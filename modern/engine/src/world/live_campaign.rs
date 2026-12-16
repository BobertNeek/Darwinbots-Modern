use super::divided_fen::{DividedFen, FenAction};
use crate::campaign_cannibal::{
    Arm, ArmOutcome, ArmVerdict, CannibalObserver, PreTick, prepare_room, reduce_pair,
};
use crate::campaign_leviathan::{
    EXTRACTION_LIMIT, ExtractionRun, LeviathanBeforeTick, LeviathanObserver, LeviathanVerdict,
    prepare_leviathan_channel, prepare_leviathan_source,
};
use crate::campaign_pandemic::{
    PANDEMIC_DEADLINE, PANDEMIC_HOLD_TICKS, PANDEMIC_MIN_SLIME, PANDEMIC_MIN_SURVIVORS,
    PandemicObserver, PandemicVerdict, load_pandemic_attempt,
};
use crate::campaign_symbiosis::{
    SYMBIOSIS_DEADLINE, SYMBIOSIS_HOLD_TICKS, SymbiosisObserver, SymbiosisVerdict,
    load_symbiosis_attempt,
};
use crate::nursery::{
    BLACKOUT_CYCLES, BLACKOUT_UPKEEP, CULTURE_DEADLINE, CULTURE_POPULATION, CulturePhase,
    FAMILY_CYCLES, NurseryObserver, NurseryVerdict, RECOVERY_DEADLINE, RECOVERY_RESERVE,
    checkpoint_digest, load_attempt,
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
    NurseryCulture,
    Cannibal,
    CannibalFieldwork,
    Leviathan,
    LeviathanFieldwork,
    Pandemic,
    Symbiosis,
    DividedFen,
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
    Leviathan(Box<LeviathanRun>),
    Pandemic(Box<PandemicObserver>),
    Symbiosis(Box<SymbiosisObserver>),
    Fen(Box<DividedFen>),
}

struct CampaignOpening {
    checkpoint: Vec<u8>,
    dna: String,
}

impl CampaignOpening {
    fn with_revision(self: &Arc<Self>, replacement: Option<&str>) -> Arc<Self> {
        match replacement {
            Some(dna) => Arc::new(Self {
                checkpoint: self.checkpoint.clone(),
                dna: dna.to_owned(),
            }),
            None => Arc::clone(self),
        }
    }
}

#[derive(Clone)]
struct CannibalRun {
    opening: Arc<CampaignOpening>,
    observer: CannibalObserver,
    kin: Option<ArmVerdict>,
    passed: Option<bool>,
    fieldwork: bool,
    contested: bool,
}

#[derive(Clone)]
struct LeviathanRun {
    observer: LeviathanObserver,
    fieldwork: Option<Arc<CampaignOpening>>,
    channel: bool,
    extraction: Option<ExtractionRun>,
}

impl LeviathanRun {
    fn survey_complete(&self) -> bool {
        self.fieldwork.is_some()
            && !self.channel
            && self.observer.progress().first_payment_tick.is_some()
            && self.observer.progress().player_vitals.is_some()
            && !matches!(self.observer.verdict(), LeviathanVerdict::Lost { .. })
    }

    fn can_enter_channel(&self) -> bool {
        self.survey_complete()
            || self.channel
                && (matches!(self.observer.verdict(), LeviathanVerdict::Lost { .. })
                    || self
                        .extraction
                        .as_ref()
                        .is_some_and(|run| matches!(run.outcome, Some(Err(_)))))
    }

    fn extraction_ready(&self) -> bool {
        self.channel
            && self.extraction.is_none()
            && matches!(self.observer.verdict(), LeviathanVerdict::Won { .. })
    }

    fn finished(&self) -> bool {
        if let Some(run) = &self.extraction {
            return run.outcome.is_some();
        }
        !self.survey_complete()
            && !self.extraction_ready()
            && self.observer.verdict() != LeviathanVerdict::InProgress
    }
}

pub(super) enum CampaignBeforeTick {
    Nursery,
    Cannibal(PreTick),
    Leviathan(LeviathanBeforeTick),
    Extraction,
    Pandemic,
    Symbiosis,
    Fen,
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
            CampaignScenario::DividedFen => {
                const SEAL: &str =
                    "15c57568f75dc50f130fbe9d9a4faf606b18a0bc63bc4b1ff49ad3657784cec8";
                if !SEAL.eq_ignore_ascii_case(digest) {
                    return Err(EngineError::InvalidSave(
                        "The Divided Fen opening does not match its seal".into(),
                    ));
                }
                let (world, observer, _) = load_attempt(checkpoint, SEAL, dna)
                    .map_err(|error| EngineError::Invariant(error.to_string()))?;
                let observer = DividedFen::new(observer, world.config.metabolism_cost);
                (world, CampaignRun::Fen(Box::new(observer)))
            }
            CampaignScenario::Nursery | CampaignScenario::NurseryCulture => {
                let (world, mut observer, _) = load_attempt(checkpoint, digest, dna)
                    .map_err(|error| EngineError::Invariant(error.to_string()))?;
                if matches!(scenario, CampaignScenario::NurseryCulture) {
                    observer.enable_culture(world.config.metabolism_cost);
                }
                (world, CampaignRun::Nursery(observer))
            }
            CampaignScenario::Cannibal | CampaignScenario::CannibalFieldwork => {
                let seal = checkpoint_digest(checkpoint);
                if !seal.eq_ignore_ascii_case(digest) || !CANNIBAL_PONDS.contains(&seal.as_str()) {
                    return Err(EngineError::InvalidSave(
                        "Cannibal checkpoint SHA-256 mismatch".into(),
                    ));
                }
                let (world, observer) = prepare_room(checkpoint, dna, Arm::Kin, false)
                    .map_err(|error| EngineError::Invariant(error.to_string()))?;
                (
                    world,
                    CampaignRun::Cannibal(Box::new(CannibalRun {
                        opening: Arc::new(CampaignOpening {
                            checkpoint: checkpoint.to_vec(),
                            dna: dna.to_owned(),
                        }),
                        observer,
                        kin: None,
                        passed: None,
                        fieldwork: matches!(scenario, CampaignScenario::CannibalFieldwork),
                        contested: false,
                    })),
                )
            }
            CampaignScenario::Leviathan | CampaignScenario::LeviathanFieldwork => {
                if !checkpoint_digest(checkpoint).eq_ignore_ascii_case(digest) {
                    return Err(EngineError::InvalidSave(
                        "Leviathan checkpoint SHA-256 mismatch".into(),
                    ));
                }
                let (world, observer) = prepare_leviathan_source(checkpoint, dna)?;
                let fieldwork =
                    matches!(scenario, CampaignScenario::LeviathanFieldwork).then(|| {
                        Arc::new(CampaignOpening {
                            checkpoint: checkpoint.to_vec(),
                            dna: dna.to_owned(),
                        })
                    });
                (
                    world,
                    CampaignRun::Leviathan(Box::new(LeviathanRun {
                        observer,
                        fieldwork,
                        channel: false,
                        extraction: None,
                    })),
                )
            }
            CampaignScenario::Pandemic => {
                if !digest.is_empty() && !checkpoint_digest(checkpoint).eq_ignore_ascii_case(digest)
                {
                    return Err(EngineError::InvalidSave(
                        "Pandemic checkpoint SHA-256 mismatch".into(),
                    ));
                }
                let (world, observer) = load_pandemic_attempt(checkpoint, dna)?;
                (world, CampaignRun::Pandemic(Box::new(observer)))
            }
            CampaignScenario::Symbiosis => {
                if !digest.is_empty() && !checkpoint_digest(checkpoint).eq_ignore_ascii_case(digest)
                {
                    return Err(EngineError::InvalidSave(
                        "Symbiosis checkpoint SHA-256 mismatch".into(),
                    ));
                }
                let (world, observer) = load_symbiosis_attempt(checkpoint, dna)?;
                (world, CampaignRun::Symbiosis(Box::new(observer)))
            }
        };
        world.live_campaign = Some(LiveCampaignAttempt {
            run,
            invalid_reason: None,
        });
        Ok(world)
    }

    pub(crate) fn apply_fen_action(&self, action: &FenAction) -> Result<Self, EngineError> {
        let unavailable = || EngineError::Invariant("No active Divided Fen expedition".into());
        let mut candidate = self.fork_cpu_command_candidate()?.ok_or_else(unavailable)?;
        let Some(mut attempt) = candidate.live_campaign.take() else {
            return Err(unavailable());
        };
        let CampaignRun::Fen(fen) = &mut attempt.run else {
            return Err(unavailable());
        };
        if attempt.invalid_reason.is_some() {
            return Err(unavailable());
        }
        fen.apply(&mut candidate, action)?;
        candidate.live_campaign = Some(attempt);
        Ok(candidate)
    }

    pub(crate) fn continue_campaign_attempt(
        &self,
        revised_dna: Option<&str>,
    ) -> Result<Self, EngineError> {
        let unavailable = || EngineError::Invariant("No campaign stage is ready to start".into());
        if let Some(LiveCampaignAttempt {
            run: CampaignRun::Nursery(observer),
            invalid_reason: None,
        }) = &self.live_campaign
            && observer.culture().is_some_and(|culture| culture.waiting())
        {
            if revised_dna.is_some() {
                return Err(EngineError::Invariant(
                    "The same culture must survive and recover".into(),
                ));
            }
            let mut world = self.fork_cpu_command_candidate()?.ok_or_else(unavailable)?;
            let Some(LiveCampaignAttempt {
                run: CampaignRun::Nursery(observer),
                ..
            }) = &mut world.live_campaign
            else {
                return Err(unavailable());
            };
            let phase = observer.continue_culture().ok_or_else(unavailable)?;
            let restoring = phase == CulturePhase::Recovery;
            let baseline_metabolism = observer
                .culture()
                .ok_or_else(unavailable)?
                .baseline_metabolism;
            world.config.metabolism_cost = if restoring {
                baseline_metabolism
            } else {
                baseline_metabolism.saturating_add(BLACKOUT_UPKEEP)
            };
            world.config.vegetation.daytime = restoring;
            world.remember_native_sun_indicator(restoring);
            if restoring {
                // Recovery uses the laboratory's wide lamp, so a viable colony
                // can demonstrably recover regardless of the old moving edge.
                world.config.vegetation.weather_enabled = false;
                world.config.vegetation.sun_on_random = false;
                world.config.vegetation.max_energy_per_tick = 2_400;
                world.vegetation_runtime.open_recovery_lamp();
            }
            world.publish_snapshot();
            return Ok(world);
        }
        if let Some(LiveCampaignAttempt {
            run: CampaignRun::Leviathan(current),
            invalid_reason: None,
        }) = &self.live_campaign
            && current.extraction_ready()
        {
            if revised_dna.is_some() {
                return Err(EngineError::Invariant(
                    "Extract the same cell that fought in the channel".into(),
                ));
            }
            let mut world = self.fork_cpu_command_candidate()?.ok_or_else(unavailable)?;
            let extraction = ExtractionRun::open(&mut world, current.observer.progress().player)?;
            let Some(LiveCampaignAttempt {
                run: CampaignRun::Leviathan(run),
                ..
            }) = &mut world.live_campaign
            else {
                return Err(unavailable());
            };
            run.extraction = Some(extraction);
            return Ok(world);
        }
        if let Some(LiveCampaignAttempt {
            run: CampaignRun::Leviathan(current),
            invalid_reason: None,
        }) = &self.live_campaign
            && let Some(opening) = current
                .fieldwork
                .as_ref()
                .filter(|_| current.can_enter_channel())
        {
            let dna = revised_dna.unwrap_or(&opening.dna);
            let (mut world, observer) = prepare_leviathan_channel(&opening.checkpoint, dna)?;
            // The channel is viscous. The native speed cap makes crossing under
            // fire and leaving with a reserve part of the same fight.
            world.config.physics.max_velocity = 9.0;
            world.config.metabolism_cost = world.config.metabolism_cost.saturating_add(1);
            world.publish_snapshot();
            world.live_campaign = Some(LiveCampaignAttempt {
                run: CampaignRun::Leviathan(Box::new(LeviathanRun {
                    observer,
                    fieldwork: Some(opening.with_revision(revised_dna)),
                    channel: true,
                    extraction: None,
                })),
                invalid_reason: None,
            });
            return Ok(world);
        }
        let Some(LiveCampaignAttempt {
            run: CampaignRun::Cannibal(current),
            invalid_reason: None,
        }) = &self.live_campaign
        else {
            return Err(unavailable());
        };
        let (arm, kin, contested) = match current.observer.verdict() {
            Some(verdict) if verdict.arm() == Arm::Kin => {
                (Arm::Stranger, Some(verdict.clone()), current.contested)
            }
            Some(_) if current.fieldwork && !current.contested && current.passed == Some(true) => {
                (Arm::Kin, None, true)
            }
            Some(_) if current.fieldwork && current.contested && current.passed == Some(false) => {
                (Arm::Kin, None, true)
            }
            _ => return Err(unavailable()),
        };
        if revised_dna.is_some() && arm != Arm::Kin {
            return Err(EngineError::Invariant(
                "Use the same DNA for both trials in this lane".into(),
            ));
        }
        let (mut world, observer) = prepare_room(
            &current.opening.checkpoint,
            revised_dna.unwrap_or(&current.opening.dna),
            arm,
            contested,
        )
        .map_err(|error| EngineError::Invariant(error.to_string()))?;
        world.live_campaign = Some(LiveCampaignAttempt {
            run: CampaignRun::Cannibal(Box::new(CannibalRun {
                opening: current.opening.with_revision(revised_dna),
                observer,
                kin,
                passed: None,
                fieldwork: current.fieldwork,
                contested,
            })),
            invalid_reason: None,
        });
        Ok(world)
    }

    pub(crate) fn campaign_starter(&self) -> Option<OrganismId> {
        Some(match &self.live_campaign.as_ref()?.run {
            CampaignRun::Nursery(observer) => observer.founder_id(),
            CampaignRun::Cannibal(run) => run.observer.starter_id(),
            CampaignRun::Leviathan(run) => run.observer.progress().player,
            CampaignRun::Pandemic(_) | CampaignRun::Symbiosis(_) => {
                self.snapshot
                    .organisms
                    .iter()
                    .find(|o| o.flags.exists && !o.flags.corpse && !o.vegetable)
                    .map(|o| o.id)?
            }
            CampaignRun::Fen(run) => run.starter(),
        })
    }

    pub(super) fn campaign_paused(&self) -> bool {
        self.live_campaign.as_ref().is_some_and(|attempt| {
            attempt.invalid_reason.is_some()
                || match &attempt.run {
                    CampaignRun::Nursery(observer) => {
                        observer.verdict().is_some()
                            || observer.culture().is_some_and(|culture| culture.waiting())
                    }
                    CampaignRun::Cannibal(run) => run.observer.verdict().is_some(),
                    CampaignRun::Leviathan(run) => {
                        run.survey_complete() || run.extraction_ready() || run.finished()
                    }
                    CampaignRun::Pandemic(run) => run.verdict() != PandemicVerdict::InProgress,
                    CampaignRun::Symbiosis(run) => run.verdict() != SymbiosisVerdict::InProgress,
                    CampaignRun::Fen(run) => run.paused(),
                }
        })
    }

    pub(crate) fn invalidate_campaign(&mut self, reason: &str) {
        if let Some(attempt) = self.live_campaign.as_mut() {
            let finished = match &attempt.run {
                CampaignRun::Nursery(observer) => observer.verdict().is_some(),
                CampaignRun::Cannibal(run) => {
                    run.passed.is_some()
                        && !(run.fieldwork && !run.contested && run.passed == Some(true))
                }
                CampaignRun::Leviathan(run) => run.finished(),
                CampaignRun::Pandemic(run) => run.verdict() != PandemicVerdict::InProgress,
                CampaignRun::Symbiosis(run) => run.verdict() != SymbiosisVerdict::InProgress,
                CampaignRun::Fen(run) => run.finished(),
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
            CampaignRun::Fen(_) => CampaignBeforeTick::Fen,
            CampaignRun::Nursery(_) => CampaignBeforeTick::Nursery,
            CampaignRun::Pandemic(_) => CampaignBeforeTick::Pandemic,
            CampaignRun::Symbiosis(_) => CampaignBeforeTick::Symbiosis,
            CampaignRun::Cannibal(run) => CampaignBeforeTick::Cannibal(
                run.observer
                    .capture(self)
                    .map_err(|error| error.to_string())?,
            ),
            CampaignRun::Leviathan(run) if run.extraction.is_some() => {
                CampaignBeforeTick::Extraction
            }
            CampaignRun::Leviathan(run) => CampaignBeforeTick::Leviathan(
                run.observer
                    .capture_pre_tick(&self.snapshot)
                    .map_err(|error| error.to_string())?,
            ),
        }))
    }

    pub(super) fn observe_campaign_commit(
        &mut self,
        before: CampaignBeforeTick,
        trace: Option<&CycleTrace>,
        sunlight: u64,
    ) {
        let Some(attempt) = self.live_campaign.as_mut() else {
            return;
        };
        let result = trace
            .ok_or_else(|| "campaign commit has no native trace".to_owned())
            .and_then(|trace| attempt.run.advance(before, &self.snapshot, trace, sunlight));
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
        sunlight: u64,
    ) -> Result<(), String> {
        match (self, before) {
            (Self::Fen(run), CampaignBeforeTick::Fen) => run.advance(snapshot, trace, sunlight),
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
            (Self::Leviathan(run), CampaignBeforeTick::Leviathan(before)) => run
                .observer
                .advance(before, snapshot, trace)
                .map(|_| ())
                .map_err(|error| error.to_string()),
            (Self::Leviathan(run), CampaignBeforeTick::Extraction) => run
                .extraction
                .as_mut()
                .ok_or_else(|| "Campaign extraction did not start".to_owned())?
                .advance(snapshot, trace),
            (Self::Pandemic(run), CampaignBeforeTick::Pandemic) => {
                run.advance(snapshot);
                Ok(())
            }
            (Self::Symbiosis(run), CampaignBeforeTick::Symbiosis) => {
                run.advance(snapshot);
                Ok(())
            }
            _ => Err("campaign sample belongs to a different mission".into()),
        }
    }

    fn progress(&self) -> Value {
        match self {
            Self::Fen(run) => run.progress(),
            Self::Pandemic(run) => {
                let (status, reason) = match run.verdict() {
                    PandemicVerdict::InProgress => ("running", None),
                    PandemicVerdict::Won { .. } => ("won", None),
                    PandemicVerdict::Lost { reason, .. } => ("lost", Some(reason)),
                };
                json!({
                    "scenario": "pandemic",
                    "status": status,
                    "reason": reason,
                    "completed_ticks": run.elapsed(),
                    "family_cycles": run.healthy_streak(),
                    "family_cycles_required": PANDEMIC_HOLD_TICKS,
                    "deadline": PANDEMIC_DEADLINE,
                    "min_survivors": PANDEMIC_MIN_SURVIVORS,
                    "viruses_observed": run.viruses_observed(),
                    "max_slime": run.max_slime_observed(),
                    "protected_cells": run.protected(),
                    "required_slime": PANDEMIC_MIN_SLIME,
                    "vectors": run.vectors(),
                })
            }
            Self::Symbiosis(run) => {
                let (status, reason) = match run.verdict() {
                    SymbiosisVerdict::InProgress => ("running", None),
                    SymbiosisVerdict::Won { .. } => ("won", None),
                    SymbiosisVerdict::Lost { reason, .. } => ("lost", Some(reason)),
                };
                json!({
                    "scenario": "symbiosis",
                    "status": status,
                    "reason": reason,
                    "completed_ticks": run.elapsed(),
                    "family_cycles": run.multibot_streak(),
                    "family_cycles_required": SYMBIOSIS_HOLD_TICKS,
                    "deadline": SYMBIOSIS_DEADLINE,
                    "peak_hardened_ties": run.peak_hardened_ties(),
                })
            }
            Self::Nursery(observer) => {
                let (status, reason) = match observer.verdict() {
                    Some(NurseryVerdict::Won) => ("won", None),
                    Some(NurseryVerdict::Lost(reason)) => ("lost", Some(reason)),
                    None if observer.culture().is_some_and(|culture| culture.waiting()) => {
                        ("intermission", None)
                    }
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
                    "nursery_culture": observer.culture().map(|culture| json!({
                        "phase": culture.phase,
                        "phase_ticks": culture.phase_ticks,
                        "phase_limit": match culture.phase {
                            CulturePhase::Establish | CulturePhase::ReadyForBlackout => CULTURE_DEADLINE,
                            CulturePhase::Blackout | CulturePhase::ReadyForRecovery => BLACKOUT_CYCLES,
                            CulturePhase::Recovery => RECOVERY_DEADLINE,
                        },
                        "living": culture.living,
                        "target_population": match culture.phase {
                            CulturePhase::Blackout | CulturePhase::ReadyForRecovery => 3,
                            _ => CULTURE_POPULATION,
                        },
                        "reserve_recovered": culture.reserve_recovered,
                        "reserve_required": RECOVERY_RESERVE,
                        "extra_upkeep": BLACKOUT_UPKEEP,
                        "new_births": culture.new_births,
                    })),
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
                let chamber_ready = run.fieldwork && !run.contested && run.passed == Some(true);
                let status = match run.passed {
                    Some(true) if chamber_ready => "intermission",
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
                    "stage": run.fieldwork.then_some(if run.contested { "contested_lane" } else { "examine_the_signal" }),
                    "next_action": if chamber_ready {
                        Some("enter_contested_lane")
                    } else if run.contested && run.passed == Some(false) {
                        Some("retry_contested_lane")
                    } else {
                        None
                    },
                    "required_returns": if run.contested { 2 } else { 1 },
                })
            }
            Self::Leviathan(run) => {
                if let Some(extraction) = &run.extraction {
                    let (status, reason) = match extraction.outcome {
                        Some(Ok(())) => ("won", None),
                        Some(Err(reason)) => ("lost", Some(reason)),
                        None => ("running", None),
                    };
                    return json!({
                        "scenario": "leviathan",
                        "status": status,
                        "reason": reason,
                        "completed_ticks": extraction.elapsed,
                        "stage": "extract_the_starter",
                        "next_action": run.can_enter_channel().then_some("retry_armored_channel"),
                        "extraction": extraction,
                        "extraction_limit": EXTRACTION_LIMIT,
                    });
                }
                let (status, reason) = match run.observer.verdict() {
                    _ if run.survey_complete() || run.extraction_ready() => ("intermission", None),
                    LeviathanVerdict::InProgress => ("running", None),
                    LeviathanVerdict::Won { .. } => ("won", None),
                    LeviathanVerdict::Lost { reason } => ("lost", Some(reason)),
                };
                json!({
                    "scenario": "leviathan",
                    "status": status,
                    "reason": reason,
                    "completed_ticks": run.observer.progress().elapsed,
                    "leviathan": run.observer.progress(),
                    "stage": run.fieldwork.as_ref().map(|_| if run.channel { "armored_channel" } else { "test_a_route" }),
                    "next_action": if run.extraction_ready() { Some("begin_extraction") } else {
                        run.can_enter_channel().then_some(if run.channel {
                            "retry_armored_channel"
                        } else {
                            "enter_armored_channel"
                        })
                    },
                })
            }
        }
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn fieldwork_cannot_skip_an_opening_or_qualify_a_passive_founder() {
        let fixtures = [
            (
                CampaignScenario::NurseryCulture,
                &include_bytes!("../../../campaign/m1/nursery/nursery.db3s")[..],
            ),
            (
                CampaignScenario::CannibalFieldwork,
                &include_bytes!("../../../campaign/m1/cannibal/pond.db3s")[..],
            ),
            (
                CampaignScenario::LeviathanFieldwork,
                &include_bytes!("../../../campaign/m1/leviathan/pond.db3s")[..],
            ),
        ];
        for (scenario, bytes) in fixtures {
            let mut world = Engine::from_campaign_attempt(
                scenario,
                bytes,
                &checkpoint_digest(bytes),
                "start stop end",
            )
            .expect("admit the packaged opening");
            assert!(world.continue_campaign_attempt(None).is_err());
            for _ in 0..CULTURE_DEADLINE {
                if world.campaign_paused() {
                    break;
                }
                world.tick().expect("native CPU campaign tick");
            }
            assert!(world.campaign_paused());
            if matches!(scenario, CampaignScenario::CannibalFieldwork) {
                assert!(
                    world
                        .continue_campaign_attempt(Some("start stop end"))
                        .is_err()
                );
                world = world
                    .continue_campaign_attempt(None)
                    .expect("same DNA in the feeding trial");
                for _ in 0..20 {
                    if world.campaign_paused() {
                        break;
                    }
                    world.tick().expect("native CPU feeding trial tick");
                }
            }
            assert_eq!(world.campaign_progress().unwrap()["status"], "lost");
            assert!(world.continue_campaign_attempt(None).is_err());
        }
    }
}
