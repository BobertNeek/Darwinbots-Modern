//! Bidirectional live bridge between the full CPU `Engine` and the
//! device-resident `ResidentWorld` GPU Turbo Pond engine.
//!
//! Lets any live game switch CPU → GPU Turbo → CPU at the push of a button
//! while preserving species, organisms, individual evolved DNA, energy, body,
//! chloroplasts, slime, waste, live feeding shots, obstacles, biomes, and stats.

use super::{Engine, OrganismSnapshot, Snapshot};
use crate::biology::resource_readback;
use crate::resident_world::{
    BATCH_LIMIT, FLIGHT_DEPTH, MAX_CAPACITY, MAX_ENV_ITEMS, MUTABLE_DNA_STRIDE, ResidentBiome,
    ResidentBody, ResidentCheckpoint, ResidentChloroplastBudget, ResidentConfig, ResidentCounts,
    ResidentFeeding, ResidentFlight, ResidentFlightRule, ResidentFlightTotals, ResidentGenome,
    ResidentGeometry, ResidentLaunchPhase, ResidentLightCycle, ResidentNativeScale, ResidentRead,
    ResidentSettleSchedule, ResidentWorld, TURBO_MUTABLE_DNA_VERSION, compile_single_forgiving_dna,
    format_slot_dna_row,
};
use crate::robot_state::{RobotCounters, RobotFlags, RobotState};
use crate::{
    BiomeZoneKind, BiologyState, EngineError, HistorySample, LegacyDna, OrganismId,
    ProjectileSpawn, RenderInstance, ShotSnapshot, SpeciesId, StandardMutationProfile,
    VisionSnapshot, VisualPhenotype, VmMemory,
};
use std::collections::{BTreeMap, HashMap, HashSet};
use std::f32::consts::TAU;

const UNITS: f32 = 100.0;
const FALLBACK_DNA: &str = "start\nstop\nend";
const MAX_HISTORY_SAMPLES: usize = 2_000;

#[derive(Clone)]
struct GpuSlotOrigin {
    cpu_id: OrganismId,
    gpu_generation: u32,
    initial_lineage_mutations: u32,
    original_dna: LegacyDna,
    phenotype: VisualPhenotype,
    parents: [Option<OrganismId>; 2],
    absolute_id: u64,
    parent_absolute_id: u64,
    birth_cycle: u64,
}

pub(crate) struct GpuTurboSession {
    world: ResidentWorld,
    species_map: Vec<SpeciesId>,
    slot_origins: Vec<Option<GpuSlotOrigin>>,
    base_engine_tick: u64,
    base_native_cycle: Option<i32>,
    base_births: u64,
    base_deaths: u64,
    base_mutations: u64,
    adapter_label: String,
    capacity: usize,
}

impl GpuTurboSession {
    pub(crate) fn adapter_label(&self) -> &str {
        &self.adapter_label
    }
}

fn shift_color_for_mutations(base: u32, mutations: u32, seed: u32) -> u32 {
    if mutations == 0 {
        return base;
    }
    let a = base & 0xff00_0000;
    let r = ((base >> 16) & 0xff) as i32;
    let g = ((base >> 8) & 0xff) as i32;
    let b = (base & 0xff) as i32;
    let hash = mutations.wrapping_mul(2654435761) ^ seed.wrapping_mul(2246822519);
    let dr = (((hash & 0x3f) as i32) - 32) * 2;
    let dg = ((((hash >> 6) & 0x3f) as i32) - 32) * 2;
    let db = ((((hash >> 12) & 0x3f) as i32) - 32) * 2;
    let nr = (r + dr).clamp(28, 245) as u32;
    let ng = (g + dg).clamp(28, 245) as u32;
    let nb = (b + db).clamp(28, 245) as u32;
    a | (nr << 16) | (ng << 8) | nb
}

fn wrap_device_coord(value: f32, extent: f32) -> f32 {
    let wrapped = value.rem_euclid(extent);
    if !wrapped.is_finite() || wrapped >= extent {
        0.0
    } else {
        wrapped.clamp(0.0, (extent - 1e-4).max(0.0))
    }
}

impl Engine {
    pub fn is_gpu_turbo_active(&self) -> bool {
        self.gpu_turbo.is_some()
    }

    pub fn gpu_turbo_adapter(&self) -> Option<String> {
        self.gpu_turbo
            .as_ref()
            .map(|session| session.adapter_label().to_owned())
    }

    /// Toggle live GPU Turbo Mode on or off for the currently running game.
    ///
    /// - `true`: uploads all live organisms, individual DNA, species, live feeding
    ///   shots, obstacles, and biomes onto the GPU `ResidentWorld`.
    /// - `false`: downloads the latest GPU state including mutated DNA, reconciles
    ///   it back into CPU `Engine` slots, and resumes full CPU simulation.
    pub fn set_gpu_turbo_mode(&mut self, enabled: bool) -> Result<(), EngineError> {
        if enabled {
            if self.gpu_turbo.is_some() {
                return Ok(());
            }
            let session = self.build_gpu_turbo_session()?;
            self.gpu_turbo = Some(session);
            self.publish_gpu_turbo_snapshot()?;
            Ok(())
        } else {
            let Some(mut session) = self.gpu_turbo.take() else {
                return Ok(());
            };
            let read = session.world.checkpoint()?;
            let _ = self.reconcile_gpu_checkpoint(&session, &read)?;
            self.publish_snapshot();
            Ok(())
        }
    }

    /// Sync live GPU Turbo state back into CPU `Engine` storage without leaving
    /// GPU Turbo Mode (used before saving `.db3s` files).
    pub fn sync_gpu_turbo_to_cpu(&mut self) -> Result<(), EngineError> {
        let Some(mut session) = self.gpu_turbo.take() else {
            return Ok(());
        };
        let result = (|| {
            let read = session.world.checkpoint()?;
            let next_origins = self.reconcile_gpu_checkpoint(&session, &read)?;
            session.slot_origins = next_origins;
            Ok(())
        })();
        self.gpu_turbo = Some(session);
        result
    }

    /// Read a robot's DNA source even while GPU Turbo Mode is active (reads
    /// mutated GPU bytecode directly for GPU-born offspring without leaving GPU mode).
    pub(crate) fn read_robot_dna_live(
        &mut self,
        id: OrganismId,
        marker_position: Option<u32>,
    ) -> Result<String, EngineError> {
        if let Some(session) = self.gpu_turbo.as_mut() {
            let slot = id.slot() as usize;
            if slot < session.capacity {
                if let Some(origin) = session.slot_origins[slot]
                    .as_ref()
                    .filter(|o| o.gpu_generation == id.generation())
                {
                    return Ok(origin
                        .original_dna
                        .to_robot_display_source(marker_position));
                }
                return session.world.read_slot_dna(id.slot());
            }
            return Err(EngineError::StaleOrganismId);
        }
        self.read_robot_dna(id, marker_position)
    }

    /// Advance the simulation on GPU when GPU Turbo Mode is active.
    pub(crate) fn tick_gpu_turbo(&mut self, count: u32) -> Result<(), EngineError> {
        if count == 0 {
            return Ok(());
        }
        let Some(session) = self.gpu_turbo.as_mut() else {
            return Ok(());
        };
        let mut remaining = count;
        while remaining > 0 {
            let batch = remaining.min(BATCH_LIMIT);
            session.world.submit_ticks(batch)?;
            remaining -= batch;
        }
        self.publish_gpu_turbo_snapshot()
    }

    fn build_gpu_turbo_session(&self) -> Result<GpuTurboSession, EngineError> {
        let mut live_entries: Vec<(OrganismId, &RobotState)> = Vec::new();
        for (index, slot) in self.slots.iter().enumerate() {
            if let Some(robot) = slot.organism.as_ref() {
                if robot.flags.hidden || robot.flags.dead || robot.flags.corpse {
                    continue;
                }
                live_entries.push((OrganismId::new(index as u32, slot.generation), robot));
            }
        }
        if live_entries.len() > MAX_CAPACITY {
            return Err(EngineError::Invariant(format!(
                "GPU Turbo Mode supports up to {MAX_CAPACITY} living organisms (current live population: {})",
                live_entries.len()
            )));
        }

        // Map all active/registered species (up to 64) to GPU genome indices.
        let mut species_map: Vec<SpeciesId> = Vec::new();
        let mut species_to_genome: HashMap<SpeciesId, u32> = HashMap::new();
        let mut genomes: Vec<ResidentGenome> = Vec::new();
        let fallback_dna = LegacyDna::parse(FALLBACK_DNA)?;

        let mut ensure_species = |species_id: SpeciesId, sample_dna: Option<&LegacyDna>| -> u32 {
            if let Some(&idx) = species_to_genome.get(&species_id) {
                return idx;
            }
            if genomes.len() >= 64 {
                return 0;
            }
            let species_def = self.species.get(species_id.0 as usize);
            let autotroph = species_def.is_some_and(|s| s.vegetable);
            let dna = sample_dna
                .cloned()
                .or_else(|| {
                    self.species_templates
                        .get(species_id.0 as usize)
                        .and_then(|t| t.as_ref())
                        .map(|t| t.dna.clone())
                })
                .unwrap_or_else(|| fallback_dna.clone());
            let idx = genomes.len() as u32;
            species_map.push(species_id);
            species_to_genome.insert(species_id, idx);
            genomes.push(ResidentGenome { dna, autotroph });
            idx
        };

        for (_, robot) in &live_entries {
            ensure_species(robot.identity.species, Some(&robot.program.dna));
        }
        for idx in 0..self.species.len() {
            ensure_species(SpeciesId(idx as u32), None);
        }
        if genomes.is_empty() {
            species_map.push(SpeciesId(0));
            genomes.push(ResidentGenome {
                dna: fallback_dna,
                autotroph: false,
            });
        }

        let capacity = if live_entries.len() * 2 > MAX_CAPACITY {
            MAX_CAPACITY
        } else {
            (live_entries.len().max(512) * 2)
                .next_power_of_two()
                .clamp(1024, MAX_CAPACITY)
        };

        let extent = [
            (self.config.world_width / UNITS).clamp(32.0, 1000.0),
            (self.config.world_height / UNITS).clamp(32.0, 1000.0),
        ];
        let max_contact_diameter = 2.0 * 512.0 / UNITS;
        let max_radius = max_contact_diameter * 0.5;

        let mut bodies = vec![ResidentBody::default(); capacity];
        let mut slot_dna = vec![0i32; capacity * MUTABLE_DNA_STRIDE];
        let mut slot_origins: Vec<Option<GpuSlotOrigin>> = vec![None; capacity];
        let mut cpu_to_gpu_slot: HashMap<OrganismId, (u32, u32)> = HashMap::new();
        let mut next_free = 0usize;

        for (cpu_id, robot) in live_entries {
            let preferred = cpu_id.slot() as usize;
            let gpu_slot = if preferred < capacity && bodies[preferred].alive == 0 {
                preferred
            } else {
                while next_free < capacity && bodies[next_free].alive != 0 {
                    next_free += 1;
                }
                if next_free >= capacity {
                    break;
                }
                next_free
            };

            let genome_idx = species_to_genome
                .get(&robot.identity.species)
                .copied()
                .unwrap_or(0);
            let gpu_gen = cpu_id.generation().max(1);
            let lineage_mutations = robot
                .program
                .mutation_metadata
                .total_mutations
                .min(u32::MAX as u64) as u32;
            let pos = [
                wrap_device_coord(robot.kinematics.position[0] / UNITS, extent[0]),
                wrap_device_coord(robot.kinematics.position[1] / UNITS, extent[1]),
            ];
            let vel = [
                (robot.kinematics.velocity[0] / UNITS).clamp(-0.95, 0.95),
                (robot.kinematics.velocity[1] / UNITS).clamp(-0.95, 0.95),
            ];
            let radius = (robot.materials.radius / UNITS).clamp(0.05, max_radius);
            let heading = (-robot.heading()).rem_euclid(TAU);

            bodies[gpu_slot] = ResidentBody {
                position: pos,
                velocity: vel,
                energy: (robot.materials.energy.round() as i32).clamp(1, 32_000),
                stock: ((robot.materials.body * 10.0).round() as i32).clamp(1, 320_000),
                heading,
                allele_delta: 0,
                generation: gpu_gen,
                genome: genome_idx,
                alive: 1,
                lineage_mutations,
                chloroplasts: (robot.materials.chloroplasts.round() as i32).clamp(0, 32_000),
                slime_tenths: ((robot.materials.slime * 10.0).round() as i32).clamp(0, 2_000),
                waste: (robot.materials.waste.round() as i32).clamp(0, 32_000),
                age: robot.counters.age.min(999_999) as u32,
                radius,
                radius_pad: 0,
            };

            let compiled_row = compile_single_forgiving_dna(&robot.program.dna);
            let start = gpu_slot * MUTABLE_DNA_STRIDE;
            slot_dna[start..start + MUTABLE_DNA_STRIDE].copy_from_slice(&compiled_row);

            slot_origins[gpu_slot] = Some(GpuSlotOrigin {
                cpu_id,
                gpu_generation: gpu_gen,
                initial_lineage_mutations: lineage_mutations,
                original_dna: robot.program.dna.clone(),
                phenotype: robot.phenotype.clone(),
                parents: robot.identity.parents,
                absolute_id: robot.identity.absolute_id,
                parent_absolute_id: robot.identity.parent_absolute_id,
                birth_cycle: robot.counters.birth_cycle,
            });
            cpu_to_gpu_slot.insert(cpu_id, (gpu_slot as u32, gpu_gen));
        }

        // Upload live -1 / -2 feeding shots into GPU flight slots.
        let mut flights: Vec<ResidentFlight> = Vec::new();
        let mut used_flight_slots: HashSet<u32> = HashSet::new();
        for idx in 0..self.projectiles.alive.len() {
            if !self.projectiles.alive[idx] {
                continue;
            }
            let kind = self.projectiles.kinds[idx];
            let phase = match kind {
                -1 => 1u32,
                -2 => 2u32,
                _ => continue,
            };
            let owner_cpu = self.projectiles.owners[idx];
            let Some(&(owner_gpu, owner_gen)) = cpu_to_gpu_slot.get(&owner_cpu) else {
                continue;
            };
            let mut chosen_slot = None;
            // Place pre-existing CPU flights at the high end of the 48-tick ring
            // so newly spawned GPU shots on ticks 0..22 never collide with them.
            for ring in (0..FLIGHT_DEPTH).rev() {
                let candidate = (ring * capacity) as u32 + owner_gpu;
                if used_flight_slots.insert(candidate) {
                    chosen_slot = Some(candidate);
                    break;
                }
            }
            let Some(flight_slot) = chosen_slot else {
                continue;
            };
            let range = (self.projectiles.ranges[idx].round() as u32).clamp(1, 22);
            let age = self.projectiles.ages[idx];
            let ticks_left = range.saturating_sub(age).clamp(1, range);
            let power = (self.projectiles.energies[idx].round() as i32).clamp(1, 1000);
            let payload = if phase == 2 {
                self.projectiles.values[idx].abs().clamp(1, 1000)
            } else {
                0
            };
            let pos = [
                wrap_device_coord(self.projectiles.positions[idx][0] / UNITS, extent[0]),
                wrap_device_coord(self.projectiles.positions[idx][1] / UNITS, extent[1]),
            ];
            let vel = [
                (self.projectiles.velocities[idx][0] / UNITS).clamp(-4.9, 4.9),
                (self.projectiles.velocities[idx][1] / UNITS).clamp(-4.9, 4.9),
            ];
            flights.push(ResidentFlight {
                position: pos,
                velocity: vel,
                phase,
                ticks_left,
                owner: owner_gpu,
                owner_generation: owner_gen,
                payload,
                nominal_power: power,
                slot: flight_slot,
                initial_ticks: range,
            });
        }
        flights.sort_by_key(|f| f.slot);

        // Convert obstacles (up to 16) and biomes (up to 16) to device units.
        let obstacles: Vec<[f32; 4]> = self
            .obstacles
            .iter()
            .take(MAX_ENV_ITEMS)
            .map(|ob| {
                [
                    ob.minimum[0] / UNITS,
                    ob.minimum[1] / UNITS,
                    ob.maximum[0] / UNITS,
                    ob.maximum[1] / UNITS,
                ]
            })
            .collect();
        let biomes: Vec<ResidentBiome> = self
            .biomes
            .iter()
            .take(MAX_ENV_ITEMS)
            .map(|b| {
                let (kind, param0, param1) = match b.zone {
                    BiomeZoneKind::LightZone { intensity } => (1, intensity, 0.0),
                    BiomeZoneKind::ThermalVent { energy_per_tick } => (2, energy_per_tick, 0.0),
                    BiomeZoneKind::FluidCurrent { force } => (3, force[0] / UNITS, force[1] / UNITS),
                    BiomeZoneKind::ViscosityZone { drag_multiplier } => (4, drag_multiplier, 0.0),
                    BiomeZoneKind::ToxinPocket {
                        damage_per_tick,
                        waste_per_tick,
                    } => (5, damage_per_tick as f32, waste_per_tick as f32),
                };
                ResidentBiome {
                    center: [b.center[0] / UNITS, b.center[1] / UNITS],
                    radius: b.radius / UNITS,
                    kind,
                    param0,
                    param1,
                }
            })
            .collect();

        let mutation_per_million = if self.mutations_enabled {
            ((20_000.0 * self.global_mutation_multiplier.max(0.0)).round() as u32)
                .clamp(0, 1_000_000)
        } else {
            0
        };
        let drag = (1.0 - self.config.drag).clamp(0.5, 1.0);
        let max_speed = (self.config.physics.max_velocity / UNITS).clamp(0.1, 1.0);
        let accel = (self.config.physics.movement_efficiency / UNITS).clamp(0.001, 10.0);
        let ambient = (self.config.brownian_motion * 0.5 / UNITS).clamp(0.0, 1.0);
        let plant_body_permille = (self.config.vegetation.feeding_to_body * 1000.0)
            .round()
            .clamp(0.0, 1000.0) as u32;
        let photosynthesis = self.config.vegetation.max_energy_per_tick.clamp(0, 1000);
        let upkeep = self.config.metabolism_cost.clamp(0, 1000);
        let seed = ((self.config.seed ^ self.tick.wrapping_mul(0x9e37_79b9)) as u32).max(1);

        let config = ResidentConfig {
            extent,
            seed,
            geometry: ResidentGeometry::CellBitsets,
            sight: 14.4,
            bite_reach: 3.6,
            bite_units: 18,
            upkeep,
            photosynthesis,
            acceleration: accel,
            drag,
            maximum_speed: max_speed,
            mutation_per_million,
            light_cycle: Some(ResidentLightCycle {
                day_ticks: 1,
                dark_ticks: 0,
                band: [0.0, 1.0],
            }),
            settle_schedule: ResidentSettleSchedule::PermutedWork,
            feeding: ResidentFeeding::NativeEnergyFlight,
            flight_rule: ResidentFlightRule::StaticNativeDose,
            chloroplast_budget: ResidentChloroplastBudget::StarterZeroCost,
            launch_phase: ResidentLaunchPhase::PostMotion,
            native_cold_senses: false,
            native_photosynthesis: true,
            native_snapshot_contacts: true,
            native_brownian_inertia: true,
            native_fixed_ports: false,
            native_private_vm: false,
            native_peer_ports: false,
            native_actuation_shot: false,
            actuation_shot_cost: 0,
            native_virtual_shots: false,
            mutable_dna: true,
            native_scale: Some(ResidentNativeScale {
                native_units_per_device: UNITS,
                max_contact_diameter,
                ambient_impulse: ambient,
                plant_body_permille,
            }),
        };

        let checkpoint = ResidentCheckpoint {
            version: TURBO_MUTABLE_DNA_VERSION,
            tick: 0,
            config,
            genomes,
            bodies,
            flights,
            flight_totals: ResidentFlightTotals::default(),
            environmental_chloroplast_units: 0,
            private_vm: Vec::new(),
            peer_state: Vec::new(),
            actuation_totals: Default::default(),
            shot_taste: Vec::new(),
            slot_dna,
            obstacles,
            biomes,
            counts: ResidentCounts::default(),
        };

        let world = ResidentWorld::restore(checkpoint)?;
        let receipt = world.adapter();
        let adapter_label = format!("{} ({})", receipt.name, receipt.backend);

        Ok(GpuTurboSession {
            world,
            species_map,
            slot_origins,
            base_engine_tick: self.tick,
            base_native_cycle: self.native_cycle,
            base_births: self.stats.births,
            base_deaths: self.stats.deaths,
            base_mutations: self.stats.mutations,
            adapter_label,
            capacity,
        })
    }

    /// Download one compact `LabFrame` (no `slot_dna` readback) and project it into
    /// `self.snapshot` so the main Desktop viewport renders the live GPU pond natively.
    pub(crate) fn publish_gpu_turbo_snapshot(&mut self) -> Result<(), EngineError> {
        let Some(session) = self.gpu_turbo.as_mut() else {
            return Ok(());
        };
        let lab = session.world.lab_frame()?;
        if lab.frame.fault != 0 {
            return Err(EngineError::Gpu(format!(
                "GPU Turbo Mode reported device fault code {}",
                lab.frame.fault
            )));
        }

        let gpu_ticks = u64::from(lab.frame.tick);
        self.tick = session.base_engine_tick.saturating_add(gpu_ticks);
        if let Some(base_cycle) = session.base_native_cycle {
            self.native_cycle = Some(base_cycle.saturating_add(lab.frame.tick as i32));
        }

        self.stats.completed_cycles = self.tick;
        self.stats.population = lab.frame.cells.len();
        self.stats.births = session.base_births.saturating_add(u64::from(lab.frame.births));
        self.stats.deaths = session.base_deaths.saturating_add(u64::from(lab.frame.deaths));
        self.stats.mutations = session
            .base_mutations
            .saturating_add(u64::from(lab.frame.mutations));

        let mut total_energy: i64 = 0;
        let mut total_chloroplasts: i64 = 0;
        let mut total_mutations_sum: u64 = 0;
        let mut organisms = Vec::with_capacity(lab.frame.cells.len());
        let mut render_instances = Vec::with_capacity(lab.frame.cells.len());
        let mut species_counts: BTreeMap<usize, (usize, i64)> = BTreeMap::new();

        for cell in &lab.frame.cells {
            let genome_idx = cell.genome as usize;
            let species_id = session
                .species_map
                .get(genome_idx)
                .copied()
                .unwrap_or(SpeciesId(0));
            let species_def = self.species.get(species_id.0 as usize);
            let vegetable = species_def.is_some_and(|s| s.vegetable);
            let base_color = species_def.map_or(0xff62_a844, |s| s.color);
            let base_skin = species_def.map_or_else(crate::default_skin, |s| s.skin);
            let founder_name = species_def.map_or_else(String::new, |s| s.name.clone());

            let origin = session
                .slot_origins
                .get(cell.slot as usize)
                .and_then(|o| o.as_ref())
                .filter(|o| o.gpu_generation == cell.generation);

            let phenotype = if let Some(orig) = origin {
                orig.phenotype.clone()
            } else {
                VisualPhenotype {
                    lineage_id: u64::from(species_id.0) + 1,
                    color: shift_color_for_mutations(base_color, cell.lineage_mutations, cell.slot),
                    skin: base_skin,
                    accumulated_mutations: cell.lineage_mutations,
                }
            };

            let aim = (cell.native_heading * 200.0).round() as i32;
            let body = (cell.soil_or_body_stock / 10).max(1);
            let id = OrganismId::new(cell.slot, cell.generation);
            let mut flags = RobotFlags::default();
            flags.vegetable = vegetable;

            total_energy += i64::from(cell.energy);
            total_chloroplasts += i64::from(cell.chloroplasts);
            total_mutations_sum += u64::from(cell.lineage_mutations);

            let entry = species_counts.entry(species_id.0 as usize).or_insert((0, 0));
            entry.0 += 1;
            entry.1 += i64::from(cell.energy);

            organisms.push(OrganismSnapshot {
                id,
                generation: cell.generation,
                flags,
                counters: RobotCounters {
                    generation: cell.generation,
                    birth_cycle: origin.map_or(self.tick, |o| o.birth_cycle),
                    ..RobotCounters::default()
                },
                position: cell.position,
                velocity: [0.0, 0.0],
                energy: cell.energy,
                age: 0,
                birth_cycle: origin.map_or(self.tick, |o| o.birth_cycle),
                current_gene: 0,
                condition_count: 0,
                activation_bitmap: Vec::new(),
                activation_history: Vec::new(),
                debug_text: String::new(),
                private_variable_count: 0,
                used_variables: Vec::new(),
                occurrence_counts: vec![0; 21],
                memory: Vec::new(),
                species: species_id,
                founder_name,
                vegetable,
                parents: origin.map_or([None, None], |o| o.parents),
                parent_absolute_id: origin.map_or(0, |o| o.parent_absolute_id),
                body,
                mass: (body as f32 * 0.001 + cell.chloroplasts as f32 * 0.99).max(1.0),
                radius: cell.radius,
                waste: 0,
                permanent_waste: 0,
                shell: 0,
                slime: 0,
                venom: 0,
                poison: 0,
                touch: 0,
                taste: 0,
                chloroplasts: cell.chloroplasts,
                aim,
                paralyzed: 0,
                poisoned: 0,
                offspring: 0,
                descendants: 0,
                kills: 0,
                simulation_id: u64::from(cell.slot),
                unique_id: origin.map_or(u64::from(cell.slot) + 1, |o| o.absolute_id),
                virus_timer: 0,
                new_mutations: 0,
                total_mutations: u64::from(cell.lineage_mutations),
                last_mutation_cycle: None,
                last_mutation_kind: None,
                mutation_log: Vec::new(),
                mutation_class_counts: BTreeMap::new(),
                subspecies: 0,
                mutation_profile: StandardMutationProfile::default(),
                dna_length: 0,
                gene_count: 0,
                phenotype: phenotype.clone(),
                vision: VisionSnapshot::default(),
                flagella: Vec::new(),
                powers: crate::cell_powers::CellPowersSnapshot::default(),
            });

            render_instances.push(RenderInstance {
                slot: cell.slot,
                position: cell.position,
                radius: cell.radius,
                color: phenotype.color,
                generation: cell.generation,
                aim,
                skin: phenotype.skin,
                lineage_id: phenotype.lineage_id,
                vegetable,
            });
        }

        self.stats.total_energy = total_energy;

        // Project live GPU feeding packets into ShotSnapshot for viewport rendering.
        let shots: Vec<ShotSnapshot> = lab
            .packets
            .iter()
            .map(|p| {
                let is_return = p.phase == 2;
                let end = [p.position[0] + p.velocity[0], p.position[1] + p.velocity[1]];
                ShotSnapshot {
                    owner: OrganismId::new(p.owner, p.generation),
                    start: p.position,
                    end,
                    velocity: p.velocity,
                    age: 0,
                    range: 10,
                    energy: 20.0,
                    kind: if is_return { -2 } else { -1 },
                    value: 20,
                    alive: true,
                    impact_flash: false,
                    color: if is_return { 0xff38_bdf8 } else { 0xfff9_7316 },
                    source_vegetable: false,
                    source_species_name: None,
                    memory_location: 0,
                    memory_value: 0,
                    stored: false,
                    gene_number: 0,
                    dna_length: 0,
                    payload: None,
                }
            })
            .collect();

        // Append a live history sample if tick advanced.
        if self.history.last().is_none_or(|h| h.tick < self.tick) {
            let pop = organisms.len();
            let pop_f = pop.max(1) as f64;
            let species_graphs = species_counts
                .iter()
                .filter_map(|(&idx, &(count, nrg))| {
                    let s = self.species.get(idx)?;
                    let mut values = BTreeMap::new();
                    values.insert("population".to_owned(), count as f64);
                    values.insert("energy".to_owned(), nrg as f64);
                    Some(crate::SpeciesGraphSample {
                        name: s.name.clone(),
                        color: s.color,
                        values,
                    })
                })
                .collect();
            self.history.push(HistorySample {
                tick: self.tick,
                population: pop,
                total_energy,
                births: self.stats.births,
                deaths: self.stats.deaths,
                mutations: self.stats.mutations,
                shots_fired: self.stats.shots_fired,
                projectile_impacts: self.stats.projectile_impacts,
                plant_energy_generated: self.stats.plant_energy_generated,
                average_mutations: total_mutations_sum as f64 / pop_f,
                average_mutations_per_dna_length: 0.0,
                average_age: 0.0,
                average_descendents: 0.0,
                average_energy: total_energy as f64 / pop_f,
                average_dna_length: 0.0,
                average_dna_conditions: 0.0,
                dynamic_cost_stats: 0.0,
                species_diversity: species_counts.len() as f64,
                average_chloroplasts: total_chloroplasts as f64 / pop_f,
                selective_genetic_distance: 0.0,
                generational_distance: 0.0,
                slow_genetic_distance: 0.0,
                species_graphs,
                dynamic_cost_series: [0.0; 6],
            });
            if self.history.len() > MAX_HISTORY_SAMPLES {
                let overflow = self.history.len() - MAX_HISTORY_SAMPLES;
                self.history.drain(0..overflow);
            }
        }

        let adapter_label = session.adapter_label.clone();

        self.snapshot = Snapshot {
            schema_version: super::default_snapshot_schema_version(),
            tick: self.tick,
            native_cycle: self.native_cycle,
            native_sun_on: self.native_sun_on(),
            native_light_field: self.native_light_field(),
            native_f1_enabled: self.native_f1_enabled(),
            gene_activation_meter: None,
            native_scene_palette: self.native_scene_palette,
            death_poffs_enabled: self.death_poffs_enabled,
            ordinary_restart_available: self.ordinary_restart_available(),
            ordinary_restart_on_extinction: self.ordinary_restart.enabled,
            ordinary_restart_pending: self.ordinary_restart.pending,
            ordinary_restart_count: self.ordinary_restart.count,
            world_size: [self.config.world_width, self.config.world_height],
            organisms,
            corpses: self.corpse_views(),
            shots,
            history: self.history.clone(),
            stats: self.stats.clone(),
            ties: Vec::new(),
            render_instances,
            species: self.species.clone(),
            mutations_enabled: self.mutations_enabled,
            global_mutation_multiplier: self.global_mutation_multiplier,
            mutation_profile: self.default_mutation_profile.clone(),
            ties_enabled: self.ties_enabled,
            robot_fixing_allowed: self.robot_fixing_allowed,
            asexual_reproduction_allowed: self.asexual_reproduction_allowed,
            player_bot: self.player_bot.clone(),
            restriction_options: self.restriction_options.clone(),
            obstacles: self.obstacles.clone(),
            biomes: self.biomes.clone(),
            scents: Vec::new(),
            teleporters: self.teleporters.clone(),
            file_teleporters: self.file_teleporters.clone(),
            phase_timings: self.phase_timings.clone(),
            local_mode: self.local_mode.presentation(),
            gpu_turbo_active: true,
            gpu_turbo_adapter: Some(adapter_label),
        };
        self.snapshot_publication_count += 1;
        Ok(())
    }

    /// Reconcile a full GPU `ResidentCheckpoint` (with evolved `slot_dna` and live
    /// `flights`) back into CPU `self.slots`, `self.projectiles`, and counters.
    fn reconcile_gpu_checkpoint(
        &mut self,
        session: &GpuTurboSession,
        read: &ResidentRead,
    ) -> Result<Vec<Option<GpuSlotOrigin>>, EngineError> {
        let cp = &read.checkpoint;
        let fallback_dna = LegacyDna::parse(FALLBACK_DNA)?;

        // 1. Identify which original CPU organisms survived on GPU.
        let mut surviving_cpu_ids: HashSet<OrganismId> = HashSet::new();
        for (gpu_slot, body) in cp.bodies.iter().enumerate() {
            if body.alive == 0 {
                continue;
            }
            if let Some(origin) = session
                .slot_origins
                .get(gpu_slot)
                .and_then(|o| o.as_ref())
                .filter(|o| o.gpu_generation == body.generation)
            {
                surviving_cpu_ids.insert(origin.cpu_id);
            }
        }

        // 2. Remove CPU robots that died while running on GPU.
        let to_remove: Vec<OrganismId> = self
            .slots
            .iter()
            .enumerate()
            .filter_map(|(index, slot)| {
                let robot = slot.organism.as_ref()?;
                if robot.flags.hidden || robot.flags.corpse {
                    return None;
                }
                let id = OrganismId::new(index as u32, slot.generation);
                (!surviving_cpu_ids.contains(&id)).then_some(id)
            })
            .collect();
        for id in to_remove {
            let _ = self.slots.remove(id);
        }

        // Drop ties referencing removed organisms.
        let slots_ref = &self.slots;
        self.ties.retain(|tie| {
            super::slot_id_valid(slots_ref, tie.first) && super::slot_id_valid(slots_ref, tie.second)
        });

        // 3. Update survivors and spawn GPU-born descendants into CPU `self.slots`.
        let mut gpu_to_cpu_id: HashMap<u32, OrganismId> = HashMap::new();
        let mut next_origins: Vec<Option<GpuSlotOrigin>> = vec![None; session.capacity];

        for (gpu_slot, body) in cp.bodies.iter().enumerate() {
            if body.alive == 0 {
                continue;
            }
            let pos = [
                (body.position[0] * UNITS).clamp(0.0, self.config.world_width),
                (body.position[1] * UNITS).clamp(0.0, self.config.world_height),
            ];
            let vel = [body.velocity[0] * UNITS, body.velocity[1] * UNITS];
            let native_heading = (-body.heading).rem_euclid(TAU);
            let aim = resource_readback(native_heading * 200.0);
            let body_pts = (body.stock as f32 / 10.0).max(1.0);
            let radius = (body.radius * UNITS).max(5.0);
            let slime = body.slime_tenths as f32 / 10.0;
            let species_id = session
                .species_map
                .get(body.genome as usize)
                .copied()
                .unwrap_or(SpeciesId(0));

            let matched_origin = session
                .slot_origins
                .get(gpu_slot)
                .and_then(|o| o.as_ref())
                .filter(|o| o.gpu_generation == body.generation);

            if let Some(origin) = matched_origin {
                if let Ok(robot) = self.slots.get_mut(origin.cpu_id) {
                    robot.kinematics.previous_position = robot.kinematics.position;
                    robot.kinematics.position = pos;
                    robot.kinematics.velocity = vel;
                    robot.kinematics.actual_velocity = vel;
                    robot.kinematics.aim_radians = Some(native_heading);
                    robot.kinematics.aim_vector = [native_heading.cos(), -native_heading.sin()];
                    robot.materials.energy = body.energy as f32;
                    robot.materials.previous_energy = body.energy as f32;
                    robot.materials.body = body_pts;
                    robot.materials.previous_body = body_pts;
                    robot.materials.radius = radius;
                    robot.materials.chloroplasts = body.chloroplasts as f32;
                    robot.materials.slime = slime;
                    robot.materials.waste = body.waste as f32;
                    robot.materials.aim = aim;
                    robot.counters.age = u64::from(body.age);

                    if body.lineage_mutations != origin.initial_lineage_mutations {
                        let dna = decode_slot_dna(
                            &cp.slot_dna,
                            gpu_slot,
                            &origin.original_dna,
                        );
                        robot.program.dna = dna;
                        robot.program.mutation_metadata.total_mutations =
                            u64::from(body.lineage_mutations);
                    }

                    gpu_to_cpu_id.insert(gpu_slot as u32, origin.cpu_id);
                    next_origins[gpu_slot] = Some(GpuSlotOrigin {
                        cpu_id: origin.cpu_id,
                        gpu_generation: body.generation,
                        initial_lineage_mutations: body.lineage_mutations,
                        original_dna: robot.program.dna.clone(),
                        phenotype: robot.phenotype.clone(),
                        parents: robot.identity.parents,
                        absolute_id: robot.identity.absolute_id,
                        parent_absolute_id: robot.identity.parent_absolute_id,
                        birth_cycle: robot.counters.birth_cycle,
                    });
                    continue;
                }
            }

            // Newborn organism created on GPU during Turbo Mode.
            let species_def = self.species.get(species_id.0 as usize).cloned();
            let vegetable = species_def.as_ref().is_some_and(|s| s.vegetable);
            let species_template_dna = self
                .species_templates
                .get(species_id.0 as usize)
                .and_then(|t| t.as_ref())
                .map(|t| &t.dna)
                .or_else(|| cp.genomes.get(body.genome as usize).map(|g| &g.dna))
                .unwrap_or(&fallback_dna);

            let evolved_dna = decode_slot_dna(&cp.slot_dna, gpu_slot, species_template_dna);
            let mut materials = BiologyState::default();
            materials.energy = body.energy as f32;
            materials.previous_energy = body.energy as f32;
            materials.body = body_pts;
            materials.previous_body = body_pts;
            materials.mass = (body_pts * 0.001 + body.chloroplasts as f32 * 0.99).max(1.0);
            materials.radius = radius;
            materials.chloroplasts = body.chloroplasts as f32;
            materials.slime = slime;
            materials.waste = body.waste as f32;
            materials.aim = aim;

            let base_color = species_def.as_ref().map_or(0xff62_a844, |s| s.color);
            let base_skin = species_def
                .as_ref()
                .map_or_else(crate::default_skin, |s| s.skin);
            let lineage_id = self.next_lineage_id.max(1);
            self.next_lineage_id = lineage_id + 1;
            let phenotype = VisualPhenotype {
                lineage_id,
                color: shift_color_for_mutations(base_color, body.lineage_mutations, gpu_slot as u32),
                skin: base_skin,
                accumulated_mutations: body.lineage_mutations,
            };

            let rng_seed = ((u64::from(body.generation) << 32) ^ (gpu_slot as u64 + 1)).max(1);
            let mut robot = RobotState::new(
                evolved_dna.clone(),
                VmMemory::default(),
                rng_seed,
                species_id,
                [None, None],
                vegetable,
                pos,
                materials,
                phenotype.clone(),
            );
            robot.kinematics.velocity = vel;
            robot.kinematics.actual_velocity = vel;
            robot.kinematics.aim_radians = Some(native_heading);
            robot.kinematics.aim_vector = [native_heading.cos(), -native_heading.sin()];
            robot.counters.age = u64::from(body.age);
            robot.counters.generation = body.generation;
            robot.counters.birth_cycle = self.tick.saturating_sub(u64::from(body.age));
            robot.program.mutation_metadata.total_mutations = u64::from(body.lineage_mutations);
            let abs_id = self.next_absolute_id.max(1);
            self.next_absolute_id = abs_id + 1;
            robot.identity.absolute_id = abs_id;
            if let Some(def) = species_def.as_ref() {
                robot.identity.species_file = def.name.clone();
            }

            let cpu_id = self.slots.spawn(robot);
            gpu_to_cpu_id.insert(gpu_slot as u32, cpu_id);
            next_origins[gpu_slot] = Some(GpuSlotOrigin {
                cpu_id,
                gpu_generation: body.generation,
                initial_lineage_mutations: body.lineage_mutations,
                original_dna: evolved_dna,
                phenotype,
                parents: [None, None],
                absolute_id: abs_id,
                parent_absolute_id: 0,
                birth_cycle: self.tick.saturating_sub(u64::from(body.age)),
            });
        }

        // 4. Restore live GPU feeding shots back into CPU `self.projectiles`.
        self.projectiles = crate::ProjectilePool::default();
        for flight in &cp.flights {
            if !matches!(flight.phase, 1 | 2) {
                continue;
            }
            let Some(&owner_id) = gpu_to_cpu_id.get(&flight.owner) else {
                continue;
            };
            let pos = [flight.position[0] * UNITS, flight.position[1] * UNITS];
            let vel = [flight.velocity[0] * UNITS, flight.velocity[1] * UNITS];
            let angle = (-vel[1]).atan2(vel[0]).rem_euclid(TAU);
            let kind = if flight.phase == 2 { -2 } else { -1 };
            let value = if flight.phase == 2 {
                flight.payload as f32
            } else {
                flight.nominal_power as f32
            };
            let spawn = ProjectileSpawn {
                owner: owner_id,
                owner_position: pos,
                owner_velocity: vel,
                owner_actual_velocity: vel,
                correct_position: false,
                owner_radius: 0.0,
                owner_virtual_body: 1_000.0,
                range_multiplier: 1.0,
                angle,
                kind,
                value,
                payload: None,
                source_species_name: None,
                toxin_memory_location: 0,
                toxin_memory_value: 0,
                color: if flight.phase == 2 {
                    0xff38_bdf8
                } else {
                    0xfff9_7316
                },
                source_vegetable: false,
                stored: false,
                gene_number: 0,
                dna_length: 0,
            };
            let slot = self.projectiles.spawn(spawn, &self.config.shots);
            if let Some(idx) = (slot != u32::MAX).then_some(slot as usize) {
                self.projectiles.positions[idx] = pos;
                self.projectiles.previous_positions[idx] = pos;
                self.projectiles.velocities[idx] = vel;
                self.projectiles.ranges[idx] = flight.initial_ticks as f32;
                self.projectiles.ages[idx] = flight.initial_ticks.saturating_sub(flight.ticks_left);
            }
        }

        // 5. Commit final ticks & cumulative stats.
        let gpu_ticks = u64::from(cp.tick);
        self.tick = session.base_engine_tick.saturating_add(gpu_ticks);
        if let Some(base_cycle) = session.base_native_cycle {
            self.native_cycle = Some(base_cycle.saturating_add(cp.tick as i32));
        }
        self.stats.completed_cycles = self.tick;
        self.stats.births = session.base_births.saturating_add(u64::from(cp.counts.births));
        self.stats.deaths = session.base_deaths.saturating_add(u64::from(cp.counts.deaths));
        self.stats.mutations = session
            .base_mutations
            .saturating_add(u64::from(cp.counts.mutations));
        self.pending_gpu_render_instances = None;
        self.pending_gpu_collision_pairs = None;

        Ok(next_origins)
    }
}

fn decode_slot_dna(slot_dna: &[i32], gpu_slot: usize, fallback: &LegacyDna) -> LegacyDna {
    let start = gpu_slot * MUTABLE_DNA_STRIDE;
    let Some(row) = slot_dna.get(start..start + MUTABLE_DNA_STRIDE) else {
        return fallback.clone();
    };
    let text = format_slot_dna_row(row);
    if text.trim().is_empty() {
        return fallback.clone();
    }
    LegacyDna::parse(&text).unwrap_or_else(|_| fallback.clone())
}

#[cfg(test)]
mod tests {
    use super::*;
    use crate::{BackendPreference, BiomeZone, EngineConfig, Obstacle, SaveFile, SpeciesDefinition};

    const PLANT: &str =
        include_str!("../../../../Installer/bots/Alga_Minimalis_Chloroplastus.txt");
    const ANIMAL: &str = include_str!("../../../../Installer/bots/Animal_Minimalis.txt");
    const CUSTOM_WORKSHOP_BOT: &str = r#"
cond
 *.eye5 20 >
 *.body 50 >
start
 10 .up store
 3 .flagella store
else
 5 .sx store
 40 .aimdx store
stop
cond
 *.nrg 4000 >
start
 40 .repro store
stop
end
"#;

    fn make_live_pond() -> Engine {
        let config = EngineConfig {
            seed: 42,
            backend: BackendPreference::Cpu,
            organism_capacity: 4_000,
            ..Default::default()
        };
        let mut engine = Engine::new_native(config).expect("create native engine");
        let plant_dna = engine.load_dna_source(PLANT).unwrap();
        let animal_dna = engine.load_dna_source(ANIMAL).unwrap();
        let custom_dna = engine.load_dna_source(CUSTOM_WORKSHOP_BOT).unwrap();

        let sp_plant = engine.register_species(SpeciesDefinition {
            name: "Alga Minimalis".to_owned(),
            vegetable: true,
            color: 0xff4c_963b,
            mutation_rate: 1.0,
            minimum_population: 20,
            reseed: true,
            skin: crate::default_skin(),
            custom_skin: true,
            ..Default::default()
        });
        let sp_animal = engine.register_species(SpeciesDefinition {
            name: "Animal Minimalis".to_owned(),
            vegetable: false,
            color: 0xff23_9ac0,
            mutation_rate: 1.0,
            minimum_population: 10,
            reseed: true,
            skin: crate::default_skin(),
            custom_skin: true,
            ..Default::default()
        });
        let sp_custom = engine.register_species(SpeciesDefinition {
            name: "Custom Flagellate".to_owned(),
            vegetable: false,
            color: 0xffd9_46ef,
            mutation_rate: 1.0,
            minimum_population: 5,
            reseed: false,
            skin: crate::default_skin(),
            custom_skin: true,
            ..Default::default()
        });

        engine
            .spawn_species_batch_with_native_placement(plant_dna, sp_plant, vec![[0.; 2]; 180], 5_000, true)
            .unwrap();
        engine
            .spawn_species_batch_with_native_placement(animal_dna, sp_animal, vec![[0.; 2]; 60], 5_000, true)
            .unwrap();
        engine
            .spawn_species_batch_with_native_placement(custom_dna, sp_custom, vec![[0.; 2]; 20], 5_000, true)
            .unwrap();

        // Give starter plants chloroplasts so they immediately photosynthesize & reproduce.
        for slot in engine.slots.iter_mut() {
            if let Some(robot) = slot.organism.as_mut() {
                if robot.flags.vegetable {
                    robot.materials.chloroplasts = 8_000.0;
                }
            }
        }
        engine
            .add_obstacle(Obstacle::new(1, [6_000.0, 4_000.0], [7_200.0, 5_200.0]))
            .unwrap();
        engine
            .add_biome_zone(BiomeZone {
                id: 0,
                label: "Vent".to_owned(),
                center: [3_000.0, 3_000.0],
                radius: 1_500.0,
                color: 0x66dc8b5c,
                zone: BiomeZoneKind::ThermalVent {
                    energy_per_tick: 15.0,
                },
            })
            .unwrap();
        engine.global_mutation_multiplier = 25.0; // high rate so mutations happen fast in test
        engine
    }

    #[test]
    fn live_engine_switches_cpu_to_gpu_turbo_and_back_with_evolved_dna_and_save() {
        let mut engine = make_live_pond();
        engine.tick_many(5).unwrap();
        let cpu_tick_before = engine.snapshot().tick;
        let cpu_pop_before = engine.snapshot().organisms.len();
        assert_eq!(cpu_tick_before, 5);
        assert!(cpu_pop_before >= 200);
        assert!(!engine.snapshot().gpu_turbo_active);

        // Switch live game to GPU Turbo Mode!
        engine.set_gpu_turbo_mode(true).unwrap();
        assert!(engine.is_gpu_turbo_active());
        assert!(engine.snapshot().gpu_turbo_active);
        assert!(engine.snapshot().gpu_turbo_adapter.is_some());
        assert_eq!(engine.snapshot().organisms.len(), cpu_pop_before);
        assert_eq!(engine.snapshot().obstacles.len(), 1);
        assert_eq!(engine.snapshot().biomes.len(), 1);

        // Run 256 ticks on GPU in one batch!
        let started = std::time::Instant::now();
        engine.tick_many(256).unwrap();
        let elapsed = started.elapsed();

        let gpu_snap = engine.snapshot().clone();
        assert_eq!(gpu_snap.tick, cpu_tick_before + 256);
        assert!(gpu_snap.gpu_turbo_active);
        assert!(gpu_snap.organisms.len() > 0);
        let tps = 256.0 / elapsed.as_secs_f64().max(1e-6);
        eprintln!(
            "Live Game GPU Turbo: adapter={:?}, pop={}->{}, births={}, mutations={}, 256 ticks in {:.3}s ({:.1} TPS)",
            gpu_snap.gpu_turbo_adapter,
            cpu_pop_before,
            gpu_snap.organisms.len(),
            gpu_snap.stats.births,
            gpu_snap.stats.mutations,
            elapsed.as_secs_f64(),
            tps
        );
        assert!(
            gpu_snap.stats.births > 0,
            "expected GPU Turbo Mode to produce births in live game"
        );
        assert!(
            gpu_snap.stats.mutations > 0,
            "expected GPU Turbo Mode to produce real DNA mutations"
        );

        // Inspect DNA live while still in GPU Turbo Mode.
        let sample_id = gpu_snap.organisms[0].id;
        let live_dna = engine.read_robot_dna_live(sample_id, None).unwrap();
        assert!(!live_dna.trim().is_empty());

        // Test live sync-to-CPU while staying in GPU Turbo Mode (for saving mid-GPU run).
        engine.sync_gpu_turbo_to_cpu().unwrap();
        assert!(engine.is_gpu_turbo_active());
        let saved_mid_gpu = SaveFile::encode(&engine).unwrap();
        let reloaded_mid = SaveFile::decode(&saved_mid_gpu).unwrap();
        assert_eq!(reloaded_mid.snapshot().tick, gpu_snap.tick);
        assert_eq!(reloaded_mid.snapshot().organisms.len(), gpu_snap.organisms.len());

        // Switch the live game cleanly back to Classic CPU!
        engine.set_gpu_turbo_mode(false).unwrap();
        assert!(!engine.is_gpu_turbo_active());
        assert!(!engine.snapshot().gpu_turbo_active);
        assert_eq!(engine.snapshot().tick, gpu_snap.tick);
        assert_eq!(engine.snapshot().organisms.len(), gpu_snap.organisms.len());

        // Continue ticking 10 more cycles on Classic CPU!
        engine.tick_many(10).unwrap();
        assert_eq!(engine.snapshot().tick, gpu_snap.tick + 10);
        assert!(!engine.snapshot().organisms.is_empty());

        // Full .db3s save & decode after round-trip.
        let saved = SaveFile::encode(&engine).unwrap();
        let restored = SaveFile::decode(&saved).unwrap();
        assert_eq!(restored.snapshot().tick, gpu_snap.tick + 10);
    }

    #[test]
    fn rapid_cpu_gpu_cpu_gpu_cpu_toggle_preserves_live_game() {
        let mut engine = make_live_pond();
        engine.tick_many(2).unwrap();
        assert_eq!(engine.snapshot().tick, 2);

        engine.set_gpu_turbo_mode(true).unwrap();
        engine.tick_many(32).unwrap();
        assert_eq!(engine.snapshot().tick, 34);

        engine.set_gpu_turbo_mode(false).unwrap();
        engine.tick_many(3).unwrap();
        assert_eq!(engine.snapshot().tick, 37);

        engine.set_gpu_turbo_mode(true).unwrap();
        engine.tick_many(32).unwrap();
        assert_eq!(engine.snapshot().tick, 69);

        engine.set_gpu_turbo_mode(false).unwrap();
        engine.tick_many(3).unwrap();
        assert_eq!(engine.snapshot().tick, 72);
        assert!(!engine.snapshot().organisms.is_empty());
    }
}
