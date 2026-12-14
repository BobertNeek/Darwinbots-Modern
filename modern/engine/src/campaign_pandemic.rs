//! Campaign Mission 4: Pandemic
//! Survive a virulent -7 virus outbreak using .slime defense or counter-viruses
//! while keeping your genome within the mission DNA budget.

use crate::{
    BackendPreference, BiomeZone, BiomeZoneKind, Engine, EngineConfig, EngineError, LegacyDna,
    SaveFile, Snapshot, SpeciesDefinition,
};
use serde::Serialize;

pub const PANDEMIC_MAX_DNA_BLOCKS: usize = 250;
pub const PANDEMIC_HOLD_TICKS: u64 = 180;
pub const PANDEMIC_DEADLINE: u64 = 360;
pub const PANDEMIC_MIN_SURVIVORS: usize = 2;
pub const PANDEMIC_MIN_SLIME: i32 = 100;

const PLAGUE_VECTOR_DNA: &str = "
' Plague Vector - Virulent -7 injector
cond
 *.vtimer 0 =
 *.nrg 900 >
start
 1 .mkvirus store
stop

cond
 *.vtimer 1 =
 *.eye5 10 >
 *.refeye *.myeye !=
start
 120 .vshoot store
stop

cond
 *.eye5 30 >
 *.refeye *.myeye !=
start
 -1 .shoot store
 *.refvelup 15 add .up store
stop

cond
 *.eye5 30 <=
start
 *.eye9 *.eye1 sub 4 mult .aimdx store
 24 .up store
stop

cond
 *.nrg 9500 >
start
 30 .repro store
stop
end
";

const NUTRIENT_ALGA_DNA: &str = "
cond
 *.chlr 14000 <
 *.nrg 800 >
start
 160 .mkchlr store
stop

cond
 *.nrg 7000 >
start
 45 .repro store
stop
end
";

#[derive(Clone, Copy, Debug, PartialEq, Eq, Serialize)]
#[serde(tag = "state", rename_all = "snake_case")]
pub enum PandemicVerdict {
    InProgress,
    Won { tick: u64, survivors: usize },
    Lost { tick: u64, reason: &'static str },
}

#[derive(Clone, Debug)]
pub struct PandemicObserver {
    start_tick: u64,
    elapsed: u64,
    player_species: u32,
    healthy_streak: u64,
    protected: usize,
    vectors: usize,
    viruses_observed: u64,
    max_slime_observed: i32,
    verdict: PandemicVerdict,
}

impl PandemicObserver {
    pub fn new(start_tick: u64, player_species: u32) -> Self {
        Self {
            start_tick,
            elapsed: 0,
            player_species,
            healthy_streak: 0,
            protected: 0,
            vectors: 0,
            viruses_observed: 0,
            max_slime_observed: 0,
            verdict: PandemicVerdict::InProgress,
        }
    }

    pub fn verdict(&self) -> PandemicVerdict {
        self.verdict
    }

    pub fn elapsed(&self) -> u64 {
        self.elapsed
    }

    pub fn healthy_streak(&self) -> u64 {
        self.healthy_streak
    }

    pub fn protected(&self) -> usize {
        self.protected
    }

    pub fn vectors(&self) -> usize {
        self.vectors
    }

    pub fn viruses_observed(&self) -> u64 {
        self.viruses_observed
    }

    pub fn max_slime_observed(&self) -> i32 {
        self.max_slime_observed
    }

    pub fn advance(&mut self, snapshot: &Snapshot) {
        if self.verdict != PandemicVerdict::InProgress {
            return;
        }
        self.elapsed = snapshot.tick.saturating_sub(self.start_tick);

        let mut player_alive = 0usize;
        self.protected = 0;
        self.vectors = 0;
        for org in &snapshot.organisms {
            if !org.flags.exists || org.flags.corpse || org.flags.hidden {
                continue;
            }
            if org.species.0 == self.player_species {
                player_alive += 1;
                self.protected += usize::from(org.slime >= PANDEMIC_MIN_SLIME);
                self.max_slime_observed = self.max_slime_observed.max(org.slime);
            } else if !org.vegetable {
                self.vectors += 1;
            }
        }
        let active_viruses = snapshot
            .shots
            .iter()
            .filter(|s| s.kind == -7 && (s.alive || s.impact_flash))
            .count() as u64;
        self.viruses_observed = self.viruses_observed.saturating_add(active_viruses);

        if player_alive == 0 {
            self.verdict = PandemicVerdict::Lost {
                tick: snapshot.tick,
                reason: "player_extinct",
            };
            return;
        }

        // The founders can survive the time limit without a single instruction.
        // Count cells that are protected now, even after division or a lost coat.
        if self.protected >= PANDEMIC_MIN_SURVIVORS {
            self.healthy_streak += 1;
        } else {
            self.healthy_streak = 0;
        }

        if self.vectors == 0 && player_alive >= PANDEMIC_MIN_SURVIVORS {
            self.verdict = PandemicVerdict::Won {
                tick: snapshot.tick,
                survivors: player_alive,
            };
            return;
        }

        if self.healthy_streak >= PANDEMIC_HOLD_TICKS {
            self.verdict = PandemicVerdict::Won {
                tick: snapshot.tick,
                survivors: player_alive,
            };
            return;
        }

        if self.elapsed >= PANDEMIC_DEADLINE {
            self.verdict = PandemicVerdict::Lost {
                tick: snapshot.tick,
                reason: "deadline_exceeded",
            };
        }
    }
}

/// Constructs the deterministic Pandemic campaign checkpoint with a nutrient oasis,
/// plague vector viral injectors, and a placeholder player starter species.
pub fn build_pandemic_checkpoint() -> Result<Vec<u8>, EngineError> {
    let mut engine = Engine::new_native(EngineConfig {
        seed: 64_104,
        backend: BackendPreference::Cpu,
        world_width: 4_800.0,
        world_height: 3_600.0,
        organism_capacity: 512,
        metabolism_cost: 2,
        ..EngineConfig::default()
    })?;

    engine.add_biome_zone(BiomeZone {
        id: 1,
        label: "Quarantine Light Well".into(),
        center: [2_400.0, 1_800.0],
        radius: 1_500.0,
        color: 0x44facc15,
        zone: BiomeZoneKind::LightZone { intensity: 1.3 },
    })?;

    let alga_dna = engine.load_dna_source(NUTRIENT_ALGA_DNA)?;
    let alga_species = engine.register_species(SpeciesDefinition {
        name: "Nutrient Alga".into(),
        vegetable: true,
        color: 0xff34d399,
        minimum_population: 8,
        reseed: true,
        ..SpeciesDefinition::default()
    });
    engine.spawn_species_batch(
        alga_dna,
        alga_species,
        [
            [1_800.0, 1_400.0],
            [2_200.0, 1_200.0],
            [2_700.0, 1_300.0],
            [3_000.0, 1_800.0],
            [2_600.0, 2_300.0],
            [2_000.0, 2_200.0],
            [1_500.0, 1_900.0],
            [2_400.0, 1_800.0],
        ],
        7_000,
    )?;

    let plague_dna = engine.load_dna_source(PLAGUE_VECTOR_DNA)?;
    let plague_species = engine.register_species(SpeciesDefinition {
        name: "Plague Vector".into(),
        vegetable: false,
        color: 0xfff43f5e,
        minimum_population: 0,
        reseed: false,
        ..SpeciesDefinition::default()
    });
    engine.spawn_species_batch(
        plague_dna,
        plague_species,
        [[3_150.0, 1_550.0], [3_150.0, 2_050.0], [2_850.0, 1_800.0]],
        5_500,
    )?;

    let placeholder_dna = engine.load_dna_source("start\nstop\nend")?;
    let player_species = engine.register_species(SpeciesDefinition {
        name: "Player Strain".into(),
        vegetable: false,
        color: 0xff38bdf8,
        minimum_population: 0,
        reseed: false,
        ..SpeciesDefinition::default()
    });
    engine.spawn_species_batch(
        placeholder_dna,
        player_species,
        [[1_650.0, 1_650.0], [1_650.0, 1_950.0]],
        6_500,
    )?;

    SaveFile::encode(&engine)
}

pub fn load_pandemic_attempt(
    checkpoint: &[u8],
    dna: &str,
) -> Result<(Engine, PandemicObserver), EngineError> {
    let parsed = LegacyDna::parse(dna)?;
    if parsed.blocks().len() > PANDEMIC_MAX_DNA_BLOCKS {
        return Err(EngineError::Invariant(format!(
            "Pandemic DNA budget is {} bp (submitted {} bp).",
            PANDEMIC_MAX_DNA_BLOCKS,
            parsed.blocks().len()
        )));
    }
    let mut engine = SaveFile::decode_db3s_with_backend(checkpoint, BackendPreference::Cpu)?;
    let player_species = engine
        .snapshot()
        .species
        .iter()
        .enumerate()
        .find(|(_, s)| s.name == "Player Strain")
        .map(|(i, _)| i as u32)
        .ok_or_else(|| EngineError::InvalidSave("Pandemic checkpoint missing Player Strain".into()))?;

    let player_ids: Vec<_> = engine
        .snapshot()
        .organisms
        .iter()
        .filter(|o| o.species.0 == player_species && o.flags.exists)
        .map(|o| o.id)
        .collect();
    if player_ids.is_empty() {
        return Err(EngineError::InvalidSave(
            "Pandemic checkpoint has no player founders".into(),
        ));
    }
    for id in player_ids {
        engine.replace_dna(id, parsed.clone())?;
    }
    let start_tick = engine.snapshot().tick;
    Ok((engine, PandemicObserver::new(start_tick, player_species)))
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn slime_defended_strain_survives_pandemic_mission() {
        let checkpoint = build_pandemic_checkpoint().unwrap();
        let defended_dna = "
        cond *.slime 400 < *.nrg 1200 > start 120 .mkslime store stop
        cond *.eye5 40 > *.refeye *.myeye != start -1 .shoot store *.refvelup 15 add .up store stop
        cond *.eye5 40 <= start *.eye9 *.eye1 sub 3 mult .aimdx store 20 .up store stop
        cond *.nrg 8000 > start 40 .repro store stop
        end";
        let (mut engine, mut observer) = load_pandemic_attempt(&checkpoint, defended_dna).unwrap();
        for _ in 0..PANDEMIC_DEADLINE {
            engine.tick().unwrap();
            observer.advance(engine.snapshot());
            if observer.verdict() != PandemicVerdict::InProgress {
                break;
            }
        }
        assert!(
            matches!(observer.verdict(), PandemicVerdict::Won { .. }),
            "expected win, got {:?} (slime={}, streak={})",
            observer.verdict(),
            observer.max_slime_observed(),
            observer.healthy_streak()
        );
        assert!(observer.max_slime_observed() >= PANDEMIC_MIN_SLIME);
        assert!(observer.healthy_streak() >= PANDEMIC_HOLD_TICKS || observer.vectors() == 0);
    }

    #[test]
    fn unattended_pond_cannot_win_by_waiting_out_the_outbreak() {
        let checkpoint = build_pandemic_checkpoint().unwrap();
        let (mut world, mut observer) =
            load_pandemic_attempt(&checkpoint, "start stop end").unwrap();
        for _ in 0..PANDEMIC_DEADLINE {
            world.tick().unwrap();
            observer.advance(world.snapshot());
            if observer.verdict() != PandemicVerdict::InProgress {
                break;
            }
        }
        assert!(matches!(observer.verdict(), PandemicVerdict::Lost { .. }));
        assert_eq!(observer.healthy_streak(), 0);
        assert!(observer.viruses_observed() > 0);
    }

    #[test]
    fn loss_of_a_protective_coat_resets_the_streak() {
        let checkpoint = build_pandemic_checkpoint().unwrap();
        let (world, mut observer) = load_pandemic_attempt(&checkpoint, "start stop end").unwrap();
        let mut snapshot = world.snapshot().clone();
        let mut founders = vec![];
        for (slot, cell) in snapshot.organisms.iter_mut().enumerate() {
            if cell.species.0 == observer.player_species {
                cell.slime = PANDEMIC_MIN_SLIME;
                founders.push(slot);
            }
        }
        assert_eq!(founders.len(), PANDEMIC_MIN_SURVIVORS);
        snapshot.tick += 1;
        observer.advance(&snapshot);
        assert_eq!(observer.healthy_streak(), 1);
        snapshot.organisms[founders[0]].slime -= 1;
        snapshot.tick += 1;
        observer.advance(&snapshot);
        assert_eq!(observer.healthy_streak(), 0);
        assert_eq!(observer.protected(), 1);
    }

    #[test]
    fn rejects_dna_exceeding_pandemic_budget() {
        let checkpoint = build_pandemic_checkpoint().unwrap();
        let huge = format!("start\n{}\nstop\nend", "1 drop\n".repeat(140));
        assert!(load_pandemic_attempt(&checkpoint, &huge).is_err());
    }
}
