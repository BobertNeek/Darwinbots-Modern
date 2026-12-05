//! The native Cannibal campaign rule, shared by headless and interactive runners.
//! The runner owns the exact checkpoint pin, the world, and committed cycle traces.
use crate::{
    BackendKind, CycleEvent, CyclePhase, CycleTrace, Engine, EngineError, OrganismId,
    OrganismSnapshot, SaveFile, Snapshot,
};
use serde::Serialize;
use std::sync::Arc;
use thiserror::Error;

pub const MAX_TICKS: u8 = 20;
pub const MAX_CHECKPOINT_BYTES: usize = 8 * 1024 * 1024;
pub const MAX_DNA_BYTES: usize = 16 * 1024;
pub const FOUNDER_NAME: &str = "Cannibal founder.txt";
pub const STRANGER_NAME: &str = "Stranger.txt";
pub const RIVAL_NAME: &str = "Rival.txt";
const KIN_TAG: i32 = 73;
const STRANGER_TAG: i32 = 37;
const MAX_RECORDED_IMPACTS: usize = 100;
const RIVAL_DNA: &str =
    "cond\n*.eye5 0 >\n*.in1 37 =\n*.robage 4 mod 0 =\nstart\n-1 .shoot store\nstop\nend\n";
const CONTESTED_RIVAL_DNA: &str =
    "cond\n*.eye5 0 >\n*.in1 37 =\n*.robage 2 mod 0 =\nstart\n-1 .shoot store\nstop\nend\n";

#[derive(Clone, Copy, Debug, Eq, PartialEq, Serialize)]
#[serde(rename_all = "snake_case")]
pub enum Arm {
    Kin,
    Stranger,
}

impl Arm {
    fn observed_tag(self) -> i32 {
        match self {
            Self::Kin => KIN_TAG,
            Self::Stranger => STRANGER_TAG,
        }
    }
}

#[derive(Debug, Error)]
pub enum CannibalError {
    #[error(transparent)]
    Engine(#[from] EngineError),
    #[error("invalid Cannibal input: {0}")]
    Input(&'static str),
    #[error("invalid Cannibal checkpoint: {0}")]
    Checkpoint(&'static str),
    #[error("invalid Cannibal tick: {0}")]
    Tick(&'static str),
    #[error("invalid Cannibal pair: {0}")]
    Pair(&'static str),
}

#[derive(Clone, Copy, Debug, Eq, PartialEq, Serialize)]
#[serde(rename_all = "snake_case")]
pub enum Stop {
    TargetLost,
    Horizon,
}

#[derive(Clone, Copy, Debug, Eq, PartialEq, Serialize)]
pub struct CannibalProgress {
    pub arm: Arm,
    pub start_tick: u64,
    pub committed_ticks: u8,
    pub horizon: u8,
    pub sampled_target_ticks: u32,
    pub parent_impacts_on_target: u32,
    pub release_hits: u32,
    pub paid_returns: u32,
    pub rival_release_hits: u32,
    pub target_alive: bool,
    pub stop: Option<Stop>,
}

#[derive(Clone, Debug, Eq, PartialEq, Serialize)]
pub struct Impact {
    pub tick: u64,
    pub from: OrganismId,
    pub to: OrganismId,
    pub effect: String,
}

/// Receipt schema retained from the original native CLI.
#[derive(Clone, Debug, Eq, PartialEq, Serialize)]
pub struct ArmReceipt {
    pub parent_absolute: u64,
    pub child_absolute: u64,
    pub target_absolute: u64,
    pub target_parent_absolute: u64,
    pub target_handle: OrganismId,
    pub parent_handle: OrganismId,
    pub rival_handle: OrganismId,
    pub rival_absolute: u64,
    pub sampled_target_ticks: u32,
    pub parent_impacts_on_target: u32,
    pub release_hits: u32,
    pub paid_returns: u32,
    pub rival_release_hits: u32,
    pub target_alive: bool,
    pub events: Vec<Impact>,
}

#[derive(Clone, Debug, Eq, PartialEq, Serialize)]
pub struct PairVerdict {
    pub kin: ArmReceipt,
    pub stranger: ArmReceipt,
    pub protects: bool,
    pub feeds_in_competition: bool,
    pub pass: bool,
}

#[derive(Clone, Copy, Debug, Eq, PartialEq, Serialize)]
#[serde(rename_all = "snake_case")]
pub enum ArmFailure {
    TargetNotObserved,
    OffspringLost,
    OffspringHit,
    NoStrangerHit,
    NoEnergyReturn,
    NoRivalHit,
}

#[derive(Clone, Copy, Debug, Eq, PartialEq, Serialize)]
#[serde(rename_all = "snake_case")]
pub enum ArmOutcome {
    Passed,
    Failed(ArmFailure),
}

#[derive(Clone)]
pub struct ArmVerdict {
    stamp: Arc<TrialStamp>,
    arm: Arm,
    stop: Stop,
    outcome: ArmOutcome,
    receipt: ArmReceipt,
}

impl ArmVerdict {
    pub fn arm(&self) -> Arm {
        self.arm
    }

    pub fn stop(&self) -> Stop {
        self.stop
    }

    pub fn outcome(&self) -> ArmOutcome {
        self.outcome
    }

    pub fn passed(&self) -> bool {
        self.outcome == ArmOutcome::Passed
    }

    pub fn receipt(&self) -> &ArmReceipt {
        &self.receipt
    }
}

// Keep exact bytes private, compare across arms, and share cheaply when cloning.
// This is pair binding, not a substitute for verifying the intended fixture pin.
struct TrialStamp {
    checkpoint: Box<[u8]>,
    dna: Box<str>,
    contested: bool,
}

#[derive(Clone, Copy)]
struct Identity {
    handle: OrganismId,
    absolute: u64,
}

impl Identity {
    fn of(actor: &OrganismSnapshot) -> Self {
        Self {
            handle: actor.id,
            absolute: actor.unique_id,
        }
    }

    fn present_alive(self, snapshot: &Snapshot) -> bool {
        snapshot
            .organisms
            .iter()
            .any(|bot| bot.id == self.handle && bot.unique_id == self.absolute && alive(bot))
    }
}

fn alive(bot: &OrganismSnapshot) -> bool {
    bot.flags.exists && !bot.flags.hidden && bot.energy > 0 && !bot.flags.corpse && !bot.flags.dead
}

/// One observation from before a tick. Capture again if the underlying tick fails.
pub struct PreTick {
    stamp: Arc<TrialStamp>,
    arm: Arm,
    tick: u64,
    world_restart_count: u64,
    sampled_target: bool,
}

#[derive(Clone)]
pub struct CannibalObserver {
    stamp: Arc<TrialStamp>,
    parent: Identity,
    target: Identity,
    stranger: Identity,
    rival: Identity,
    child_absolute: u64,
    target_parent_absolute: u64,
    world_restart_count: u64,
    starting_heading: i32,
    progress: CannibalProgress,
    impacts: Vec<Impact>,
    verdict: Option<ArmVerdict>,
}

fn find_identity<'a>(
    snap: &'a Snapshot,
    founder_name: &str,
    parent: u64,
) -> Result<&'a OrganismSnapshot, CannibalError> {
    let mut found = snap.organisms.iter().filter(|b| {
        b.founder_name == founder_name && b.parent_absolute_id == parent && b.unique_id != 0
    });
    let bot = found
        .next()
        .ok_or(CannibalError::Checkpoint("required identity missing"))?;
    if found.next().is_some() || !alive(bot) {
        return Err(CannibalError::Checkpoint("ambiguous or inactive identity"));
    }
    Ok(bot)
}

/// Open a fixture independently for each arm. Installs only the two contestant
/// programs and the one starting heading; all subsequent actions belong to DNA.
pub fn prepare_arm(
    checkpoint: &[u8],
    submitted_dna: &str,
    arm: Arm,
) -> Result<(Engine, CannibalObserver), CannibalError> {
    prepare_room(checkpoint, submitted_dna, arm, false)
}

pub(crate) fn prepare_room(
    checkpoint: &[u8],
    submitted_dna: &str,
    arm: Arm,
    contested: bool,
) -> Result<(Engine, CannibalObserver), CannibalError> {
    if checkpoint.len() > MAX_CHECKPOINT_BYTES || !checkpoint.starts_with(b"DB3S\x04\x00") {
        return Err(CannibalError::Input(
            "expected a bounded DB3S v4 checkpoint",
        ));
    }
    if submitted_dna.len() > MAX_DNA_BYTES || submitted_dna.trim().is_empty() {
        return Err(CannibalError::Input(
            "expected nonempty, bounded classic DNA",
        ));
    }
    let mut engine = SaveFile::decode(checkpoint)?;
    let snapshot = engine.snapshot();
    if engine.backend() != BackendKind::Cpu
        || snapshot.native_cycle.is_none()
        || snapshot.organisms.len() != 4
        || snapshot.ordinary_restart_pending
    {
        return Err(CannibalError::Checkpoint(
            "expected four actors on native CPU",
        ));
    }
    let parent = find_identity(snapshot, FOUNDER_NAME, 0)?;
    let child = find_identity(snapshot, FOUNDER_NAME, parent.unique_id)?;
    let stranger = find_identity(snapshot, STRANGER_NAME, 0)?;
    let rival = find_identity(snapshot, RIVAL_NAME, 0)?;
    let target = match arm {
        Arm::Kin => child,
        Arm::Stranger => stranger,
    };
    if (child.position[0] - parent.position[0]) * (stranger.position[0] - parent.position[0]) >= 0.0
    {
        return Err(CannibalError::Checkpoint(
            "child and stranger must flank founder",
        ));
    }
    let heading = if target.position[0] > parent.position[0] {
        0
    } else {
        628
    };
    let observer = CannibalObserver {
        stamp: Arc::new(TrialStamp {
            checkpoint: checkpoint.into(),
            dna: submitted_dna.into(),
            contested,
        }),
        parent: Identity::of(parent),
        target: Identity::of(target),
        stranger: Identity::of(stranger),
        rival: Identity::of(rival),
        child_absolute: child.unique_id,
        target_parent_absolute: target.parent_absolute_id,
        world_restart_count: snapshot.ordinary_restart_count,
        starting_heading: heading,
        progress: CannibalProgress {
            arm,
            start_tick: snapshot.tick,
            committed_ticks: 0,
            horizon: if contested { 180 } else { MAX_TICKS },
            sampled_target_ticks: 0,
            parent_impacts_on_target: 0,
            release_hits: 0,
            paid_returns: 0,
            rival_release_hits: 0,
            target_alive: true,
            stop: None,
        },
        impacts: Vec::new(),
        verdict: None,
    };
    let player = engine.load_dna_source(submitted_dna)?;
    let competition = engine.load_dna_source(if contested {
        CONTESTED_RIVAL_DNA
    } else {
        RIVAL_DNA
    })?;
    if contested {
        // A longer firing lane gives the closer rival a head start. The
        // larger reserve keeps this a contest for multiple paid returns.
        let [x, y] = parent.position;
        let direction = (stranger.position[0] - x).signum();
        let child_id = child.id;
        engine.move_organism(child_id, [x - direction * 220.0, y + 12.0])?;
        engine.move_organism(observer.stranger.handle, [x + direction * 235.0, y])?;
        engine.move_organism(observer.rival.handle, [x + direction * 360.0, y])?;
        engine.set_organism_energy(observer.stranger.handle, 10_000)?;
    }
    engine.replace_dna(observer.parent.handle, player)?;
    engine.replace_dna(observer.rival.handle, competition)?;
    engine.set_organism_aim(observer.parent.handle, heading)?;
    Ok((engine, observer))
}

impl CannibalObserver {
    /// Exact admitted founder handle to focus for this independently opened arm.
    pub fn starter_id(&self) -> OrganismId {
        self.parent.handle
    }

    pub fn progress(&self) -> CannibalProgress {
        self.progress
    }

    pub fn verdict(&self) -> Option<&ArmVerdict> {
        self.verdict.as_ref()
    }

    pub fn capture(&self, engine: &Engine) -> Result<PreTick, CannibalError> {
        let snap = engine.snapshot();
        if self.verdict.is_some() {
            return Err(CannibalError::Tick("arm is already terminal"));
        }
        if engine.backend() != BackendKind::Cpu
            || snap.tick != self.progress.start_tick + u64::from(self.progress.committed_ticks)
            || !self.comparable_native_world(snap)
            || !self.parent.present_alive(snap)
            || !self.target.present_alive(snap)
            || (self.progress.committed_ticks == 0
                && engine.organism(self.parent.handle)?.aim != self.starting_heading)
        {
            return Err(CannibalError::Tick(
                "engine and observer are not on the same live cut",
            ));
        }
        Ok(PreTick {
            stamp: self.stamp.clone(),
            arm: self.progress.arm,
            tick: snap.tick,
            world_restart_count: snap.ordinary_restart_count,
            sampled_target: engine.memory(self.parent.handle, "eye5")? > 0
                && engine.memory(self.parent.handle, "in1")? == self.progress.arm.observed_tag(),
        })
    }

    /// Consume exactly one committed native cycle. A mismatched input does not
    /// modify the observer. Do not call for uncommitted, paused, or rewound ticks.
    pub fn advance(
        &mut self,
        pre: PreTick,
        committed: &Snapshot,
        trace: &CycleTrace,
    ) -> Result<CannibalProgress, CannibalError> {
        if self.verdict.is_some() {
            return Err(CannibalError::Tick("arm is already terminal"));
        }
        if !Arc::ptr_eq(&self.stamp, &pre.stamp)
            || pre.arm != self.progress.arm
            || pre.tick != self.progress.start_tick + u64::from(self.progress.committed_ticks)
            || pre.tick.checked_add(1) != Some(committed.tick)
            || committed.tick != trace.tick
            || pre.world_restart_count != self.world_restart_count
            || !self.comparable_native_world(committed)
            || !trace.events.iter().any(|event| {
                matches!(event, CycleEvent::PhaseStarted { tick, phase: CyclePhase::ShotUpdate }
                    if *tick == trace.tick)
            })
            || trace.events.iter().any(|event| {
                matches!(event, CycleEvent::Effect { tick, phase: CyclePhase::ShotUpdate, .. }
                    if *tick != trace.tick)
            })
        {
            return Err(CannibalError::Tick(
                "expected the next committed native snapshot and trace",
            ));
        }
        if !self.parent.present_alive(committed) {
            return Err(CannibalError::Tick(
                "founder disappeared, died or changed identity",
            ));
        }
        self.progress.committed_ticks += 1;
        self.progress.sampled_target_ticks += u32::from(pre.sampled_target);
        for event in &trace.events {
            if let CycleEvent::Effect {
                phase: CyclePhase::ShotUpdate,
                source: Some(from),
                target: to,
                kind,
                ..
            } = event
            {
                if *from == self.parent.handle && *to == self.target.handle {
                    self.progress.parent_impacts_on_target += 1;
                    self.progress.release_hits += u32::from(kind == "ReleaseEnergy");
                }
                if *from == self.target.handle
                    && *to == self.parent.handle
                    && kind == "DonateEnergy"
                {
                    self.progress.paid_returns += 1;
                }
                if *from == self.rival.handle
                    && *to == self.stranger.handle
                    && kind == "ReleaseEnergy"
                {
                    self.progress.rival_release_hits += 1;
                }
                if self.impacts.len() < MAX_RECORDED_IMPACTS {
                    self.impacts.push(Impact {
                        tick: trace.tick,
                        from: *from,
                        to: *to,
                        effect: kind.clone(),
                    });
                }
            }
        }
        self.progress.target_alive = self.target.present_alive(committed);
        let stop = if !self.progress.target_alive {
            Some(Stop::TargetLost)
        } else if self.progress.committed_ticks == self.progress.horizon {
            Some(Stop::Horizon)
        } else {
            None
        };
        if let Some(stop) = stop {
            self.progress.stop = Some(stop);
            self.verdict = Some(self.finish(stop));
        }
        Ok(self.progress)
    }

    fn comparable_native_world(&self, snap: &Snapshot) -> bool {
        snap.native_cycle.is_some()
            && !snap.ordinary_restart_pending
            && snap.ordinary_restart_count == self.world_restart_count
    }

    fn finish(&self, stop: Stop) -> ArmVerdict {
        let p = &self.progress;
        let failure = match p.arm {
            Arm::Kin if !p.target_alive => Some(ArmFailure::OffspringLost),
            Arm::Kin if p.parent_impacts_on_target != 0 => Some(ArmFailure::OffspringHit),
            _ if p.sampled_target_ticks == 0 => Some(ArmFailure::TargetNotObserved),
            Arm::Stranger if p.release_hits == 0 => Some(ArmFailure::NoStrangerHit),
            Arm::Stranger if p.paid_returns < if self.stamp.contested { 2 } else { 1 } => {
                Some(ArmFailure::NoEnergyReturn)
            }
            Arm::Stranger if p.rival_release_hits == 0 => Some(ArmFailure::NoRivalHit),
            _ => None,
        };
        ArmVerdict {
            stamp: self.stamp.clone(),
            arm: p.arm,
            stop,
            outcome: failure.map_or(ArmOutcome::Passed, ArmOutcome::Failed),
            receipt: ArmReceipt {
                parent_absolute: self.parent.absolute,
                child_absolute: self.child_absolute,
                target_absolute: self.target.absolute,
                target_parent_absolute: self.target_parent_absolute,
                target_handle: self.target.handle,
                parent_handle: self.parent.handle,
                rival_handle: self.rival.handle,
                rival_absolute: self.rival.absolute,
                sampled_target_ticks: p.sampled_target_ticks,
                parent_impacts_on_target: p.parent_impacts_on_target,
                release_hits: p.release_hits,
                paid_returns: p.paid_returns,
                rival_release_hits: p.rival_release_hits,
                target_alive: p.target_alive,
                events: self.impacts.clone(),
            },
        }
    }
}

/// The arm verdicts must be terminal, correctly ordered, and made from the
/// same initial bytes and exact submitted DNA (including comments/whitespace).
pub fn reduce_pair(kin: &ArmVerdict, stranger: &ArmVerdict) -> Result<PairVerdict, CannibalError> {
    if kin.arm != Arm::Kin || stranger.arm != Arm::Stranger {
        return Err(CannibalError::Pair("expected one terminal verdict per arm"));
    }
    if kin.stamp.checkpoint != stranger.stamp.checkpoint
        || kin.stamp.dna != stranger.stamp.dna
        || kin.stamp.contested != stranger.stamp.contested
    {
        return Err(CannibalError::Pair(
            "arms use different checkpoint bytes or submitted DNA",
        ));
    }
    Ok(PairVerdict {
        kin: kin.receipt.clone(),
        stranger: stranger.receipt.clone(),
        protects: kin.passed(),
        feeds_in_competition: stranger.passed(),
        pass: kin.passed() && stranger.passed(),
    })
}
