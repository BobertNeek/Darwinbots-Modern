//! Bidirectional live bridge between the full CPU `Engine` and the
//! device-resident `ResidentWorld` GPU Turbo Pond engine.
//!
//! Lets any live game switch CPU → GPU Turbo → CPU at the push of a button
//! while preserving species, organisms, individual evolved DNA, energy, body,
//! chloroplasts, slime, waste, live feeding shots, obstacles, biomes, and stats.

use super::{Engine, OrganismSnapshot, Snapshot};
use crate::biology::resource_readback;
use crate::cell_powers::{
    CellPowersSnapshot, MEM_ARM, MEM_ARM_DIR, MEM_BUBBLES, MEM_DISGUISE, MEM_GLOW, MEM_HAIR_PULL,
    MEM_HAIRS, MEM_NEST_GLUE, MEM_PACK_COUNT, MEM_SLEEP, MEM_SMELL_DANGER, MEM_SMELL_FOOD,
    MEM_SMELL_TURN, MEM_STEAL_SUN, ScentPuffSnapshot,
};
use crate::flagella::{
    FlagellumSnapshot, MEM_FLAGELLA_ANGLE, MEM_FLAGELLA_BEAT, MEM_FLAGELLA_COUNT,
    MEM_FLAGELLA_SPREAD,
};
use crate::resident_world::{
    BATCH_LIMIT, EXT_STRIDE, FLIGHT_DEPTH, MAX_CAPACITY, MAX_ENV_ITEMS, MUTABLE_DNA_STRIDE,
    ResidentBiome, ResidentBody, ResidentCheckpoint, ResidentChloroplastBudget, ResidentConfig,
    ResidentCounts, ResidentFeeding, ResidentFlight, ResidentFlightRule, ResidentFlightTotals,
    ResidentGenome, ResidentGeometry, ResidentLaunchPhase, ResidentLightCycle, ResidentNativeScale,
    ResidentRead, ResidentSettleSchedule, ResidentTeleporter, ResidentWorld, SCENT_COUNT,
    SCENT_WORDS, TURBO_MUTABLE_DNA_VERSION, compile_single_forgiving_dna, format_slot_dna_row,
};
use crate::robot_state::{RobotCounters, RobotFlags, RobotState};
use crate::tie::{HARD_TIE_B, HARD_TIE_K, SOFT_TIE_B, SOFT_TIE_K};
use crate::{
    BiomeZoneKind, BiologyState, EngineError, HistorySample, LegacyDna, OrganismId,
    ProjectileSpawn, RenderInstance, ShotSnapshot, SpeciesId, StandardMutationProfile, TieSnapshot,
    TieState, VisionSnapshot, VisualPhenotype, VmMemory,
};
use std::collections::{BTreeMap, HashMap, HashSet};
use std::f32::consts::{PI, TAU};

const UNITS: f32 = 100.0;
const FALLBACK_DNA: &str = "start\nstop\nend";
const MAX_HISTORY_SAMPLES: usize = 2_000;
// A single long Metal command buffer with thousands of compute passes can
// exhaust the virtual GPU before it can allocate the next display buffer.
const METAL_TICKS_PER_SUBMISSION: u32 = 32;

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
    ticks_per_submission: u32,
    species_map: Vec<SpeciesId>,
    slot_origins: Vec<Option<GpuSlotOrigin>>,
    cpu_to_gpu_slot: HashMap<OrganismId, (u32, u32)>,
    // Includes vacant slots, so removing an actor and uploading a new one
    // cannot give the replacement a key still held by the viewport.
    checkpoint_generations: Vec<u32>,
    base_engine_tick: u64,
    base_native_cycle: Option<i32>,
    base_births: u64,
    base_deaths: u64,
    base_mutations: u64,
    adapter_label: String,
    capacity: usize,
}

impl GpuTurboSession {
    fn display_id(&self, id: OrganismId) -> Option<OrganismId> {
        let &(slot, generation) = self.cpu_to_gpu_slot.get(&id)?;
        Some(OrganismId::new(slot, generation))
    }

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
        self.switch_turbo_and_track(enabled, &[]).map(|_| ())
    }

    /// Carry selections through the switch while both allocators are known.
    /// Dead targets become empty, even if another cell has reused their slot.
    pub(crate) fn switch_turbo_and_track(
        &mut self,
        enabled: bool,
        tracked: &[OrganismId],
    ) -> Result<Vec<Option<OrganismId>>, EngineError> {
        if enabled == self.is_gpu_turbo_active() {
            return Ok(tracked.iter().copied().map(Some).collect());
        }
        if enabled {
            self.start_gpu_turbo(None)?;
            return Ok(tracked.iter().map(|&id| self.live_display_id(id)).collect());
        }
        self.sync_gpu_turbo_to_cpu()?;
        let selected = tracked.iter().map(|&id| self.live_cpu_id(id).ok()).collect();
        self.gpu_turbo = None;
        self.publish_snapshot();
        Ok(selected)
    }

    pub(crate) fn start_gpu_turbo(&mut self, previous: Option<&Engine>) -> Result<(), EngineError> {
        if self.gpu_turbo.is_some() {
            return Ok(());
        }
        let prior = previous.and_then(|engine| engine.gpu_turbo.as_ref());
        self.gpu_turbo = Some(self.build_gpu_turbo_session(prior)?);
        if let Err(error) = self.publish_gpu_turbo_snapshot() {
            self.gpu_turbo = None;
            return Err(error);
        }
        Ok(())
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
            session.checkpoint_generations.clear();
            session.checkpoint_generations.extend(read.checkpoint.bodies.iter().map(|b| b.generation));
            session.cpu_to_gpu_slot.clear();
            for (slot, origin) in next_origins.iter().enumerate() {
                if let Some(origin) = origin {
                    session.cpu_to_gpu_slot.insert(origin.cpu_id, (slot as u32, origin.gpu_generation));
                }
            }
            session.slot_origins = next_origins;
            Ok(())
        })();
        self.gpu_turbo = Some(session);
        result
    }

    /// Resolve a displayed key after sync, including descendants born in GPU slots
    /// whose generation or slot differs from the CPU allocator's choice.
    pub(crate) fn live_cpu_id(&self, id: OrganismId) -> Result<OrganismId, EngineError> {
        let Some(session) = self.gpu_turbo.as_ref() else {
            return Ok(id);
        };
        session
            .slot_origins
            .get(id.slot() as usize)
            .and_then(Option::as_ref)
            .filter(|origin| origin.gpu_generation == id.generation())
            .map(|origin| origin.cpu_id)
            .ok_or(EngineError::StaleOrganismId)
    }

    pub(crate) fn live_display_id(&self, id: OrganismId) -> Option<OrganismId> {
        self.gpu_turbo.as_ref().map_or(Some(id), |session| session.display_id(id))
    }

    #[cfg(test)]
    pub(crate) fn turbo_session_start_tick(&self) -> Option<u64> {
        self.gpu_turbo.as_ref().map(|session| session.base_engine_tick)
    }

    pub(crate) fn read_robot_dna_live(
        &mut self,
        id: OrganismId,
        marker_position: Option<u32>,
    ) -> Result<String, EngineError> {
        self.sync_gpu_turbo_to_cpu()?;
        self.read_robot_dna(self.live_cpu_id(id)?, marker_position)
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
            let batch = remaining.min(session.ticks_per_submission);
            session.world.submit_ticks(batch)?;
            remaining -= batch;
            if remaining > 0 && session.ticks_per_submission < BATCH_LIMIT {
                // Let Metal retire the preceding commands. Only the completed
                // frame below reads data back or publishes to the desktop.
                session.world.synchronize()?;
            }
        }
        self.publish_gpu_turbo_snapshot()
    }

    fn build_gpu_turbo_session(&self, prior: Option<&GpuTurboSession>) -> Result<GpuTurboSession, EngineError> {
        for (kind, count) in [
            ("barriers", self.obstacles.len()),
            ("habitats", self.biomes.len()),
            ("teleporters", self.teleporters.len()),
        ] {
            if count > MAX_ENV_ITEMS {
                return Err(EngineError::Invariant(format!(
                    "GPU Turbo supports up to {MAX_ENV_ITEMS} {kind}. This pond has {count}."
                )));
            }
        }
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
        if live_entries
            .iter()
            .any(|(_, robot)| !species_to_genome.contains_key(&robot.identity.species))
        {
            return Err(EngineError::Invariant(
                "GPU Turbo supports up to 64 living species in one pond".to_owned(),
            ));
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

        // The GPU must never grow past the slots available on return to CPU.
        let capacity = capacity.max(prior.map_or(0, |session| session.capacity))
            .min(self.config.organism_capacity.max(live_entries.len()).max(1));

        let extent = [
            (self.config.world_width / UNITS).clamp(32.0, 1000.0),
            (self.config.world_height / UNITS).clamp(32.0, 1000.0),
        ];
        let max_contact_diameter = 2.0 * 512.0 / UNITS;
        let max_radius = max_contact_diameter * 0.5;

        let mut bodies = vec![ResidentBody::default(); capacity];
        if let Some(previous) = prior {
            // Place survivors in their existing GPU slots before allocating
            // room for new cells, even if CPU reconciliation compacted them.
            live_entries.sort_by_key(|(id, _)| !previous.cpu_to_gpu_slot.contains_key(id));
            for (body, &generation) in bodies.iter_mut().zip(&previous.checkpoint_generations) {
                body.generation = generation;
            }
        }
        let mut slot_dna = vec![0i32; capacity * MUTABLE_DNA_STRIDE];
        let mut slot_ext = vec![0i32; capacity * EXT_STRIDE];
        for row in slot_ext.chunks_exact_mut(EXT_STRIDE) {
            row[5] = -1;  // tie_partner = none
            row[26] = -1; // disguise_genome = none
        }
        let mut slot_origins: Vec<Option<GpuSlotOrigin>> = vec![None; capacity];
        let mut cpu_to_gpu_slot: HashMap<OrganismId, (u32, u32)> = HashMap::new();
        let mut next_free = 0usize;

        for (cpu_id, robot) in live_entries {
            let survivor = prior.and_then(|session| session.display_id(cpu_id));
            let preferred = survivor.unwrap_or(cpu_id).slot() as usize;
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
            let gpu_gen = match survivor {
                Some(id) if id.slot() as usize == gpu_slot => id.generation(),
                _ if prior.is_some() => bodies[gpu_slot].generation.wrapping_add(1).max(1),
                _ => cpu_id.generation().max(1),
            };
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

            let ext_start = gpu_slot * EXT_STRIDE;
            let mem = &robot.program.memory;
            slot_ext[ext_start + 0] = (robot.materials.shell.round() as i32).clamp(0, 32_000);
            slot_ext[ext_start + 1] = (robot.materials.venom.round() as i32).clamp(0, 32_000);
            slot_ext[ext_start + 2] = (robot.materials.poison.round() as i32).clamp(0, 32_000);
            slot_ext[ext_start + 3] = robot.materials.paralyzed.clamp(0, 200);
            slot_ext[ext_start + 4] = robot.materials.poisoned.clamp(0, 200);
            slot_ext[ext_start + 10] = robot.effects.virus_build_timer.clamp(0, 200);
            slot_ext[ext_start + 11] = mem.read(335).clamp(0, 32);
            slot_ext[ext_start + 12] = mem.read(MEM_FLAGELLA_COUNT).clamp(0, 6);
            slot_ext[ext_start + 13] = mem.read(MEM_FLAGELLA_ANGLE).clamp(-628, 628);
            slot_ext[ext_start + 14] = mem.read(MEM_FLAGELLA_SPREAD).clamp(0, 628);
            slot_ext[ext_start + 15] = mem.read(MEM_FLAGELLA_BEAT).clamp(0, 50);
            slot_ext[ext_start + 16] = mem.read(MEM_HAIRS).clamp(0, 3);
            slot_ext[ext_start + 17] = i32::from(mem.read(MEM_HAIR_PULL) > 0);
            slot_ext[ext_start + 18] = i32::from(mem.read(MEM_STEAL_SUN) > 0);
            slot_ext[ext_start + 19] = i32::from(mem.read(MEM_SLEEP) > 0);
            slot_ext[ext_start + 20] = i32::from(mem.read(MEM_ARM) > 0);
            slot_ext[ext_start + 21] = mem.read(MEM_ARM_DIR).clamp(-628, 628);
            slot_ext[ext_start + 22] = i32::from(mem.read(MEM_NEST_GLUE) > 0);
            slot_ext[ext_start + 23] = mem.read(MEM_BUBBLES).clamp(0, 100);
            slot_ext[ext_start + 24] = mem.read(MEM_GLOW).clamp(0, 100);
            slot_ext[ext_start + 25] = i32::from(mem.read(MEM_DISGUISE) > 0);
            slot_ext[ext_start + 27] = mem.read(MEM_PACK_COUNT).clamp(0, 32_000);
            slot_ext[ext_start + 28] = mem.read(MEM_SMELL_FOOD).clamp(0, 1000);
            slot_ext[ext_start + 29] = mem.read(MEM_SMELL_DANGER).clamp(0, 1000);
            slot_ext[ext_start + 30] = mem.read(MEM_SMELL_TURN).clamp(-100, 100);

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

        // Upload live ties into slot_ext pairs (first tie per organism).
        for tie in &self.ties {
            let (Some(&(s1, g1)), Some(&(s2, g2))) = (
                cpu_to_gpu_slot.get(&tie.first),
                cpu_to_gpu_slot.get(&tie.second),
            ) else {
                continue;
            };
            if s1 == s2 {
                continue;
            }
            let e1 = s1 as usize * EXT_STRIDE;
            let e2 = s2 as usize * EXT_STRIDE;
            if slot_ext[e1 + 5] >= 0 || slot_ext[e2 + 5] >= 0 {
                continue;
            }
            let rest_x100 = (tie.rest_length.round() as i32).clamp(50, 900);
            let age = if tie.hardened { 25 } else { 0 };
            let port1 = tie.first_port.abs().clamp(1, 32_000);
            let port2 = tie.second_port.abs().clamp(1, 32_000);
            slot_ext[e1 + 5] = s2 as i32;
            slot_ext[e1 + 6] = g2 as i32;
            slot_ext[e1 + 7] = port1;
            slot_ext[e1 + 8] = rest_x100;
            slot_ext[e1 + 9] = age;
            slot_ext[e2 + 5] = s1 as i32;
            slot_ext[e2 + 6] = g1 as i32;
            slot_ext[e2 + 7] = port2;
            slot_ext[e2 + 8] = rest_x100;
            slot_ext[e2 + 9] = age;
        }

        // Upload live -1 / -2 / -3 (venom) / -5 (poison) / virus shots into GPU flight slots.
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
                -3 => 5u32,
                -5 => 6u32,
                -4 => 4u32,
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

        let teleporters: Vec<ResidentTeleporter> = self
            .teleporters
            .iter()
            .map(|tp| ResidentTeleporter {
                source: [tp.center[0] / UNITS, tp.center[1] / UNITS],
                radius: (tp.radius / UNITS).max(0.2),
                destination: [tp.destination[0] / UNITS, tp.destination[1] / UNITS],
                random_destination: tp.random_destination,
            })
            .collect();
        let mut scents = vec![0i32; SCENT_COUNT * SCENT_WORDS];
        for (i, puff) in self
            .cell_powers_runtime
            .scents
            .iter()
            .take(SCENT_COUNT)
            .enumerate()
        {
            let at = i * SCENT_WORDS;
            scents[at] = (puff.position[0] / UNITS).to_bits() as i32;
            scents[at + 1] = (puff.position[1] / UNITS).to_bits() as i32;
            scents[at + 2] = i32::from(puff.kind);
            scents[at + 3] = puff.strength.to_bits() as i32;
        }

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
            teleporters,
            slot_ext,
            scents,
            counts: ResidentCounts::default(),
        };

        let world = ResidentWorld::restore_with_previous(checkpoint, prior.map(|p| &p.world))?;
        let receipt = world.adapter();
        let adapter_label = format!("{} ({})", receipt.name, receipt.backend);

        Ok(GpuTurboSession {
            ticks_per_submission: if receipt.backend == "Metal" {
                METAL_TICKS_PER_SUBMISSION
            } else {
                BATCH_LIMIT
            },
            world,
            species_map,
            slot_origins,
            cpu_to_gpu_slot,
            checkpoint_generations: Vec::new(),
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
        let mut live_cell_gen: HashMap<u32, u32> = HashMap::with_capacity(lab.frame.cells.len());
        for c in &lab.frame.cells {
            live_cell_gen.insert(c.slot, c.generation);
        }
        let mut ties: Vec<TieSnapshot> = Vec::new();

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
                    lineage_id: species_def.map_or(u64::from(species_id.0) + 1, |s| s.lineage_id),
                    color: shift_color_for_mutations(base_color, cell.lineage_mutations, cell.slot),
                    skin: base_skin,
                    accumulated_mutations: cell.lineage_mutations,
                }
            };

            let ext_base = cell.slot as usize * EXT_STRIDE;
            let ext = lab.slot_ext.get(ext_base..ext_base + EXT_STRIDE);
            let (
                shell,
                venom,
                poison,
                paralyzed,
                poisoned,
                virus_timer,
                flagella,
                powers,
            ) = if let Some(e) = ext {
                // Emit live tie once per pair (slot < partner).
                if e[5] >= 0 {
                    let partner = e[5] as u32;
                    let partner_gen = e[6] as u32;
                    if cell.slot < partner
                        && live_cell_gen.get(&partner).copied() == Some(partner_gen)
                    {
                        let hardened = e[9] >= 20;
                        ties.push(TieSnapshot {
                            first: OrganismId::new(cell.slot, cell.generation),
                            second: OrganismId::new(partner, partner_gen),
                            rest_length: e[8].max(50) as f32,
                            first_port: e[7],
                            second_port: e[7],
                            last: if hardened { 0 } else { -(20 - e[9]).max(1) },
                            b: if hardened { HARD_TIE_B } else { SOFT_TIE_B },
                            k: if hardened { HARD_TIE_K } else { SOFT_TIE_K },
                            hardened,
                            requested_angle: 0.0,
                            angle_fixed: false,
                            angle_initialized: false,
                            energy_flow: 0.0,
                        });
                    }
                }
                let disguise_color = if e[25] > 0 && e[26] >= 0 {
                    session
                        .species_map
                        .get(e[26] as usize)
                        .and_then(|sid| self.species.get(sid.0 as usize))
                        .map(|s| s.color)
                } else {
                    None
                };
                let flagella = decode_flagella_from_ext(e);
                let powers = decode_powers_from_ext(e, vegetable, cell.chloroplasts, disguise_color);
                (e[0], e[1], e[2], e[3], e[4], e[10], flagella, powers)
            } else {
                (0, 0, 0, 0, 0, 0, Vec::new(), CellPowersSnapshot::default())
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

            let age = u64::from(cell.age);
            let birth_cycle = origin.map_or(self.tick.saturating_sub(age), |o| o.birth_cycle);
            organisms.push(OrganismSnapshot {
                id,
                generation: cell.generation,
                flags,
                counters: RobotCounters {
                    generation: cell.generation,
                    age,
                    birth_cycle,
                    ..RobotCounters::default()
                },
                position: cell.position,
                velocity: cell.velocity,
                energy: cell.energy,
                age,
                birth_cycle,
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
                parents: origin.map_or([None, None], |o| {
                    o.parents.map(|id| id.and_then(|id| session.display_id(id)))
                }),
                parent_absolute_id: origin.map_or(0, |o| o.parent_absolute_id),
                body,
                mass: (body as f32 * 0.001 + cell.chloroplasts as f32 * 0.99).max(1.0),
                radius: cell.radius,
                waste: cell.waste,
                permanent_waste: 0,
                shell,
                slime: cell.slime_tenths / 10,
                venom,
                poison,
                touch: 0,
                taste: 0,
                chloroplasts: cell.chloroplasts,
                aim,
                paralyzed,
                poisoned,
                offspring: 0,
                descendants: 0,
                kills: 0,
                simulation_id: u64::from(cell.slot),
                unique_id: origin.map_or(u64::from(cell.slot) + 1, |o| o.absolute_id),
                virus_timer,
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
                flagella,
                powers,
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

        // Project live GPU packets (feeding, return, virus, venom, poison) into ShotSnapshot.
        let shots: Vec<ShotSnapshot> = lab
            .packets
            .iter()
            .map(|p| {
                let (kind, color) = match p.phase {
                    2 => (-2, 0xff38_bdf8), // energy return (cyan)
                    4 => (-4, 0xff22_c55e), // virus (bright green)
                    5 => (-3, 0xffa8_55f7), // venom (purple)
                    6 => (-5, 0xff84_cc16), // poison (lime)
                    _ => (-1, 0xfff9_7316), // feeding (orange)
                };
                let end = [p.position[0] + p.velocity[0], p.position[1] + p.velocity[1]];
                ShotSnapshot {
                    owner: OrganismId::new(p.owner, p.generation),
                    start: p.position,
                    end,
                    velocity: p.velocity,
                    age: 0,
                    range: 10,
                    energy: 20.0,
                    kind,
                    value: 20,
                    alive: true,
                    impact_flash: false,
                    color,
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

        let scents = decode_scents_from_gpu(&lab.scents);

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

        let mut player_bot = self.player_bot.clone();
        player_bot.focus = player_bot.focus.and_then(|id| session.display_id(id))
            .filter(|id| live_cell_gen.get(&id.slot()) == Some(&id.generation()));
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
            ties,
            render_instances,
            species: self.species.clone(),
            mutations_enabled: self.mutations_enabled,
            global_mutation_multiplier: self.global_mutation_multiplier,
            mutation_profile: self.default_mutation_profile.clone(),
            ties_enabled: self.ties_enabled,
            robot_fixing_allowed: self.robot_fixing_allowed,
            asexual_reproduction_allowed: self.asexual_reproduction_allowed,
            player_bot,
            restriction_options: self.restriction_options.clone(),
            obstacles: self.obstacles.clone(),
            biomes: self.biomes.clone(),
            scents,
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

                    let ext_slice = cp.slot_ext.get(gpu_slot * EXT_STRIDE..(gpu_slot + 1) * EXT_STRIDE);
                    let infected_or_mutated = body.lineage_mutations != origin.initial_lineage_mutations
                        || ext_slice.is_some_and(|e| (e[31] & (1 << 16)) != 0);
                    if let Some(e) = ext_slice {
                        apply_ext_to_robot(robot, e);
                    }

                    if infected_or_mutated {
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
            let lineage_id = species_def.as_ref().map_or(u64::from(species_id.0) + 1, |s| s.lineage_id);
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
            if let Some(e) = cp.slot_ext.get(gpu_slot * EXT_STRIDE..(gpu_slot + 1) * EXT_STRIDE) {
                apply_ext_to_robot(&mut robot, e);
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

        // 4. Restore live GPU ties and chemical scents back into CPU state.
        self.ties.clear();
        for (gpu_slot, body) in cp.bodies.iter().enumerate() {
            if body.alive == 0 {
                continue;
            }
            let Some(e) = cp.slot_ext.get(gpu_slot * EXT_STRIDE..(gpu_slot + 1) * EXT_STRIDE) else {
                continue;
            };
            if e[5] < 0 {
                continue;
            }
            let partner = e[5] as usize;
            if gpu_slot >= partner || partner >= cp.bodies.len() {
                continue;
            }
            let pbody = cp.bodies[partner];
            if pbody.alive == 0 || pbody.generation != e[6] as u32 {
                continue;
            }
            let (Some(&first_id), Some(&second_id)) = (
                gpu_to_cpu_id.get(&(gpu_slot as u32)),
                gpu_to_cpu_id.get(&(partner as u32)),
            ) else {
                continue;
            };
            let rest_len = e[8].max(50) as f32;
            let port = e[7].max(1);
            let tie = if e[9] >= 20 {
                TieState::legacy(first_id, second_id, rest_len, port, port)
            } else {
                TieState::new(first_id, second_id, rest_len, port, port)
            };
            self.ties.push(tie);
        }
        self.cell_powers_runtime.scents = decode_scents_from_gpu(&cp.scents);

        // 5. Restore live GPU shots (-1, -2, -3 venom, -5 poison) back into CPU `self.projectiles`.
        self.projectiles = crate::ProjectilePool::default();
        for flight in &cp.flights {
            if !matches!(flight.phase, 1 | 2 | 5 | 6) {
                continue;
            }
            let Some(&owner_id) = gpu_to_cpu_id.get(&flight.owner) else {
                continue;
            };
            let pos = [flight.position[0] * UNITS, flight.position[1] * UNITS];
            let vel = [flight.velocity[0] * UNITS, flight.velocity[1] * UNITS];
            let angle = (-vel[1]).atan2(vel[0]).rem_euclid(TAU);
            let (kind, color) = match flight.phase {
                2 => (-2, 0xff38_bdf8),
                5 => (-3, 0xffa8_55f7),
                6 => (-5, 0xff84_cc16),
                _ => (-1, 0xfff9_7316),
            };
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
                color,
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

fn decode_flagella_from_ext(e: &[i32]) -> Vec<FlagellumSnapshot> {
    let count = e[12].clamp(0, 6) as usize;
    if count == 0 {
        return Vec::new();
    }
    let center_offset = e[13].clamp(-628, 628) as f32;
    let raw_spread = e[14].clamp(0, 628) as f32;
    let spread = if count > 1 && raw_spread == 0.0 {
        110.0
    } else {
        raw_spread
    };
    let length_scale = (1.06 - (count.saturating_sub(1) as f32) * 0.055).clamp(0.76, 1.10);
    let half = (count as f32 - 1.0) * 0.5;
    (0..count)
        .map(|i| {
            let offset = center_offset + (i as f32 - half) * spread;
            FlagellumSnapshot {
                mount_angle_rad: PI + offset / 200.0,
                length_scale,
            }
        })
        .collect()
}

fn decode_powers_from_ext(
    e: &[i32],
    is_vegetable: bool,
    chloroplasts: i32,
    disguise_color: Option<u32>,
) -> CellPowersSnapshot {
    let hairs = e[16].clamp(0, 3) as u8;
    let hair_pull = hairs > 0 && e[17] > 0;
    let sleeping = e[19] > 0;
    let arm_angle_rad = (e[20] > 0).then(|| e[21].clamp(-628, 628) as f32 / 200.0);
    let nest_glued = e[22] > 0 && e[27] >= 2;
    let bubbles = e[23].clamp(0, 100) as u8;
    let glow = e[24].clamp(0, 100) as u8;
    let stolen_solar = !is_vegetable && (chloroplasts > 20 || (e[31] & 1) != 0);
    CellPowersSnapshot {
        hairs,
        hair_pull,
        sleeping,
        arm_angle_rad,
        nest_glued,
        bubbles,
        glow,
        disguise_color,
        stolen_solar,
        harpoon_target: None,
        gene_share_target: None,
    }
}

fn decode_scents_from_gpu(raw: &[i32]) -> Vec<ScentPuffSnapshot> {
    let mut out = Vec::new();
    for chunk in raw.chunks_exact(SCENT_WORDS) {
        let kind = chunk[2];
        if !(1..=3).contains(&kind) {
            continue;
        }
        let x = f32::from_bits(chunk[0] as u32) * UNITS;
        let y = f32::from_bits(chunk[1] as u32) * UNITS;
        let strength = f32::from_bits(chunk[3] as u32);
        if x.is_finite() && y.is_finite() && strength.is_finite() && strength > 0.04 {
            out.push(ScentPuffSnapshot {
                position: [x, y],
                kind: kind as u8,
                strength,
            });
        }
    }
    out
}

fn apply_ext_to_robot(robot: &mut RobotState, e: &[i32]) {
    robot.materials.shell = e[0].clamp(0, 32_000) as f32;
    robot.materials.venom = e[1].clamp(0, 32_000) as f32;
    robot.materials.poison = e[2].clamp(0, 32_000) as f32;
    robot.materials.paralyzed = e[3].clamp(0, 200);
    robot.materials.poisoned = e[4].clamp(0, 200);
    robot.effects.virus_build_timer = e[10].clamp(0, 200);
    let mem = &mut robot.program.memory;
    if e[11] > 0 {
        mem.write(335, e[11]);
    }
    mem.write(MEM_FLAGELLA_COUNT, e[12].clamp(0, 6));
    mem.write(MEM_FLAGELLA_ANGLE, e[13].clamp(-628, 628));
    mem.write(MEM_FLAGELLA_SPREAD, e[14].clamp(0, 628));
    mem.write(MEM_FLAGELLA_BEAT, e[15].clamp(0, 50));
    mem.write(MEM_HAIRS, e[16].clamp(0, 3));
    mem.write(MEM_HAIR_PULL, i32::from(e[17] > 0));
    mem.write(MEM_STEAL_SUN, i32::from(e[18] > 0));
    mem.write(MEM_SLEEP, i32::from(e[19] > 0));
    mem.write(MEM_ARM, i32::from(e[20] > 0));
    mem.write(MEM_ARM_DIR, e[21].clamp(-628, 628));
    mem.write(MEM_NEST_GLUE, i32::from(e[22] > 0));
    mem.write(MEM_BUBBLES, e[23].clamp(0, 100));
    mem.write(MEM_GLOW, e[24].clamp(0, 100));
    mem.write(MEM_DISGUISE, i32::from(e[25] > 0));
    mem.write(MEM_PACK_COUNT, e[27].clamp(0, 32_000));
    mem.write(MEM_SMELL_FOOD, e[28].clamp(0, 1000));
    mem.write(MEM_SMELL_DANGER, e[29].clamp(0, 1000));
    mem.write(MEM_SMELL_TURN, e[30].clamp(-100, 100));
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
    fn turbo_rejects_oversized_habitat_lists_before_upload() {
        let mut engine = make_live_pond();
        let zone = engine.biomes[0].clone();
        engine.biomes.resize(MAX_ENV_ITEMS + 1, zone);
        let error = engine.set_gpu_turbo_mode(true).unwrap_err();
        assert!(error.to_string().contains("habitats"));
        assert!(!engine.is_gpu_turbo_active());
        assert_eq!(engine.biomes.len(), MAX_ENV_ITEMS + 1);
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

        // Run one 256-cycle frame, including the bounded path on Metal.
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
        assert!(gpu_snap.organisms.iter().any(|cell| cell.age > 0));
        let sample_id = gpu_snap.organisms[0].id;
        let live_dna = engine.read_robot_dna_live(sample_id, None).unwrap();
        assert!(!live_dna.trim().is_empty());
        for displayed in &gpu_snap.organisms {
            let id = engine.live_cpu_id(displayed.id).unwrap();
            assert_eq!(engine.live_display_id(id), Some(displayed.id));
            let reconciled = engine.robot_state(id).unwrap();
            assert_eq!(displayed.age, reconciled.counters.age);
            assert_eq!(displayed.phenotype.lineage_id, reconciled.phenotype.lineage_id);
            assert_eq!(displayed.species, reconciled.identity.species);
        }
        assert!(engine
            .live_cpu_id(OrganismId::new(sample_id.slot(), sample_id.generation().wrapping_add(1)))
            .is_err());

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
    fn bounded_gpu_submissions_publish_one_complete_frame_including_the_tail() {
        let mut engine = make_live_pond();
        engine.set_gpu_turbo_mode(true).unwrap();
        let session = engine.gpu_turbo.as_mut().unwrap();
        // Exercise the Metal schedule on every adapter, including Vulkan CI.
        session.ticks_per_submission = METAL_TICKS_PER_SUBMISSION;
        let before = session.world.io();
        let ticks = 2 * METAL_TICKS_PER_SUBMISSION + 1;
        engine.tick_many(ticks).unwrap();
        let after = engine.gpu_turbo.as_ref().unwrap().world.io();
        assert_eq!(engine.snapshot().tick, u64::from(ticks));
        assert_eq!(after.submitted_tick_requests - before.submitted_tick_requests, u64::from(ticks));
        assert_eq!(after.simulation_submissions - before.simulation_submissions, 3);
        assert_eq!(after.frame_reads - before.frame_reads, 1);
        assert_eq!(after.maps - before.maps, 1);
        assert_eq!(after.waits - before.waits, 3);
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

    #[test]
    fn gpu_turbo_executes_ties_viruses_venom_poison_shell_teleporters_flagella_and_cell_powers() {
        let config = EngineConfig {
            seed: 99,
            backend: BackendPreference::Cpu,
            organism_capacity: 2_000,
            ..Default::default()
        };
        let mut engine = Engine::new_native(config).expect("create engine");

        // 1. Armored Venom/Poison + Flagella + Cell Powers bot (faces right -> hits target!)
        let hunter_dna = engine
            .load_dna_source(
                r#"
cond
start
 200 .mkshell store
 100 .mkvenom store
 100 .mkpoison store
 3 .flagella store
 20 .flagbeat store
 2 .hairs store
 1 .dropscent store
 40 .bubbles store
 60 .glow store
 1 .disguise store
stop
cond
 *.venom 30 >
start
 -3 .shoot store
stop
end
"#,
            )
            .unwrap();

        // 2. Virus + Tie + Gene Buddy bot (builds virus gene 1, shoots when ready, ties to neighbor)
        let viral_tie_dna = engine
            .load_dna_source(
                r#"
cond
 *.shell 50 <
start
 50 .mkshell store
stop
cond
 *.vtimer 0 =
start
 1 .mkvirus store
stop
cond
 *.vtimer 1 =
start
 40 .vshoot store
stop
cond
 *.numties 0 =
 *.eye5 10 >
start
 1 .tie store
stop
cond
 *.numties 0 >
start
 50 .sharenrg store
stop
end
"#,
            )
            .unwrap();

        // 3. Target bot (stationary receiver for virus infection, venom paralysis, and ties)
        let target_dna = engine
            .load_dna_source(
                r#"
cond
 *.nrg 100 >
start
 1 .sleep store
stop
end
"#,
            )
            .unwrap();

        let sp_hunter = engine.register_species(SpeciesDefinition {
            name: "Venom Flagellate".to_owned(),
            color: 0xffa8_55f7,
            ..Default::default()
        });
        let sp_viral = engine.register_species(SpeciesDefinition {
            name: "Viral Tier".to_owned(),
            color: 0xff22_c55e,
            ..Default::default()
        });
        let sp_target = engine.register_species(SpeciesDefinition {
            name: "Target Pod".to_owned(),
            color: 0xff38_bdf8,
            ..Default::default()
        });

        // Place hunter facing target at close range (within sight & shot range)
        let hunter_id = engine
            .spawn_species_at(hunter_dna, sp_hunter, [2_000.0, 2_000.0])
            .unwrap();
        let venom_target_id = engine
            .spawn_species_at(target_dna.clone(), sp_target, [2_450.0, 2_000.0])
            .unwrap();

        // Place viral/tie bot facing its target at close range
        let viral_id = engine
            .spawn_species_at(viral_tie_dna, sp_viral, [6_000.0, 2_000.0])
            .unwrap();
        let viral_target_id = engine
            .spawn_species_at(target_dna.clone(), sp_target, [6_300.0, 2_000.0])
            .unwrap();

        // Place a bot directly inside a Teleporter to verify GPU teleportation!
        let tp_bot_id = engine
            .spawn_species_at(target_dna, sp_target, [9_000.0, 4_000.0])
            .unwrap();

        for id in [hunter_id, venom_target_id, viral_id, viral_target_id, tp_bot_id] {
            let r = engine.slots.get_mut(id).unwrap();
            r.materials.energy = 10_000.0;
        }
        // Aim hunter and viral bot directly right (0 radians -> +X)
        for id in [hunter_id, viral_id] {
            let r = engine.slots.get_mut(id).unwrap();
            r.kinematics.aim_radians = Some(0.0);
            r.materials.aim = 0;
        }

        // Add a local teleporter warping (9000, 4000) -> (13000, 9000)
        engine
            .add_teleporter(crate::Teleporter::new(
                1,
                [9_000.0, 4_000.0],
                400.0,
                [13_000.0, 9_000.0],
            ))
            .unwrap();

        // Turn ON GPU Turbo Mode and run 32 ticks on the RTX 3050!
        engine.set_gpu_turbo_mode(true).unwrap();
        engine.tick_many(32).unwrap();

        let snap = engine.snapshot().clone();
        assert!(snap.gpu_turbo_active);

        // Verify live Flagella, Cell Powers, Shell/Venom/Poison, Scents, and Ties in live GPU Snapshot!
        let has_flagella = snap.organisms.iter().any(|o| o.flagella.len() == 3);
        let has_powers = snap
            .organisms
            .iter()
            .any(|o| o.powers.hairs == 2 && o.powers.bubbles == 40 && o.powers.glow == 60);
        let has_shell_venom_poison = snap
            .organisms
            .iter()
            .any(|o| o.shell >= 200 && o.poison >= 100);
        let has_scents = !snap.scents.is_empty();
        let has_ties = !snap.ties.is_empty();
        let has_paralyzed = snap.organisms.iter().any(|o| o.paralyzed > 0);

        eprintln!(
            "GPU Turbo Specialized Mechanics: flagella={has_flagella}, powers={has_powers}, shell/venom/poison={has_shell_venom_poison}, scents={} ({has_scents}), ties={} ({has_ties}), paralyzed={has_paralyzed}",
            snap.scents.len(),
            snap.ties.len()
        );
        assert!(has_flagella, "expected live GPU flagella");
        assert!(has_powers, "expected live GPU cell powers");
        assert!(has_shell_venom_poison, "expected live GPU shell/venom/poison");
        assert!(has_scents, "expected live GPU drifting scent puffs");
        assert!(has_ties, "expected live GPU spring ties");
        assert!(has_paralyzed, "expected live GPU venom paralysis on target");

        // Switch cleanly back to CPU and verify all specialized state + teleporter + viral gene splice round-tripped!
        engine.set_gpu_turbo_mode(false).unwrap();
        assert!(!engine.is_gpu_turbo_active());

        // Check teleporter warped tp_bot near (13000, 9000)
        let tp_bot = engine.slots.get(tp_bot_id).unwrap();
        let dx = tp_bot.kinematics.position[0] - 13_000.0;
        let dy = tp_bot.kinematics.position[1] - 9_000.0;
        assert!(
            dx * dx + dy * dy < 1_000.0 * 1_000.0,
            "expected GPU teleporter to warp bot near (13000, 9000), got {:?}",
            tp_bot.kinematics.position
        );

        // Check hunter's shell/poison/flagella/cell powers synced cleanly back into CPU RobotState
        let hunter = engine.slots.get(hunter_id).unwrap();
        assert!(hunter.materials.shell >= 200.0);
        assert!(hunter.materials.poison >= 100.0);
        assert_eq!(hunter.program.memory.read(MEM_FLAGELLA_COUNT), 3);
        assert_eq!(hunter.program.memory.read(MEM_HAIRS), 2);
        assert_eq!(hunter.program.memory.read(MEM_BUBBLES), 40);

        // Check venom target retained paralysis on CPU!
        let v_target = engine.slots.get(venom_target_id).unwrap();
        assert!(v_target.materials.paralyzed > 0 || v_target.program.memory.read(MEM_SLEEP) == 1);

        // Check GPU tie persisted back into CPU `engine.ties`!
        assert!(!engine.ties.is_empty(), "expected GPU tie to persist back into CPU engine.ties");
        assert!(!engine.cell_powers_runtime.scents.is_empty(), "expected GPU scents to persist back into CPU");

        // Check viral target received the real spliced viral gene from viral_id!
        let infected = engine.slots.get(viral_target_id).unwrap();
        let infected_src = infected.program.dna.to_source();
        eprintln!(
            "Viral target post-GPU mutations={}, DNA:\n{}",
            infected.program.mutation_metadata.total_mutations, infected_src
        );
        assert!(
            infected.program.mutation_metadata.total_mutations >= 1
                && infected_src.contains("mkshell"),
            "expected GPU virus to splice donor's gene 1 (.mkshell) into target DNA, got:\n{infected_src}"
        );
    }
}
