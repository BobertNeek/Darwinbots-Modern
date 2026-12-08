use std::f32::consts::PI;

use serde::{Deserialize, Serialize};

use crate::physics::MovementInput;
use crate::VmMemory;

pub const MEM_FLAGELLA_COUNT: i32 = 930;
pub const MEM_FLAGELLA_ANGLE: i32 = 931;
pub const MEM_FLAGELLA_SPREAD: i32 = 932;
pub const MEM_FLAGELLA_BEAT: i32 = 933;

pub const MAX_FLAGELLA: usize = 6;
const DB2_UNITS_PER_RAD: f32 = 200.0;
const DEFAULT_MULTI_SPREAD_UNITS: f32 = 110.0;

/// Single biological flagellum mounted on an organism's membrane, resolved from DNA sysvars.
#[derive(Clone, Copy, Debug, PartialEq, Serialize, Deserialize)]
pub struct FlagellumSnapshot {
    /// Mounting angle in radians relative to the cell's nose (`0` = front, `PI` = rear tail).
    pub mount_angle_rad: f32,
    /// Visual/mechanical length multiplier (`0.75..1.15`).
    pub length_scale: f32,
}

/// Physics outcome produced by an organism's flagella on a single tick.
#[derive(Clone, Copy, Debug, Default, PartialEq)]
pub struct FlagellaPhysicsEffect {
    /// Additional world-space impulse to add to `pending_velocity`.
    pub extra_world_impulse: [f32; 2],
    /// Angular rotation delta (in DB2 aim units, `200 = 1 rad`) caused by asymmetric placement.
    pub aim_delta_units: f32,
    /// Additional metabolic energy cost for active flagellar beating.
    pub extra_energy_cost: f64,
}

/// Resolves mounted flagella from a robot's memory (`930..932`).
/// Returns an empty list for classic organisms that never set `.flagella`.
pub fn resolve_flagella(memory: &VmMemory) -> Vec<FlagellumSnapshot> {
    let count = memory.read(MEM_FLAGELLA_COUNT).clamp(0, MAX_FLAGELLA as i32) as usize;
    if count == 0 {
        return Vec::new();
    }

    let center_offset_units = memory.read(MEM_FLAGELLA_ANGLE).clamp(-628, 628) as f32;
    let raw_spread = memory.read(MEM_FLAGELLA_SPREAD).clamp(0, 628) as f32;
    let spread_units = if count > 1 && raw_spread == 0.0 {
        DEFAULT_MULTI_SPREAD_UNITS
    } else {
        raw_spread
    };
    let length_scale = (1.06 - (count.saturating_sub(1) as f32) * 0.055).clamp(0.76, 1.10);

    let half = (count as f32 - 1.0) * 0.5;
    (0..count)
        .map(|i| {
            let offset_units = center_offset_units + (i as f32 - half) * spread_units;
            // `0` in `.flagangle` means mounted at the rear tail (`PI` opposite the cell's nose).
            let mount_angle_rad = PI + offset_units / DB2_UNITS_PER_RAD;
            FlagellumSnapshot {
                mount_angle_rad,
                length_scale,
            }
        })
        .collect()
}

/// Computes how gene-placed flagella amplify existing voluntary movement commands (`.up`/`.dn`/`.sx`/`.dx`),
/// apply autonomous `.flagbeat` thrust, and impart hydrodynamic turning torque when mounted off-center.
pub(crate) fn compute_flagella_physics(
    memory: &VmMemory,
    input: MovementInput,
    base_world_impulse: [f32; 2],
    mass: f32,
    movement_efficiency: f32,
    max_velocity: f32,
) -> FlagellaPhysicsEffect {
    let flagella = resolve_flagella(memory);
    if flagella.is_empty() {
        return FlagellaPhysicsEffect::default();
    }

    let count = flagella.len() as f32;
    let beat = memory.read(MEM_FLAGELLA_BEAT).clamp(0, 50) as f32;
    let local_fwd = (input.up as i64 - input.down as i64) as f32;
    let local_lat = (input.left as i64 - input.right as i64) as f32;
    let cmd_mag = local_fwd.hypot(local_lat);

    let mut extra_world = [0.0f32; 2];
    let mut torque_units = 0.0f32;
    let mut extra_cost = 0.0f64;

    // 1. Synergy with existing swimming genes (.up / .dn / .sx / .dx)
    if cmd_mag > f32::EPSILON {
        let dir_fwd = local_fwd / cmd_mag;
        let dir_lat = local_lat / cmd_mag;

        let mut alignment_sum = 0.0f32;
        let mut asymmetry_sum = 0.0f32;

        for f in &flagella {
            // A flagellum at `mount_angle_rad` pushes the cell in the opposite direction.
            // Local coordinates: +X is forward (nose, angle 0), +Y is left (angle -PI/2 in screen, +PI/2 in DB2).
            let push_fwd = -f.mount_angle_rad.cos();
            let push_lat = -f.mount_angle_rad.sin();
            let align = (push_fwd * dir_fwd + push_lat * dir_lat).max(0.0);
            alignment_sum += align;

            // Off-center mounting creates hydrodynamic yaw torque during thrust:
            // sin(mount - PI) is 0 for straight-rear (PI) and straight-front (0),
            // positive on one flank and negative on the opposite flank (cancels for symmetric pairs!).
            let lever = (f.mount_angle_rad - PI).sin();
            asymmetry_sum += lever * (0.45 + 0.55 * align);
        }

        // Up to +55% bonus thrust when flagella align with the commanded swim direction
        let boost_ratio = (alignment_sum * 0.18).min(0.55);
        extra_world[0] += base_world_impulse[0] * boost_ratio;
        extra_world[1] += base_world_impulse[1] * boost_ratio;

        // Asymmetric placement bends the cell's heading smoothly as it thrusts
        let thrust_factor = (cmd_mag / 30.0).clamp(0.0, 2.0);
        torque_units += asymmetry_sum * thrust_factor * 14.0;
        extra_cost += f64::from(count) * 0.04;
    }

    // 2. Autonomous flagellar beat (.flagbeat) pushing opposite the mounted flagella
    if beat > 0.0 {
        let mut net_push_fwd = 0.0f32;
        let mut net_push_lat = 0.0f32;
        let mut beat_torque = 0.0f32;

        for f in &flagella {
            let push_fwd = -f.mount_angle_rad.cos();
            let push_lat = -f.mount_angle_rad.sin();
            net_push_fwd += push_fwd;
            net_push_lat += push_lat;
            beat_torque += (f.mount_angle_rad - PI).sin();
        }

        // Diminishing returns beyond 2 tails so 6-tail rings don't exceed physics sanity
        let scale = (beat * (0.55 + 0.22 * count.min(4.0)) / count.max(1.0))
            * if input.new_move { 1.0 } else { mass.max(1.0) }
            * movement_efficiency;

        let local_x = net_push_fwd * scale;
        let local_y = net_push_lat * scale;
        let (sin_a, cos_a) = input.aim_radians.sin_cos();
        // Match DB2 movement convention from physics/movement.rs
        let wx = local_x * cos_a + local_y * sin_a;
        let wy = local_y * cos_a - local_x * sin_a;

        extra_world[0] += wx;
        extra_world[1] += wy;
        torque_units += beat_torque * (beat / 25.0) * 16.0;
        extra_cost += f64::from(beat * count) * 0.035;
    }

    // Clamp combined boost so total impulse stays well-behaved
    let cap = max_velocity.max(1.0) * 1.65;
    let total_x = base_world_impulse[0] + extra_world[0];
    let total_y = base_world_impulse[1] + extra_world[1];
    let total_mag = total_x.hypot(total_y);
    if total_mag > cap && total_mag > f32::EPSILON {
        let ratio = cap / total_mag;
        extra_world[0] = total_x * ratio - base_world_impulse[0];
        extra_world[1] = total_y * ratio - base_world_impulse[1];
    }

    FlagellaPhysicsEffect {
        extra_world_impulse: extra_world,
        aim_delta_units: torque_units.clamp(-85.0, 85.0),
        extra_energy_cost: extra_cost,
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn classic_bot_without_flagella_has_zero_effect() {
        let mem = VmMemory::default();
        assert!(resolve_flagella(&mem).is_empty());
        let effect = compute_flagella_physics(
            &mem,
            MovementInput { up: 30, ..Default::default() },
            [30.0, 0.0],
            1.0,
            1.0,
            60.0,
        );
        assert_eq!(effect.extra_world_impulse, [0.0, 0.0]);
        assert_eq!(effect.aim_delta_units, 0.0);
    }

    #[test]
    fn rear_tuft_boosts_forward_thrust_without_spurious_torque() {
        let mut mem = VmMemory::default();
        mem.write(MEM_FLAGELLA_COUNT, 3);
        mem.write(MEM_FLAGELLA_ANGLE, 0);
        mem.write(MEM_FLAGELLA_SPREAD, 110);

        let flagella = resolve_flagella(&mem);
        assert_eq!(flagella.len(), 3);
        let effect = compute_flagella_physics(
            &mem,
            MovementInput { up: 30, aim_radians: 0.0, ..Default::default() },
            [30.0, 0.0],
            1.0,
            1.0,
            60.0,
        );
        assert!(effect.extra_world_impulse[0] > 12.0, "expected rear tuft boost, got {:?}", effect);
        assert!(effect.aim_delta_units.abs() < 0.01, "symmetric tuft should swim straight");
    }

    #[test]
    fn asymmetric_side_flagellum_creates_turning_torque() {
        let mut mem = VmMemory::default();
        mem.write(MEM_FLAGELLA_COUNT, 1);
        mem.write(MEM_FLAGELLA_ANGLE, 260); // mounted off-center on flank

        let effect = compute_flagella_physics(
            &mem,
            MovementInput { up: 30, aim_radians: 0.0, ..Default::default() },
            [30.0, 0.0],
            1.0,
            1.0,
            60.0,
        );
        assert!(effect.aim_delta_units.abs() > 5.0, "off-center flagellum should create turning torque");
    }

    #[test]
    fn autonomous_flagbeat_propels_without_up_command() {
        let mut mem = VmMemory::default();
        mem.write(MEM_FLAGELLA_COUNT, 2);
        mem.write(MEM_FLAGELLA_ANGLE, 0);
        mem.write(MEM_FLAGELLA_BEAT, 20);

        let effect = compute_flagella_physics(
            &mem,
            MovementInput { up: 0, aim_radians: 0.0, ..Default::default() },
            [0.0, 0.0],
            1.0,
            1.0,
            60.0,
        );
        assert!(effect.extra_world_impulse[0] > 5.0, "flagbeat should propel forward");
        assert!(effect.extra_energy_cost > 0.0);
    }
}
