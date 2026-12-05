//! Native rules for the frozen Armored Leviathan pond. Presentation is a caller concern.
//! Advance only with the snapshot and trace of a successfully committed native tick.

use crate::{
    BackendKind, CycleEvent, CyclePhase, CycleTrace, Engine, EngineError, LegacyDna, OrganismId,
    OrganismSnapshot, SaveFile, Snapshot,
};
use serde::Serialize;

pub const LEVIATHAN_CHECKPOINT_BYTES: usize = 27_614;
pub const LEVIATHAN_CHECKPOINT_SHA256: &str =
    "bd430b0397967b654e7e7f8c6882ffdd8b4697fd094ba64ffacfa97f31975d50";
pub const LEVIATHAN_TICK_LIMIT: u64 = 60;
pub const MAX_CANDIDATE_DNA_BYTES: usize = 16 * 1024;
const MAX_CANDIDATE_BLOCKS: usize = 1000;
pub const PLAYER_NAME: &str = "Player.txt";
pub const LEVIATHAN_NAME: &str = "Leviathan.txt";
const CHANNEL_DEFENSE_DNA: &str = "
cond *.shell 600 < start 100 .mkshell store stop
cond *.poison 380 < start 100 .mkpoison store stop
cond *.eye5 0 > *.robage 22 mod 0 = start -1 .shoot store stop
end";

#[derive(Clone, Copy, Debug, PartialEq, Eq, Serialize)]
#[serde(rename_all = "snake_case")]
pub enum LeviathanRoute {
    FeedingTie,
    BodyShot,
}

#[derive(Clone, Copy, Debug, PartialEq, Eq, Serialize)]
#[serde(rename_all = "snake_case")]
pub enum LeviathanLoss {
    PlayerDefeated,
    OpponentDefeatedWithoutQualifiedAttack,
    Deadline,
}

pub(crate) const EXTRACTION_LIMIT: u64 = 480;
const EXTRACTION_RESERVE: i32 = 900;

#[derive(Clone, Debug, Serialize)]
pub(crate) struct ExtractionRun {
    pub(crate) destination_x: f32,
    pub(crate) player_x: f32,
    pub(crate) energy: i32,
    pub(crate) elapsed: u64,
    #[serde(skip)]
    player: OrganismId,
    #[serde(skip)]
    identity: u64,
    #[serde(skip)]
    start_tick: u64,
    #[serde(skip)]
    east: bool,
    #[serde(skip)]
    pub(crate) outcome: Option<Result<(), &'static str>>,
}

impl ExtractionRun {
    pub(crate) fn open(world: &mut Engine, player: OrganismId) -> Result<Self, EngineError> {
        let snapshot = world.snapshot();
        let bot = live(snapshot, player).ok_or(EngineError::StaleOrganismId)?;
        let east = bot.position[0] <= snapshot.world_size[0] * 0.5;
        let destination_x = if east {
            snapshot.world_size[0] - 320.0
        } else {
            320.0
        };
        let run = Self {
            destination_x,
            player_x: bot.position[0],
            energy: bot.energy,
            elapsed: 0,
            player,
            identity: bot.unique_id,
            start_tick: snapshot.tick,
            east,
            outcome: None,
        };
        world.set_organism_aim(player, if east { 0 } else { 628 })?;
        Ok(run)
    }

    pub(crate) fn advance(
        &mut self,
        snapshot: &Snapshot,
        trace: &CycleTrace,
    ) -> Result<(), String> {
        if snapshot.tick != self.start_tick + self.elapsed + 1 || trace.tick != snapshot.tick {
            return Err("Extraction requires the next committed native cycle".into());
        }
        self.elapsed += 1;
        if let Some(bot) = live(snapshot, self.player).filter(|bot| bot.unique_id == self.identity)
        {
            self.player_x = bot.position[0];
            self.energy = bot.energy;
            let at_bank = if self.east {
                self.player_x >= self.destination_x
            } else {
                self.player_x <= self.destination_x
            };
            if at_bank {
                self.outcome = Some(if self.energy >= EXTRACTION_RESERVE {
                    Ok(())
                } else {
                    Err("insufficient_extraction_reserve")
                });
            } else if self.elapsed >= EXTRACTION_LIMIT {
                self.outcome = Some(Err("extraction_deadline"));
            }
        } else {
            self.outcome = Some(Err("player_defeated"));
        }
        Ok(())
    }
}

#[derive(Clone, Copy, Debug, PartialEq, Eq, Serialize)]
#[serde(tag = "state", rename_all = "snake_case")]
pub enum LeviathanVerdict {
    InProgress,
    Won { route: LeviathanRoute },
    Lost { reason: LeviathanLoss },
}

#[derive(Clone, Copy, Debug, PartialEq, Eq, Serialize)]
pub struct LeviathanVitals {
    pub energy: i32,
    pub body: i32,
    pub shell: i32,
    pub poison: i32,
}

impl From<&OrganismSnapshot> for LeviathanVitals {
    fn from(bot: &OrganismSnapshot) -> Self {
        Self {
            energy: bot.energy,
            body: bot.body,
            shell: bot.shell,
            poison: bot.poison,
        }
    }
}

#[derive(Clone, Debug, PartialEq, Eq, Serialize)]
pub struct LeviathanProgress {
    pub player: OrganismId,
    pub opponent: OrganismId,
    pub start_tick: u64,
    pub tick: u64,
    pub elapsed: u64,
    pub tick_limit: u64,
    pub player_vitals: Option<LeviathanVitals>,
    pub opponent_vitals: Option<LeviathanVitals>,
    pub tie_present: bool,
    pub first_tie_tick: Option<u64>,
    pub first_payment_tick: Option<u64>,
    pub established_tie_payment: bool,
    pub returned_packet_payment: bool,
    pub energy_shot_hit: bool,
    pub body_shot_hit: bool,
    pub shell_breached_with_body_shot: bool,
    pub counterpoison_hit: bool,
    pub verdict: LeviathanVerdict,
}

#[derive(Clone, Debug)]
pub struct LeviathanObserver {
    progress: LeviathanProgress,
    returned_body_packet: bool,
    channel: bool,
    tie_exhaustion_tick: Option<u64>,
}

/// A capability to score exactly the next ordered tick for these two actors.
/// Capture it before stepping; do not reuse it after advance.
#[derive(Debug)]
pub struct LeviathanBeforeTick {
    tick: u64,
    player: OrganismId,
    opponent: OrganismId,
    player_vitals: LeviathanVitals,
    opponent_vitals: LeviathanVitals,
    tie_present: bool,
    opponent_return_packet_present: bool,
    player_kills: u64,
}

#[derive(Debug, Serialize)]
pub struct LeviathanEffect {
    pub phase: CyclePhase,
    pub source: OrganismId,
    pub target: OrganismId,
    pub kind: String,
}

#[derive(Debug, Serialize)]
pub struct LeviathanProjectile {
    pub owner: OrganismId,
    pub kind: i32,
    pub age: u32,
    pub alive: bool,
    pub start: [f32; 2],
    pub end: [f32; 2],
}

#[derive(Debug, Serialize)]
pub struct LeviathanTie {
    pub first: OrganismId,
    pub second: OrganismId,
    pub first_port: i32,
    pub second_port: i32,
}

#[derive(Debug, Serialize)]
pub struct LeviathanFrame {
    pub tick: u64,
    pub player_before: LeviathanVitals,
    pub opponent_before: LeviathanVitals,
    pub player_after: Option<LeviathanVitals>,
    pub opponent_after: Option<LeviathanVitals>,
    pub effects: Vec<LeviathanEffect>,
    pub ties: Vec<LeviathanTie>,
    pub shots: Vec<LeviathanProjectile>,
}

fn live(s: &Snapshot, id: OrganismId) -> Option<&OrganismSnapshot> {
    s.organisms
        .iter()
        .find(|o| o.id == id && o.flags.exists && !o.flags.corpse && !o.flags.dead)
}

fn has_tie(s: &Snapshot, first: OrganismId, second: OrganismId) -> bool {
    s.ties.iter().any(|tie| {
        (tie.first == first && tie.second == second) || (tie.first == second && tie.second == first)
    })
}

fn open_frozen(checkpoint: &[u8]) -> Result<Engine, EngineError> {
    // Pin the independently verified pond without embedding a pending mission asset.
    if checkpoint.len() != LEVIATHAN_CHECKPOINT_BYTES
        || !checkpoint.starts_with(b"DB3S\x04\x00")
        || crate::nursery::checkpoint_digest(checkpoint) != LEVIATHAN_CHECKPOINT_SHA256
    {
        return Err(EngineError::InvalidSave(
            "fixture differs from frozen Leviathan checkpoint".to_owned(),
        ));
    }
    SaveFile::decode(checkpoint)
}

fn observe_opening(engine: &Engine) -> Result<LeviathanObserver, EngineError> {
    let snap = engine.snapshot();
    let opening_error =
        || EngineError::InvalidSave("expected the native CPU shielded two-robot opening".into());
    let find = |name| {
        snap.organisms
            .iter()
            .find(|bot| bot.founder_name == name && live(snap, bot.id).is_some())
            .ok_or_else(opening_error)
    };
    let player = find(PLAYER_NAME)?;
    let opponent = find(LEVIATHAN_NAME)?;
    if engine.backend() != BackendKind::Cpu
        || snap.native_cycle.is_none()
        || snap.organisms.len() != 2
        || !snap.shots.is_empty()
        || !snap.ties.is_empty()
        || !snap.ties_enabled
        || opponent.shell < 550
        || opponent.poison < 300
    {
        return Err(opening_error());
    }
    Ok(LeviathanObserver {
        progress: LeviathanProgress {
            player: player.id,
            opponent: opponent.id,
            start_tick: snap.tick,
            tick: snap.tick,
            elapsed: 0,
            tick_limit: LEVIATHAN_TICK_LIMIT,
            player_vitals: Some(player.into()),
            opponent_vitals: Some(opponent.into()),
            tie_present: false,
            first_tie_tick: None,
            first_payment_tick: None,
            established_tie_payment: false,
            returned_packet_payment: false,
            energy_shot_hit: false,
            body_shot_hit: false,
            shell_breached_with_body_shot: false,
            counterpoison_hit: false,
            verdict: LeviathanVerdict::InProgress,
        },
        returned_body_packet: false,
        channel: false,
        tie_exhaustion_tick: None,
    })
}

/// Prepare from an ordinary native compiled genome (e.g. a Workshop selection).
pub fn prepare_leviathan(
    checkpoint: &[u8],
    dna: LegacyDna,
) -> Result<(Engine, LeviathanObserver), EngineError> {
    install_candidate(open_frozen(checkpoint)?, dna)
}

/// Prepare with the ordinary native DNA source loader.
pub fn prepare_leviathan_source(
    checkpoint: &[u8],
    source: &str,
) -> Result<(Engine, LeviathanObserver), EngineError> {
    if source.len() > MAX_CANDIDATE_DNA_BYTES {
        return Err(EngineError::Invariant(
            "Leviathan candidate exceeds 16 KiB of DNA source".into(),
        ));
    }
    let engine = open_frozen(checkpoint)?;
    let dna = engine.load_dna_source(source)?;
    install_candidate(engine, dna)
}

pub(crate) fn prepare_leviathan_channel(
    checkpoint: &[u8],
    source: &str,
) -> Result<(Engine, LeviathanObserver), EngineError> {
    let (mut world, mut observer) = prepare_leviathan_source(checkpoint, source)?;
    let player = observer.progress.player;
    let opponent = observer.progress.opponent;
    let opponent_dna = world.load_dna_source(CHANNEL_DEFENSE_DNA)?;
    world.replace_dna(opponent, opponent_dna)?;
    world.move_organism(player, [700.0, 1000.0])?;
    world.move_organism(opponent, [1880.0, 1012.0])?;
    world.set_organism_energy(opponent, 24_000)?;
    observer.progress.opponent_vitals = live(world.snapshot(), opponent).map(Into::into);
    observer.progress.tick_limit = 560;
    observer.channel = true;
    Ok((world, observer))
}

fn install_candidate(
    mut engine: Engine,
    dna: LegacyDna,
) -> Result<(Engine, LeviathanObserver), EngineError> {
    if dna.blocks().len() > MAX_CANDIDATE_BLOCKS {
        return Err(EngineError::Invariant(
            "Leviathan candidate exceeds 1,000 native DNA blocks".into(),
        ));
    }
    let observer = observe_opening(&engine)?;
    engine.replace_dna(observer.progress.player, dna)?;
    Ok((engine, observer))
}

impl LeviathanObserver {
    pub fn progress(&self) -> &LeviathanProgress {
        &self.progress
    }

    pub fn verdict(&self) -> LeviathanVerdict {
        self.progress.verdict
    }

    pub fn capture_pre_tick(
        &self,
        snapshot: &Snapshot,
    ) -> Result<LeviathanBeforeTick, EngineError> {
        let p = &self.progress;
        let player = live(snapshot, p.player);
        let player_vitals: Option<LeviathanVitals> = player.map(Into::into);
        let opponent_vitals: Option<LeviathanVitals> = live(snapshot, p.opponent).map(Into::into);
        let tie_present = has_tie(snapshot, p.player, p.opponent);
        if p.verdict != LeviathanVerdict::InProgress
            || snapshot.native_cycle.is_none()
            || p.tick != snapshot.tick
            || p.player_vitals != player_vitals
            || p.opponent_vitals != opponent_vitals
            || p.tie_present != tie_present
        {
            return Err(EngineError::Invariant(
                "capture requires the active Leviathan observer's current native snapshot".into(),
            ));
        }
        Ok(LeviathanBeforeTick {
            tick: p.tick,
            player: p.player,
            opponent: p.opponent,
            player_vitals: player_vitals.ok_or(EngineError::StaleOrganismId)?,
            opponent_vitals: opponent_vitals.ok_or(EngineError::StaleOrganismId)?,
            tie_present,
            opponent_return_packet_present: snapshot
                .shots
                .iter()
                .any(|shot| shot.owner == p.opponent && shot.kind == -2 && shot.alive),
            player_kills: player.ok_or(EngineError::StaleOrganismId)?.kills,
        })
    }

    /// Advance only after a successful simulation commit. Rejected input does not
    /// change the observer, so a caller can stage it with other transactional state.
    pub fn advance(
        &mut self,
        before: LeviathanBeforeTick,
        committed: &Snapshot,
        trace: &CycleTrace,
    ) -> Result<LeviathanFrame, EngineError> {
        let p = &mut self.progress;
        let tick = committed.tick;
        if p.verdict != LeviathanVerdict::InProgress
            || before.tick != p.tick
            || Some(tick) != before.tick.checked_add(1)
            || committed.native_cycle.is_none()
            || before.player != p.player
            || before.opponent != p.opponent
            || p.player_vitals != Some(before.player_vitals)
            || p.opponent_vitals != Some(before.opponent_vitals)
            || p.tie_present != before.tie_present
            || trace.tick != tick
            || !matches!(trace.events.last(), Some(CycleEvent::PhaseStarted { tick: published, phase: CyclePhase::Publication }) if *published == tick)
        {
            return Err(EngineError::Invariant(
                "expected next committed native Leviathan snapshot and publication trace".into(),
            ));
        }
        let player = live(committed, p.player);
        let player_after: Option<LeviathanVitals> = player.map(Into::into);
        let opponent_after: Option<LeviathanVitals> = live(committed, p.opponent).map(Into::into);
        let player_gain = player_after.map_or(0, |bot| bot.energy) - before.player_vitals.energy;
        let opponent_loss =
            before.opponent_vitals.energy - opponent_after.map_or(0, |bot| bot.energy);
        let mut effects = Vec::new();
        let (mut paid_tie_this_tick, mut body_impact_this_tick, mut return_this_tick) =
            (false, false, false);
        let mut tied_energy_this_tick = false;
        let mut shot_impact_this_tick = false;
        for event in &trace.events {
            let CycleEvent::Effect {
                tick: effect_tick,
                phase,
                source: Some(source),
                target,
                kind,
            } = event
            else {
                continue;
            };
            if *effect_tick != tick {
                continue;
            }
            if *source == p.player && *target == p.opponent {
                match (*phase, kind.as_str()) {
                    (CyclePhase::TieFire, "tie_created") => {
                        p.first_tie_tick.get_or_insert(tick);
                    }
                    (CyclePhase::Tie, "tie_resource_energy")
                        if before.tie_present
                            && p.first_tie_tick.is_some_and(|created| created < tick)
                            && player_gain >= 400
                            && opponent_loss >= 650
                            && before.opponent_vitals.shell >= 300 =>
                    {
                        tied_energy_this_tick = true;
                        paid_tie_this_tick = true;
                        p.established_tie_payment = true;
                        p.first_payment_tick.get_or_insert(tick);
                    }
                    (CyclePhase::Tie, "tie_resource_energy") => tied_energy_this_tick = true,
                    (CyclePhase::ShotUpdate, "ReleaseBody") => {
                        p.body_shot_hit = true;
                        body_impact_this_tick = true;
                        shot_impact_this_tick = true;
                    }
                    (CyclePhase::ShotUpdate, "ReleaseEnergy") => {
                        p.energy_shot_hit = true;
                        shot_impact_this_tick = true;
                    }
                    _ => (),
                }
            } else if *source == p.opponent
                && *target == p.player
                && *phase == CyclePhase::ShotUpdate
            {
                match kind.as_str() {
                    "Poison" => p.counterpoison_hit = true,
                    "DonateEnergy"
                        if player_gain > 0
                            && (before.opponent_return_packet_present
                                || p.body_shot_hit
                                || p.energy_shot_hit) =>
                    {
                        p.returned_packet_payment = true;
                        return_this_tick = true;
                    }
                    _ => (),
                }
            }
            effects.push(LeviathanEffect {
                phase: *phase,
                source: *source,
                target: *target,
                kind: kind.clone(),
            });
        }

        // A ReleaseBody event also fires when armor absorbed all the damage.
        // Never credit that, or a paid return from a mixed ordinary-shot route.
        if body_impact_this_tick
            && !p.energy_shot_hit
            && opponent_after.map_or(0, |bot| bot.body) < before.opponent_vitals.body
            && opponent_after.map_or(0, |bot| bot.shell) == 0
        {
            p.shell_breached_with_body_shot = true;
        }
        if return_this_tick && p.shell_breached_with_body_shot && !p.energy_shot_hit {
            self.returned_body_packet = true;
            p.first_payment_tick.get_or_insert(tick);
        }
        // An already proven tie may take the last few energy units. The fixed
        // payout threshold for the first full transfer must not veto that kill.
        if self.channel
            && p.established_tie_payment
            && before.tie_present
            && tied_energy_this_tick
            && !shot_impact_this_tick
            && before.opponent_vitals.energy > 0
            && opponent_after.is_none_or(|bot| bot.energy <= 0)
            && player.is_some_and(|bot| bot.kills > before.player_kills)
        {
            self.tie_exhaustion_tick = Some(tick);
        }
        p.tick = tick;
        p.elapsed = tick - p.start_tick;
        p.player_vitals = player_after;
        p.opponent_vitals = opponent_after;
        p.tie_present = has_tie(committed, p.player, p.opponent);
        p.verdict = if player_after.is_none() {
            LeviathanVerdict::Lost {
                reason: LeviathanLoss::PlayerDefeated,
            }
        } else if opponent_after.is_none() {
            if paid_tie_this_tick
                || self
                    .tie_exhaustion_tick
                    .is_some_and(|exhaustion| tick - exhaustion <= 1)
            {
                LeviathanVerdict::Won {
                    route: LeviathanRoute::FeedingTie,
                }
            } else if body_impact_this_tick && self.returned_body_packet && !p.energy_shot_hit {
                LeviathanVerdict::Won {
                    route: LeviathanRoute::BodyShot,
                }
            } else {
                LeviathanVerdict::Lost {
                    reason: LeviathanLoss::OpponentDefeatedWithoutQualifiedAttack,
                }
            }
        } else if p.elapsed >= p.tick_limit {
            LeviathanVerdict::Lost {
                reason: LeviathanLoss::Deadline,
            }
        } else {
            LeviathanVerdict::InProgress
        };

        Ok(LeviathanFrame {
            tick,
            player_before: before.player_vitals,
            opponent_before: before.opponent_vitals,
            player_after,
            opponent_after,
            effects,
            ties: committed
                .ties
                .iter()
                .map(|t| LeviathanTie {
                    first: t.first,
                    second: t.second,
                    first_port: t.first_port,
                    second_port: t.second_port,
                })
                .collect(),
            shots: committed
                .shots
                .iter()
                .map(|s| LeviathanProjectile {
                    owner: s.owner,
                    kind: s.kind,
                    age: s.age,
                    alive: s.alive,
                    start: s.start,
                    end: s.end,
                })
                .collect(),
        })
    }
}
