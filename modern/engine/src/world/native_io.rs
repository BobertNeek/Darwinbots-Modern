//! Apply the complete 2.48.32 native stream. Unrepresented metadata remains in
//! `native_origin` through modern saves; it is never passed off as a live export.

use super::*;
use crate::native_binary::{
    NativeRecordFile, NativeRobotRecord, NativeSimulationTail, NativeValue,
};
use crate::{CorpseDecayMode, DnaBlock, MutationRate, ShapeDriftSettings};

fn invalid(message: impl Into<String>) -> EngineError {
    EngineError::InvalidSave(format!("native DB2 {}", message.into()))
}

pub(super) fn text(bytes: &[u8]) -> String {
    // VB6 saves ANSI, not UTF-8. Retain the original bytes in native_origin;
    // the Windows-1252 projection supplies names used by the running world.
    const C1: [char; 32] = [
        '€', '\u{81}', '‚', 'ƒ', '„', '…', '†', '‡', 'ˆ', '‰', 'Š', '‹', 'Œ', '\u{8d}', 'Ž',
        '\u{8f}', '\u{90}', '‘', '’', '“', '”', '•', '–', '—', '˜', '™', 'š', '›', 'œ', '\u{9d}',
        'ž', 'Ÿ',
    ];
    bytes
        .iter()
        .map(|&b| {
            if (128..160).contains(&b) {
                C1[(b - 128) as usize]
            } else {
                char::from(b)
            }
        })
        .collect()
}

fn word(bytes: &[u8], offset: usize) -> i32 {
    i32::from(i16::from_le_bytes(
        bytes[offset..offset + 2].try_into().unwrap(),
    ))
}

fn long(bytes: &[u8], offset: usize) -> i32 {
    i32::from_le_bytes(bytes[offset..offset + 4].try_into().unwrap())
}

fn single(bytes: &[u8], offset: usize) -> f32 {
    f32::from_le_bytes(bytes[offset..offset + 4].try_into().unwrap())
}

fn boolean(record: &NativeRobotRecord, name: &str) -> Result<bool, EngineError> {
    Ok(record.word(name)? != 0)
}

fn nonnegative(value: i32, name: &str) -> Result<u64, EngineError> {
    u64::try_from(value).map_err(|_| invalid(format!("{name} is negative")))
}

pub(super) fn color(value: i32) -> u32 {
    let bgr = value as u32;
    0xff00_0000 | ((bgr & 0xff) << 16) | (bgr & 0xff00) | ((bgr >> 16) & 0xff)
}

pub(super) fn skin(bytes: &[u8]) -> [SkinPoint; 4] {
    std::array::from_fn(|i| SkinPoint {
        radius: word(bytes, i * 4) as f32 / 60.0,
        angle: 314 - word(bytes, i * 4 + 2) * 2,
    })
}

fn mutation_profile(
    rates: &[u8],
    shapes: &[u8],
    point: i32,
    copy: i32,
) -> Result<StandardMutationProfile, EngineError> {
    let rate = |i: usize| MutationRate {
        one_in: f64::from(single(rates, i * 4)),
        mean: f64::from(single(shapes, i * 8)),
        std_dev: f64::from(single(shapes, i * 8 + 4)),
    };
    let profile = StandardMutationProfile {
        point: rate(0),
        minor_deletion: rate(1),
        reversal: rate(2),
        insertion: rate(3),
        amplification: rate(4),
        major_deletion: rate(5),
        copy_error: rate(6),
        delta: rate(7),
        translocation: rate(8),
        point2: rate(9),
        copy_error2: rate(10),
        point_value_change_percent: u8::try_from(point)
            .map_err(|_| invalid("point mutation policy is invalid"))?,
        copy_error_value_change_percent: u8::try_from(copy)
            .map_err(|_| invalid("copy mutation policy is invalid"))?,
        ..StandardMutationProfile::default()
    };
    profile.validate().map_err(|e| invalid(e.to_string()))?;
    Ok(profile)
}

fn dna(bytes: &[u8]) -> Result<LegacyDna, EngineError> {
    let blocks = bytes
        .chunks_exact(4)
        .map(|b| {
            let class = match word(b, 0) {
                0 => TokenClass::Number,
                1 => TokenClass::Dereference,
                2 => TokenClass::Basic,
                3 => TokenClass::Advanced,
                4 => TokenClass::Bitwise,
                5 => TokenClass::Condition,
                6 => TokenClass::Logic,
                7 => TokenClass::Store,
                8 => TokenClass::Reserved,
                9 => TokenClass::Flow,
                10 => TokenClass::End,
                other => return Err(invalid(format!("unsupported DNA class {other}"))),
            };
            Ok(DnaBlock {
                class,
                value: word(b, 2),
            })
        })
        .collect::<Result<Vec<_>, _>>()?;
    Ok(LegacyDna::from_legacy_blocks(blocks))
}

pub(super) fn shape_drift(t: &NativeSimulationTail) -> Result<ShapeDriftSettings, EngineError> {
    Ok(ShapeDriftSettings {
        horizontal: t.integer("shapes_horizontal")? != 0,
        vertical: t.integer("shapes_vertical")? != 0,
        rate: i16::try_from(t.integer("shape_drift")?)
            .map_err(|_| invalid("shape drift rate is outside the Integer range"))?,
    })
}

pub(super) fn read_cost_preset(t: &NativeSimulationTail) -> Result<u8, EngineError> {
    Ok(match t.integer("cost_radio")? {
        value @ 0..=2 => value as u8,
        _ => 2,
    })
}

fn read_native_tie_end(core: &[u8], extension: &[u8]) -> crate::tie::NativeTieEnd {
    crate::tie::NativeTieEnd {
        rest_length: single(extension, 9),
        length: Some(long(core, 16)),
        saved_reciprocal: Some(word(core, 4)),
        last: word(core, 26),
        b: single(extension, 1),
        k: single(extension, 5),
        hardened: extension[0] == 3,
        kind: extension[0],
        shrink: long(core, 20),
        angle: single(core, 6),
        bend: single(core, 10),
        angle_fixed: word(core, 14) != 0,
        angle_initialized: true,
    }
}

struct DboTieRow {
    owner: OrganismId,
    endpoint: TieEndpointState,
    end: crate::tie::NativeTieEnd,
    back: bool,
}

fn decode_tie_row(
    owner: OrganismId,
    target: OrganismId,
    core: &[u8],
    extension: &[u8],
) -> Result<DboTieRow, EngineError> {
    let end = read_native_tie_end(core, extension);
    if [end.rest_length, end.b, end.k, end.angle, end.bend]
        .iter()
        .any(|value| !value.is_finite())
    {
        return Err(invalid("nonfinite original tie state"));
    }
    Ok(DboTieRow {
        owner,
        endpoint: TieEndpointState {
            other: Some(target),
            reciprocal_index: u8::try_from(word(core, 4)).unwrap_or(0),
            port: word(core, 0),
            current_angle: end.angle,
            requested_angle: end.angle,
            current_length: long(core, 16) as f32,
            requested_length: end.rest_length,
            countdown: end.last,
            information: word(core, 34),
            sharing_marker: word(core, 36),
            energy_marker: word(core, 32),
            ..TieEndpointState::default()
        },
        end,
        back: word(core, 30) != 0,
    })
}

fn dbo_tie(row: &DboTieRow, reciprocal: Option<&DboTieRow>) -> TieState {
    let mut tie = TieState::new(
        row.owner,
        row.endpoint.other.unwrap(),
        row.end.rest_length,
        row.endpoint.port,
        reciprocal.map_or(0, |other| other.endpoint.port),
    );
    tie.native_ends = Some([row.end, reciprocal.map_or(row.end, |other| other.end)]);
    tie.directed_native_back = reciprocal.is_none().then_some(row.back);
    tie.information = row.endpoint.information != 0;
    tie.sharing_first = row.endpoint.sharing_marker != 0;
    tie.sharing_second = reciprocal.is_some_and(|other| other.endpoint.sharing_marker != 0);
    tie.sync_native_primary();
    tie
}

fn configuration(t: &NativeSimulationTail) -> Result<EngineConfig, EngineError> {
    let n = |name| t.number(name).map(|v| v as f32);
    let b = |name| t.integer(name).map(|v| v != 0);
    let u = |name| nonnegative(t.integer(name)?, name);
    let max_velocity = n("max_velocity")?;
    let raw = t.bytes("costs")?;
    let c = |i: usize| f64::from(single(raw, i * 4));
    let dynamic_sensitivity = c(55);
    let costs = DnaCosts {
        number: c(0),
        dereference: c(1),
        basic: c(2),
        advanced: c(3),
        bitwise: c(4),
        condition: c(5),
        logic: c(6),
        store: c(7),
        chloroplast_construction: c(8),
        flow: c(9),
        movement: c(20),
        rotation: c(21),
        tie_formation: c(22),
        shot_formation: c(23),
        dna_upkeep: c(24),
        dna_copy: c(25),
        venom: c(26),
        poison: c(27),
        slime: c(28),
        shell: c(29),
        body_upkeep: c(30),
        age_base: c(31),
        age_start: c(32),
        age_linear: c(33),
        age_linear_enabled: Some(c(60) == 1.0),
        age_logarithmic: c(51),
        global_multiplier: c(54),
        dynamic_target_population: c(53).max(0.0) as usize,
        dynamic_cost_multiplier: c(56),
        // HDRoutines.LoadSimulation supplies 500 when this Single is zero.
        dynamic_sensitivity: if dynamic_sensitivity == 0.0 {
            500.0
        } else {
            dynamic_sensitivity
        },
        dynamic_all_robots: c(61) != 0.0,
        dynamic_lower_zero_threshold: c(52),
        dynamic_lower_range_percent: c(58),
        dynamic_upper_range_percent: c(57),
        dynamic_lower_reinstate_threshold: c(59),
        dynamic_allow_negative: c(62) != 0.0,
        ..DnaCosts::default()
    };
    if raw
        .chunks_exact(4)
        .any(|chunk| !single(chunk, 0).is_finite())
    {
        return Err(invalid("nonfinite cost"));
    }
    let config = EngineConfig {
        advanced_mutation: AdvancedMutationSettings {
            oscillation: crate::MutationOscillationSettings {
                mode: if !b("mutation_oscillate")? {
                    crate::MutationOscillationMode::Disabled
                } else if b("mutation_sine")? {
                    crate::MutationOscillationMode::Sine
                } else {
                    crate::MutationOscillationMode::Sawtooth
                },
                high_cycles: u("mutation_max")?,
                low_cycles: u("mutation_min")?,
                ..Default::default()
            },
            ..Default::default()
        },
        backend: BackendPreference::Cpu,
        seed: t.integer("seed")? as u32 as u64,
        world_width: n("field_width")?,
        world_height: n("field_height")?,
        native_field_size: u8::try_from(t.integer("field_size")?)
            .ok()
            .filter(|preset| crate::config::native_field_dimensions(*preset).is_some()),
        toroidal_world: b("toroidal")?,
        axis_topology: Some([b("wrap_x")?, b("wrap_y")?]),
        vegetable_population_cap: u("max_population")? as usize,
        fixed_bot_radii: b("fixed_radii")?,
        shapes_visible: b("shapes_visible")?,
        shape_drift: Some(shape_drift(t)?),
        native_cost_preset: Some(read_cost_preset(t)?),
        brownian_motion: n("brownian")?,
        gravity: [0.0, n("y_gravity")?],
        physics: PhysicsSettings {
            // HDRoutines.ReadSim resets out-of-range velocity limits when loading .sim.
            max_velocity: if max_velocity > 0.0 && max_velocity <= 200.0 {
                max_velocity
            } else {
                40.0
            },
            movement_efficiency: n("movement")?,
            surface_gravity: n("z_gravity")?,
            static_friction: n("static_friction")?,
            kinetic_friction: n("kinetic_friction")?,
            density: t.number("density")?,
            viscosity: t.number("viscosity")?,
            elasticity: n("elasticity")?,
            planet_eaters: b("planet")?,
            planet_eaters_g: n("planet_gravity")?,
            zero_momentum: b("zero_momentum")?,
        },
        shots: ShotSettings {
            feeding_proportional: b("feeding_type")?,
            feeding_fixed_power: t.integer("feeding_fixed")?,
            feeding_proportion: n("feeding_proportion")?,
            energy_shots_do_not_decay: b("no_shot_decay")?,
            waste_shots_do_not_decay: b("no_waste_decay")?,
            ..ShotSettings::default()
        },
        waste: WasteSettings {
            // HDRoutines.ReadSim normalizes the source Integer zero before C0.
            alzheimer_threshold: match t.integer("bad_waste")? {
                0 => 400,
                value => value,
            },
            ..WasteSettings::default()
        },
        corpse_decay: CorpseDecaySettings {
            enabled: b("corpses")?,
            packet_size: n("decay")?.round_ties_even() as i32,
            period: u("decay_delay")?,
            mode: match t.integer("decay_type")? {
                2 => CorpseDecayMode::WasteShot,
                3 => CorpseDecayMode::EnergyShot,
                _ => CorpseDecayMode::None,
            },
            ..CorpseDecaySettings::default()
        },
        vegetation: VegetationSettings {
            max_energy_per_tick: t.integer("max_energy")?,
            minimum_chloroplast_equivalents: u("minimum_plants")? as usize,
            repopulation_amount: u("repop_amount")? as usize,
            repopulation_cooldown: u("repop_cooldown")?,
            feeding_to_body: n("feeding_to_body")?,
            daytime: b("daytime")?,
            day_night_enabled: b("day_night")?,
            cycle_length: u("cycle_length")?,
            sun_up_enabled: b("sun_up")?,
            sun_up_threshold: t.integer("sun_up_threshold")?,
            sun_down_enabled: b("sun_down")?,
            sun_down_threshold: t.integer("sun_down_threshold")?,
            sun_threshold_mode: t.integer("sun_threshold_mode")?,
            sun_on_random: b("sun_random")?,
            pond_mode: b("pond")?,
            light_intensity: n("light")?,
            gradient: n("gradient")?,
            tides: u("tides")? as u32,
            tides_offset: t.integer("tides_offset")?,
            ..VegetationSettings::default()
        },
        recording: RecordingSettings {
            dead_snapshot_enabled: b("dead_snapshot")?,
            exclude_repopulating_robots: b("exclude_plants")?,
            sampling_interval: u("chart_interval")?,
            ..RecordingSettings::default()
        },
        auto_speciation: b("speciation_enabled")?,
        speciation_genetic_distance_percent: n("speciation_distance")?,
        dna_costs: costs,
        ..EngineConfig::default()
    };
    if config.world_width <= 0.0 || config.world_height <= 0.0 {
        return Err(invalid("world dimensions must be positive"));
    }
    Ok(config)
}

impl Engine {
    /// Load a genuine 2.48.32 `.sim`, retaining all source records and metadata.
    pub fn from_native_sim(bytes: &[u8]) -> Result<Self, EngineError> {
        // StartChlr belongs to Global.gset. Without a profile, VB6 leaves it at zero.
        Self::from_native_sim_with_options(bytes, 0, 0)
    }

    /// Load a genuine 2.48.32 `.sim` using the original process's StartChlr setting.
    pub fn from_native_sim_with_start_chloroplasts(
        bytes: &[u8],
        start_chloroplasts: i32,
    ) -> Result<Self, EngineError> {
        Self::from_native_sim_with_options(bytes, start_chloroplasts, 0)
    }

    pub(crate) fn from_native_sim_with_seed(
        bytes: &[u8],
        native_seed: i32,
    ) -> Result<Self, EngineError> {
        Self::from_native_sim_with_options(bytes, 0, native_seed)
    }

    fn from_native_sim_with_options(
        bytes: &[u8],
        start_chloroplasts: i32,
        native_seed: i32,
    ) -> Result<Self, EngineError> {
        let file = NativeRecordFile::decode(bytes)?;
        let tail = NativeSimulationTail::decode(&file.tail)?;
        // The lossless codec permits every float bit pattern. Runtime state does not.
        for field in file
            .robots
            .iter()
            .flat_map(NativeRobotRecord::fields)
            .chain(tail.fields())
        {
            let finite = match field.value {
                NativeValue::Single(bits) => f32::from_bits(bits).is_finite(),
                NativeValue::Double(bits) => f64::from_bits(bits).is_finite(),
                _ => true,
            };
            if !finite {
                return Err(invalid(format!("nonfinite {}", field.name)));
            }
        }
        let mut config = configuration(&tail)?;
        config.vegetation.start_chloroplasts = start_chloroplasts;
        if native_seed != 0 {
            config.seed = u64::from(native_seed as u32);
        }
        let mut engine = Self::new(config)?;
        // SimOpts.F1 is part of the .sim stream. Global x_restartmode and
        // x_fudge live in separate .gset files and cannot be inferred here.
        engine.native_f1 = Some(tail.integer("f1")? != 0);
        engine.dynamic_cost_state.saved_multiplier = tail.number("old_cost")?;
        engine.config.shapes_visible = tail.integer("shapes_visible")? != 0;
        let native_cycle = tail.integer("total_cycles")?;
        if native_cycle < -1 {
            return Err(invalid("total cycles cannot precede -1"));
        }
        engine.native_cycle = Some(native_cycle);
        engine.tick = native_cycle.max(0) as u64;
        engine.stats.completed_cycles = engine.tick;
        engine.stats.births = nonnegative(tail.integer("total_born")?, "total born")?;
        engine.ties_enabled = tail.integer("disable_ties")? == 0;
        engine.robot_fixing_allowed = tail.integer("disable_fixing")? == 0;
        engine.asexual_reproduction_allowed = tail.integer("disable_asexual")? == 0;
        // HDRoutines reads a 16-bit Boolean then clears values outside 0..=1.
        // Canonical VB True (-1) therefore resets DisableMutations to False;
        // only the noncanonical raw +1 value survives as disabled.
        engine.mutations_enabled = tail.integer("disable_mutations")? != 1;
        engine.global_mutation_multiplier = tail.number("mutation_multiplier")? as f32;
        engine.next_absolute_id =
            nonnegative(tail.integer("max_absolute_id")?, "max absolute ID")?.saturating_add(1);
        engine.speciation_fork_interval =
            nonnegative(tail.integer("speciation_interval")?, "speciation interval")?;
        engine.vegetation_runtime = serde_json::from_value(serde_json::json!({
            "day_night_counter": nonnegative(tail.integer("daylight_counter")?, "daylight counter")?,
            "sun_position": tail.number("sun_position")?, "sun_range": tail.number("sun_range")?,
            "sun_change": tail.integer("sun_change")?, "repopulation_counter": 0,
        }))?;
        engine
            .vegetation_runtime
            .initialize_native_loaded_repopulation(
                engine.config.vegetation.repopulation_cooldown,
            )?;
        engine.species.clear();
        engine.species_templates.clear();
        engine.subspecies_counters.clear();
        let saved_species_count = tail.integer("species_count")? as usize;
        for i in 0..saved_species_count {
            let p = format!("species[{i}].");
            let b = |name: &str| tail.integer(&(p.clone() + name)).map(|v| v != 0);
            let restrictions = RestrictionColumn {
                fixed_in_place: b("fixed")?,
                disable_vision: b("cant_see")?,
                disable_dna: b("disable_dna")?,
                disable_movement: b("disable_movement")?,
                disable_reproduction: b("cant_reproduce")?,
                virus_immune: b("virus_immune")?,
                disable_mutations: !b("mutations_enabled")?,
                ..RestrictionColumn::default()
            };
            let profile = mutation_profile(
                tail.bytes(&(p.clone() + "mutation_rates"))?,
                tail.bytes(&(p.clone() + "mutation_shapes"))?,
                tail.integer(&(p.clone() + "point_policy"))?,
                tail.integer(&(p.clone() + "copy_error_policy"))?,
            )?;
            let placement = tail.bytes(&(p.clone() + "placement"))?;
            engine.species.push(SpeciesDefinition {
                name: text(tail.bytes(&(p.clone() + "name"))?),
                vegetable: b("vegetable")?,
                color: color(tail.integer(&(p.clone() + "color"))?),
                skin: skin(tail.bytes(&(p.clone() + "skin"))?),
                custom_skin: true,
                placement_bounds: std::array::from_fn(|index| {
                    f32::from_le_bytes(placement[index * 4..index * 4 + 4].try_into().unwrap())
                }),
                lineage_id: i as u64 + 1,
                reseed: b("native")?,
                minimum_population: nonnegative(
                    tail.integer(&(p.clone() + "quantity"))?,
                    "species quantity",
                )? as usize,
                mutation_profile: Some(profile),
                restrictions: Some(restrictions),
                ..SpeciesDefinition::default()
            });
            engine.species_templates.push(None);
            engine
                .subspecies_counters
                .push(tail.integer(&(p.clone() + "subspecies_counter"))?);
        }
        let hide_baselines = tail.integer("hide_pred")? != 0;
        let mut old_slots = HashMap::new();
        let mut absolute_ids = HashMap::new();
        for (index, record) in file.robots.iter().enumerate() {
            let mut robot = engine.native_robot(record)?;
            // The saved hidepred applies to the exact FName even when there
            // is no external restart mode to schedule the next switch.
            robot.flags.hidden = hide_baselines && robot.identity.species_file == "Base.txt";
            robot.native_record_index = Some(index);
            // LoadSimulation restores the tie array and VM memory cell 466.
            // The separate runtime .numties starts at zero until Update_Ties.
            robot.native_tie_count_pending = true;
            let absolute_id = robot.identity.absolute_id;
            let id = engine.slots.spawn(robot);
            if old_slots.insert(record.word("old_slot")?, id).is_some() {
                return Err(invalid("duplicate robot slot"));
            }
            // LoadOrganism preserves nonzero AbsNum, so imports can create
            // legitimate duplicates. Slot identity remains unambiguous.
            absolute_ids.entry(absolute_id).or_insert(id);
        }
        for (i, record) in file.robots.iter().enumerate() {
            let state = engine.slots[i].organism.as_mut().unwrap();
            state.identity.parents[0] = absolute_ids
                .get(&(record.long("parent")? as u32 as u64))
                .copied();
            if state.flags.corpse {
                continue;
            }
            let species_index = state.identity.species.0 as usize;
            if engine.species_templates[species_index].is_none() {
                let (initial_energy, initial_population) = if species_index < saved_species_count {
                    let p = format!("species[{species_index}].");
                    (
                        tail.integer(&(p.clone() + "start_energy"))?,
                        nonnegative(tail.integer(&(p + "quantity"))?, "quantity")? as usize,
                    )
                } else {
                    (3000, engine.species[species_index].minimum_population)
                };
                engine.species_templates[species_index] = Some(SpeciesTemplate {
                    retired: false,
                    comment: String::new(),
                    source_text: None,
                    dna: state.program.dna.clone(),
                    initial_energy,
                    initial_population,
                });
            }
        }
        engine.load_native_tie_rows(&file, &old_slots, false)?;
        engine.native_shots(&tail, &old_slots)?;
        engine.native_environment(&tail)?;
        engine.refresh_native_chloroplast_population();
        engine.native_origin = Some(file);
        engine.initialize_native_load();
        engine.remember_native_sun_indicator(true);
        engine.mark_native_loaded_census();
        Self::restore(engine)
    }

    /// Loading a .sim replaces SimOpts, while Global.gset policies stay live.
    pub(crate) fn retain_native_global_preferences(&mut self, current: &EngineConfig) {
        self.config.recognition_fudging = current.recognition_fudging;
        self.config.disqualification = current.disqualification;
        self.config.body_cutoff = current.body_cutoff;
        self.config.greedy_reproduction = current.greedy_reproduction;
        let oscillation = self.config.advanced_mutation.oscillation;
        self.config.advanced_mutation = current.advanced_mutation.clone();
        // Oscillate/MutateMax/MutateMin are SimOpts fields saved in .sim.
        self.config.advanced_mutation.oscillation = oscillation;
        self.config.vegetation.start_chloroplasts = current.vegetation.start_chloroplasts;
        self.config.recording.safemode_backup = current.recording.safemode_backup;
        self.publish_snapshot();
    }

    pub(super) fn native_record_species_definition(
        &self,
        r: &NativeRobotRecord,
        name: String,
    ) -> Result<SpeciesDefinition, EngineError> {
        Ok(SpeciesDefinition {
            name,
            vegetable: boolean(r, "vegetable")?,
            color: color(r.long("color")?),
            skin: skin(r.bytes("skin")?),
            custom_skin: true,
            minimum_population: 5,
            reseed: false,
            mutation_profile: Some(self.default_mutation_profile.clone()),
            restrictions: Some(RestrictionColumn {
                disable_vision: boolean(r, "cant_see")?,
                disable_dna: boolean(r, "disable_dna")?,
                disable_movement: boolean(r, "disable_movement")?,
                disable_reproduction: boolean(r, "cant_reproduce")?,
                virus_immune: boolean(r, "virus_immune")?,
                disable_mutations: !boolean(r, "mutations_enabled")?,
                ..RestrictionColumn::default()
            }),
            ..SpeciesDefinition::default()
        })
    }

    pub(super) fn native_robot(
        &mut self,
        r: &NativeRobotRecord,
    ) -> Result<RobotState, EngineError> {
        let name = text(r.bytes("species_name")?);
        let species = if let Some(index) = self.species.iter().position(|s| s.name == name) {
            index
        } else if name == "Corpse" || boolean(r, "corpse")? {
            0
        } else {
            // Save Robot's DNA can change FName between UpdateCounters and
            // SaveSimulation. Restore an unlisted founder as native AddSpecie does.
            self.next_lineage_id = self.next_lineage_id.max(self.species.len() as u64 + 1);
            let definition = self.native_record_species_definition(r, name.clone())?;
            self.register_species_unpublished(definition).0 as usize
        };
        let position = [r.single("position_x")?, r.single("position_y")?];
        let mut memory = VmMemory::default();
        for (address, value) in r.bytes("memory")?.chunks_exact(2).enumerate().skip(1) {
            memory.restore_native_cell(address as i32, word(value, 0) as i16);
        }
        let body = r.single("body")?;
        let energy = r.single("energy")?;
        let materials = BiologyState {
            energy,
            body,
            // LoadRobotBody does not save onrg/obody; a fresh robot starts at zero.
            previous_energy: 0.0,
            previous_body: 0.0,
            waste: r.single("waste")?,
            permanent_waste: r.single("permanent_waste")?,
            shell: r.single("shell")?,
            slime: r.single("slime")?,
            poison: r.single("poison")?,
            venom: r.single("venom")?,
            chloroplasts: r.single("chloroplasts")?,
            ..BiologyState::default()
        };
        let mut robot = RobotState::new(
            dna(r.bytes("dna")?)?,
            memory,
            self.config.seed ^ r.long("absolute_id")? as u64,
            SpeciesId(species as u32),
            [None; 2],
            boolean(r, "vegetable")?,
            position,
            materials,
            VisualPhenotype::new(
                self.species.get(species).map_or(0, |s| s.lineage_id),
                color(r.long("color")?),
                skin(r.bytes("skin")?),
            ),
        );
        // Construction computes occurrence counts. Restore the saved VM cells afterwards.
        for (address, value) in r.bytes("memory")?.chunks_exact(2).enumerate().skip(1) {
            robot
                .program
                .memory
                .restore_native_cell(address as i32, word(value, 0) as i16);
        }
        robot.identity.species_file = name;
        robot.identity.owner = text(r.bytes("owner")?);
        if robot.identity.owner.is_empty() {
            robot.identity.owner = "Local".to_owned();
        }
        robot.identity.tag = text(r.bytes("tag")?)
            .trim_end_matches(['\0', ' '])
            .to_owned();
        robot.identity.absolute_id = r.long("absolute_id")? as u32 as u64;
        robot.identity.parent_absolute_id = r.long("parent")? as u32 as u64;
        robot.identity.simulation_id = r.long("simulation_id")? as u32 as u64;
        robot.set_heading_for_profile(r.single("aim")?, true);
        // The saved angle is restored, but LoadRobotBody leaves its unsaved
        // aimvector at the freshly allocated zero value until SetAimFunc.
        robot.kinematics.aim_vector = [0.0; 2];
        robot.kinematics.velocity = [r.single("velocity_x")?, r.single("velocity_y")?];
        robot.kinematics.actual_velocity = [
            r.single("actual_velocity_x")?,
            r.single("actual_velocity_y")?,
        ];
        robot.kinematics.angular_momentum = r.single("angular_momentum")?;
        robot.kinematics.angular_torque = r.single("angular_torque")?;
        robot.buoyancy = r.single("buoyancy")?;
        robot.flags.exists = boolean(r, "exists")?;
        if robot.flags.exists {
            // LoadRobot refreshes these even when DisableDNA skips the VM.
            robot
                .program
                .memory
                .write(MEM_DNA_LENGTH, robot.program.dna.blocks().len() as i32);
            robot.program.memory.write(
                MEM_GENES,
                robot
                    .program
                    .dna
                    .gene_count_for_world(self.native_cycle.is_some()),
            );
        }
        robot.flags.corpse = boolean(r, "corpse")?;
        robot.flags.dead = boolean(r, "dead")?;
        robot.flags.fixed = boolean(r, "fixed")?;
        robot.flags.wall = boolean(r, "wall")?;
        robot.flags.view = boolean(r, "view")?;
        robot.flags.new_move = boolean(r, "new_move")?;
        robot.flags.can_see = !boolean(r, "cant_see")?;
        robot.flags.can_execute_dna = !boolean(r, "disable_dna")?;
        robot.flags.can_move = !boolean(r, "disable_movement")?;
        robot.flags.can_reproduce = !boolean(r, "cant_reproduce")?;
        robot.flags.can_mutate = boolean(r, "mutations_enabled")?;
        robot.flags.virus_immune = boolean(r, "virus_immune")?;
        robot.flags.can_receive_viruses = !robot.flags.virus_immune;
        robot.flags.no_chloroplasts = boolean(r, "no_chloroplasts")?;
        robot.flags.can_use_chloroplasts = !robot.flags.no_chloroplasts;
        robot.counters.age = nonnegative(r.long("age")?, "age")?;
        robot.counters.birth_cycle = nonnegative(r.long("birth_cycle")?, "birth cycle")?;
        robot.counters.generation = r.word("generation")? as u16 as u32;
        robot.counters.offspring = r.word("offspring")? as u16 as u64;
        robot.counters.old_mutations = r.long("old_mutations")? as u32 as u64;
        robot.counters.old_slot_number = r.word("old_slot")? as u16 as u32;
        robot.counters.slot_order = robot.counters.old_slot_number;
        robot.counters.multibot = boolean(r, "multibot")?;
        for (name, target) in [
            ("multibot_time", &mut robot.counters.multibot_time),
            (
                "chloroplast_share_delay",
                &mut robot.counters.chloroplast_share_delay,
            ),
            ("disqualification", &mut robot.counters.disqualification),
        ] {
            if let NativeValue::Byte(value) = r.value(name)? {
                *target = *value;
            }
        }
        robot.program.mutation_profile = mutation_profile(
            r.bytes("mutation_rates")?,
            r.bytes("mutation_shapes")?,
            i32::from(r.word("point_policy")?),
            i32::from(r.word("copy_error_policy")?),
        )?;
        // HDRoutines.LoadRobotBody clears only these rates in pre-sunbelt saves.
        // Their shape parameters and the other mutation settings remain intact.
        if !boolean(r, "sunbelt")? {
            for rate in [
                &mut robot.program.mutation_profile.point2,
                &mut robot.program.mutation_profile.copy_error2,
                &mut robot.program.mutation_profile.amplification,
                &mut robot.program.mutation_profile.translocation,
            ] {
                rate.one_in = 0.0;
            }
        }
        robot.program.mutation_metadata.total_mutations = r.word("mutations")? as u16 as u64;
        robot.program.mutation_metadata.native_last_mutations =
            r.word("last_mutation")? as u16 as u64;
        robot.program.mutation_metadata.last_mutation_cycle = None;
        let mut graph = crate::GeneticGraphState::for_dna(&robot.program.dna);
        graph.previous_distance = r.single("old_genetic_distance")?;
        robot.program.genetic_graph = Some(graph);
        robot.program.mutation_metadata.subspecies = i32::from(r.word("subspecies")?);
        robot.program.mutation_metadata.detailed_log = text(r.bytes("mutation_details")?)
            .lines()
            .map(str::to_owned)
            .collect();
        robot.program.private_variable_count = r.word("private_variable_count")? as u16;
        let mut variables = Vec::new();
        let private = r.bytes("private_variables")?;
        let mut offset = 0;
        for address in 1..=50 {
            let length = word(private, offset) as usize;
            offset += 2;
            let name = text(&private[offset..offset + length]);
            offset += length;
            variables.push((name, word(private, offset)));
            robot
                .program
                .private_variables
                .restore_native_cell(address, word(private, offset) as i16);
            offset += 2;
        }
        robot.program.dna.set_native_context(
            variables,
            robot.flags.new_move,
            DnaMetadata {
                generation: robot.counters.generation,
                mutations: robot.program.mutation_metadata.total_mutations,
                tag: robot.identity.tag.clone(),
                ..DnaMetadata::default()
            },
        );
        for (i, chunk) in r.bytes("epigenetic_memory")?.chunks_exact(2).enumerate() {
            robot.heredity.epigenetic_staging[i] = word(chunk, 0);
        }
        robot.effects.fertilization_timer = i32::from(r.word("fertilized")?);
        if !r.bytes("sperm_dna")?.is_empty() {
            robot.effects.stored_sperm = Some(StoredGeneticMaterial {
                dna: dna(r.bytes("sperm_dna")?)?,
                source: None,
            });
        }
        // Mass is not saved by LoadRobotBody. CalcMass initializes each actor
        // in slot order; earlier collisions can still see an unvisited zero mass.
        robot.materials.mass = 0.0;
        // HDRoutines calculates radius after body, before loading chloroplasts.
        robot.materials.radius =
            crate::physics::organism_radius(robot.materials.body, 0.0, self.config.fixed_bot_radii);
        Ok(robot)
    }

    pub(super) fn load_native_tie_rows(
        &mut self,
        file: &NativeRecordFile,
        old_slots: &HashMap<i16, OrganismId>,
        remap_dbo: bool,
    ) -> Result<(), EngineError> {
        let members = file
            .robots
            .iter()
            .map(|record| {
                let old = record.word("old_slot")?;
                let id = old_slots[&old];
                let number = if remap_dbo {
                    i16::try_from(id.slot() + 1)
                        .map_err(|_| invalid("DBO tie slot exceeds Integer range"))?
                } else {
                    old
                };
                Ok((old, number, id))
            })
            .collect::<Result<Vec<_>, EngineError>>()?;
        let runtime_slots: HashMap<_, _> = members
            .iter()
            .map(|&(_, number, id)| (number, id))
            .collect();
        let mut rows = Vec::new();

        for (record, &(_, _, owner)) in file.robots.iter().zip(&members) {
            let core = record.bytes("ties_core")?;
            let extension = record.bytes("ties_extension")?;
            let mut pointers: [i16; 10] =
                std::array::from_fn(|i| word(core, (i + 1) * 38 + 2) as i16);
            // HDRoutines.RemapTies visits the group in file order and rewrites
            // the positive prefix in place. A later old number can match a
            // number written earlier in the loop.
            if remap_dbo {
                for &(old, new, _) in &members {
                    for point in pointers.iter_mut().take_while(|point| **point > 0) {
                        if *point == old {
                            *point = new;
                        }
                    }
                }
            }
            for point in pointers.iter_mut() {
                if *point <= 0 {
                    break;
                }
                if !runtime_slots.contains_key(point) {
                    *point = 0;
                }
            }

            for (i, pointer) in pointers
                .into_iter()
                .take_while(|point| *point > 0)
                .enumerate()
            {
                let c = &core[(i + 1) * 38..(i + 2) * 38];
                let e = &extension[(i + 1) * 13..(i + 2) * 13];
                let row = decode_tie_row(owner, runtime_slots[&pointer], c, e)?;
                self.slots.get_mut(owner)?.ties[i] = Some(row.endpoint);
                rows.push(row);
            }
        }

        // Collapse actual forward/back pairs just like freshly fired ties.
        // Keep unmatched rows independent, even when they point to their owner.
        let mut paired = vec![false; rows.len()];
        for (index, row) in rows.iter().enumerate() {
            if row.back || paired[index] {
                continue;
            }
            let target = row.endpoint.other.unwrap();
            let reciprocal = (target != row.owner)
                .then(|| {
                    rows.iter().enumerate().find(|(ordinal, other)| {
                        !paired[*ordinal]
                            && other.back
                            && other.owner == target
                            && other.endpoint.other == Some(row.owner)
                    })
                })
                .flatten();
            if let Some((ordinal, back)) = reciprocal {
                paired[ordinal] = true;
                paired[index] = true;
                self.ties.push(dbo_tie(row, Some(back)));
            }
        }
        for (row, paired) in rows.iter().zip(paired) {
            if !paired {
                self.ties.push(dbo_tie(row, None));
            }
        }
        Ok(())
    }

    /// A new tie can fill the zero that hid later saved rows. VB6's next
    /// prefix scan sees those literal pointers at their original positions.
    pub(super) fn activate_dormant_native_ties(
        &mut self,
        owner: OrganismId,
        occupied: usize,
    ) -> bool {
        if occupied >= MAX_TIES_PER_ROBOT {
            return false;
        }
        let Ok(robot) = self.slots.get(owner) else {
            return false;
        };
        let Some(mut record) = robot
            .native_record_override
            .as_deref()
            .cloned()
            .or_else(|| {
                let index = robot.native_record_index?;
                self.native_origin.as_ref()?.robots.get(index).cloned()
            })
        else {
            return false;
        };
        let (Ok(core), Ok(extension)) = (record.bytes("ties_core"), record.bytes("ties_extension"))
        else {
            return false;
        };
        if !(1..=occupied).any(|row| word(core, row * 38 + 2) <= 0) {
            return false;
        }
        let mut retained = core.to_vec();
        let mut rows = Vec::new();
        for i in occupied + 1..=MAX_TIES_PER_ROBOT {
            let c = &core[i * 38..(i + 1) * 38];
            let pointer = word(c, 2);
            if pointer <= 0 {
                break;
            }
            let slot = (pointer - 1) as usize;
            let slots: &[RobotSlot] = &self.slots;
            let Some(entry) = slots.get(slot) else {
                break;
            };
            if entry
                .organism
                .as_ref()
                .is_none_or(|robot| !robot.flags.exists)
            {
                break;
            }
            let target = OrganismId::new(slot as u32, entry.generation);
            let e = &extension[i * 13..(i + 1) * 13];
            let Ok(row) = decode_tie_row(owner, target, c, e) else {
                break;
            };
            retained[i * 38 + 2..i * 38 + 4].fill(0);
            rows.push((i - 1, row));
        }
        if rows.is_empty()
            || record
                .set_value("ties_core", NativeValue::Bytes(retained))
                .is_err()
        {
            return false;
        }
        let robot = self.slots.get_mut(owner).unwrap();
        for (index, row) in rows {
            robot.ties[index] = Some(row.endpoint);
            self.ties.push(dbo_tie(&row, None));
        }
        robot.native_record_override = Some(Box::new(record));
        true
    }

    pub(super) fn native_ties(
        &mut self,
        file: &NativeRecordFile,
        old_slots: &HashMap<i16, OrganismId>,
    ) -> Result<(), EngineError> {
        let source_records: HashMap<_, _> = file
            .robots
            .iter()
            .map(|r| Ok((r.word("old_slot")?, r)))
            .collect::<Result<_, EngineError>>()?;
        for r in &file.robots {
            let core = r.bytes("ties_core")?;
            let extensions = r.bytes("ties_extension")?;
            let first = *old_slots
                .get(&r.word("old_slot")?)
                .ok_or_else(|| invalid("robot slot is missing from tie remap"))?;
            for index in 1..=10 {
                let c = &core[index * 38..(index + 1) * 38];
                let e = &extensions[index * 13..(index + 1) * 13];
                let Some(&second) = old_slots.get(&(word(c, 2) as i16)) else {
                    continue;
                };
                if first == second {
                    return Err(invalid("self tie"));
                }
                if [
                    single(c, 6),
                    single(c, 10),
                    single(e, 1),
                    single(e, 5),
                    single(e, 9),
                ]
                .iter()
                .any(|v| !v.is_finite())
                {
                    return Err(invalid("nonfinite tie state"));
                }
                let endpoint = TieEndpointState {
                    other: Some(second),
                    reciprocal_index: word(c, 4) as u8,
                    port: word(c, 0),
                    current_angle: single(c, 6),
                    requested_angle: single(c, 6),
                    current_length: long(c, 16) as f32,
                    requested_length: long(c, 20) as f32,
                    countdown: word(c, 26),
                    information: word(c, 34),
                    sharing_marker: word(c, 36),
                    energy_marker: word(c, 32),
                    ..TieEndpointState::default()
                };
                self.slots.get_mut(first)?.ties[index - 1] = Some(endpoint);
                if word(c, 30) != 0 {
                    continue;
                }
                let second_record = source_records[&(word(c, 2) as i16)];
                let second_core = second_record.bytes("ties_core")?;
                let second_extension = second_record.bytes("ties_extension")?;
                // DeleteTie compacts a local array without repairing every saved
                // ptt. Read the other robot's actual endpoint independently.
                let first_old_slot = r.word("old_slot")?;
                let reciprocal = (1..=10)
                    .find(|&index| word(second_core, index * 38 + 2) as i16 == first_old_slot)
                    .unwrap_or(word(c, 4) as usize);
                let second_port = if (1..=10).contains(&reciprocal) {
                    word(second_core, reciprocal * 38)
                } else {
                    0
                };
                let first_end = read_native_tie_end(c, e);
                let second_end = if (1..=10).contains(&reciprocal) {
                    read_native_tie_end(
                        &second_core[reciprocal * 38..(reciprocal + 1) * 38],
                        &second_extension[reciprocal * 13..(reciprocal + 1) * 13],
                    )
                } else {
                    crate::tie::NativeTieEnd {
                        angle_fixed: false,
                        ..first_end
                    }
                };
                if [
                    second_end.rest_length,
                    second_end.b,
                    second_end.k,
                    second_end.angle,
                    second_end.bend,
                ]
                .iter()
                .any(|value| !value.is_finite())
                {
                    return Err(invalid("nonfinite reciprocal tie state"));
                }
                self.ties.push(TieState {
                    native_ends: Some([first_end, second_end]),
                    directed_native_back: None,
                    first,
                    second,
                    rest_length: single(e, 9),
                    first_port: word(c, 0),
                    second_port,
                    last: word(c, 26),
                    b: single(e, 1),
                    k: single(e, 5),
                    hardened: e[0] == 3,
                    information: word(c, 34) != 0,
                    sharing_first: word(c, 36) != 0,
                    sharing_second: false,
                    requested_angle: single(c, 6),
                    angle_fixed: word(c, 14) != 0,
                    angle_initialized: true,
                    energy_flow: 0.0,
                });
            }
        }
        Ok(())
    }

    fn native_shots(
        &mut self,
        t: &NativeSimulationTail,
        slots: &HashMap<i16, OrganismId>,
    ) -> Result<(), EngineError> {
        let mut owners = Vec::new();
        let mut positions = Vec::new();
        let mut previous = Vec::new();
        let mut velocities = Vec::new();
        let mut ages = Vec::new();
        let mut energies = Vec::new();
        let mut kinds = Vec::new();
        let mut values = Vec::new();
        let mut alive = Vec::new();
        let mut payloads = Vec::new();
        let mut free = Vec::new();
        let mut ranges = Vec::new();
        for i in 0..t.integer("shot_count")? {
            let p = format!("shot[{i}].");
            let n = |name: &str| t.number(&(p.clone() + name)).map(|v| v as f32);
            let w = |name: &str| t.integer(&(p.clone() + name));
            let parent = w("parent")? as i16;
            // RemapAllShots only remaps existing shots; an unknown numeric parent
            // remains a literal slot (possibly naming a different packed occupant).
            let owner = if w("exists")? != 0 {
                slots
                    .get(&parent)
                    .copied()
                    .filter(|&owner| self.slots.get(owner).is_ok_and(|robot| robot.flags.exists))
            } else {
                None
            };
            owners.push(owner.unwrap_or_else(|| native_shots::owner_from_literal_slot(parent)));
            positions.push([n("x")?, n("y")?]);
            previous.push([n("old_x")?, n("old_y")?]);
            velocities.push([n("vx")?, n("vy")?]);
            ages.push(nonnegative(w("age")?, "shot age")? as u32);
            ranges.push(n("range")?);
            energies.push(n("energy")?);
            kinds.push(w("kind")?);
            values.push(w("value")?);
            alive.push(w("exists")? != 0);
            if !alive[i as usize] {
                free.push(i as u32);
            }
            let raw = t.bytes(&(p.clone() + "dna"))?;
            payloads.push(if raw.is_empty() {
                None
            } else {
                Some(dna(raw)?)
            });
        }
        let count = owners.len();
        self.projectiles = ProjectilePool::from_legacy_wire_parts(
            owners,
            positions,
            previous,
            velocities,
            ages,
            vec![0; count],
            energies,
            kinds,
            values,
            alive,
            vec![false; count],
            payloads,
            free,
        );
        self.projectiles.ranges = ranges;
        // ReadSim retains saved maxshotarray; an empty old format uses100.
        self.projectiles.pool_capacity = if count == 0 { 100 } else { count };
        for i in 0..count {
            let p = format!("shot[{i}].");
            let w = |name: &str| t.integer(&(p.clone() + name));
            self.projectiles.source_species_names[i] =
                Some(text(t.bytes(&(p.clone() + "species"))?));
            self.projectiles.toxin_memory_locations[i] = w("memory_location")?;
            self.projectiles.toxin_memory_values[i] = w("memory_value")?;
            self.projectiles.colors[i] = color(w("color")?);
            self.projectiles.source_vegetables[i] = w("vegetable")? != 0;
            let remapped_parent = slots
                .get(&(w("parent")? as i16))
                .copied()
                .is_some_and(|owner| self.slots.get(owner).is_ok_and(|robot| robot.flags.exists));
            self.projectiles.stored[i] =
                w("stored")? != 0 && (!self.projectiles.alive[i] || remapped_parent);
            self.projectiles.gene_numbers[i] = w("gene_number")?;
            self.projectiles.dna_lengths[i] =
                nonnegative(w("dna_length")?, "shot DNA length")? as u32;
            if self.projectiles.stored[i] && self.projectiles.alive[i] {
                let owner = self.projectiles.owners[i];
                if let Ok(robot) = self.slots.get_mut(owner) {
                    robot.effects.stored_virus =
                        self.projectiles.payloads[i]
                            .clone()
                            .map(|dna| StoredGeneticMaterial {
                                dna,
                                source: Some(owner),
                            });
                    // HDRoutines.LoadRobot initializes Vtimer to zero, independently of mem(337).
                    robot.effects.virus_build_timer = 0;
                }
            }
        }
        Ok(())
    }

    fn native_environment(&mut self, t: &NativeSimulationTail) -> Result<(), EngineError> {
        for i in 0..t.integer("obstacles")? {
            let p = format!("obstacle[{i}].");
            let n = |name: &str| t.number(&(p.clone() + name)).map(|v| v as f32);
            if t.integer(&(p.clone() + "exists"))? == 0 {
                continue;
            }
            let minimum = [n("x")?, n("y")?];
            let extents = [n("width")?, n("height")?];
            let mut shape = Obstacle::new(
                i as u32,
                minimum,
                [minimum[0] + extents[0], minimum[1] + extents[1]],
            );
            shape.color = color(t.integer(&(p.clone() + "color"))?);
            shape.opacity = if t.integer("shapes_transparent")? != 0 {
                0.0
            } else {
                1.0
            };
            shape.drift = [n("vx")?, n("vy")?];
            shape.vision_policy = if t.integer("shapes_see_through")? != 0 {
                ShapeVisionPolicy::SeeThrough
            } else {
                ShapeVisionPolicy::Opaque
            };
            shape.shot_policy = if t.integer("shapes_absorb")? != 0 {
                ShapeShotPolicy::Absorb
            } else {
                ShapeShotPolicy::Reflect
            };
            self.native_obstacle_extents.insert(shape.id, extents);
            self.obstacles.push(shape);
        }
        for i in 0..t.integer("teleporters")? {
            let p = format!("teleporter[{i}].");
            let n = |name: &str| t.number(&(p.clone() + name)).map(|v| v as f32);
            let w = |name: &str| t.integer(&(p.clone() + name));
            let position = [n("x")?, n("y")?];
            let width = n("width")?;
            let height = n("height")?;
            let center = [position[0] + width / 2.0, position[1] + height / 2.0];
            let mut tele = Teleporter::new(i as u32, center, width / 2.0, center);
            tele.width = width;
            tele.height = height;
            tele.color = color(w("color")?);
            tele.velocity = [n("vx")?, n("vy")?];
            tele.path = text(t.bytes(&(p.clone() + "path"))?).into();
            tele.inbound = w("inbound")? != 0;
            tele.outbound = w("outbound")? != 0;
            tele.local = w("local")? != 0;
            tele.internet = w("internet")? != 0;
            if !tele.internet {
                tele.native_top_left = Some(position);
                // SIM carries no cached center. A fresh VB6 process starts with zeroed slots.
                tele.native_contact_center = Some([0.0; 2]);
            }
            // DB2 stores the gateway geometry, not a fixed output position.
            tele.random_destination = tele.local && !tele.outbound && !tele.internet;
            tele.drift_horizontal = w("horizontal")? != 0;
            tele.drift_vertical = w("vertical")? != 0;
            tele.fixed_position = !tele.drift_horizontal && !tele.drift_vertical;
            tele.highlight = w("highlight")? != 0;
            tele.respect_shapes = w("respect_shapes")? != 0;
            tele.filters.teleport_vegetables = w("vegetables")? != 0;
            tele.filters.teleport_corpses = w("corpses")? != 0;
            tele.filters.teleport_heterotrophs = w("heterotrophs")? != 0;
            tele.sent = nonnegative(w("teleported")?, "teleported count")?;
            tele.poll_interval = nonnegative(w("poll_cycles")?, "poll cycles")? as u32;
            tele.capacity = nonnegative(w("bots_per_poll")?, "bots per poll")? as usize;
            tele.poll_countdown = nonnegative(w("poll_countdown")?, "poll countdown")? as u32;
            self.teleporters.push(tele);
        }
        Ok(())
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    use crate::SaveFile;

    #[test]
    fn native_sim_load_restores_only_exact_baseline_visibility_without_a_restart_mode() {
        let mut source = Engine::new_native(EngineConfig::testing()).unwrap();
        for (name, x) in [
            ("Base.txt", 100.0),
            ("base.txt", 400.0),
            ("Mutate.txt", 700.0),
        ] {
            let species = source.register_species(SpeciesDefinition {
                name: name.into(),
                ..Default::default()
            });
            source
                .spawn_species_batch(
                    LegacyDna::parse("start 111 901 store stop").unwrap(),
                    species,
                    [[x, 400.0]],
                    3000,
                )
                .unwrap();
        }
        let save = source.export_native_sim().unwrap();
        for hide in [0_i16, -1] {
            let mut file = NativeRecordFile::decode(&save).unwrap();
            let mut tail = NativeSimulationTail::decode(&file.tail).unwrap();
            tail.set_value("hide_pred", NativeValue::Word(hide))
                .unwrap();
            tail.set_value("mode_cycles", NativeValue::Long(17))
                .unwrap();
            tail.set_value("handicap", NativeValue::Double((-1.5_f64).to_bits()))
                .unwrap();
            file.tail = tail.encode().unwrap();
            let world = Engine::from_native_sim(&file.encode().unwrap()).unwrap();
            let reopened = SaveFile::decode(&SaveFile::encode(&world).unwrap()).unwrap();

            for mut loaded in [world, reopened] {
                assert_eq!(loaded.local_mode.status, LocalModeStatus::Idle);
                assert!(loaded.local_mode.evolution.is_none());
                let saved = NativeRecordFile::decode(&loaded.export_native_sim().unwrap()).unwrap();
                let saved_tail = NativeSimulationTail::decode(&saved.tail).unwrap();
                for field in ["hide_pred", "mode_cycles", "handicap"] {
                    assert_eq!(saved_tail.value(field).unwrap(), tail.value(field).unwrap());
                }
                let ids = loaded.slots.ids_in_slot_order();
                assert_eq!(ids.len(), 3);
                for &id in &ids {
                    let robot = loaded.slots.get(id).unwrap();
                    let hidden = hide != 0 && robot.identity.species_file == "Base.txt";
                    assert_eq!(robot.flags.hidden, hidden);
                    assert_eq!(
                        loaded
                            .snapshot()
                            .render_instances
                            .iter()
                            .any(|instance| instance.slot == id.slot()),
                        !hidden
                    );
                }
                loaded.tick().unwrap();
                for id in ids {
                    let robot = loaded.slots.get(id).unwrap();
                    let hidden = hide != 0 && robot.identity.species_file == "Base.txt";
                    assert_eq!(robot.flags.hidden, hidden);
                    assert_eq!(robot.program.memory.read(901), if hidden { 0 } else { 111 });
                }
            }
        }
    }

    const ORIGINAL: &[u8] = include_bytes!("../../tests/fixtures/db24832-original-user.sim");
    const MOVEMENT_START: &[u8] =
        include_bytes!("../../tests/fixtures/db24832-movement-start-48032.sim");

    #[test]
    fn native_load_restores_angle_but_zeroes_unsaved_direction_and_resource_history() {
        let mut file = NativeRecordFile::decode(MOVEMENT_START).unwrap();
        file.robots[0].set_single("aim", 1.25).unwrap();
        let input = file.encode().unwrap();
        let loaded = Engine::from_native_sim(&input).unwrap();
        let first = loaded.slots[0].organism.as_ref().unwrap();
        assert_eq!(first.heading(), 1.25);
        assert_eq!(first.kinematics.aim_vector, [0.0; 2]);
        assert_eq!(first.materials.previous_energy, 0.0);
        assert_eq!(first.materials.previous_body, 0.0);
        assert_eq!(first.materials.mass, 0.0);
        assert_eq!(first.identity.owner, "Local");
        // Retained origin is the input, including its empty owner and old rates.
        assert_eq!(
            loaded.native_origin.as_ref().unwrap().encode().unwrap(),
            input
        );
        let save = SaveFile::encode(&loaded).unwrap();
        let resumed = SaveFile::decode(&save).unwrap();
        assert_eq!(SaveFile::encode(&resumed).unwrap(), save);
        let first = resumed.slots[0].organism.as_ref().unwrap();
        assert_eq!(first.heading(), 1.25);
        assert_eq!(first.kinematics.aim_vector, [0.0; 2]);
        assert_eq!(first.materials.previous_energy, 0.0);
        assert_eq!(first.materials.previous_body, 0.0);
        assert_eq!(first.materials.mass, 0.0);
        assert_eq!(first.identity.owner, "Local");
    }

    #[test]
    fn native_load_retains_nonempty_owner_and_only_disables_pre_sunbelt_rates() {
        for sunbelt in [false, true] {
            let mut file = NativeRecordFile::decode(MOVEMENT_START).unwrap();
            let record = &mut file.robots[0];
            record
                .set_value("sunbelt", NativeValue::Word(if sunbelt { -1 } else { 0 }))
                .unwrap();
            record
                .set_value("owner_length", NativeValue::Word(8))
                .unwrap();
            record
                .set_value("owner", NativeValue::Bytes(b"Someone ".to_vec()))
                .unwrap();
            let mut rates = record.bytes("mutation_rates").unwrap().to_vec();
            let mut shapes = record.bytes("mutation_shapes").unwrap().to_vec();
            for index in 0..11 {
                rates[index * 4..index * 4 + 4]
                    .copy_from_slice(&(1000.0 + index as f32).to_le_bytes());
                shapes[index * 8..index * 8 + 4]
                    .copy_from_slice(&(index as f32 + 0.25).to_le_bytes());
                shapes[index * 8 + 4..index * 8 + 8]
                    .copy_from_slice(&(index as f32 + 0.5).to_le_bytes());
            }
            record
                .set_value("mutation_rates", NativeValue::Bytes(rates.clone()))
                .unwrap();
            record
                .set_value("mutation_shapes", NativeValue::Bytes(shapes.clone()))
                .unwrap();
            let input = file.encode().unwrap();
            let engine = Engine::from_native_sim(&input).unwrap();
            assert_eq!(
                engine.slots[0].organism.as_ref().unwrap().identity.owner,
                "Someone "
            );
            let output = NativeRecordFile::decode(&engine.export_native_sim().unwrap()).unwrap();
            let live = &output.robots[0];
            if !sunbelt {
                for index in [4, 8, 9, 10] {
                    rates[index * 4..index * 4 + 4].copy_from_slice(&0.0_f32.to_le_bytes());
                }
            }
            assert_eq!(live.bytes("mutation_rates").unwrap(), rates);
            assert_eq!(live.bytes("mutation_shapes").unwrap(), shapes);
            assert_eq!(
                live.word("point_policy").unwrap(),
                file.robots[0].word("point_policy").unwrap()
            );
            assert_eq!(
                live.word("copy_error_policy").unwrap(),
                file.robots[0].word("copy_error_policy").unwrap()
            );
            assert_eq!(live.word("sunbelt").unwrap(), if sunbelt { -1 } else { 0 });
            assert_eq!(
                engine.native_origin.as_ref().unwrap().encode().unwrap(),
                input
            );
            let resumed = SaveFile::decode(&SaveFile::encode(&engine).unwrap()).unwrap();
            assert_eq!(
                resumed.export_native_sim().unwrap(),
                engine.export_native_sim().unwrap()
            );
        }
    }

    fn original_with_contest_flags(f1: bool, restart: bool) -> Vec<u8> {
        let mut file = NativeRecordFile::decode(ORIGINAL).unwrap();
        let mut tail = NativeSimulationTail::decode(&file.tail).unwrap();
        for (name, enabled) in [("f1", f1), ("restart", restart)] {
            tail.set_value(name, NativeValue::Word(if enabled { -1 } else { 0 }))
                .unwrap();
        }
        file.tail = tail.encode().unwrap();
        file.encode().unwrap()
    }

    fn restore_without_native_f1(engine: &Engine) -> Engine {
        let bytes = SaveFile::encode(engine).unwrap();
        let mut payload: serde_json::Value = serde_json::from_slice(&bytes[10..]).unwrap();
        payload.as_object_mut().unwrap().remove("native_f1");
        let payload = serde_json::to_vec(&payload).unwrap();
        let mut framed = bytes[..6].to_vec();
        framed.extend_from_slice(&(payload.len() as u32).to_le_bytes());
        framed.extend_from_slice(&payload);
        SaveFile::decode(&framed).unwrap()
    }

    fn exported_f1(engine: &Engine) -> bool {
        let file = NativeRecordFile::decode(&engine.export_native_sim().unwrap()).unwrap();
        NativeSimulationTail::decode(&file.tail)
            .unwrap()
            .integer("f1")
            .unwrap()
            != 0
    }

    #[test]
    fn native_f1_import_preserves_contest_flag_without_inventing_global_modes() {
        for f1 in [false, true] {
            let input = original_with_contest_flags(f1, !f1);
            let engine = Engine::from_native_sim(&input).unwrap();
            assert_eq!(engine.native_f1, Some(f1));
            assert!(engine.local_mode.config.is_none());
            assert_eq!(engine.config.recognition_fudging, 0);
            assert_eq!(
                engine.native_origin.as_ref().unwrap().encode().unwrap(),
                input
            );
            assert_eq!(exported_f1(&engine), f1);
            let exported = NativeRecordFile::decode(&engine.export_native_sim().unwrap()).unwrap();
            let tail = NativeSimulationTail::decode(&exported.tail).unwrap();
            // This Boolean is SimOpts.Restart, not the separate restart mode.
            assert_eq!(tail.integer("restart").unwrap() != 0, !f1);
        }
    }

    #[test]
    fn original_load_retains_global_preferences_and_keeps_saved_simulation_options() {
        let mut loaded = Engine::from_native_sim(ORIGINAL).unwrap();
        let native = loaded.config.clone();
        let native_memory = loaded.slots[0]
            .organism
            .as_ref()
            .unwrap()
            .program
            .memory
            .clone();
        let publications = loaded.snapshot_publication_count;
        let mut current = EngineConfig {
            recognition_fudging: 2,
            disqualification: 1,
            body_cutoff: 321,
            greedy_reproduction: true,
            ..EngineConfig::testing()
        };
        current.advanced_mutation.point2_enabled = true;
        current.advanced_mutation.copy_error2_enabled = true;
        current.advanced_mutation.amplification_enabled = true;
        current.advanced_mutation.translocation_enabled = true;
        current.advanced_mutation.normalization_enabled = true;
        current.advanced_mutation.normalization_dna_length = 1234;
        current.advanced_mutation.native_delta2.preference_step = 7;
        current.advanced_mutation.delta2.enabled = true;
        current.advanced_mutation.delta2.interval = 17;
        current.advanced_mutation.epigenetic.native_exponent = 2.5;
        current.advanced_mutation.epigenetic.reset_enabled = true;
        current.advanced_mutation.epigenetic.amplification = 3.0;
        current.advanced_mutation.epigenetic.overload_threshold = 11;
        current.advanced_mutation.epigenetic.save_as_temporary_gene = true;
        current.advanced_mutation.oscillation.mode = crate::MutationOscillationMode::Sine;
        current.advanced_mutation.oscillation.high_cycles = 2222;
        current.advanced_mutation.oscillation.low_cycles = 3333;
        current.vegetation.start_chloroplasts = 1234;
        current.recording.safemode_backup = !native.recording.safemode_backup;
        current.recording.sampling_interval = native.recording.sampling_interval + 1;
        current.recording.dead_snapshot_enabled = !native.recording.dead_snapshot_enabled;
        current.recording.exclude_repopulating_robots =
            !native.recording.exclude_repopulating_robots;
        assert_ne!(
            native.advanced_mutation.oscillation,
            current.advanced_mutation.oscillation
        );

        loaded.retain_native_global_preferences(&current);

        assert_eq!(loaded.config.recognition_fudging, 2);
        assert_eq!(loaded.config.disqualification, 1);
        assert_eq!(loaded.config.body_cutoff, 321);
        assert!(loaded.config.greedy_reproduction);
        let mut expected_advanced = current.advanced_mutation.clone();
        expected_advanced.oscillation = native.advanced_mutation.oscillation;
        assert_eq!(loaded.config.advanced_mutation, expected_advanced);
        let mut expected_vegetation = native.vegetation.clone();
        expected_vegetation.start_chloroplasts = 1234;
        assert_eq!(loaded.config.vegetation, expected_vegetation);
        let mut expected_recording = native.recording;
        expected_recording.safemode_backup = current.recording.safemode_backup;
        assert_eq!(loaded.config.recording, expected_recording);
        assert_eq!(loaded.config.world_width, native.world_width);
        assert_eq!(loaded.config.world_height, native.world_height);
        assert_eq!(loaded.config.dna_costs, native.dna_costs);
        assert_eq!(loaded.config.physics, native.physics);
        assert_eq!(loaded.tick, 281);
        assert_eq!(
            loaded.slots[0].organism.as_ref().unwrap().program.memory,
            native_memory
        );
        assert_eq!(
            loaded.native_origin.as_ref().unwrap().encode().unwrap(),
            ORIGINAL
        );
        assert_eq!(loaded.snapshot_publication_count, publications + 1);
        let resumed = SaveFile::decode(&SaveFile::encode(&loaded).unwrap()).unwrap();
        assert_eq!(
            serde_json::to_value(&resumed.config).unwrap(),
            serde_json::to_value(&loaded.config).unwrap()
        );
    }

    #[test]
    fn native_f1_survives_modern_save_and_migrates_from_an_older_retained_origin() {
        for f1 in [false, true] {
            let engine = Engine::from_native_sim(&original_with_contest_flags(f1, false)).unwrap();
            let save = SaveFile::encode(&engine).unwrap();
            let resumed = SaveFile::decode(&save).unwrap();
            assert_eq!(resumed.native_f1, Some(f1));
            assert_eq!(SaveFile::encode(&resumed).unwrap(), save);
            let migrated = restore_without_native_f1(&engine);
            assert_eq!(migrated.native_f1, Some(f1));
            assert!(migrated.local_mode.config.is_none());
            assert_eq!(exported_f1(&migrated), f1);
        }
        let ordinary = Engine::new(EngineConfig::testing()).unwrap();
        let migrated = restore_without_native_f1(&ordinary);
        assert_eq!(migrated.native_f1, None);
        assert!(!exported_f1(&migrated));
    }

    #[test]
    fn explicit_modern_f1_false_is_not_replaced_by_true_in_the_retained_origin() {
        let mut engine =
            Engine::from_native_sim(&original_with_contest_flags(true, false)).unwrap();
        engine.native_f1 = Some(false);
        let resumed = SaveFile::decode(&SaveFile::encode(&engine).unwrap()).unwrap();
        assert_eq!(resumed.native_f1, Some(false));
        assert!(!exported_f1(&resumed));
    }

    #[test]
    fn native_export_projects_current_offline_contest_modes_over_imported_f1() {
        for (kind, workflow, expected) in [
            (
                crate::LocalModeKind::League,
                crate::LeagueWorkflow::Direct,
                true,
            ),
            (
                crate::LocalModeKind::League,
                crate::LeagueWorkflow::Ladder,
                true,
            ),
            (
                crate::LocalModeKind::League,
                crate::LeagueWorkflow::Tournament,
                true,
            ),
            (
                crate::LocalModeKind::League,
                crate::LeagueWorkflow::Seeding,
                false,
            ),
            (
                crate::LocalModeKind::Contest,
                crate::LeagueWorkflow::Direct,
                true,
            ),
            (
                crate::LocalModeKind::SimpleSurvival,
                crate::LeagueWorkflow::Direct,
                false,
            ),
            (
                crate::LocalModeKind::EcoSurvival,
                crate::LeagueWorkflow::Direct,
                false,
            ),
            (
                crate::LocalModeKind::Zerobot,
                crate::LeagueWorkflow::Direct,
                false,
            ),
        ] {
            for imported in [None, Some(!expected)] {
                let mut engine = Engine::new(EngineConfig::testing()).unwrap();
                engine.native_f1 = imported;
                engine.local_mode.config = Some(crate::LocalModeConfig {
                    kind,
                    workflow,
                    ..crate::LocalModeConfig::default()
                });
                assert_eq!(exported_f1(&engine), expected, "{kind:?}/{workflow:?}");
            }
        }
    }

    #[test]
    fn native_export_marks_evolution_champion_tests_but_not_zerobot_tests_as_f1() {
        use crate::{
            EvolutionConfig, EvolutionGenome, EvolutionMode, EvolutionPhase, EvolutionState,
        };

        // MDIForm1 restart 6 enables F1; restart 9 explicitly disables it.
        for (kind, mode) in [
            (
                crate::LocalModeKind::SimpleSurvival,
                EvolutionMode::SimpleSurvival,
            ),
            (crate::LocalModeKind::EcoSurvival, EvolutionMode::Eco),
            (crate::LocalModeKind::Zerobot, EvolutionMode::Zerobot),
        ] {
            for phase in [
                EvolutionPhase::Evolving,
                EvolutionPhase::Testing,
                EvolutionPhase::ZerobotTesting,
            ] {
                let mut engine = Engine::new(EngineConfig::testing()).unwrap();
                engine.native_f1 = Some(true);
                engine.local_mode.config = Some(crate::LocalModeConfig {
                    kind,
                    ..crate::LocalModeConfig::default()
                });
                let mut state = EvolutionState::new(
                    EvolutionConfig {
                        mode,
                        ..EvolutionConfig::default()
                    },
                    vec![EvolutionGenome {
                        dna: LegacyDna::parse("start stop").unwrap(),
                        mutation_profile: StandardMutationProfile::default(),
                    }],
                )
                .unwrap();
                state.phase = phase;
                engine.local_mode.evolution = Some(state);
                assert_eq!(
                    exported_f1(&engine),
                    phase == EvolutionPhase::Testing,
                    "{kind:?}/{phase:?}"
                );

                // An explicit league contest supplies SimOpts.F1 even if a
                // retained evolution state says its restart mode was nine.
                if phase == EvolutionPhase::ZerobotTesting {
                    engine.local_mode.config.as_mut().unwrap().kind = crate::LocalModeKind::League;
                    assert!(exported_f1(&engine));
                }
            }
        }
    }

    #[test]
    fn genuine_native_save_becomes_a_live_world_with_exact_resources_and_shots() {
        let engine = Engine::from_native_sim(ORIGINAL).unwrap();
        assert_eq!(engine.tick, 281);
        assert_eq!(engine.slots.len(), 196);
        assert_eq!(engine.species.len(), 2);
        assert_eq!(engine.projectiles.owners.len(), 146);
        assert_eq!(engine.config.world_width, 16_000.0);
        assert_eq!(engine.config.world_height, 12_000.0);
        assert_eq!(engine.config.vegetation.start_chloroplasts, 0);
        let first = engine.slots[0].organism.as_ref().unwrap();
        assert_eq!(first.materials.energy.to_bits(), 0x4412_c0fd);
        assert_eq!(first.materials.body.to_bits(), 153.94617_f32.to_bits());
        assert_eq!(first.heading().to_bits(), 2.146511_f32.to_bits());
        assert_eq!(first.identity.absolute_id, 224);
        assert_eq!(first.program.dna.blocks().len(), 378);
        assert_eq!(engine.stats.births, 184);
        assert_eq!(
            engine
                .slots
                .iter()
                .filter(|s| s.organism.as_ref().unwrap().flags.vegetable)
                .count(),
            37
        );
        assert_eq!(engine.projectiles.ranges[0], 19.0);
        assert_eq!(engine.projectiles.positions[0], [15360.911, 5212.058]);
        assert_eq!(
            engine.native_origin.as_ref().unwrap().encode().unwrap(),
            ORIGINAL
        );
    }

    #[test]
    fn native_shape_drift_survives_db3s_and_migrates_from_retained_origin() {
        let mut source = Engine::new(EngineConfig::testing()).unwrap();
        let mut shape = Obstacle::new(1, [20.0, 30.0], [50.0, 70.0]);
        shape.drift = [2.5, -1.25];
        source.add_obstacle(shape).unwrap();

        let mut file = NativeRecordFile::decode(&source.export_native_sim().unwrap()).unwrap();
        let mut tail = NativeSimulationTail::decode(&file.tail).unwrap();
        for (field, value) in [
            ("shapes_horizontal", -1),
            ("shapes_vertical", 0),
            ("shape_drift", 23),
        ] {
            tail.set_value(field, NativeValue::Word(value)).unwrap();
        }
        file.tail = tail.encode().unwrap();
        let mut imported = Engine::from_native_sim(&file.encode().unwrap()).unwrap();
        let settings = imported.config.shape_drift.as_ref().unwrap();
        assert_eq!(
            (settings.horizontal, settings.vertical, settings.rate),
            (true, false, 23)
        );
        let resumed = SaveFile::decode(&SaveFile::encode(&imported).unwrap()).unwrap();

        imported.config.shape_drift = None;
        imported.native_obstacle_extents.clear();
        let old_save = SaveFile::encode(&imported).unwrap();
        let old_payload: serde_json::Value = serde_json::from_slice(&old_save[10..]).unwrap();
        assert!(old_payload["config"].get("shape_drift").is_none());
        assert!(old_payload.get("native_obstacle_extents").is_none());
        let mut migrated = SaveFile::decode(&old_save).unwrap();

        for engine in [&resumed, &migrated] {
            let settings = engine.config.shape_drift.as_ref().unwrap();
            assert_eq!(
                (settings.horizontal, settings.vertical, settings.rate),
                (true, false, 23)
            );
            assert_eq!(engine.obstacles.len(), 1);
            assert_eq!(engine.obstacles[0].drift, [2.5, -1.25]);
            assert_eq!(
                engine.obstacle_extents(&engine.obstacles[0]),
                engine.obstacles[0].extents()
            );
        }

        // DB3S and native export must prefer the current settings over the retained source.
        let settings = migrated.config.shape_drift.as_mut().unwrap();
        settings.horizontal = false;
        settings.vertical = true;
        settings.rate = 31;
        let edited = SaveFile::decode(&SaveFile::encode(&migrated).unwrap()).unwrap();
        let projected = NativeRecordFile::decode(&edited.export_native_sim().unwrap()).unwrap();
        let projected_tail = NativeSimulationTail::decode(&projected.tail).unwrap();
        assert_eq!(projected_tail.integer("shapes_horizontal").unwrap(), 0);
        assert_eq!(projected_tail.integer("shapes_vertical").unwrap(), -1);
        assert_eq!(projected_tail.integer("shape_drift").unwrap(), 31);
    }

    #[test]
    fn native_shape_drift_preserves_original_extents_across_fractional_motion_and_edits() {
        let extents = [20.2_f32, 39.51_f32];
        let mut expected_position = [100.5_f32, 200.25_f32];
        let velocity = [0.3_f32, -0.13_f32];
        let mut source = Engine::new(EngineConfig::testing()).unwrap();
        let mut shape = Obstacle::new(1, expected_position, [120.7, 239.76]);
        shape.drift = velocity;
        source.add_obstacle(shape).unwrap();
        let mut file = NativeRecordFile::decode(&source.export_native_sim().unwrap()).unwrap();
        let mut tail = NativeSimulationTail::decode(&file.tail).unwrap();
        for (name, value) in ["obstacle[0].width", "obstacle[0].height"]
            .into_iter()
            .zip(extents)
        {
            tail.set_value(name, NativeValue::Single(value.to_bits()))
                .unwrap();
        }
        file.tail = tail.encode().unwrap();
        let mut world = Engine::from_native_sim(&file.encode().unwrap()).unwrap();
        assert_ne!(world.obstacles[0].extents(), extents);

        for _ in 0..500 {
            world.move_obstacles();
            expected_position[0] += velocity[0];
            expected_position[1] += velocity[1];
        }
        let checkpoint = SaveFile::encode(&world).unwrap();
        let mut world = SaveFile::decode(&checkpoint).unwrap();
        for _ in 0..500 {
            world.move_obstacles();
            expected_position[0] += velocity[0];
            expected_position[1] += velocity[1];
        }
        assert_eq!(world.obstacles[0].minimum, expected_position);
        assert_eq!(
            world.obstacles[0].maximum,
            [
                expected_position[0] + extents[0],
                expected_position[1] + extents[1]
            ]
        );

        let mut edited = world.obstacles[0].clone();
        edited.drift = [0.0; 2];
        world.update_obstacle(edited).unwrap();
        let projected = NativeRecordFile::decode(&world.export_native_sim().unwrap()).unwrap();
        let projected_tail = NativeSimulationTail::decode(&projected.tail).unwrap();
        for (name, extent) in ["obstacle[0].width", "obstacle[0].height"]
            .into_iter()
            .zip(extents)
        {
            assert_eq!(
                projected_tail.value(name).unwrap(),
                &NativeValue::Single(extent.to_bits())
            );
        }

        let mut resized = world.obstacles[0].clone();
        resized.minimum = [10.0, 20.0];
        resized.maximum = [40.0, 70.0];
        let id = resized.id;
        world.update_obstacle(resized).unwrap();
        assert_eq!(world.obstacle_extents(&world.obstacles[0]), [30.0, 50.0]);
        world.remove_obstacle(id).unwrap();
        assert!(!world.native_obstacle_extents.contains_key(&id));
        world
            .add_obstacle(Obstacle::new(id, [20.0, 30.0], [32.0, 44.0]))
            .unwrap();
        assert_eq!(world.obstacle_extents(&world.obstacles[0]), [12.0, 14.0]);
    }

    #[test]
    fn native_origin_and_live_state_survive_modern_save_and_resume() {
        let mut original = Engine::from_native_sim(ORIGINAL).unwrap();
        let modern = SaveFile::encode(&original).unwrap();
        let mut resumed = SaveFile::decode(&modern).unwrap();
        assert_eq!(
            resumed.native_origin.as_ref().unwrap().encode().unwrap(),
            ORIGINAL
        );
        assert_eq!(modern, SaveFile::encode(&resumed).unwrap());
        original.tick().unwrap();
        resumed.tick().unwrap();
        assert_eq!(original.tick, 282);
        assert_eq!(
            SaveFile::encode(&original).unwrap(),
            SaveFile::encode(&resumed).unwrap()
        );
    }

    #[test]
    fn native_sim_load_applies_the_original_dynamic_sensitivity_fallback() {
        for (configured, expected) in [(0.0, 500.0), (37.5, 37.5)] {
            let mut live = Engine::from_native_sim(ORIGINAL).unwrap();
            live.config.dna_costs.dynamic_sensitivity = configured;

            let modern = SaveFile::encode(&live).unwrap();
            let resumed = SaveFile::decode(&modern).unwrap();
            assert_eq!(resumed.config.dna_costs.dynamic_sensitivity, configured);

            let native = live.export_native_sim().unwrap();
            let file = NativeRecordFile::decode(&native).unwrap();
            let tail = NativeSimulationTail::decode(&file.tail).unwrap();
            let costs = tail.bytes("costs").unwrap();
            assert_eq!(single(costs, 55 * 4), configured as f32);

            let imported = Engine::from_native_sim(&native).unwrap();
            assert_eq!(imported.config.dna_costs.dynamic_sensitivity, expected);
            assert_eq!(
                imported.native_origin.as_ref().unwrap().encode().unwrap(),
                native
            );
        }
    }

    #[test]
    fn native_runtime_rejects_nonfinite_stores_and_truncated_tails() {
        let mut bytes = ORIGINAL.to_vec();
        bytes[454..458].copy_from_slice(&f32::NAN.to_le_bytes());
        assert!(Engine::from_native_sim(&bytes).is_err());
        assert!(Engine::from_native_sim(&ORIGINAL[..ORIGINAL.len() - 1]).is_err());
    }
    #[test]
    fn native_disable_mutations_load_reproduces_the_original_boolean_guard() {
        // Get preserves the raw Integer-sized field before HDRoutines' CInt
        // range check. Only +1 survives. The genuine canonical -1 case below
        // is observed; malformed raw words are source-derived boundary tests.
        for (saved, enabled) in [
            (0, true),
            (-1, true),
            (1, false),
            (2, true),
            (-32768, true),
            (32767, true),
        ] {
            let mut file = NativeRecordFile::decode(MOVEMENT_START).unwrap();
            let mut tail = NativeSimulationTail::decode(&file.tail).unwrap();
            tail.set_value("disable_mutations", NativeValue::Word(saved))
                .unwrap();
            file.tail = tail.encode().unwrap();
            let input = file.encode().unwrap();
            let engine = Engine::from_native_sim(&input).unwrap();
            assert_eq!(
                engine.mutations_enabled, enabled,
                "saved raw Boolean {saved}"
            );
            assert_eq!(
                engine.native_origin.as_ref().unwrap().encode().unwrap(),
                input
            );
            let save = SaveFile::encode(&engine).unwrap();
            let resumed = SaveFile::decode(&save).unwrap();
            assert_eq!(resumed.mutations_enabled, enabled);
            assert_eq!(SaveFile::encode(&resumed).unwrap(), save);
            // Native re-export canonicalizes Boolean +1 to -1. That malformed
            // input is not a claim of original native-file round-trip parity.
        }
    }
}
