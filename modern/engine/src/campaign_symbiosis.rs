//! Campaign Mission 5: Symbiosis / Multibot
//! Coordinate a hardened 2+ cell tethered organism inside an active fluid current
//! and sustain the multibot colony inside the illuminated safe zone.

use crate::{
    BackendPreference, BiomeZone, BiomeZoneKind, Engine, EngineConfig, EngineError, LegacyDna,
    SaveFile, Snapshot, SpeciesDefinition,
};
use serde::Serialize;

pub const SYMBIOSIS_MAX_DNA_BLOCKS: usize = 280;
pub const SYMBIOSIS_HOLD_TICKS: u64 = 40;
pub const SYMBIOSIS_DEADLINE: u64 = 360;

const CURRENT_ALGA_DNA: &str = "
cond
 *.chlr 15000 <
 *.nrg 800 >
start
 180 .mkchlr store
stop

cond
 *.nrg 7500 >
start
 45 .repro store
stop
end
";

#[derive(Clone, Copy, Debug, PartialEq, Eq, Serialize)]
#[serde(tag = "state", rename_all = "snake_case")]
pub enum SymbiosisVerdict {
    InProgress,
    Won { tick: u64, hardened_ties: usize },
    Lost { tick: u64, reason: &'static str },
}

#[derive(Clone, Debug)]
pub struct SymbiosisObserver {
    start_tick: u64,
    elapsed: u64,
    player_species: u32,
    multibot_streak: u64,
    peak_hardened_ties: usize,
    verdict: SymbiosisVerdict,
}

impl SymbiosisObserver {
    pub fn new(start_tick: u64, player_species: u32) -> Self {
        Self {
            start_tick,
            elapsed: 0,
            player_species,
            multibot_streak: 0,
            peak_hardened_ties: 0,
            verdict: SymbiosisVerdict::InProgress,
        }
    }

    pub fn verdict(&self) -> SymbiosisVerdict {
        self.verdict
    }

    pub fn elapsed(&self) -> u64 {
        self.elapsed
    }

    pub fn multibot_streak(&self) -> u64 {
        self.multibot_streak
    }

    pub fn peak_hardened_ties(&self) -> usize {
        self.peak_hardened_ties
    }

    pub fn advance(&mut self, snapshot: &Snapshot) {
        if self.verdict != SymbiosisVerdict::InProgress {
            return;
        }
        self.elapsed = snapshot.tick.saturating_sub(self.start_tick);

        let player_ids: std::collections::HashSet<_> = snapshot
            .organisms
            .iter()
            .filter(|o| {
                o.flags.exists
                    && !o.flags.corpse
                    && !o.flags.hidden
                    && o.species.0 == self.player_species
            })
            .map(|o| o.id)
            .collect();

        if player_ids.is_empty() {
            self.verdict = SymbiosisVerdict::Lost {
                tick: snapshot.tick,
                reason: "player_extinct",
            };
            return;
        }

        let hardened_player_ties = snapshot
            .ties
            .iter()
            .filter(|t| t.hardened && player_ids.contains(&t.first) && player_ids.contains(&t.second))
            .count();

        self.peak_hardened_ties = self.peak_hardened_ties.max(hardened_player_ties);

        if hardened_player_ties >= 1 && player_ids.len() >= 2 {
            self.multibot_streak += 1;
        } else {
            self.multibot_streak = 0;
        }

        if self.multibot_streak >= SYMBIOSIS_HOLD_TICKS {
            self.verdict = SymbiosisVerdict::Won {
                tick: snapshot.tick,
                hardened_ties: hardened_player_ties,
            };
            return;
        }

        if self.elapsed >= SYMBIOSIS_DEADLINE {
            self.verdict = SymbiosisVerdict::Lost {
                tick: snapshot.tick,
                reason: "multibot_not_established",
            };
        }
    }
}

/// Constructs the deterministic Symbiosis / Multibot checkpoint with a directional Fluid Current,
/// an illuminated oasis, and a toxin hazard downstream.
pub fn build_symbiosis_checkpoint() -> Result<Vec<u8>, EngineError> {
    let mut engine = Engine::new_native(EngineConfig {
        seed: 64_105,
        backend: BackendPreference::Cpu,
        world_width: 4_800.0,
        world_height: 3_600.0,
        organism_capacity: 512,
        metabolism_cost: 2,
        ..EngineConfig::default()
    })?;

    engine.add_biome_zone(BiomeZone {
        id: 1,
        label: "Central Jet Stream".into(),
        center: [2_400.0, 1_800.0],
        radius: 1_650.0,
        color: 0x3338bdf8,
        zone: BiomeZoneKind::FluidCurrent { force: [1.8, 0.0] },
    })?;
    engine.add_biome_zone(BiomeZone {
        id: 2,
        label: "Thermal Refuge".into(),
        center: [2_100.0, 1_800.0],
        radius: 1_100.0,
        color: 0x44f97316,
        zone: BiomeZoneKind::ThermalVent {
            energy_per_tick: 18.0,
        },
    })?;
    engine.add_biome_zone(BiomeZone {
        id: 3,
        label: "Downstream Silt".into(),
        center: [3_800.0, 1_800.0],
        radius: 750.0,
        color: 0x44854d0e,
        zone: BiomeZoneKind::ViscosityZone {
            drag_multiplier: 3.8,
        },
    })?;

    let alga_dna = engine.load_dna_source(CURRENT_ALGA_DNA)?;
    let alga_species = engine.register_species(SpeciesDefinition {
        name: "Current Alga".into(),
        vegetable: true,
        color: 0xff22c55e,
        minimum_population: 6,
        reseed: true,
        ..SpeciesDefinition::default()
    });
    engine.spawn_species_batch(
        alga_dna,
        alga_species,
        [
            [1_800.0, 1_500.0],
            [2_100.0, 1_400.0],
            [2_400.0, 1_600.0],
            [2_100.0, 2_100.0],
            [1_850.0, 2_050.0],
            [2_400.0, 2_000.0],
        ],
        6_500,
    )?;

    let placeholder_dna = engine.load_dna_source("start\nstop\nend")?;
    let player_species = engine.register_species(SpeciesDefinition {
        name: "Symbiont Founder".into(),
        vegetable: false,
        color: 0xff34d399,
        minimum_population: 0,
        reseed: false,
        ..SpeciesDefinition::default()
    });
    let spawned = engine.spawn_species_batch(
        placeholder_dna,
        player_species,
        [[1_880.0, 1_800.0], [2_020.0, 1_800.0]],
        9_500,
    )?;
    if spawned.len() == 2 {
        engine.set_organism_aim(spawned[0], 0)?;
        engine.set_organism_aim(spawned[1], 628)?;
    }

    SaveFile::encode(&engine)
}

pub fn load_symbiosis_attempt(
    checkpoint: &[u8],
    dna: &str,
) -> Result<(Engine, SymbiosisObserver), EngineError> {
    let parsed = LegacyDna::parse(dna)?;
    if parsed.blocks().len() > SYMBIOSIS_MAX_DNA_BLOCKS {
        return Err(EngineError::Invariant(format!(
            "Symbiosis DNA budget is {} bp (submitted {} bp).",
            SYMBIOSIS_MAX_DNA_BLOCKS,
            parsed.blocks().len()
        )));
    }
    let mut engine = SaveFile::decode_db3s_with_backend(checkpoint, BackendPreference::Cpu)?;
    let player_species = engine
        .snapshot()
        .species
        .iter()
        .enumerate()
        .find(|(_, s)| s.name == "Symbiont Founder")
        .map(|(i, _)| i as u32)
        .ok_or_else(|| {
            EngineError::InvalidSave("Symbiosis checkpoint missing Symbiont Founder".into())
        })?;

    let player_ids: Vec<_> = engine
        .snapshot()
        .organisms
        .iter()
        .filter(|o| o.species.0 == player_species && o.flags.exists)
        .map(|o| o.id)
        .collect();
    if player_ids.is_empty() {
        return Err(EngineError::InvalidSave(
            "Symbiosis checkpoint has no player founder".into(),
        ));
    }
    for id in player_ids {
        engine.replace_dna(id, parsed.clone())?;
    }
    let start_tick = engine.snapshot().tick;
    Ok((engine, SymbiosisObserver::new(start_tick, player_species)))
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn tied_multibot_wins_symbiosis_while_untethered_fails() {
        let checkpoint = build_symbiosis_checkpoint().unwrap();

        let multibot_dna = "
        cond *.eye5 0 > *.numties 0 = start 1 .tie store stop
        cond *.numties 0 > *.multi 1 = start 50 .sharenrg store 140 .fixlen store stop
        cond *.nrg 7000 > *.numties 2 < start 40 .repro store stop
        end";
        let (mut engine, mut observer) = load_symbiosis_attempt(&checkpoint, multibot_dna).unwrap();
        for _ in 0..SYMBIOSIS_DEADLINE {
            engine.tick().unwrap();
            observer.advance(engine.snapshot());
            if observer.verdict() != SymbiosisVerdict::InProgress {
                break;
            }
        }
        assert!(
            matches!(observer.verdict(), SymbiosisVerdict::Won { .. }),
            "expected multibot win, got {:?} (peak_ties={}, streak={})",
            observer.verdict(),
            observer.peak_hardened_ties(),
            observer.multibot_streak()
        );

        let solo_dna = "cond *.nrg 5000 > start 40 .repro store stop end";
        let (mut solo_engine, mut solo_observer) =
            load_symbiosis_attempt(&checkpoint, solo_dna).unwrap();
        for _ in 0..SYMBIOSIS_DEADLINE {
            solo_engine.tick().unwrap();
            solo_observer.advance(solo_engine.snapshot());
            if solo_observer.verdict() != SymbiosisVerdict::InProgress {
                break;
            }
        }
        assert!(
            matches!(solo_observer.verdict(), SymbiosisVerdict::Lost { .. }),
            "expected untethered solo bot to lose, got {:?}",
            solo_observer.verdict()
        );
    }
}
