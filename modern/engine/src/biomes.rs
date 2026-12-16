use serde::{Deserialize, Serialize};

#[derive(Clone, Debug, PartialEq, Serialize, Deserialize)]
#[serde(tag = "kind", rename_all = "snake_case")]
pub enum BiomeZoneKind {
    /// Illuminated photosynthesis patch. When any light or thermal zone exists,
    /// autotrophs/chloroplasts gain full photosynthesis energy inside these zones.
    LightZone {
        #[serde(default = "default_light_intensity")]
        intensity: f32,
    },
    /// Geothermal vent supplying ambient photosynthetic/chemosynthetic energy.
    ThermalVent {
        #[serde(default = "default_vent_energy")]
        energy_per_tick: f32,
    },
    /// Directional fluid flow field pushing lightweight bots more strongly than heavy bodies.
    FluidCurrent { force: [f32; 2] },
    /// High-viscosity mud / gel region that multiplies hydrodynamic drag.
    ViscosityZone {
        #[serde(default = "default_viscosity_multiplier")]
        drag_multiplier: f32,
    },
    /// Hazardous chemical zone draining energy and injecting metabolic waste.
    ToxinPocket {
        #[serde(default = "default_toxin_damage")]
        damage_per_tick: i32,
        #[serde(default = "default_toxin_waste")]
        waste_per_tick: i32,
    },
}

fn default_light_intensity() -> f32 {
    1.0
}

fn default_vent_energy() -> f32 {
    24.0
}

fn default_viscosity_multiplier() -> f32 {
    4.0
}

fn default_toxin_damage() -> i32 {
    18
}

fn default_toxin_waste() -> i32 {
    6
}

#[derive(Clone, Debug, PartialEq, Serialize, Deserialize)]
pub struct BiomeZone {
    pub id: u32,
    pub label: String,
    pub center: [f32; 2],
    pub radius: f32,
    #[serde(default = "default_biome_color")]
    pub color: u32,
    pub zone: BiomeZoneKind,
}

fn default_biome_color() -> u32 {
    0x6638bdf8
}

impl BiomeZone {
    pub fn contains(&self, point: [f32; 2]) -> bool {
        if !self.radius.is_finite() || self.radius <= 0.0 {
            return false;
        }
        let dx = point[0] - self.center[0];
        let dy = point[1] - self.center[1];
        dx * dx + dy * dy <= self.radius * self.radius
    }

    /// Radial falloff in [0.0, 1.0]: 1.0 at center, 0.35 near perimeter, 0.0 outside.
    pub fn radial_strength(&self, point: [f32; 2]) -> f32 {
        if !self.radius.is_finite() || self.radius <= 0.0 {
            return 0.0;
        }
        let dx = point[0] - self.center[0];
        let dy = point[1] - self.center[1];
        let dist_sq = dx * dx + dy * dy;
        let r_sq = self.radius * self.radius;
        if dist_sq > r_sq {
            return 0.0;
        }
        let normalized = (dist_sq / r_sq).sqrt();
        (1.0 - 0.65 * normalized).clamp(0.35, 1.0)
    }

    pub fn validate(&self) -> Result<(), String> {
        if !self.center[0].is_finite() || !self.center[1].is_finite() {
            return Err("biome center must be finite".into());
        }
        if !self.radius.is_finite() || self.radius < 20.0 {
            return Err("biome radius must be at least 20 world units".into());
        }
        match self.zone {
            BiomeZoneKind::LightZone { intensity } => {
                if !intensity.is_finite() || intensity <= 0.0 {
                    return Err("light zone intensity must be positive".into());
                }
            }
            BiomeZoneKind::ThermalVent { energy_per_tick } => {
                if !energy_per_tick.is_finite() || energy_per_tick <= 0.0 {
                    return Err("thermal vent energy must be positive".into());
                }
            }
            BiomeZoneKind::FluidCurrent { force } => {
                if !force[0].is_finite() || !force[1].is_finite() {
                    return Err("fluid current force must be finite".into());
                }
            }
            BiomeZoneKind::ViscosityZone { drag_multiplier } => {
                if !drag_multiplier.is_finite() || drag_multiplier < 1.0 {
                    return Err("viscosity drag multiplier must be >= 1.0".into());
                }
            }
            BiomeZoneKind::ToxinPocket {
                damage_per_tick,
                waste_per_tick,
            } => {
                if damage_per_tick < 0 || waste_per_tick < 0 {
                    return Err("toxin pocket values must be non-negative".into());
                }
            }
        }
        Ok(())
    }
}

#[derive(Clone, Copy, Debug, Default, PartialEq)]
pub struct BiomeSample {
    pub has_light_or_thermal_zones: bool,
    pub light_multiplier: f32,
    pub thermal_energy: f32,
    pub current_force: [f32; 2],
    pub viscosity_multiplier: f32,
    pub toxin_damage: i32,
    pub toxin_waste: i32,
}

impl BiomeSample {
    /// Sandbox tools add local light to daylight. Authored missions can instead
    /// limit all photosynthesis to the lit patches of a dark pond.
    pub(crate) fn plant_delta(self, daylight: f32, authored_lighting: bool) -> f32 {
        let gain = if !self.has_light_or_thermal_zones {
            daylight
        } else if authored_lighting {
            daylight * self.light_multiplier
        } else {
            daylight + daylight.max(0.0) * self.light_multiplier
        };
        gain + self.thermal_energy
    }
}

/// Evaluates all biome zones at a given world coordinate.
/// When no LightZone/ThermalVent exists in `zones`, `light_multiplier` defaults to 1.0
/// so standard simulations without biome zones preserve exact classic DB2 behavior.
pub fn sample_biomes(zones: &[BiomeZone], position: [f32; 2]) -> BiomeSample {
    let mut sample = BiomeSample {
        viscosity_multiplier: 1.0,
        ..BiomeSample::default()
    };
    if zones.is_empty() {
        sample.light_multiplier = 1.0;
        return sample;
    }

    let mut light_sum = 0.0_f32;
    for zone in zones {
        if matches!(
            zone.zone,
            BiomeZoneKind::LightZone { .. } | BiomeZoneKind::ThermalVent { .. }
        ) {
            sample.has_light_or_thermal_zones = true;
        }
        let strength = zone.radial_strength(position);
        if strength <= 0.0 {
            continue;
        }
        match zone.zone {
            BiomeZoneKind::LightZone { intensity } => {
                light_sum += intensity * strength;
            }
            BiomeZoneKind::ThermalVent { energy_per_tick } => {
                sample.thermal_energy += energy_per_tick * strength;
                light_sum += 0.75 * strength;
            }
            BiomeZoneKind::FluidCurrent { force } => {
                sample.current_force[0] += force[0] * strength;
                sample.current_force[1] += force[1] * strength;
            }
            BiomeZoneKind::ViscosityZone { drag_multiplier } => {
                sample.viscosity_multiplier =
                    sample.viscosity_multiplier.max(1.0 + (drag_multiplier - 1.0) * strength);
            }
            BiomeZoneKind::ToxinPocket {
                damage_per_tick,
                waste_per_tick,
            } => {
                sample.toxin_damage = sample
                    .toxin_damage
                    .saturating_add((damage_per_tick as f32 * strength).round() as i32);
                sample.toxin_waste = sample
                    .toxin_waste
                    .saturating_add((waste_per_tick as f32 * strength).round() as i32);
            }
        }
    }

    sample.light_multiplier = if sample.has_light_or_thermal_zones {
        light_sum.clamp(0.0, 3.0)
    } else {
        1.0
    };
    sample
}

/// Computes velocity impulse from a fluid current scaled inversely by body mass and
/// further resisted by multibot tie anchoring.
pub fn fluid_current_velocity_delta(
    current_force: [f32; 2],
    body: i32,
    tie_count: usize,
    fixed: bool,
) -> [f32; 2] {
    if fixed || (current_force[0] == 0.0 && current_force[1] == 0.0) {
        return [0.0, 0.0];
    }
    let mass_factor = (200.0 / (body.max(25) as f32 + 120.0)).clamp(0.08, 1.5);
    let tether_factor = 1.0 / (1.0 + tie_count as f32 * 0.65);
    let scale = mass_factor * tether_factor;
    [current_force[0] * scale, current_force[1] * scale]
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn empty_biomes_preserve_neutral_defaults() {
        let s = sample_biomes(&[], [1000.0, 1000.0]);
        assert!(!s.has_light_or_thermal_zones);
        assert_eq!(s.light_multiplier, 1.0);
        assert_eq!(s.viscosity_multiplier, 1.0);
        assert_eq!(s.current_force, [0.0, 0.0]);
        assert_eq!(s.toxin_damage, 0);
        assert_eq!(s.plant_delta(10.0, false), 10.0);
    }

    #[test]
    fn light_and_thermal_zones_restrict_photosynthesis_to_lit_regions() {
        let zones = vec![
            BiomeZone {
                id: 1,
                label: "Sun Oasis".into(),
                center: [1000.0, 1000.0],
                radius: 400.0,
                color: 0x55ffd166,
                zone: BiomeZoneKind::LightZone { intensity: 1.4 },
            },
            BiomeZone {
                id: 2,
                label: "Hydrothermal Vent".into(),
                center: [3000.0, 1000.0],
                radius: 300.0,
                color: 0x55ff6b6b,
                zone: BiomeZoneKind::ThermalVent {
                    energy_per_tick: 30.0,
                },
            },
        ];

        let inside_light = sample_biomes(&zones, [1000.0, 1000.0]);
        assert!(inside_light.has_light_or_thermal_zones);
        assert!(inside_light.light_multiplier > 1.0);

        let dark_void = sample_biomes(&zones, [2000.0, 2000.0]);
        assert!(dark_void.has_light_or_thermal_zones);
        assert_eq!(dark_void.light_multiplier, 0.0);
        assert_eq!(dark_void.thermal_energy, 0.0);
        assert_eq!(dark_void.plant_delta(10.0, true), 0.0);
        assert_eq!(dark_void.plant_delta(10.0, false), 10.0);
        assert_eq!(inside_light.plant_delta(10.0, false), 24.0);
        assert_eq!(inside_light.plant_delta(-2.0, false), -2.0);

        let inside_vent = sample_biomes(&zones, [3000.0, 1000.0]);
        assert!(inside_vent.thermal_energy >= 29.0);
    }

    #[test]
    fn fluid_current_pushes_lightweight_bots_more_than_heavy_multibots() {
        let light = fluid_current_velocity_delta([10.0, 0.0], 80, 0, false);
        let heavy = fluid_current_velocity_delta([10.0, 0.0], 2000, 0, false);
        let tethered = fluid_current_velocity_delta([10.0, 0.0], 80, 3, false);
        let anchored = fluid_current_velocity_delta([10.0, 0.0], 80, 0, true);
        assert!(light[0] > heavy[0] * 4.0);
        assert!(light[0] > tethered[0] * 2.0);
        assert_eq!(anchored, [0.0, 0.0]);
    }

    #[test]
    fn viscosity_and_toxin_pockets_apply_inside_radius() {
        let zones = vec![
            BiomeZone {
                id: 1,
                label: "Silt Bed".into(),
                center: [500.0, 500.0],
                radius: 250.0,
                color: 0x558b6f47,
                zone: BiomeZoneKind::ViscosityZone {
                    drag_multiplier: 5.0,
                },
            },
            BiomeZone {
                id: 2,
                label: "Acid Plume".into(),
                center: [500.0, 500.0],
                radius: 250.0,
                color: 0x55a855f7,
                zone: BiomeZoneKind::ToxinPocket {
                    damage_per_tick: 20,
                    waste_per_tick: 8,
                },
            },
        ];
        let s = sample_biomes(&zones, [500.0, 500.0]);
        assert!(s.viscosity_multiplier >= 4.9);
        assert_eq!(s.toxin_damage, 20);
        assert_eq!(s.toxin_waste, 8);
    }
}
