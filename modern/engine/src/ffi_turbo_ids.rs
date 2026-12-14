//! Translate only typed organism references. Other ids (species, obstacles,
//! memory addresses and graph slots) have independent namespaces.
use super::{EngineCommand, OrganismIdCommand};
use crate::{Engine, EngineError, OrganismId};
use serde::Deserialize;
use serde_json::Value;

impl EngineCommand {
    /// Translate against the still-live session before a CPU edit, including
    /// nested references. A stale input must never select a recycled CPU slot.
    pub(super) fn resolve_turbo_ids(&mut self, engine: &Engine) -> Result<(), EngineError> {
        let resolve = |slot: &mut u32, generation: &mut u32| -> Result<(), EngineError> {
            let cpu = engine.live_cpu_id(OrganismId::new(*slot, *generation))?;
            *slot = cpu.slot();
            *generation = cpu.generation();
            Ok(())
        };
        let resolve_key = |id: &mut OrganismIdCommand| resolve(&mut id.slot, &mut id.generation);
        match self {
            Self::Remove { slot, generation }
            | Self::MoveOrganism {
                slot, generation, ..
            }
            | Self::CloneOrganism {
                slot, generation, ..
            }
            | Self::ReplaceDna {
                slot, generation, ..
            }
            | Self::ReadRobotTag { slot, generation }
            | Self::SetRobotTag {
                slot, generation, ..
            }
            | Self::ExportDna {
                slot, generation, ..
            }
            | Self::ReadRobotDna {
                slot, generation, ..
            }
            | Self::CompareLiveParentDna {
                slot, generation, ..
            }
            | Self::RenameRobotFounder {
                slot, generation, ..
            }
            | Self::ListLegacyOrganismGroup { slot, generation }
            | Self::ReproduceNativeRobotInfo { slot, generation }
            | Self::UpdateOrganismMutationProfile {
                slot, generation, ..
            }
            | Self::SetOrganismColor {
                slot, generation, ..
            }
            | Self::MakeNewSpecies {
                slot, generation, ..
            }
            | Self::ForkRobotAndDescendants { slot, generation }
            | Self::SetPlayerBotKey {
                slot, generation, ..
            }
            | Self::SetOrganismMemory {
                slot, generation, ..
            }
            | Self::SetOrganismEnergy {
                slot, generation, ..
            }
            | Self::SetNativeConsoleEnergy {
                slot, generation, ..
            }
            | Self::SetOrganismAim {
                slot, generation, ..
            } => resolve(slot, generation)?,
            Self::RemoveMany { organisms, .. } | Self::ExportOrganismGroup { organisms } => {
                organisms.iter_mut().try_for_each(resolve_key)?;
            }
            Self::DragHighlightedRobots {
                anchor,
                grabbed,
                placements,
            } => {
                resolve_key(anchor)?;
                resolve_key(grabbed)?;
                for placement in placements {
                    resolve_key(&mut placement.id)?;
                }
            }
            Self::ManualReproduce {
                first_slot,
                first_generation,
                second_slot,
                second_generation,
                ..
            } => {
                resolve(first_slot, first_generation)?;
                if let (Some(slot), Some(generation)) = (second_slot, second_generation) {
                    resolve(slot, generation)?;
                }
            }
            Self::SetPlayerBotTargets { focus, highlights } => {
                focus
                    .iter_mut()
                    .chain(highlights)
                    .try_for_each(resolve_key)?;
            }
            Self::ConfigureGeneActivationWatch { focus, .. }
            | Self::ConfigureNativePostDnaMemoryWatch { focus, .. }
            | Self::ConfigurePlayerBot { focus, .. } => {
                focus.iter_mut().try_for_each(resolve_key)?
            }
            Self::ResolveMemoryAddress {
                focus: Some(id), ..
            } => *id = engine.live_cpu_id(*id)?,
            Self::Tick {
                console_focuses, ..
            } => {
                for id in console_focuses {
                    *id = engine.live_cpu_id(*id)?;
                }
            }
            _ => {}
        }
        Ok(())
    }
}

/// Keep the locations of replies that carry live ids. The edit may have
/// rebuilt the session, so these use the *new* map, never the input map.
pub(super) enum ReplyIds {
    Single,
    Selection,
    Family,
    Group,
}

impl ReplyIds {
    pub(super) fn collect(commands: &[EngineCommand]) -> Vec<(usize, Self)> {
        commands
            .iter()
            .enumerate()
            .filter_map(|(index, command)| {
                let kind = match command {
                    EngineCommand::ImportDna { .. }
                    | EngineCommand::CloneOrganism { .. }
                    | EngineCommand::ReproduceNativeRobotInfo { .. }
                    | EngineCommand::ManualReproduce { .. }
                    | EngineCommand::FindBestRobot { .. } => Self::Single,
                    EngineCommand::SelectBestRobot { .. } => Self::Selection,
                    EngineCommand::CompareLiveParentDna { .. } => Self::Family,
                    EngineCommand::ListLegacyOrganismGroup { .. } => Self::Group,
                    _ => return None,
                };
                Some((index, kind))
            })
            .collect()
    }

    pub(super) fn present(self, engine: &Engine, value: &mut Value) {
        let present_id = |value: &mut Value| {
            if let Ok(id) = OrganismId::deserialize(&*value)
                && let Some(display) = engine.live_display_id(id)
            {
                value["slot"] = display.slot().into();
                value["generation"] = display.generation().into();
            }
        };
        match self {
            Self::Single => present_id(value),
            Self::Selection => {
                if let Some(selected) = value.get_mut("selected") {
                    present_id(selected);
                }
            }
            Self::Family => {
                for key in ["child", "parent"] {
                    if let Some(actor) = value.get_mut(key) {
                        present_id(actor);
                    }
                }
            }
            Self::Group => {
                if let Some(members) = value.as_array_mut() {
                    members.iter_mut().for_each(present_id);
                }
            }
        }
    }
}
