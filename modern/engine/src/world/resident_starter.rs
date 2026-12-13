//! Construct a real fresh stock world through the normal native placement path.
//! This is an explicit separate world, not a saved-world migration or a backend
//! toggle that discards parts of a running game.
use super::{Engine, EngineConfig, SpeciesDefinition};
use crate::{
    BackendPreference, EngineError,
    resident_world::{
        ResidentBody, ResidentCheckpoint, ResidentChloroplastBudget, ResidentConfig,
        ResidentCounts, ResidentFeeding, ResidentFlightRule, ResidentFlightTotals, ResidentGenome,
        ResidentGeometry, ResidentLaunchPhase, ResidentLightCycle, ResidentNativeScale,
        ResidentSettleSchedule, ResidentWorld, VERSION,
    },
};

const PLANT: &str = include_str!("../../../../Installer/bots/Alga_Minimalis_Chloroplastus.txt");
const ANIMAL: &str = include_str!("../../../../Installer/bots/Animal_Minimalis.txt");
const UNITS: f32 = 100.;
const STARTER_POPULATION: usize = 400;

pub(crate) fn is_zero_cost_starter_genomes(genomes: &[ResidentGenome]) -> bool {
    genomes.len() == 2
        && [(PLANT, true), (ANIMAL, false)].iter().zip(genomes).all(
            |(&(native, autotroph), admitted)| {
                autotroph == admitted.autotroph
                    && crate::LegacyDna::parse(native)
                        .is_ok_and(|dna| dna.blocks() == admitted.dna.blocks())
            },
        )
}

#[derive(Clone, Copy, Debug)]
pub struct ResidentStarterOptions {
    pub seed: u64,
    /// Deliberate experimental capacity, including free slots. This does not
    /// change or truncate the normal native world's separate 25,000 slot cap.
    pub experimental_capacity: usize,
    pub geometry: ResidentGeometry,
}

pub struct PreparedResidentStarter {
    native_reference: Engine,
    initial: ResidentCheckpoint,
}

fn rejected(why: &str) -> EngineError {
    EngineError::Invariant(format!("experimental fresh Starter: {why}"))
}

impl PreparedResidentStarter {
    /// No ordinary save/engine input is accepted. The stock scene is generated
    /// using the same new native process and random-placement calls as Setup.
    pub fn new(opts: ResidentStarterOptions) -> Result<Self, EngineError> {
        if !(STARTER_POPULATION..=crate::resident_world::MAX_CAPACITY)
            .contains(&opts.experimental_capacity)
        {
            return Err(rejected(
                "choose an explicit 400–16,384 slot capacity",
            ));
        }
        if opts.geometry == ResidentGeometry::FineHash {
            return Err(rejected(
                "variable native body radii require Exhaustive or CellBitsets",
            ));
        }
        let seed = u32::try_from(opts.seed).map_err(|_| {
            rejected("experimental seed must fit in the full unsigned 32-bit range")
        })?;
        // Fresh desktop Setup overrides the standalone Rust defaults.
        // Keep the source reference's full ordinary capacity and material cut.
        let c = EngineConfig {
            seed: opts.seed,
            backend: BackendPreference::Cpu,
            organism_capacity: 25_000,
            vegetable_population_cap: 500,
            native_cost_preset: Some(2),
            vegetation: crate::VegetationSettings {
                start_chloroplasts: 0,
                ..Default::default()
            },
            ..Default::default()
        };
        let mut engine = Engine::new_native(c.clone())?;
        let rosters = [
            ("Alga Minimalis", PLANT, true, 0xff4c963b, 300, 0.5),
            ("Animal Minimalis", ANIMAL, false, 0xff239ac0, 100, 1.0),
        ];
        let mut genomes = Vec::new();
        let mut species_ids = Vec::new();
        for (name, source, vegetable, color, count, mutation_rate) in rosters {
            let dna = engine.load_dna_source(source)?;
            let species = engine.register_species(SpeciesDefinition {
                name: name.to_owned(),
                vegetable,
                color,
                mutation_rate,
                minimum_population: count / 5,
                reseed: true,
                skin: crate::default_skin(),
                custom_skin: true,
                ..Default::default()
            });
            engine.spawn_species_batch_with_native_placement(
                dna.clone(),
                species,
                vec![[0.; 2]; count],
                1000,
                true,
            )?;
            engine.retain_species_template_source(species, source.to_owned())?;
            genomes.push(ResidentGenome {
                dna,
                autotroph: vegetable,
            });
            species_ids.push(species);
        }
        let snapshot = engine.snapshot();
        if engine.tick != 0
            || engine.native_cycle != Some(-1)
            || engine.native_origin.is_some()
            || snapshot.organisms.len() != STARTER_POPULATION
            || !snapshot.shots.is_empty()
            || !snapshot.ties.is_empty()
            || snapshot.world_size != [c.world_width, c.world_height]
        {
            return Err(rejected(
                "ordinary start did not produce the expected fresh stock cut",
            ));
        }
        let base_sight = snapshot.organisms[0].vision.eyes[4].range;
        let mut counts = [0; 2];
        let mut bodies = vec![ResidentBody::default(); opts.experimental_capacity];
        for raw in &snapshot.organisms {
            let slot = raw.id.slot() as usize;
            let live = engine.slots.get(raw.id)?;
            let m = &live.materials;
            let id = species_ids
                .iter()
                .position(|&species| species == raw.species)
                .ok_or_else(|| rejected("unexpected native stock species identity"))?;
            if slot >= bodies.len()
                || bodies[slot].alive != 0
                || raw.age != 0
                || raw.energy != 1000
                || raw.vegetable != genomes[id].autotroph
                || live.program.dna.blocks() != genomes[id].dna.blocks()
                || raw.vision.eyes[4].range != base_sight
                || raw.vision.eyes[4].direction != 0
                || raw.vision.eyes[4].width != 0
                || !m.radius.is_finite()
                || m.radius <= 0.
                || m.radius > 512.
                || raw.velocity != [0.; 2]
                || !raw.flags.can_execute_dna
                || raw.flags.fixed
                || raw.flags.dead
                || raw.flags.corpse
            {
                return Err(rejected(
                    "stock setup differs in live provenance, sensors or starting state",
                ));
            }
            counts[id] += 1;
            bodies[slot] = ResidentBody {
                position: raw.position.map(|p| p / UNITS),
                velocity: raw.velocity.map(|v| v / UNITS),
                energy: raw.energy,
                stock: (m.body * 10.).round_ties_even() as i32,
                heading: (-live.heading()).rem_euclid(std::f32::consts::TAU),
                generation: raw.generation,
                genome: id as u32,
                alive: 1,
                chloroplasts: raw.chloroplasts,
                slime_tenths: (m.slime * 10.).round_ties_even() as i32,
                waste: raw.waste,
                radius: m.radius / UNITS,
                ..Default::default()
            };
        }
        if counts != [300, 100] || !base_sight.is_finite() || base_sight <= 0. {
            return Err(rejected("stock roster or normal central eye width differs"));
        }
        // Instantaneous equivalent surface reach only: no claim that the
        // original's traveling feeding and returned shots were migrated.
        let nominal_body = 1_000_f64;
        let flight_ticks = ((nominal_body.ln() * 60. + 41.).round_ties_even() as u64 / 40).max(1);
        let config = ResidentConfig {
            extent: snapshot.world_size.map(|v| v / UNITS),
            seed,
            geometry: opts.geometry,
            sight: base_sight / UNITS,
            bite_reach: c.shots.speed * flight_ticks as f32 / UNITS,
            bite_units: 18,
            upkeep: c.metabolism_cost,
            photosynthesis: c.vegetation.max_energy_per_tick,
            // Voluntary impulse and subsequent mass divide cancel for this
            // default stock movement mode. New fixed/tethered worlds not admitted.
            acceleration: c.physics.movement_efficiency / UNITS,
            drag: 1.0,
            maximum_speed: c.physics.max_velocity / UNITS,
            mutation_per_million: 20_000,
            light_cycle: Some(ResidentLightCycle {
                day_ticks: 1,
                dark_ticks: 0,
                band: [0.0, 1.0],
            }),
            settle_schedule: ResidentSettleSchedule::FixedSlots,
            feeding: ResidentFeeding::InstantBodyStock,
            flight_rule: ResidentFlightRule::StaticLinear,
            chloroplast_budget: ResidentChloroplastBudget::EnergyConversion,
            launch_phase: ResidentLaunchPhase::CurrentCut,
            native_cold_senses: false,
            native_photosynthesis: false,
            native_snapshot_contacts: false,
            native_brownian_inertia: false,
            native_fixed_ports: false,
            native_private_vm: false,
            native_peer_ports: false,
            native_actuation_shot: false,
            actuation_shot_cost: 0,
            native_virtual_shots: false,
            mutable_dna: false,
            native_scale: Some(ResidentNativeScale {
                native_units_per_device: UNITS,
                max_contact_diameter: 2. * 512. / UNITS,
                ambient_impulse: c.brownian_motion * 0.5 / UNITS,
                plant_body_permille: (c.vegetation.feeding_to_body * 1000.).round_ties_even()
                    as u32,
            }),
        };
        let initial = ResidentCheckpoint {
            version: VERSION,
            tick: 0,
            config,
            genomes,
            bodies,
            flights: Vec::new(),
            flight_totals: ResidentFlightTotals::default(),
            environmental_chloroplast_units: 0,
            private_vm: Vec::new(),
            peer_state: Vec::new(),
            actuation_totals: Default::default(),
            shot_taste: Vec::new(),
            slot_dna: Vec::new(),
            obstacles: Vec::new(),
            biomes: Vec::new(),
            teleporters: Vec::new(),
            slot_ext: Vec::new(),
            scents: Vec::new(),
            counts: ResidentCounts::default(),
        };
        Ok(Self {
            native_reference: engine,
            initial,
        })
    }

    /// Fast, self-contained GPU Turbo Pond initializer with real per-organism
    /// mutable GPU bytecode, scaled arena extent, and capacity up to 16,384.
    pub fn build_turbo_pond_checkpoint(
        seed: u32,
        capacity: usize,
        initial_plants: usize,
        initial_animals: usize,
        mutation_per_million: u32,
    ) -> Result<ResidentCheckpoint, EngineError> {
        let total = initial_plants.saturating_add(initial_animals);
        if !(64..=crate::resident_world::MAX_CAPACITY).contains(&capacity)
            || total == 0
            || total > capacity
            || mutation_per_million > 1_000_000
        {
            return Err(rejected(
                "turbo pond requires capacity 64..=16,384, valid initial population, and mutation rate <= 1,000,000",
            ));
        }
        let plant_dna = crate::LegacyDna::parse(PLANT)?;
        let animal_dna = crate::LegacyDna::parse(ANIMAL)?;
        let genomes = vec![
            ResidentGenome {
                dna: plant_dna,
                autotroph: true,
            },
            ResidentGenome {
                dna: animal_dna,
                autotroph: false,
            },
        ];
        let extent = if capacity <= 1024 {
            [160.0_f32, 120.0_f32]
        } else if capacity <= 2048 {
            [240.0_f32, 180.0_f32]
        } else if capacity <= 4096 {
            [320.0_f32, 240.0_f32]
        } else {
            [480.0_f32, 360.0_f32]
        };
        let mut rng = (u64::from(seed) << 32) ^ 0x9e37_79b9_7f4a_7c15;
        let mut next_u32 = || {
            rng ^= rng >> 12;
            rng ^= rng << 25;
            rng ^= rng >> 27;
            ((rng.wrapping_mul(0x2545_f491_4f6c_dd1d)) >> 32) as u32
        };
        let mut next_f32 = || (next_u32() >> 8) as f32 / 16_777_216.0_f32;
        let nominal_radius = (1000.0_f64.ln() * 1000.0 * 216.05636).cbrt() as f32 / UNITS;
        let mut bodies = vec![ResidentBody::default(); capacity];
        for (slot, body) in bodies.iter_mut().take(total).enumerate() {
            let genome = u32::from(slot >= initial_plants);
            let is_plant = genome == 0;
            let chloroplasts = if is_plant { 8_000 } else { 0 };
            let plant_radius = if is_plant {
                let x = (1000.0_f64.ln() * 1000.0 * 216.05636).cbrt();
                ((x + (415.0 - x) * (f64::from(chloroplasts) / 32_000.0)) / 100.0) as f32
            } else {
                nominal_radius
            };
            *body = ResidentBody {
                position: [
                    (next_f32() * (extent[0] - 2.0) + 1.0).clamp(0.5, extent[0] - 0.5),
                    (next_f32() * (extent[1] - 2.0) + 1.0).clamp(0.5, extent[1] - 0.5),
                ],
                velocity: [0.0, 0.0],
                energy: 5_000,
                stock: 10_000,
                heading: next_f32() * std::f32::consts::TAU,
                allele_delta: 0,
                generation: 1,
                genome,
                alive: 1,
                lineage_mutations: 0,
                chloroplasts,
                slime_tenths: 0,
                waste: 0,
                age: 0,
                radius: plant_radius,
                radius_pad: 0,
            };
        }
        let nominal_body = 1_000_f64;
        let flight_ticks = ((nominal_body.ln() * 60. + 41.).round_ties_even() as u64 / 40).max(1);
        let c = EngineConfig::default();
        let config = ResidentConfig {
            extent,
            seed,
            geometry: ResidentGeometry::CellBitsets,
            sight: 14.4,
            bite_reach: c.shots.speed * flight_ticks as f32 / UNITS,
            bite_units: 18,
            upkeep: 0,
            photosynthesis: 100,
            acceleration: c.physics.movement_efficiency / UNITS,
            drag: 1.0,
            maximum_speed: c.physics.max_velocity / UNITS,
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
            native_cold_senses: true,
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
                max_contact_diameter: 2. * 512. / UNITS,
                ambient_impulse: 0.0025,
                plant_body_permille: 750,
            }),
        };
        let encoded = crate::resident_world::compile_turbo_programs(&genomes)?;
        let slot_dna = crate::resident_world::seed_slot_dna(&bodies, &encoded);
        Ok(ResidentCheckpoint {
            version: crate::resident_world::TURBO_MUTABLE_DNA_VERSION,
            tick: 0,
            config,
            genomes,
            bodies,
            flights: Vec::new(),
            flight_totals: ResidentFlightTotals::default(),
            environmental_chloroplast_units: 0,
            private_vm: Vec::new(),
            peer_state: Vec::new(),
            actuation_totals: Default::default(),
            shot_taste: Vec::new(),
            slot_dna,
            obstacles: Vec::new(),
            biomes: Vec::new(),
            teleporters: Vec::new(),
            slot_ext: Vec::new(),
            scents: Vec::new(),
            counts: ResidentCounts::default(),
        })
    }

    /// The ordinary source world stays independent and unmodified.
    pub fn native_reference(&self) -> &Engine {
        &self.native_reference
    }
    /// An explicit, source-checked experimental selection. A preset name or
    /// numeric ID alone is not evidence of the effective construction fee.
    pub fn with_verified_native_chloroplast_budget(mut self) -> Result<Self, EngineError> {
        if self.native_reference.tick != 0
            || self
                .native_reference
                .active_dna_costs()
                .chloroplast_construction
                != 0.0
            || !is_zero_cost_starter_genomes(&self.initial.genomes)
        {
            return Err(rejected(
                "the native zero-price chloroplast budget needs a fresh stock world and a verified zero construction fee",
            ));
        }
        self.initial.config.chloroplast_budget = ResidentChloroplastBudget::StarterZeroCost;
        Ok(self)
    }
    /// Verify the ordinary fresh native VM has not already published sensory
    /// input. The scoped resident policy leaves these first-read inputs empty
    /// for stock founders/offspring; the next ordinary optical query resumes.
    pub fn with_verified_native_cold_senses(mut self) -> Result<Self, EngineError> {
        self = self.with_verified_native_chloroplast_budget()?;
        for row in &self.native_reference.snapshot().organisms {
            let actor = self.native_reference.slots.get(row.id)?;
            if row.age != 0
                || [
                    crate::vision::EYE_VALUE_START + 4,
                    super::MEM_REF_EYE,
                    super::MEM_REF_VEL_DX,
                    super::MEM_REF_VEL_UP,
                    super::MEM_LIGHT,
                ]
                .into_iter()
                .any(|addr| actor.program.memory.read(addr) != 0)
            {
                return Err(rejected("native fresh sensory fields already published"));
            }
        }
        self.initial.config.native_cold_senses = true;
        Ok(self)
    }
    /// Check the ordinary round's actual vegetation settings before selecting
    /// the device version of the stock day's density/age-corrected supply.
    pub fn with_verified_native_photosynthesis(mut self) -> Result<Self, EngineError> {
        self = self.with_verified_native_chloroplast_budget()?;
        let c = &self.native_reference.config;
        let v = &c.vegetation;
        if !self.native_reference.obstacles.is_empty()
            || !v.daytime
            || v.day_night_enabled
            || v.sun_up_enabled
            || v.sun_down_enabled
            || v.sun_on_random
            || v.weather_enabled
            || v.pond_mode
            || v.tides != 0
            || v.max_energy_per_tick != self.initial.config.photosynthesis
            || v.feeding_to_body != 0.75
            || c.vegetable_energy_per_tick != 0
        {
            return Err(rejected(
                "native photosynthesis needs the original full-light Starter source",
            ));
        }
        self.initial.config.feeding = ResidentFeeding::NativeEnergyFlight;
        self.initial.config.native_photosynthesis = true;
        self.initial.version = crate::resident_world::resident_version(&self.initial.config);
        Ok(self)
    }
    /// Isolate an opt-in whole-device interpretation of the dry stock native
    /// contact law. It evaluates independent additive pair contributions from
    /// the same committed cut, not the legacy ordered Repel3 replay.
    pub fn with_native_snapshot_contacts(mut self) -> Result<Self, EngineError> {
        self = self.with_verified_native_photosynthesis()?;
        let c = &self.native_reference.config;
        if c.physics != crate::PhysicsSettings::default()
            || c.gravity != [0., 0.]
            || c.drag != 0.
            || c.fixed_bot_radii
            || !self.native_reference.obstacles.is_empty()
        {
            return Err(rejected(
                "native snapshot contacts need the verified dry zero-elasticity stock source",
            ));
        }
        self.initial.config.native_snapshot_contacts = true;
        self.initial.version = crate::resident_world::resident_version(&self.initial.config);
        Ok(self)
    }
    /// Verify the actual stock dry ambient force, not merely its reported
    /// preset name. With contact already selected, this composes only the two
    /// independently scoped fine-grain physical contributions.
    pub fn with_native_brownian_plant_inertia(mut self) -> Result<Self, EngineError> {
        self = self.with_verified_native_photosynthesis()?;
        let c = &self.native_reference.config;
        if c.physics != crate::PhysicsSettings::default()
            || c.gravity != [0., 0.]
            || c.drag != 0.
            || c.brownian_motion != 0.5
            || c.fixed_bot_radii
            || !self.native_reference.obstacles.is_empty()
        {
            return Err(rejected(
                "native plant inertia needs the verified default dry stock brownian force",
            ));
        }
        self.initial.config.native_brownian_inertia = true;
        self.initial.version = crate::resident_world::resident_version(&self.initial.config);
        Ok(self)
    }
    pub fn initial_checkpoint(&self) -> &ResidentCheckpoint {
        &self.initial
    }
    /// For a matched comparison, both independent worlds come from the
    /// same actual native fresh placement, without a file-load lifecycle.
    pub fn into_parts(self) -> (Engine, ResidentCheckpoint) {
        (self.native_reference, self.initial)
    }
    pub fn start(self) -> Result<ResidentWorld, EngineError> {
        ResidentWorld::restore(self.initial)
    }
}

#[cfg(test)]
mod witness {
    use super::*;

    #[test]
    fn fresh_starter_matches_independently_captured_desktop_opening() {
        // Real R19 Desktop Setup→Create→Save captured with seed 1, before
        // starting the world. Source DB3S SHA-256 f51205c25c8e5416818f66b8398a1f67f23ff4d633f88a62abab21f59daac8ec.
        // No DB3S is ever passed to the starter/resident path.
        let prepared = PreparedResidentStarter::new(ResidentStarterOptions {
            seed: 1,
            experimental_capacity: 512,
            geometry: ResidentGeometry::CellBitsets,
        })
        .unwrap();
        let native = prepared.native_reference();
        let mut rows = 0;
        let mut digest = 0xcbf29ce484222325_u64;
        let mut add = |v: u32| {
            for b in v.to_le_bytes() {
                digest = (digest ^ u64::from(b)).wrapping_mul(0x100000001b3);
            }
        };
        for seen in &native.snapshot().organisms {
            let slot = seen.id.slot();
            let robot = native.slots.get(seen.id).unwrap();
            let m = &robot.materials;
            add(slot);
            add(seen.generation);
            add(seen.species.0);
            for value in [
                seen.position[0],
                seen.position[1],
                robot.heading(),
                m.energy,
                m.body,
                m.radius,
                m.chloroplasts,
            ] {
                add(value.to_bits());
            }
            rows += 1;
        }
        assert_eq!(rows, 400);
        assert_eq!(native.snapshot().organisms[0].position, [14829., 11862.]);
        assert_eq!(native.snapshot().organisms[299].position, [4289., 8531.]);
        assert_eq!(native.snapshot().organisms[300].position, [12888., 3093.]);
        assert_eq!(native.snapshot().organisms[399].position, [1474., 1473.]);
        assert_eq!(digest, 0x3c047ce931ef8506);
    }
}
