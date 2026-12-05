use crate::nursery::{FAMILY_CYCLES, NurseryObserver, NurseryVerdict, load_attempt};
use crate::{CycleTrace, Engine, EngineError, OrganismId};
use serde_json::{Value, json};

#[derive(Clone)]
pub(super) struct LiveNurseryAttempt {
    observer: NurseryObserver,
    invalid_reason: Option<String>,
}

impl Engine {
    pub(crate) fn from_nursery_attempt(
        checkpoint: &[u8],
        digest: &str,
        dna: &str,
    ) -> Result<Self, EngineError> {
        if checkpoint.len() > 8 * 1024 * 1024 || dna.len() > 16 * 1024 {
            return Err(EngineError::Invariant(
                "Nursery input exceeds the scenario limits".into(),
            ));
        }
        let (mut world, observer, _) = load_attempt(checkpoint, digest, dna)
            .map_err(|error| EngineError::Invariant(error.to_string()))?;
        world.live_nursery = Some(LiveNurseryAttempt {
            observer,
            invalid_reason: None,
        });
        Ok(world)
    }

    pub(crate) fn nursery_founder(&self) -> Option<OrganismId> {
        self.live_nursery
            .as_ref()
            .map(|run| run.observer.founder_id())
    }

    pub(super) fn nursery_finished(&self) -> bool {
        self.live_nursery
            .as_ref()
            .is_some_and(|run| run.invalid_reason.is_some() || run.observer.verdict().is_some())
    }

    pub(crate) fn invalidate_nursery(&mut self, reason: &str) {
        if !self.nursery_finished()
            && let Some(run) = self.live_nursery.as_mut()
        {
            run.invalid_reason = Some(reason.to_owned());
        }
    }

    pub(super) fn observe_nursery_commit(&mut self, trace: &CycleTrace) {
        if let Some(run) = self.live_nursery.as_mut()
            && let Err(error) = run.observer.observe(&self.snapshot, trace)
        {
            run.invalid_reason = Some(error.to_string());
        }
    }

    pub(crate) fn nursery_progress(&self) -> Option<Value> {
        let run = self.live_nursery.as_ref()?;
        let (status, reason) = if let Some(reason) = run.invalid_reason.as_deref() {
            ("invalid", Some(reason))
        } else {
            match run.observer.verdict() {
                Some(NurseryVerdict::Won) => ("won", None),
                Some(NurseryVerdict::Lost(reason)) => ("lost", Some(reason)),
                None => ("running", None),
            }
        };
        Some(json!({
            "scenario": "nursery",
            "status": status,
            "reason": reason,
            "completed_ticks": run.observer.completed_ticks(),
            "family_cycles": run.observer.current_family_streak(),
            "family_cycles_required": FAMILY_CYCLES,
            "objectives": run.observer.objectives(),
        }))
    }
}
