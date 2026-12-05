//! Native Nursery scorer shared by headless and live gameplay adapters.
use crate::{
    BackendKind, BackendPreference, CycleEvent, CyclePhase, CycleTrace, Engine, EngineConfig,
    LegacyDna, LocalModeStatus, NativeLightField, OrganismId, OrganismSnapshot, SaveFile, Snapshot,
};
use std::collections::{BTreeSet, HashMap};
type Outcome<T> = Result<T, Box<dyn std::error::Error>>;
mod checkpoint_sha256;

pub fn checkpoint_digest(bytes: &[u8]) -> String {
    checkpoint_sha256::hex(bytes)
}

pub fn load_attempt(
    bytes: &[u8],
    digest: &str,
    source: &str,
) -> Outcome<(Engine, NurseryObserver, usize)> {
    if !bytes.starts_with(b"DB3S\x04\x00") {
        return Err("expected the current DB3S v4 checkpoint, not a legacy .sim".into());
    }
    if !checkpoint_digest(bytes).eq_ignore_ascii_case(digest) {
        return Err("Nursery checkpoint SHA-256 mismatch".into());
    }
    let mut world = SaveFile::decode(bytes)?;
    let observer = NurseryObserver::admit(&world)?;
    let dna: LegacyDna = world.load_dna_source(source)?;
    let blocks = dna.blocks().len();
    if blocks > MAX_BLOCKS {
        return Err(format!(
            "DNA uses {blocks} native blocks; maximum is {MAX_BLOCKS} including the end cell"
        )
        .into());
    }
    world.replace_dna(observer.founder_id(), dna)?;
    Ok((world, observer, blocks))
}

pub const START_ENERGY: i32 = 4400;
pub const START_CHLOROPLASTS: i32 = 480;
pub const MAX_BLOCKS: usize = 59;
pub const MAX_TICKS: u64 = 240;
const MIN_EAST_TRAVEL: f32 = 20.0;
const MIN_SOLAR: u64 = 35;
const FAMILY_SIZE: usize = 3;
pub const FAMILY_CYCLES: u64 = 12;
pub(crate) const CULTURE_POPULATION: usize = 4;
pub(crate) const CULTURE_DEADLINE: u64 = 480;
pub(crate) const BLACKOUT_CYCLES: u64 = 240;
pub(crate) const RECOVERY_DEADLINE: u64 = 480;
pub(crate) const RECOVERY_RESERVE: u64 = 1_200;
pub(crate) const BLACKOUT_UPKEEP: i32 = 2;
pub const WIDTH: f32 = 3000.0;
pub const HEIGHT: f32 = 2000.0;
pub const FOUNDER_NAME: &str = "Nursery founder.txt";

pub fn spans(field: NativeLightField) -> impl Iterator<Item = [f64; 2]> {
    std::iter::once(field.primary).chain(field.overflow)
}

pub fn in_light(field: NativeLightField, x: f32) -> bool {
    let x = f64::from(x);
    spans(field).any(|[left, right]| left < right && left <= x && x <= right)
}

pub fn geometry_changed(before: NativeLightField, after: NativeLightField) -> bool {
    before.primary != after.primary || before.overflow != after.overflow
}

fn alive(bot: &OrganismSnapshot) -> bool {
    bot.flags.exists && !bot.flags.hidden && !bot.flags.dead && !bot.flags.corpse && bot.energy > 0
}

fn admit(world: &Engine) -> Outcome<(u64, &OrganismSnapshot)> {
    let settings = world.configuration_view()?;
    let c: EngineConfig = serde_json::from_value(settings["config"].clone())?;
    let s = world.snapshot();
    let [founder] = s.organisms.as_slice() else {
        return Err("Nursery starts with exactly one native founder".into());
    };
    let light = s.native_light_field.ok_or("missing native light")?;
    if s.tick != 0
        || s.native_cycle != Some(-1)
        || s.native_f1_enabled
        || s.ordinary_restart_on_extinction
        || s.ordinary_restart_pending
        || !matches!(world.backend(), BackendKind::Cpu)
        || c.backend != BackendPreference::Cpu
        || c.brownian_motion != 0.0
        || c.axis_topology() != [false; 2]
        || c.gravity != [0.0; 2]
        || c.organism_capacity != 16
        || s.world_size != [WIDTH, HEIGHT]
        || !c.vegetation.weather_enabled
        || c.vegetation.day_night_enabled
        || c.vegetation.minimum_chloroplast_equivalents != 0
        || c.vegetation.repopulation_amount != 0
        || c.vegetation.tides != 0
        || c.vegetation.pond_mode
        || c.vegetable_energy_per_tick != 0
        || c.vegetation.max_energy_per_tick != 500
        || c.vegetation.feeding_to_body != 0.0
        || s.local_mode.status != LocalModeStatus::Idle
        || s.local_mode.config.is_some()
        || s.native_sun_on != Some(true)
        || s.ties_enabled
        || s.mutations_enabled
        || s.player_bot.enabled
        || !s.obstacles.is_empty()
        || !s.teleporters.is_empty()
        || !s.file_teleporters.is_empty()
        || !s.shots.is_empty()
        || !s.ties.is_empty()
        || s.stats.births != 0
        || s.stats.reseeds != 0
        || s.stats.shots_fired != 0
        || s.stats.plant_energy_generated != 0
        || s.stats.intentional_movement_events != 0
        || s.species
            .iter()
            .any(|row| row.reseed || row.minimum_population != 0)
        || !alive(founder)
        || !founder.vegetable
        || !founder.flags.can_move
        || !founder.flags.can_execute_dna
        || !founder.flags.can_reproduce
        || founder.flags.can_receive_viruses
        || founder.unique_id == 0
        || founder.parent_absolute_id != 0
        || founder.age != 0
        || founder.founder_name != FOUNDER_NAME
        || founder.energy != START_ENERGY
        || founder.chloroplasts != START_CHLOROPLASTS
        || founder.velocity != [0.0; 2]
        || in_light(light, founder.position[0])
    {
        return Err("checkpoint is not the native Nursery start".into());
    }
    Ok((c.seed, founder))
}

#[derive(Clone, Debug, Default, serde::Serialize)]
pub struct Objectives {
    native_light_shifted: bool,
    light_entry_tick: Option<u64>,
    pre_birth_solar_energy: u64,
    first_natural_birth_tick: Option<u64>,
    peak_family_alive: usize,
    sustained_cycles: u64,
}

fn identities(s: &Snapshot) -> HashMap<OrganismId, u64> {
    s.organisms
        .iter()
        .map(|bot| (bot.id, bot.unique_id))
        .collect()
}

fn pre_birth_solar(delta: u64) -> u64 {
    // Native stats also includes HandleWaste's one feedveg2 top-off per actor/tick.
    // In the one-founder phase, even 32,000 chloroplasts pays at most 0.5E
    // from waste plus rounding. Subtract a full unit; publish a lower bound.
    delta.saturating_sub(1)
}

#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum NurseryVerdict {
    Won,
    Lost(&'static str),
}

#[derive(Clone, Copy, Debug, PartialEq, Eq, serde::Serialize)]
#[serde(rename_all = "snake_case")]
pub(crate) enum CulturePhase {
    Establish,
    ReadyForBlackout,
    Blackout,
    ReadyForRecovery,
    Recovery,
}

#[derive(Clone, Debug, serde::Serialize)]
pub(crate) struct NurseryCulture {
    pub(crate) phase: CulturePhase,
    pub(crate) phase_ticks: u64,
    pub(crate) living: usize,
    pub(crate) reserve_recovered: u64,
    pub(crate) reserve_energy: u64,
    pub(crate) baseline_metabolism: i32,
    pub(crate) new_births: usize,
}

impl NurseryCulture {
    pub(crate) fn waiting(&self) -> bool {
        matches!(
            self.phase,
            CulturePhase::ReadyForBlackout | CulturePhase::ReadyForRecovery
        )
    }
}

/// Admission must use the independently digest-verified native checkpoint.
/// This read-only observer accepts only immediately consecutive committed ticks.
/// It is external to World, so inactive worlds and checkpoint encoding do not change.
#[derive(Clone)]
pub struct NurseryObserver {
    seed: u64,
    founder_id: OrganismId,
    founder_absolute: u64,
    start_x: f32,
    initial_band: NativeLightField,
    last_plant_energy: u64,
    movement_at_start: u64,
    family: BTreeSet<u64>,
    o: Objectives,
    pre_ids: HashMap<OrganismId, u64>,
    current_streak: u64,
    first_pre_birth_sunlit_tick: Option<u64>,
    max_pre_birth_east_travel: f32,
    last_tick: u64,
    verdict: Option<NurseryVerdict>,
    culture: Option<NurseryCulture>,
}

impl NurseryObserver {
    pub fn admit(world: &Engine) -> Outcome<Self> {
        let (seed, founder) = admit(world)?;
        let s = world.snapshot();
        let initial_band = s.native_light_field.ok_or("native light lost")?;
        Ok(Self {
            seed,
            founder_id: founder.id,
            founder_absolute: founder.unique_id,
            start_x: founder.position[0],
            initial_band,
            last_plant_energy: s.stats.plant_energy_generated,
            movement_at_start: s.stats.intentional_movement_events,
            family: BTreeSet::from([founder.unique_id]),
            o: Objectives {
                peak_family_alive: 1,
                ..Default::default()
            },
            pre_ids: identities(s),
            current_streak: 0,
            first_pre_birth_sunlit_tick: None,
            max_pre_birth_east_travel: 0.0,
            last_tick: 0,
            verdict: None,
            culture: None,
        })
    }

    pub fn seed(&self) -> u64 {
        self.seed
    }
    pub fn founder_id(&self) -> OrganismId {
        self.founder_id
    }
    pub fn objectives(&self) -> &Objectives {
        &self.o
    }
    pub fn first_pre_birth_sunlit_tick(&self) -> Option<u64> {
        self.first_pre_birth_sunlit_tick
    }
    pub fn max_pre_birth_east_travel(&self) -> f32 {
        self.max_pre_birth_east_travel
    }
    pub fn current_family_streak(&self) -> u64 {
        self.current_streak
    }
    pub fn completed_ticks(&self) -> u64 {
        self.last_tick
    }
    pub fn verdict(&self) -> Option<NurseryVerdict> {
        self.verdict
    }

    pub(crate) fn enable_culture(&mut self, baseline_metabolism: i32) {
        self.culture = Some(NurseryCulture {
            phase: CulturePhase::Establish,
            phase_ticks: 0,
            living: 1,
            reserve_recovered: 0,
            reserve_energy: 0,
            baseline_metabolism,
            new_births: 0,
        });
    }

    pub(crate) fn culture(&self) -> Option<&NurseryCulture> {
        self.culture.as_ref()
    }

    pub(crate) fn continue_culture(&mut self) -> Option<CulturePhase> {
        let culture = self.culture.as_mut()?;
        if self.verdict.is_some() {
            return None;
        }
        culture.phase = match culture.phase {
            CulturePhase::ReadyForBlackout => CulturePhase::Blackout,
            CulturePhase::ReadyForRecovery => CulturePhase::Recovery,
            _ => return None,
        };
        culture.phase_ticks = 0;
        Some(culture.phase)
    }

    pub fn observe(&mut self, s: &Snapshot, trace: &CycleTrace) -> Outcome<Option<NurseryVerdict>> {
        if self.verdict.is_some() || self.culture.as_ref().is_some_and(NurseryCulture::waiting) {
            return Err("Nursery attempt already ended".into());
        }
        let next_tick = self.last_tick + 1;
        let mut decision = self.observe_tick(s, trace, next_tick)?;
        self.last_tick = next_tick;
        if decision.is_none() && self.culture.is_none() && next_tick == MAX_TICKS {
            decision = Some(NurseryVerdict::Lost(if self.o.light_entry_tick.is_none() {
                "did_not_swim_into_moving_light"
            } else if self.o.pre_birth_solar_energy < MIN_SOLAR {
                "not_enough_measured_solar"
            } else if self.o.first_natural_birth_tick.is_none() {
                "no_natural_birth"
            } else {
                "family_did_not_hold_population"
            }));
        }
        self.verdict = decision;
        Ok(decision)
    }

    fn observe_tick(
        &mut self,
        s: &Snapshot,
        trace: &CycleTrace,
        next_tick: u64,
    ) -> Outcome<Option<NurseryVerdict>> {
        if s.tick != next_tick
            || trace.tick != s.tick
            || s.native_cycle.is_none()
            || s.stats.reseeds != 0
            || s.ordinary_restart_count != 0
        {
            return Err("native tick stopped, restarted or reseeded".into());
        }
        if s.stats.shots_fired != 0
            || !s.shots.is_empty()
            || trace.events.iter().any(|e| {
                matches!(e, CycleEvent::Effect { phase: CyclePhase::Tie, kind, .. }
                if kind.starts_with("tie_resource_") || kind.starts_with("tie_share_"))
            })
        {
            return Ok(Some(NurseryVerdict::Lost(
                "shots_or_tie_feeding_not_allowed",
            )));
        }
        // Trace order is intentional: natural births commit before the Sunlight phase.
        // Ignore unrelated births and insist on real lineage from both cut identities.
        let mut births_this_tick = 0;
        for e in &trace.events {
            let CycleEvent::Effect {
                phase: CyclePhase::CommitBirthsDeaths,
                source: Some(parent),
                target,
                kind,
                ..
            } = e
            else {
                continue;
            };
            if kind != "birth_resources_transferred" {
                continue;
            }
            let Some(&parent_absolute) = self.pre_ids.get(parent) else {
                continue;
            };
            if !self.family.contains(&parent_absolute) {
                continue;
            }
            let Some(child) = s.organisms.iter().find(|b| {
                b.id == *target && b.unique_id != 0 && b.parent_absolute_id == parent_absolute
            }) else {
                continue;
            };
            births_this_tick += usize::from(self.family.insert(child.unique_id));
            if self.o.first_natural_birth_tick.is_none() {
                self.o.first_natural_birth_tick = Some(next_tick);
                if self.o.pre_birth_solar_energy < MIN_SOLAR {
                    return Ok(Some(NurseryVerdict::Lost(
                        "natural_birth_before_enough_measured_solar",
                    )));
                }
            }
        }
        if self.o.first_natural_birth_tick.is_none() {
            if let Some(f) = s.organisms.iter().find(|b| {
                b.id == self.founder_id && b.unique_id == self.founder_absolute && alive(b)
            }) {
                let band = s.native_light_field.ok_or("native light lost")?;
                self.o.native_light_shifted |= geometry_changed(self.initial_band, band);
                let displacement = f.position[0] - self.start_x;
                self.max_pre_birth_east_travel = self.max_pre_birth_east_travel.max(displacement);
                let directly_lit = s.native_sun_on == Some(true) && in_light(band, f.position[0]);
                if directly_lit {
                    self.first_pre_birth_sunlit_tick.get_or_insert(next_tick);
                }
                let qualified_entry = self.o.native_light_shifted
                    && f.chloroplasts > 0
                    && displacement >= MIN_EAST_TRAVEL
                    && directly_lit
                    && s.stats.intentional_movement_events > self.movement_at_start;
                if qualified_entry {
                    self.o.light_entry_tick.get_or_insert(next_tick);
                    if s.organisms.iter().filter(|b| alive(b)).count() == 1 {
                        let delta = s
                            .stats
                            .plant_energy_generated
                            .saturating_sub(self.last_plant_energy);
                        self.o.pre_birth_solar_energy = self
                            .o
                            .pre_birth_solar_energy
                            .saturating_add(pre_birth_solar(delta));
                    }
                }
            }
        }
        self.last_plant_energy = s.stats.plant_energy_generated;
        let family = s
            .organisms
            .iter()
            .filter(|b| alive(b) && self.family.contains(&b.unique_id));
        let count = family.clone().count();
        self.o.peak_family_alive = self.o.peak_family_alive.max(count);
        self.current_streak = if count >= FAMILY_SIZE {
            self.current_streak + 1
        } else {
            0
        };
        self.o.sustained_cycles = self.o.sustained_cycles.max(self.current_streak);
        if count == 0 {
            return Ok(Some(NurseryVerdict::Lost("family_died_out")));
        }
        self.pre_ids = identities(s);
        if let Some(culture) = &mut self.culture {
            culture.phase_ticks += 1;
            culture.living = count;
            let reserve: u64 = family.map(|bot| bot.energy as u64).sum();
            match culture.phase {
                CulturePhase::Establish => {
                    if count >= CULTURE_POPULATION {
                        culture.phase = CulturePhase::ReadyForBlackout;
                    } else if culture.phase_ticks == CULTURE_DEADLINE {
                        return Ok(Some(NurseryVerdict::Lost("colony_too_small_for_blackout")));
                    }
                }
                CulturePhase::Blackout => {
                    if s.native_sun_on != Some(false) {
                        return Err("Nursery blackout ended outside the experiment".into());
                    }
                    if count < 3 {
                        return Ok(Some(NurseryVerdict::Lost("colony_lost_during_blackout")));
                    }
                    if culture.phase_ticks == BLACKOUT_CYCLES {
                        culture.phase = CulturePhase::ReadyForRecovery;
                        culture.reserve_energy = reserve;
                    }
                }
                CulturePhase::Recovery => {
                    if s.native_sun_on != Some(true) {
                        return Err("Nursery recovery requires restored sunlight".into());
                    }
                    culture.reserve_recovered = reserve.saturating_sub(culture.reserve_energy);
                    culture.new_births += births_this_tick;
                    if count >= CULTURE_POPULATION && culture.reserve_recovered >= RECOVERY_RESERVE
                    {
                        return Ok(Some(NurseryVerdict::Won));
                    }
                    if culture.phase_ticks == RECOVERY_DEADLINE {
                        return Ok(Some(NurseryVerdict::Lost("colony_did_not_recover")));
                    }
                }
                CulturePhase::ReadyForBlackout | CulturePhase::ReadyForRecovery => {
                    return Err("Nursery experiment is awaiting the player".into());
                }
            }
            Ok(None)
        } else {
            Ok((self.current_streak >= FAMILY_CYCLES).then_some(NurseryVerdict::Won))
        }
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn overflow_and_band_geometry_are_not_occupancy() {
        let dark = NativeLightField {
            primary: [190.0, 250.0],
            overflow: Some([0.0, 20.0]),
            occupied_fraction: 0.1,
        };
        assert!(!in_light(dark, 150.0));
        assert!(in_light(dark, 3.0));
        assert!(in_light(dark, 200.0));
        assert!(!geometry_changed(
            dark,
            NativeLightField {
                occupied_fraction: 0.5,
                ..dark
            }
        ));
        assert!(geometry_changed(
            dark,
            NativeLightField {
                primary: [191.0, 251.0],
                ..dark
            }
        ));
    }

    #[test]
    fn waste_only_counter_does_not_award_solar() {
        assert_eq!([0, 1, 2, 40].map(pre_birth_solar), [0, 0, 1, 39]);
    }
}
