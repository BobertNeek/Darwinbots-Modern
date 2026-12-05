use crate::campaign_cannibal::{
    Arm, ArmOutcome, ArmVerdict, CannibalObserver, PreTick, prepare_arm, reduce_pair,
};
use crate::campaign_leviathan::{
    LeviathanBeforeTick, LeviathanObserver, LeviathanVerdict, prepare_leviathan_source,
};
use crate::nursery::{
    FAMILY_CYCLES, NurseryObserver, NurseryVerdict, checkpoint_digest, load_attempt,
};
use crate::{CycleTrace, Engine, EngineError, OrganismId, Snapshot};
use serde::Deserialize;
use serde_json::{Value, json};
use std::sync::Arc;

const CANNIBAL_PONDS: [&str; 2] = [
    "b74302ffdd7581e2f1b548f1685ab0a864d37bc1638f2f8b824dd2f29e8f856d",
    "356983ad23993d18da244de87557b9ce1de378c1e215aa18e0f3fdc5f9442f08",
];

#[derive(Clone, Copy, Deserialize)]
#[serde(rename_all = "snake_case")]
pub(crate) enum CampaignScenario {
    Nursery,
    Cannibal,
    Leviathan,
}

#[derive(Clone)]
pub(super) struct LiveCampaignAttempt {
    run: CampaignRun,
    invalid_reason: Option<String>,
}

#[derive(Clone)]
enum CampaignRun {
    Nursery(NurseryObserver),
    Cannibal(Box<CannibalRun>),
    Leviathan(LeviathanObserver),
}

struct CannibalOpening {
    checkpoint: Vec<u8>,
    dna: String,
}

#[derive(Clone)]
struct CannibalRun {
    opening: Arc<CannibalOpening>,
    observer: CannibalObserver,
    kin: Option<ArmVerdict>,
    passed: Option<bool>,
}

pub(super) enum CampaignBeforeTick {
    Nursery,
    Cannibal(PreTick),
    Leviathan(LeviathanBeforeTick),
}

impl Engine {
    pub(crate) fn from_campaign_attempt(
        scenario: CampaignScenario,
        checkpoint: &[u8],
        digest: &str,
        dna: &str,
    ) -> Result<Self, EngineError> {
        if checkpoint.len() > 8 * 1024 * 1024 || dna.len() > 16 * 1024 {
            return Err(EngineError::Invariant(
                "Campaign input exceeds the scenario limits".into(),
            ));
        }
        let (mut world, run) = match scenario {
            CampaignScenario::Nursery => {
                let (world, observer, _) = load_attempt(checkpoint, digest, dna)
                    .map_err(|error| EngineError::Invariant(error.to_string()))?;
                (world, CampaignRun::Nursery(observer))
            }
            CampaignScenario::Cannibal => {
                let seal = checkpoint_digest(checkpoint);
                if !seal.eq_ignore_ascii_case(digest) || !CANNIBAL_PONDS.contains(&seal.as_str()) {
                    return Err(EngineError::InvalidSave(
                        "Cannibal checkpoint SHA-256 mismatch".into(),
                    ));
                }
                let (world, observer) = prepare_arm(checkpoint, dna, Arm::Kin)
                    .map_err(|error| EngineError::Invariant(error.to_string()))?;
                (
                    world,
                    CampaignRun::Cannibal(Box::new(CannibalRun {
                        opening: Arc::new(CannibalOpening {
                            checkpoint: checkpoint.to_vec(),
                            dna: dna.to_owned(),
                        }),
                        observer,
                        kin: None,
                        passed: None,
                    })),
                )
            }
            CampaignScenario::Leviathan => {
                if !checkpoint_digest(checkpoint).eq_ignore_ascii_case(digest) {
                    return Err(EngineError::InvalidSave(
                        "Leviathan checkpoint SHA-256 mismatch".into(),
                    ));
                }
                let (world, observer) = prepare_leviathan_source(checkpoint, dna)?;
                (world, CampaignRun::Leviathan(observer))
            }
        };
        world.live_campaign = Some(LiveCampaignAttempt {
            run,
            invalid_reason: None,
        });
        Ok(world)
    }

    pub(crate) fn continue_campaign_attempt(&self) -> Result<Self, EngineError> {
        let unavailable = || EngineError::Invariant("No feeding trial is ready to start".into());
        let Some(LiveCampaignAttempt {
            run: CampaignRun::Cannibal(current),
            invalid_reason: None,
        }) = &self.live_campaign
        else {
            return Err(unavailable());
        };
        let Some(kin) = current
            .observer
            .verdict()
            .filter(|verdict| verdict.arm() == Arm::Kin)
        else {
            return Err(unavailable());
        };
        let (mut world, observer) = prepare_arm(
            &current.opening.checkpoint,
            &current.opening.dna,
            Arm::Stranger,
        )
        .map_err(|error| EngineError::Invariant(error.to_string()))?;
        world.live_campaign = Some(LiveCampaignAttempt {
            run: CampaignRun::Cannibal(Box::new(CannibalRun {
                opening: Arc::clone(&current.opening),
                observer,
                kin: Some(kin.clone()),
                passed: None,
            })),
            invalid_reason: None,
        });
        Ok(world)
    }

    pub(crate) fn campaign_starter(&self) -> Option<OrganismId> {
        Some(match &self.live_campaign.as_ref()?.run {
            CampaignRun::Nursery(observer) => observer.founder_id(),
            CampaignRun::Cannibal(run) => run.observer.starter_id(),
            CampaignRun::Leviathan(observer) => observer.progress().player,
        })
    }

    pub(super) fn campaign_paused(&self) -> bool {
        self.live_campaign.as_ref().is_some_and(|attempt| {
            attempt.invalid_reason.is_some()
                || match &attempt.run {
                    CampaignRun::Nursery(observer) => observer.verdict().is_some(),
                    CampaignRun::Cannibal(run) => run.observer.verdict().is_some(),
                    CampaignRun::Leviathan(observer) => {
                        observer.verdict() != LeviathanVerdict::InProgress
                    }
                }
        })
    }

    pub(crate) fn invalidate_campaign(&mut self, reason: &str) {
        if let Some(attempt) = self.live_campaign.as_mut() {
            let finished = match &attempt.run {
                CampaignRun::Nursery(observer) => observer.verdict().is_some(),
                CampaignRun::Cannibal(run) => run.passed.is_some(),
                CampaignRun::Leviathan(observer) => {
                    observer.verdict() != LeviathanVerdict::InProgress
                }
            };
            if !finished && attempt.invalid_reason.is_none() {
                attempt.invalid_reason = Some(reason.to_owned());
            }
        }
    }

    pub(super) fn capture_campaign_before_tick(
        &self,
    ) -> Result<Option<CampaignBeforeTick>, String> {
        let Some(attempt) = &self.live_campaign else {
            return Ok(None);
        };
        Ok(Some(match &attempt.run {
            CampaignRun::Nursery(_) => CampaignBeforeTick::Nursery,
            CampaignRun::Cannibal(run) => CampaignBeforeTick::Cannibal(
                run.observer
                    .capture(self)
                    .map_err(|error| error.to_string())?,
            ),
            CampaignRun::Leviathan(observer) => CampaignBeforeTick::Leviathan(
                observer
                    .capture_pre_tick(&self.snapshot)
                    .map_err(|error| error.to_string())?,
            ),
        }))
    }

    pub(super) fn observe_campaign_commit(
        &mut self,
        before: CampaignBeforeTick,
        trace: Option<&CycleTrace>,
    ) {
        let Some(attempt) = self.live_campaign.as_mut() else {
            return;
        };
        let result = trace
            .ok_or_else(|| "campaign commit has no native trace".to_owned())
            .and_then(|trace| attempt.run.advance(before, &self.snapshot, trace));
        if let Err(reason) = result {
            attempt.invalid_reason = Some(reason);
        }
    }

    pub(crate) fn campaign_progress(&self) -> Option<Value> {
        let attempt = self.live_campaign.as_ref()?;
        let mut value = attempt.run.progress();
        if let Some(reason) = &attempt.invalid_reason {
            value["status"] = json!("invalid");
            value["reason"] = json!(reason);
        }
        Some(value)
    }
}

impl CampaignRun {
    fn advance(
        &mut self,
        before: CampaignBeforeTick,
        snapshot: &Snapshot,
        trace: &CycleTrace,
    ) -> Result<(), String> {
        match (self, before) {
            (Self::Nursery(observer), CampaignBeforeTick::Nursery) => observer
                .observe(snapshot, trace)
                .map(|_| ())
                .map_err(|error| error.to_string()),
            (Self::Cannibal(run), CampaignBeforeTick::Cannibal(before)) => {
                run.observer
                    .advance(before, snapshot, trace)
                    .map_err(|error| error.to_string())?;
                if let (Some(kin), Some(stranger)) = (&run.kin, run.observer.verdict()) {
                    run.passed = Some(
                        reduce_pair(kin, stranger)
                            .map_err(|error| error.to_string())?
                            .pass,
                    );
                }
                Ok(())
            }
            (Self::Leviathan(observer), CampaignBeforeTick::Leviathan(before)) => observer
                .advance(before, snapshot, trace)
                .map(|_| ())
                .map_err(|error| error.to_string()),
            _ => Err("campaign sample belongs to a different mission".into()),
        }
    }

    fn progress(&self) -> Value {
        match self {
            Self::Nursery(observer) => {
                let (status, reason) = match observer.verdict() {
                    Some(NurseryVerdict::Won) => ("won", None),
                    Some(NurseryVerdict::Lost(reason)) => ("lost", Some(reason)),
                    None => ("running", None),
                };
                json!({
                    "scenario": "nursery",
                    "status": status,
                    "reason": reason,
                    "completed_ticks": observer.completed_ticks(),
                    "family_cycles": observer.current_family_streak(),
                    "family_cycles_required": FAMILY_CYCLES,
                    "objectives": observer.objectives(),
                })
            }
            Self::Cannibal(run) => {
                let verdict = run.observer.verdict();
                let kin = run
                    .kin
                    .as_ref()
                    .or_else(|| verdict.filter(|run| run.arm() == Arm::Kin));
                let failure = kin
                    .filter(|trial| !trial.passed())
                    .or(verdict)
                    .and_then(|trial| match trial.outcome() {
                        ArmOutcome::Failed(reason) => Some(reason),
                        ArmOutcome::Passed => None,
                    });
                let status = match run.passed {
                    Some(true) => "won",
                    Some(false) => "lost",
                    None if verdict.is_some() => "intermission",
                    None => "running",
                };
                let progress = run.observer.progress();
                json!({
                    "scenario": "cannibal",
                    "status": status,
                    "reason": failure,
                    "completed_ticks": progress.committed_ticks,
                    "protected_offspring": kin.map(ArmVerdict::passed),
                    "cannibal": progress,
                })
            }
            Self::Leviathan(observer) => {
                let (status, reason) = match observer.verdict() {
                    LeviathanVerdict::InProgress => ("running", None),
                    LeviathanVerdict::Won { .. } => ("won", None),
                    LeviathanVerdict::Lost { reason } => ("lost", Some(reason)),
                };
                json!({
                    "scenario": "leviathan",
                    "status": status,
                    "reason": reason,
                    "completed_ticks": observer.progress().elapsed,
                    "leviathan": observer.progress(),
                })
            }
        }
    }
}
