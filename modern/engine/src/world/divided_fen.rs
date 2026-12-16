use super::*;
use crate::nursery::{CulturePhase, NurseryObserver, NurseryVerdict};
use crate::{CycleEvent, CycleTrace, SaveFile};
use serde_json::{Value, json};
use std::{collections::BTreeSet, sync::Arc};

const FEN_WIDTH: f32 = 6_000.0;
const FEN_HEIGHT: f32 = 3_000.0;
const WEST_EDGE: f32 = 2_060.0;
const EAST_EDGE: f32 = 4_950.0;
const STATION: f32 = 3_550.0;
const FIELD_LIMIT: u64 = 15_000;
const CRATE_ENERGY: u64 = 3_000;
const COLLECTOR_CAPACITY: u64 = 900;
const SIPHON_RATE: u64 = 6;
const EXPORTS_PER_BANK: u8 = 2;
const MIN_CELL_RESERVE: i32 = 240;
const CULTURE_DOSE: f32 = 720.0;
const CULTURE_COST: u64 = 600;
const TREATMENTS_PER_BANK: u8 = 4;

#[derive(Clone, Copy, Debug, Deserialize, PartialEq, Eq)]
#[serde(rename_all = "snake_case")]
pub(crate) enum FenBank {
    West,
    East,
}

impl FenBank {
    fn index(self) -> usize {
        usize::from(self == Self::East)
    }

    fn contains(self, position: [f32; 2]) -> bool {
        match self {
            Self::West => position[0] < WEST_EDGE,
            Self::East => position[0] >= EAST_EDGE,
        }
    }
}

#[derive(Clone, Copy, Debug, Deserialize, PartialEq, Eq)]
#[serde(rename_all = "snake_case")]
pub(crate) enum FenRoute {
    North,
    South,
}

impl FenRoute {
    fn entry(self) -> [f32; 2] {
        match self {
            Self::North => [2_450.0, 470.0],
            Self::South => [2_220.0, 2_500.0],
        }
    }

    fn speed(self) -> f32 {
        match self {
            Self::North => 3.1,
            Self::South => 3.35,
        }
    }
}

#[derive(Debug, Deserialize)]
#[serde(tag = "kind", rename_all = "snake_case")]
pub(crate) enum FenAction {
    Launch { donor: OrganismId, route: FenRoute },
    TrimBearing,
    Refuel,
    LeaveStation,
    OpenMarsh,
    RouteLamp { bank: FenBank },
    Treat { bank: FenBank },
    Export { bank: FenBank },
    Retry,
}

#[derive(Clone, Copy, Debug, PartialEq, Eq, serde::Serialize)]
#[serde(rename_all = "snake_case")]
enum FieldPhase {
    Crossing,
    Station,
    FinalReach,
    Arrival,
    Cultivate,
}

#[derive(Clone, Debug, Default, serde::Serialize)]
struct BankStatus {
    living: usize,
    reserve: u64,
    available: u64,
    charge: u64,
    packed: u64,
    crates: u8,
    pigment: i32,
    treatments: u8,
}

impl BankStatus {
    fn charge_limit(&self) -> u64 {
        if self.crates >= EXPORTS_PER_BANK {
            0
        } else {
            (CRATE_ENERGY - self.packed).min(COLLECTOR_CAPACITY)
        }
    }
}

#[derive(Clone)]
struct FieldRun {
    migrant: OrganismId,
    east_line: BTreeSet<u64>,
    birth_in_marsh: bool,
    phase: FieldPhase,
    lamp: FenBank,
    banks: [BankStatus; 2],
    start_tick: u64,
    last_tick: u64,
    migrant_pos: [f32; 2],
    migrant_energy: i32,
    trims: u8,
    route: FenRoute,
    refuel_used: bool,
    reason: Option<&'static str>,
}

struct FieldCheckpoint {
    bytes: Vec<u8>,
    field: FieldRun,
}

#[derive(Clone)]
pub(super) struct DividedFen {
    nursery: NurseryObserver,
    field: Option<FieldRun>,
    checkpoint: Option<Arc<FieldCheckpoint>>,
}

fn eligible(bot: &OrganismSnapshot) -> bool {
    bot.flags.exists && !bot.flags.hidden && !bot.flags.dead && !bot.flags.corpse && bot.energy > 0
}

fn reject(message: &str) -> EngineError {
    EngineError::Invariant(message.to_owned())
}

impl DividedFen {
    pub(super) fn new(mut nursery: NurseryObserver, metabolism: i32) -> Self {
        nursery.enable_culture(metabolism);
        Self {
            nursery,
            field: None,
            checkpoint: None,
        }
    }

    pub(super) fn starter(&self) -> OrganismId {
        self.field
            .as_ref()
            .map_or(self.nursery.founder_id(), |field| field.migrant)
    }

    pub(super) fn paused(&self) -> bool {
        if let Some(field) = &self.field {
            field.reason.is_some()
                || field.won()
                || matches!(field.phase, FieldPhase::Station | FieldPhase::Arrival)
        } else {
            self.nursery.verdict().is_some() || self.nursery.culture().is_some_and(|s| s.waiting())
        }
    }

    pub(super) fn finished(&self) -> bool {
        self.field
            .as_ref()
            .is_some_and(|f| f.won() || f.reason.is_some())
            || self.field.is_none() && self.nursery.verdict().is_some()
    }

    pub(super) fn advance(
        &mut self,
        snap: &Snapshot,
        trace: &CycleTrace,
        sunlight: u64,
    ) -> Result<(), String> {
        let Some(field) = &mut self.field else {
            return self
                .nursery
                .observe(snap, trace)
                .map(|_| ())
                .map_err(|e| e.to_string());
        };
        if snap.tick != field.last_tick + 1
            || trace.tick != snap.tick
            || snap.native_cycle.is_none()
        {
            return Err("Fen scoring requires the next committed native tick".into());
        }
        field.last_tick = snap.tick;
        let migrant = snap
            .organisms
            .iter()
            .find(|b| b.id == field.migrant && eligible(b));
        if let Some(bot) = migrant {
            field.migrant_pos = bot.position;
            field.migrant_energy = bot.energy;
        } else if !matches!(field.phase, FieldPhase::Cultivate) {
            field.reason = Some("The emigrant ran out of energy before reaching the marsh.");
            return Ok(());
        }
        match field.phase {
            FieldPhase::Crossing if field.migrant_pos[0] >= STATION => {
                field.phase = FieldPhase::Station
            }
            FieldPhase::FinalReach if field.migrant_pos[0] >= EAST_EDGE => {
                field.phase = FieldPhase::Arrival
            }
            FieldPhase::Cultivate => {
                // Roots only enter this set at launch. All further entries need a
                // native birth transaction and a parent already in the migrant's line.
                for event in &trace.events {
                    let CycleEvent::Effect {
                        phase: CyclePhase::CommitBirthsDeaths,
                        target,
                        kind,
                        ..
                    } = event
                    else {
                        continue;
                    };
                    if kind != "birth_resources_transferred" {
                        continue;
                    }
                    if let Some(child) = snap.organisms.iter().find(|b| b.id == *target)
                        && field.east_line.contains(&child.parent_absolute_id)
                    {
                        field.east_line.insert(child.unique_id);
                        field.birth_in_marsh |= FenBank::East.contains(child.position);
                    }
                }
                let bank = &mut field.banks[field.lamp.index()];
                bank.charge = (bank.charge + sunlight.min(SIPHON_RATE)).min(bank.charge_limit());
            }
            _ => {}
        }
        field.measure(snap);
        if field.banks[0].living < 3 {
            field.reason = Some("Fewer than three relatives survived in the source colony.");
        } else if field.phase == FieldPhase::Cultivate && field.banks[1].living == 0 {
            field.reason = Some("The receiving colony died out.");
        } else if field.last_tick - field.start_tick >= FIELD_LIMIT {
            field.reason = Some("The expedition ran past the field reservation.");
        }
        Ok(())
    }

    pub(super) fn apply(
        &mut self,
        world: &mut Engine,
        action: &FenAction,
    ) -> Result<(), EngineError> {
        if matches!(action, FenAction::Retry) {
            let saved = self
                .checkpoint
                .as_ref()
                .ok_or_else(|| reject("No field checkpoint is available."))?;
            if !self.field.as_ref().is_some_and(|f| f.reason.is_some()) {
                return Err(reject("A checkpoint retry requires a failed expedition."));
            }
            *world = SaveFile::decode(&saved.bytes)?;
            self.field = Some(saved.field.clone());
            return Ok(());
        }
        if let FenAction::Launch { donor, route } = *action {
            return self.launch(world, donor, route);
        }
        let field = self
            .field
            .as_mut()
            .ok_or_else(|| reject("Raise the source colony before operating the fen."))?;
        if field.reason.is_some() || field.won() {
            return Err(reject("This expedition is finished."));
        }
        match *action {
            FenAction::TrimBearing
                if matches!(field.phase, FieldPhase::Crossing | FieldPhase::FinalReach)
                    && field.trims > 0 =>
            {
                let energy = field.migrant_energy - 40;
                world.set_organism_energy(field.migrant, energy)?;
                world.set_organism_aim(field.migrant, 0)?;
                field.migrant_energy = energy;
                field.trims -= 1;
            }
            FenAction::LeaveStation if field.phase == FieldPhase::Station => {
                world.set_organism_aim(field.migrant, 0)?;
                field.phase = FieldPhase::FinalReach;
                self.save_checkpoint(world)?;
            }
            FenAction::Refuel
                if field.phase == FieldPhase::Station
                    && field.route == FenRoute::South
                    && !field.refuel_used =>
            {
                let supplier = field
                    .residents(world.snapshot(), FenBank::West)
                    .max_by_key(|b| b.energy)
                    .ok_or_else(|| reject("There is no source reserve to draw from."))?;
                let (id, energy) = (supplier.id, supplier.energy);
                let amount = (energy - 1_500).clamp(0, 900);
                if amount == 0 {
                    return Err(reject(
                        "Refuelling would drain the source below its reserve.",
                    ));
                }
                world.set_organism_energy(id, energy - amount)?;
                world.set_organism_energy(field.migrant, field.migrant_energy + amount)?;
                field.migrant_energy += amount;
                field.refuel_used = true;
                field.measure(world.snapshot());
            }
            FenAction::OpenMarsh if field.phase == FieldPhase::Arrival => {
                world.add_obstacle(Obstacle::new(904, [4_840.0, 0.0], [4_900.0, FEN_HEIGHT]))?;
                field.phase = FieldPhase::Cultivate;
                world.config.metabolism_cost = 1;
                world.config.vegetation.max_energy_per_tick = 3_200;
                field.treat(world, FenBank::West)?;
                field.treat(world, FenBank::East)?;
                field.lamp = FenBank::East;
                set_lamp(world, field.lamp);
                self.save_checkpoint(world)?;
            }
            FenAction::RouteLamp { bank } if field.phase == FieldPhase::Cultivate => {
                field.lamp = bank;
                set_lamp(world, bank);
            }
            FenAction::Treat { bank }
                if field.phase == FieldPhase::Cultivate && field.lamp == bank =>
            {
                field.treat(world, bank)?;
            }
            FenAction::Export { bank } if field.phase == FieldPhase::Cultivate => {
                field.export(world, bank)?;
                self.save_checkpoint(world)?;
            }
            _ => return Err(reject("That action is unavailable at this stage.")),
        }
        Ok(())
    }

    fn launch(
        &mut self,
        world: &mut Engine,
        donor: OrganismId,
        route: FenRoute,
    ) -> Result<(), EngineError> {
        if self.field.is_some()
            || !self
                .nursery
                .culture()
                .is_some_and(|c| c.phase == CulturePhase::ReadyForBlackout)
        {
            return Err(reject(
                "Raise four living relatives before exporting a daughter.",
            ));
        }
        let mut cultures: Vec<_> = world
            .snapshot()
            .organisms
            .iter()
            .filter(|b| eligible(b))
            .cloned()
            .collect();
        let chosen = cultures
            .iter()
            .find(|b| b.id == donor && b.parent_absolute_id != 0)
            .ok_or_else(|| reject("Select one of the founder’s living descendants in the pond."))?;
        let root = chosen.unique_id;
        let reserve = chosen.energy;
        let supplier = cultures
            .iter()
            .filter(|b| b.id != donor)
            .max_by_key(|b| b.energy)
            .ok_or_else(|| reject("No source cell can fund the crossing."))?;
        let transfer = (supplier.energy - 1_500).clamp(0, 2_200);
        if reserve + transfer < 1_600 {
            return Err(reject(
                "That daughter and the source together have too little crossing reserve.",
            ));
        }
        world.set_organism_energy(supplier.id, supplier.energy - transfer)?;
        world.set_organism_energy(donor, reserve + transfer)?;
        world.config.world_width = FEN_WIDTH;
        world.config.world_height = FEN_HEIGHT;
        world.config.physics.max_velocity = route.speed();
        world.config.vegetation.weather_enabled = false;
        world.config.vegetation.sun_on_random = false;
        world.config.vegetation.max_energy_per_tick = 1_600;
        world.config.metabolism_cost = 1;
        // The transfer kit separates the physical nursery birth tethers.
        // Moving a still-tethered daughter would otherwise drag the source
        // colony along with her.
        world.ties.clear();
        world.rebuild_native_tie_index();
        for (index, bot) in cultures.drain(..).filter(|b| b.id != donor).enumerate() {
            let lane = index as f32;
            world.move_organism(bot.id, [750.0 + lane * 160.0, 1_050.0 + lane * 110.0])?;
        }
        world.add_obstacle(Obstacle::new(901, [2_020.0, 0.0], [2_070.0, FEN_HEIGHT]))?;
        world.add_obstacle(Obstacle::new(902, [2_400.0, 1_030.0], [4_650.0, 2_030.0]))?;
        world.add_obstacle(Obstacle::new(903, [3_360.0, 0.0], [3_490.0, 260.0]))?;
        world.move_organism(donor, route.entry())?;
        world.set_organism_aim(donor, 0)?;
        set_lamp(world, FenBank::West);
        let tick = world.snapshot().tick;
        let mut field = FieldRun {
            migrant: donor,
            east_line: BTreeSet::from([root]),
            birth_in_marsh: false,
            phase: FieldPhase::Crossing,
            lamp: FenBank::West,
            banks: Default::default(),
            start_tick: tick,
            last_tick: tick,
            migrant_pos: route.entry(),
            migrant_energy: reserve + transfer,
            trims: 8,
            route,
            refuel_used: false,
            reason: None,
        };
        field.measure(world.snapshot());
        self.field = Some(field);
        self.save_checkpoint(world)
    }

    fn save_checkpoint(&mut self, world: &Engine) -> Result<(), EngineError> {
        if let Some(field) = &self.field {
            self.checkpoint = Some(Arc::new(FieldCheckpoint {
                bytes: SaveFile::encode(world)?,
                field: field.clone(),
            }));
        }
        Ok(())
    }

    pub(super) fn progress(&self) -> Value {
        let Some(field) = &self.field else {
            let (status, reason) = match self.nursery.verdict() {
                Some(NurseryVerdict::Lost(reason)) => ("lost", Some(reason)),
                _ if self.paused() => ("intermission", None),
                _ => ("running", None),
            };
            return json!({
                "scenario": "divided_fen", "status": status, "reason": reason,
                "completed_ticks": self.nursery.completed_ticks(), "objectives": self.nursery.objectives(),
                "fen": {
                    "phase": if self.paused() && reason.is_none() { "launch" } else { "source" },
                    "west_living": self.nursery.culture().map_or(1, |c| c.living),
                },
            });
        };
        let status = if field.won() {
            "won"
        } else if field.reason.is_some() {
            "lost"
        } else if self.paused() {
            "intermission"
        } else {
            "running"
        };
        json!({
            "scenario": "divided_fen", "status": status, "reason": field.reason, "completed_ticks": field.last_tick,
            "fen": {
                "migrant_slot": field.migrant.slot(), "migrant_generation": field.migrant.generation(),
                "west_edge": WEST_EDGE, "station_x": STATION, "east_edge": EAST_EDGE,
                "route": if field.route == FenRoute::South { "south" } else { "north" },
                "phase": field.phase, "west_living": field.banks[0].living, "east_living": field.banks[1].living,
                "west_reserve": field.banks[0].reserve, "east_reserve": field.banks[1].reserve,
                "west_available": field.banks[0].available, "east_available": field.banks[1].available,
                "west_charge": field.banks[0].charge, "east_charge": field.banks[1].charge, "crate_energy": CRATE_ENERGY,
                "west_packed": field.banks[0].packed, "east_packed": field.banks[1].packed,
                "west_draw_size": field.banks[0].charge_limit(), "east_draw_size": field.banks[1].charge_limit(),
                "west_crates": field.banks[0].crates, "east_crates": field.banks[1].crates,
                "west_pigment": field.banks[0].pigment, "east_pigment": field.banks[1].pigment,
                "west_treatments": field.banks[0].treatments, "east_treatments": field.banks[1].treatments,
                "treatment_limit": TREATMENTS_PER_BANK, "treatment_cost": CULTURE_COST,
                "crates_per_bank": EXPORTS_PER_BANK, "migrant_energy": field.migrant_energy, "trims": field.trims,
                "distance": ((if field.phase == FieldPhase::Crossing { STATION } else { EAST_EDGE }) - field.migrant_pos[0]).max(0.0),
                "lamp_east": field.lamp == FenBank::East, "local_birth": field.birth_in_marsh,
                "retry_available": field.reason.is_some(),
                "refuel_available": field.phase == FieldPhase::Station && field.route == FenRoute::South && !field.refuel_used,
            }
        })
    }
}

fn available_energy(energy: i32) -> i32 {
    (energy - MIN_CELL_RESERVE).max(0)
}

impl FieldRun {
    // A final west shipment can precede the recovery of the eastern pair.
    // Re-evaluate the goal from the current census even when no draws remain.
    fn won(&self) -> bool {
        self.reason.is_none()
            && self.banks.iter().all(|s| s.crates == EXPORTS_PER_BANK)
            && self.banks[0].living >= 3
            && self.banks[1].living >= 2
            && self.birth_in_marsh
    }

    fn residents<'a>(
        &'a self,
        snap: &'a Snapshot,
        bank: FenBank,
    ) -> impl Iterator<Item = &'a OrganismSnapshot> {
        snap.organisms.iter().filter(move |b| {
            eligible(b)
                && bank.contains(b.position)
                && self.east_line.contains(&b.unique_id) == (bank == FenBank::East)
        })
    }

    fn measure(&mut self, snap: &Snapshot) {
        for bank in [FenBank::West, FenBank::East] {
            let index = bank.index();
            let mut living = 0;
            let mut reserve = 0;
            let mut available = 0;
            let mut pigment = 0;
            for cell in self.residents(snap, bank) {
                living += 1;
                reserve += cell.energy as u64;
                available += available_energy(cell.energy) as u64;
                pigment = pigment.max(cell.chloroplasts);
            }
            let census = &mut self.banks[index];
            census.living = living;
            census.reserve = reserve;
            census.available = available;
            census.pigment = pigment;
        }
    }

    fn treat(&mut self, world: &mut Engine, bank: FenBank) -> Result<(), EngineError> {
        let index = bank.index();
        if self.banks[index].treatments >= TREATMENTS_PER_BANK {
            return Err(reject("This bank has used its culture cartridges."));
        }
        let residents: Vec<_> = self
            .residents(world.snapshot(), bank)
            .map(|bot| bot.id)
            .collect();
        self.withdraw(world, bank, CULTURE_COST)?;
        let fixed_radii = world.config.fixed_bot_radii;
        for id in residents {
            let bot = world.slots.get_mut(id)?;
            bot.materials.chloroplasts = bot.materials.chloroplasts.max(CULTURE_DOSE);
            bot.materials.radius = crate::physics::native_organism_radius(
                bot.materials.body,
                bot.materials.chloroplasts,
                fixed_radii,
            );
            bot.materials
                .publish_for_profile(&mut bot.program.memory, true);
        }
        self.banks[index].treatments += 1;
        world.publish_snapshot();
        self.measure(world.snapshot());
        Ok(())
    }

    fn export(&mut self, world: &mut Engine, bank: FenBank) -> Result<(), EngineError> {
        let current = &self.banks[bank.index()];
        let draw = current.charge_limit();
        if draw == 0 || current.charge < draw {
            return Err(reject("This bank has no completed draw ready."));
        }
        if bank == FenBank::East && (!self.birth_in_marsh || current.living < 2) {
            return Err(reject(
                "Raise a locally born daughter in the marsh before collecting its reserve.",
            ));
        }
        self.withdraw(world, bank, draw)?;
        let shipped = &mut self.banks[bank.index()];
        shipped.packed += draw;
        if shipped.packed == CRATE_ENERGY {
            shipped.crates += 1;
            shipped.packed = 0;
        }
        shipped.charge = 0;
        self.measure(world.snapshot());
        Ok(())
    }

    fn withdraw(&self, world: &mut Engine, bank: FenBank, cost: u64) -> Result<(), EngineError> {
        let mut donors: Vec<_> = self
            .residents(world.snapshot(), bank)
            .map(|b| (b.id, b.energy))
            .collect();
        donors.sort_by_key(|(_, energy)| std::cmp::Reverse(*energy));
        let available: u64 = donors
            .iter()
            .map(|(_, e)| available_energy(*e) as u64)
            .sum();
        if available < cost {
            return Err(reject(
                "The bank cannot pay without draining its cells. Grow the reserve.",
            ));
        }
        let mut remaining = cost as i32;
        for (id, energy) in donors {
            let debit = available_energy(energy).min(remaining);
            if debit > 0 {
                world.set_organism_energy(id, energy - debit)?;
                remaining -= debit;
            }
            if remaining == 0 {
                break;
            }
        }
        Ok(())
    }
}

fn set_lamp(world: &mut Engine, bank: FenBank) {
    let (center, width) = match bank {
        FenBank::West => (1_020.0, 2_040.0),
        FenBank::East => (5_250.0, 1_500.0),
    };
    let units = f64::from(FEN_WIDTH);
    let range = ((width / units - 0.25) / 0.75).cbrt();
    world
        .vegetation_runtime
        .set_lamp_band(center / units, range);
    world.publish_snapshot();
}

#[cfg(test)]
mod tests {
    use super::*;
    use crate::nursery::checkpoint_digest;
    use crate::world::CampaignScenario;

    #[test]
    fn sealed_fen_cannot_depart_before_it_has_a_native_family() {
        let raw = include_bytes!("../../../campaign/m1/divided_fen/source.db3s");
        let seal = checkpoint_digest(raw);
        let world = Engine::from_campaign_attempt(
            CampaignScenario::DividedFen,
            raw,
            &seal,
            "start stop end",
        )
        .expect("open sealed endemic nursery");
        let starter = world.campaign_starter().expect("admitted starter");
        assert!(
            world
                .apply_fen_action(&FenAction::Launch {
                    donor: starter,
                    route: FenRoute::North
                })
                .is_err()
        );
        assert!(
            Engine::from_campaign_attempt(
                CampaignScenario::DividedFen,
                raw,
                &"0".repeat(64),
                "start stop end"
            )
            .is_err()
        );
        assert_eq!(world.snapshot().tick, 0);
        assert_eq!(world.campaign_progress().unwrap()["fen"]["phase"], "source");
    }

    #[test]
    fn last_shipment_still_wins_when_the_eastern_pair_recovers_later() {
        let raw = include_bytes!("../../../campaign/m1/divided_fen/source.db3s");
        let (_, nursery, _) =
            crate::nursery::load_attempt(raw, &checkpoint_digest(raw), "start stop end").unwrap();
        let mut run = DividedFen::new(nursery, 1);
        let mut world = Engine::new_native(EngineConfig {
            world_width: FEN_WIDTH,
            world_height: FEN_HEIGHT,
            backend: crate::BackendPreference::Cpu,
            ..Default::default()
        })
        .unwrap();
        let species = world.register_species(SpeciesDefinition::default());
        let idle = world.load_dna_source("start stop end").unwrap();
        let divide = world
            .load_dna_source("start 50 .repro store stop end")
            .unwrap();
        let west = world
            .spawn_species_batch(
                idle,
                species,
                [[400., 500.], [750., 900.], [900., 1400.]],
                2_000,
            )
            .unwrap();
        world.set_organism_energy(west[0], 100).unwrap();
        let migrant = world
            .spawn_species_batch(divide, species, [[5500., 1500.]], 5_000)
            .unwrap()[0];
        let mut field = FieldRun {
            migrant,
            east_line: BTreeSet::from([world.organism(migrant).unwrap().unique_id]),
            birth_in_marsh: true,
            phase: FieldPhase::Cultivate,
            lamp: FenBank::West,
            banks: Default::default(),
            start_tick: 0,
            last_tick: 0,
            migrant_pos: [5500., 1500.],
            migrant_energy: 5_000,
            trims: 0,
            route: FenRoute::North,
            refuel_used: false,
            reason: None,
        };
        field.banks[0].crates = EXPORTS_PER_BANK - 1;
        field.banks[0].packed = CRATE_ENERGY - 300;
        field.banks[0].charge = 300;
        field.banks[1].crates = EXPORTS_PER_BANK;
        field.measure(world.snapshot());
        assert_eq!(
            field.banks[0].available,
            2 * (2_000 - MIN_CELL_RESERVE) as u64
        );
        field.export(&mut world, FenBank::West).unwrap();
        run.field = Some(field);
        assert_eq!(run.progress()["fen"]["west_draw_size"], 0);
        assert_eq!(run.progress()["fen"]["west_available"], 3_220);
        assert!(!run.finished());
        let trace = world.tick_with_trace().unwrap();
        run.advance(world.snapshot(), &trace, 0).unwrap();
        assert_eq!(run.progress()["fen"]["east_living"], 2);
        assert_eq!(run.progress()["status"], "won");
        assert!(run.finished() && run.paused());
    }

    #[test]
    fn fen_lamp_never_lights_the_other_bank() {
        let mut world = Engine::new_native(EngineConfig {
            world_width: FEN_WIDTH,
            world_height: FEN_HEIGHT,
            backend: crate::BackendPreference::Cpu,
            ..Default::default()
        })
        .unwrap();
        for (bank, near, far) in [
            (FenBank::West, 800.0, 5300.0),
            (FenBank::East, 5300.0, 800.0),
        ] {
            set_lamp(&mut world, bank);
            let light = world.snapshot().native_light_field.unwrap();
            assert!(crate::nursery::in_light(light, near));
            assert!(!crate::nursery::in_light(light, far));
            assert!(light.overflow.is_none());
        }
    }
}
