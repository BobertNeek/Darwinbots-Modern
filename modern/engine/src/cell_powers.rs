use std::collections::HashMap;
use std::f32::consts::PI;

use serde::{Deserialize, Serialize};

use crate::{LegacyDna, OrganismId, TokenClass, VmMemory};

// ── 5th-Grade-Friendly Cellular Game-Mechanic Sysvars (934..=951) ────────────
pub const MEM_HAIRS: i32 = 934;       // Tiny Swim Hairs density (0..=3)
pub const MEM_HAIR_PULL: i32 = 935;   // Food Puller suction toggle (0/1)
pub const MEM_DROP_SCENT: i32 = 936;  // Drop scent puff (1=Food, 2=Danger, 3=Home)
pub const MEM_SMELL_FOOD: i32 = 937;  // Sensor: food scent strength nearby (0..=1000)
pub const MEM_SMELL_DANGER: i32 = 938;// Sensor: danger scent strength nearby (0..=1000)
pub const MEM_SMELL_TURN: i32 = 939;  // Sensor: turn hint toward food / away from danger (-100..=100)
pub const MEM_STEAL_SUN: i32 = 940;   // Solar Thief toggle (0/1: steal chloroplasts from plants)
pub const MEM_SLEEP: i32 = 941;       // Hibernation Shell toggle (0/1: curled resting pod)
pub const MEM_HARPOON: i32 = 942;     // Sticky Harpoon fire power (0..=100)
pub const MEM_HARPOON_DIR: i32 = 943; // Sticky Harpoon aim offset (-628..=628)
pub const MEM_ARM: i32 = 944;         // Stretchy Arm toggle (0/1)
pub const MEM_ARM_DIR: i32 = 945;     // Stretchy Arm reach direction offset (-628..=628)
pub const MEM_PACK_COUNT: i32 = 946;  // Sensor: count of same-species friends nearby
pub const MEM_NEST_GLUE: i32 = 947;   // Sticky Slime Nest anchor toggle (0/1)
pub const MEM_BUBBLES: i32 = 948;     // Air Bubbles float level (0..=100)
pub const MEM_SHARE_GENE: i32 = 949;  // Gene Buddy: friendly gene slot to copy to neighbor (1..=12)
pub const MEM_GLOW: i32 = 950;        // Glow Flash startle light strength (0..=100)
pub const MEM_DISGUISE: i32 = 951;    // Color Disguise toggle (0/1: copy nearest cell's color)

pub const SCENT_FOOD: u8 = 1;
pub const SCENT_DANGER: u8 = 2;
pub const SCENT_HOME: u8 = 3;

const MAX_SCENT_PUFFS: usize = 180;
const DB2_UNITS_PER_RAD: f32 = 200.0;

/// Visual + gameplay snapshot of an organism's active cellular powers.
#[derive(Clone, Debug, Default, PartialEq, Serialize, Deserialize)]
pub struct CellPowersSnapshot {
    #[serde(default)]
    pub hairs: u8,
    #[serde(default)]
    pub hair_pull: bool,
    #[serde(default)]
    pub sleeping: bool,
    #[serde(default, skip_serializing_if = "Option::is_none")]
    pub arm_angle_rad: Option<f32>,
    #[serde(default)]
    pub nest_glued: bool,
    #[serde(default)]
    pub bubbles: u8,
    #[serde(default)]
    pub glow: u8,
    #[serde(default, skip_serializing_if = "Option::is_none")]
    pub disguise_color: Option<u32>,
    #[serde(default)]
    pub stolen_solar: bool,
    #[serde(default, skip_serializing_if = "Option::is_none")]
    pub harpoon_target: Option<[f32; 2]>,
    #[serde(default, skip_serializing_if = "Option::is_none")]
    pub gene_share_target: Option<[f32; 2]>,
}

impl CellPowersSnapshot {
    pub fn is_default(&self) -> bool {
        self.hairs == 0
            && !self.hair_pull
            && !self.sleeping
            && self.arm_angle_rad.is_none()
            && !self.nest_glued
            && self.bubbles == 0
            && self.glow == 0
            && self.disguise_color.is_none()
            && !self.stolen_solar
            && self.harpoon_target.is_none()
            && self.gene_share_target.is_none()
    }
}

/// Drifting chemical scent puff in the pond (Food, Danger, or Home trail).
#[derive(Clone, Copy, Debug, PartialEq, Serialize, Deserialize)]
pub struct ScentPuffSnapshot {
    pub position: [f32; 2],
    pub kind: u8,
    pub strength: f32,
}

#[derive(Clone, Copy, Debug, Default)]
pub(crate) struct PerBotPowerTransient {
    pub harpoon_cooldown: u8,
    pub glow_cooldown: u8,
    pub share_cooldown: u8,
    pub harpoon_flash_ticks: u8,
    pub harpoon_target: Option<[f32; 2]>,
    pub share_flash_ticks: u8,
    pub share_target: Option<[f32; 2]>,
    pub disguise_color: Option<u32>,
    pub stolen_solar: bool,
}

#[derive(Clone, Debug, Default)]
pub(crate) struct CellPowersRuntime {
    pub scents: Vec<ScentPuffSnapshot>,
    pub transients: HashMap<OrganismId, PerBotPowerTransient>,
}

impl CellPowersRuntime {
    pub fn clear(&mut self) {
        self.scents.clear();
        self.transients.clear();
    }

    pub fn decay_scents(&mut self) {
        for puff in &mut self.scents {
            puff.strength -= 0.018;
        }
        self.scents.retain(|p| p.strength > 0.04);
    }

    pub fn emit_scent(&mut self, position: [f32; 2], kind: u8) {
        if self.scents.len() >= MAX_SCENT_PUFFS {
            self.scents.remove(0);
        }
        self.scents.push(ScentPuffSnapshot {
            position,
            kind,
            strength: 1.0,
        });
    }

    pub fn snapshot_for(&self, id: OrganismId, memory: &VmMemory, is_vegetable: bool, chloroplasts: f32) -> CellPowersSnapshot {
        let hairs = memory.read(MEM_HAIRS).clamp(0, 3) as u8;
        let hair_pull = hairs > 0 && memory.read(MEM_HAIR_PULL) > 0;
        let sleeping = memory.read(MEM_SLEEP) > 0;
        let arm_angle_rad = if memory.read(MEM_ARM) > 0 {
            Some(memory.read(MEM_ARM_DIR).clamp(-628, 628) as f32 / DB2_UNITS_PER_RAD)
        } else {
            None
        };
        let nest_glued = memory.read(MEM_NEST_GLUE) > 0 && memory.read(MEM_PACK_COUNT) >= 2;
        let bubbles = memory.read(MEM_BUBBLES).clamp(0, 100) as u8;
        let glow = memory.read(MEM_GLOW).clamp(0, 100) as u8;
        let transient = self.transients.get(&id);
        let disguise_color = if memory.read(MEM_DISGUISE) > 0 {
            transient.and_then(|t| t.disguise_color)
        } else {
            None
        };
        let stolen_solar = !is_vegetable && (chloroplasts > 20.0 || transient.is_some_and(|t| t.stolen_solar));
        let harpoon_target = transient
            .filter(|t| t.harpoon_flash_ticks > 0)
            .and_then(|t| t.harpoon_target);
        let gene_share_target = transient
            .filter(|t| t.share_flash_ticks > 0)
            .and_then(|t| t.share_target);

        CellPowersSnapshot {
            hairs,
            hair_pull,
            sleeping,
            arm_angle_rad,
            nest_glued,
            bubbles,
            glow,
            disguise_color,
            stolen_solar,
            harpoon_target,
            gene_share_target,
        }
    }
}

/// Returns true if a robot's memory touches any cellular power sysvar (`934..=951`).
pub fn uses_any_cell_power(memory: &VmMemory) -> bool {
    memory.read(MEM_HAIRS) > 0
        || memory.read(MEM_HAIR_PULL) > 0
        || memory.read(MEM_DROP_SCENT) > 0
        || memory.read(MEM_STEAL_SUN) > 0
        || memory.read(MEM_SLEEP) > 0
        || memory.read(MEM_HARPOON) > 0
        || memory.read(MEM_ARM) > 0
        || memory.read(MEM_NEST_GLUE) > 0
        || memory.read(MEM_BUBBLES) > 0
        || memory.read(MEM_SHARE_GENE) > 0
        || memory.read(MEM_GLOW) > 0
        || memory.read(MEM_DISGUISE) > 0
}

/// Computes local smell sensors (food, danger, and turn hint) from drifting scent puffs.
pub fn sample_scents(
    scents: &[ScentPuffSnapshot],
    position: [f32; 2],
    heading_rad: f32,
) -> (i32, i32, i32) {
    let (sin_h, cos_h) = heading_rad.sin_cos();
    let mut food_total = 0.0f32;
    let mut danger_total = 0.0f32;
    let mut steer_bias = 0.0f32;

    for puff in scents {
        let dx = puff.position[0] - position[0];
        let dy = puff.position[1] - position[1];
        let dist_sq = dx * dx + dy * dy;
        const MAX_SMELL_RANGE: f32 = 620.0;
        if dist_sq > MAX_SMELL_RANGE * MAX_SMELL_RANGE || dist_sq < 4.0 {
            continue;
        }
        let dist = dist_sq.sqrt();
        let weight = puff.strength * (1.0 - dist / MAX_SMELL_RANGE);
        // Cross product with heading gives left/right bearing in DB2 coordinates (Y down)
        let cross = cos_h * (-dy) - sin_h * dx;
        let side = (cross / dist).clamp(-1.0, 1.0);
        match puff.kind {
            SCENT_FOOD => {
                food_total += weight;
                steer_bias += side * weight * 120.0;
            }
            SCENT_DANGER => {
                danger_total += weight;
                // Danger scent pushes steering AWAY from the danger plume
                steer_bias -= side * weight * 140.0;
            }
            _ => {}
        }
    }

    (
        (food_total * 250.0).clamp(0.0, 1000.0) as i32,
        (danger_total * 250.0).clamp(0.0, 1000.0) as i32,
        steer_bias.clamp(-100.0, 100.0) as i32,
    )
}

/// Extracts gene `slot_1based` from donor DNA and appends it to recipient DNA if room remains.
pub fn try_copy_gene_to_recipient(donor: &LegacyDna, recipient: &LegacyDna, slot_1based: usize) -> Option<LegacyDna> {
    if slot_1based == 0 {
        return None;
    }
    let blocks = donor.blocks();
    let mut gene_index = 0usize;
    let mut start = None;
    let mut end = None;
    for (idx, block) in blocks.iter().enumerate() {
        if block.class == TokenClass::Flow && block.value == 1 {
            gene_index += 1;
            if gene_index == slot_1based {
                start = Some(idx);
            }
        } else if block.class == TokenClass::Flow && block.value == 4 && start.is_some() && end.is_none() {
            end = Some(idx);
            break;
        }
    }
    let (s, e) = (start?, end?);
    let slice = &blocks[s..=e];
    if slice.is_empty() || recipient.blocks().len() + slice.len() > crate::MAX_DNA_BLOCKS {
        return None;
    }
    // Skip if recipient already contains the exact gene sequence
    if recipient.blocks().windows(slice.len()).any(|w| w == slice) {
        return None;
    }
    let mut merged = recipient.blocks().to_vec();
    // Insert right before trailing `end` if present
    let insert_at = merged
        .iter()
        .rposition(|b| b.class == TokenClass::End)
        .unwrap_or(merged.len());
    merged.splice(insert_at..insert_at, slice.iter().cloned());
    Some(LegacyDna::from_legacy_blocks(merged))
}

/// Helper: shortest signed angular difference in `[-PI, PI]`.
pub fn angle_diff(a: f32, b: f32) -> f32 {
    let mut d = (a - b) % (2.0 * PI);
    if d > PI {
        d -= 2.0 * PI;
    } else if d < -PI {
        d += 2.0 * PI;
    }
    d
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn scent_sampling_steers_toward_food_and_away_from_danger() {
        let mut rt = CellPowersRuntime::default();
        rt.emit_scent([200.0, 80.0], SCENT_FOOD);
        let (food, danger, turn) = sample_scents(&rt.scents, [100.0, 100.0], 0.0);
        assert!(food > 0);
        assert_eq!(danger, 0);
        assert!(turn > 0, "food above-right should give positive turn hint, got {turn}");

        rt.clear();
        rt.emit_scent([200.0, 80.0], SCENT_DANGER);
        let (food2, danger2, turn2) = sample_scents(&rt.scents, [100.0, 100.0], 0.0);
        assert_eq!(food2, 0);
        assert!(danger2 > 0);
        assert!(turn2 < 0, "danger above-right should steer away (negative), got {turn2}");
    }

    #[test]
    fn gene_buddy_copies_unique_gene_without_duplicating() {
        let donor = LegacyDna::parse("cond *.nrg 1000 > start 20 .mkshell store stop end").unwrap();
        let recipient = LegacyDna::parse("cond *.nrg 5000 > start 35 .repro store stop end").unwrap();
        let upgraded = try_copy_gene_to_recipient(&donor, &recipient, 1).expect("should copy gene 1");
        assert!(upgraded.blocks().len() > recipient.blocks().len());
        // Copying the same gene a second time is a no-op
        assert!(try_copy_gene_to_recipient(&donor, &upgraded, 1).is_none());
    }

    #[test]
    fn cell_powers_snapshot_is_default_for_classic_bots() {
        let rt = CellPowersRuntime::default();
        let mem = VmMemory::default();
        let snap = rt.snapshot_for(OrganismId::new(0, 0), &mem, false, 0.0);
        assert!(snap.is_default());
    }
}
