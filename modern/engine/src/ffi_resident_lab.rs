//! Separate opt-in C ABI for the actual device-resident stock laboratory.
//! No native .sim/.DB3S or EngineSession imports, mutation calls or fallback.
#![allow(clippy::not_unsafe_ptr_arg_deref)]
use super::{DbBuffer, DbStatus, fail, ffi_guard, write_buffer};
use crate::{
    EngineError,
    resident_world::{
        PreparedResidentStarter, ResidentCheckpoint, ResidentFeeding, ResidentFlightRule,
        ResidentGeometry, ResidentLaunchPhase, ResidentStarterOptions, ResidentWorld,
    },
};
use serde::{Deserialize, Serialize};
use std::slice;

const CAPACITY: usize = 512;
const FORMAT: &str = "darwinbots.resident.lab/v1";
const JOINT_PHYSICS_FORMAT: &str = "darwinbots.resident.lab-physics/v1";
const TURBO_POND_FORMAT: &str = "darwinbots.gpu.turbo-pond/v1";
const MAX_BYTES: usize = 64 * 1024 * 1024;

#[derive(Clone, Copy, PartialEq, Eq)]
enum LabProfile {
    Stock,
    JointPlantPhysics,
    TurboPond,
}
impl LabProfile {
    fn from_wire(wire: u32) -> Result<Self, EngineError> {
        match wire {
            0 => Ok(Self::Stock),
            1 => Ok(Self::JointPlantPhysics),
            2 => Ok(Self::TurboPond),
            _ => Err(EngineError::Invariant("unknown Resident Lab mode".into())),
        }
    }

    fn format(self) -> &'static str {
        match self {
            Self::Stock => FORMAT,
            Self::JointPlantPhysics => JOINT_PHYSICS_FORMAT,
            Self::TurboPond => TURBO_POND_FORMAT,
        }
    }

    fn world_version(self) -> u16 {
        match self {
            Self::Stock => crate::resident_world::NATIVE_PHOTOSYNTHESIS_VERSION,
            Self::JointPlantPhysics => crate::resident_world::NATIVE_JOINT_PHASES_VERSION,
            Self::TurboPond => crate::resident_world::TURBO_MUTABLE_DNA_VERSION,
        }
    }
}

#[derive(Serialize)]
struct BorrowsSave<'a> {
    format: &'static str,
    checkpoint: &'a ResidentCheckpoint,
}
#[derive(Deserialize)]
#[serde(deny_unknown_fields)]
struct Save {
    format: String,
    checkpoint: ResidentCheckpoint,
}

/// Opaque to managed clients. The external holder serializes access + close.
pub struct Lab {
    world: ResidentWorld,
    profile: LabProfile,
}
fn make_profile(seed: u32, mode: LabProfile) -> Result<ResidentCheckpoint, EngineError> {
    if mode == LabProfile::TurboPond {
        return PreparedResidentStarter::build_turbo_pond_checkpoint(
            seed, 1024, 600, 200, 150_000,
        );
    }
    let p = PreparedResidentStarter::new(ResidentStarterOptions {
        seed: u64::from(seed),
        experimental_capacity: CAPACITY,
        geometry: ResidentGeometry::CellBitsets,
    })?
    .with_verified_native_cold_senses()?
    .with_verified_native_photosynthesis()?;
    let p = match mode {
        LabProfile::Stock => p,
        LabProfile::JointPlantPhysics => p
            .with_native_snapshot_contacts()?
            .with_native_brownian_plant_inertia()?,
        LabProfile::TurboPond => unreachable!(),
    };
    let (_, mut c) = p.into_parts();
    c.config.feeding = ResidentFeeding::NativeEnergyFlight;
    c.config.flight_rule = ResidentFlightRule::StaticNativeDose;
    c.config.launch_phase = ResidentLaunchPhase::PostMotion;
    Ok(c)
}
fn write_world(
    destination: &mut *mut Lab,
    mode: LabProfile,
    checkpoint: ResidentCheckpoint,
) -> DbStatus {
    match ResidentWorld::restore(checkpoint) {
        Ok(world) => {
            *destination = Box::into_raw(Box::new(Lab {
                world,
                profile: mode,
            }));
            DbStatus::Ok
        }
        Err(e) => fail(DbStatus::EngineError, e),
    }
}
fn save_bytes(lab: &mut Lab) -> Result<Vec<u8>, EngineError> {
    let cut = lab.world.checkpoint()?;
    if cut.fault != 0 {
        return Err(EngineError::Invariant(format!(
            "Lab stopped; save was not written. Last committed tick {} (fault {}).",
            cut.checkpoint.tick, cut.fault
        )));
    }
    serde_json::to_vec(&BorrowsSave {
        format: lab.profile.format(),
        checkpoint: &cut.checkpoint,
    })
    .map_err(|e| EngineError::Invariant(e.to_string()))
}
fn decode_lab_for(bytes: &[u8], mode: LabProfile) -> Result<ResidentCheckpoint, EngineError> {
    let own: Save = serde_json::from_slice(bytes)
        .map_err(|_| EngineError::Invariant("unreadable resident lab checkpoint".into()))?;
    if own.format != mode.format()
        && matches!(
            own.format.as_str(),
            FORMAT | JOINT_PHYSICS_FORMAT | TURBO_POND_FORMAT
        )
    {
        return Err(EngineError::Invariant(
            "This save belongs to a different Resident Lab mode.".into(),
        ));
    }
    let valid_capacity = match mode {
        LabProfile::TurboPond => {
            (64..=crate::resident_world::MAX_CAPACITY).contains(&own.checkpoint.bodies.len())
        }
        LabProfile::Stock | LabProfile::JointPlantPhysics => own.checkpoint.bodies.len() == CAPACITY,
    };
    if own.format != mode.format()
        || !valid_capacity
        || own.checkpoint.version != mode.world_version()
    {
        return Err(EngineError::Invariant(
            "unsupported resident lab format, mode, version or capacity".into(),
        ));
    }
    let c = own.checkpoint;
    // Validate immutable profile invariants directly without spinning up a
    // 25,000-slot CPU Engine on every checkpoint open.
    let cfg = &c.config;
    let common_ok = crate::world::resident_starter::is_zero_cost_starter_genomes(&c.genomes)
        && cfg.geometry == ResidentGeometry::CellBitsets
        && cfg.feeding == ResidentFeeding::NativeEnergyFlight
        && cfg.flight_rule == ResidentFlightRule::StaticNativeDose
        && cfg.launch_phase == ResidentLaunchPhase::PostMotion
        && cfg.native_cold_senses
        && cfg.native_photosynthesis
        && cfg.upkeep == 0
        && cfg.photosynthesis == 100
        && cfg.drag == 1.0;
    let mode_ok = match mode {
        LabProfile::Stock => {
            !cfg.native_snapshot_contacts
                && !cfg.native_brownian_inertia
                && !cfg.mutable_dna
                && cfg.extent == [160.0, 120.0]
        }
        LabProfile::JointPlantPhysics => {
            cfg.native_snapshot_contacts
                && cfg.native_brownian_inertia
                && !cfg.mutable_dna
                && cfg.extent == [160.0, 120.0]
        }
        LabProfile::TurboPond => {
            cfg.native_snapshot_contacts
                && cfg.native_brownian_inertia
                && cfg.mutable_dna
        }
    };
    if !common_ok || !mode_ok {
        return Err(EngineError::Invariant(
            "resident lab checkpoints must use the declared fresh stock profile".into(),
        ));
    }
    Ok(c)
}

#[cfg(test)]
fn decode_lab(bytes: &[u8]) -> Result<ResidentCheckpoint, EngineError> {
    decode_lab_for(bytes, LabProfile::Stock)
}

#[unsafe(no_mangle)]
pub extern "C" fn db_resident_lab_create(seed: u32, destination: *mut *mut Lab) -> DbStatus {
    db_resident_lab_create_with_profile(seed, 0, destination)
}

/// Additive wire ABI: 0 legacy Lab, 1 explicit joint plant-physics trial.
#[unsafe(no_mangle)]
pub extern "C" fn db_resident_lab_create_with_profile(
    seed: u32,
    profile: u32,
    destination: *mut *mut Lab,
) -> DbStatus {
    ffi_guard("create resident lab", || {
        let Some(out) = (unsafe { destination.as_mut() }) else {
            return DbStatus::NullPointer;
        };
        *out = std::ptr::null_mut();
        let mode = match LabProfile::from_wire(profile) {
            Ok(mode) => mode,
            Err(error) => return fail(DbStatus::InvalidConfig, error),
        };
        match make_profile(seed, mode) {
            Ok(c) => write_world(out, mode, c),
            Err(e) => fail(DbStatus::InvalidConfig, e),
        }
    })
}

#[unsafe(no_mangle)]
pub extern "C" fn db_resident_lab_restore(
    data: *const u8,
    length: usize,
    destination: *mut *mut Lab,
) -> DbStatus {
    db_resident_lab_restore_with_profile(data, length, 0, destination)
}

/// A restore never changes mode, and different-mode bytes never replace live state.
#[unsafe(no_mangle)]
pub extern "C" fn db_resident_lab_restore_with_profile(
    data: *const u8,
    length: usize,
    profile: u32,
    destination: *mut *mut Lab,
) -> DbStatus {
    ffi_guard("reopen resident lab", || {
        let Some(out) = (unsafe { destination.as_mut() }) else {
            return DbStatus::NullPointer;
        };
        *out = std::ptr::null_mut();
        if data.is_null() {
            return DbStatus::NullPointer;
        }
        if !(1..=MAX_BYTES).contains(&length) {
            return fail(
                DbStatus::InvalidConfig,
                "resident lab checkpoint exceeds input limit",
            );
        }
        let mode = match LabProfile::from_wire(profile) {
            Ok(mode) => mode,
            Err(error) => return fail(DbStatus::InvalidConfig, error),
        };
        match decode_lab_for(unsafe { slice::from_raw_parts(data, length) }, mode) {
            Ok(c) => write_world(out, mode, c),
            Err(e) => fail(DbStatus::InvalidConfig, e),
        }
    })
}

#[unsafe(no_mangle)]
pub extern "C" fn db_resident_lab_destroy(handle: *mut Lab) -> DbStatus {
    ffi_guard("close resident lab", || {
        if handle.is_null() {
            return DbStatus::NullPointer;
        }
        unsafe {
            drop(Box::from_raw(handle));
        }
        DbStatus::Ok
    })
}

#[unsafe(no_mangle)]
pub extern "C" fn db_resident_lab_advance(handle: *mut Lab, ticks: u32) -> DbStatus {
    ffi_guard("advance resident lab", || {
        let Some(lab) = (unsafe { handle.as_mut() }) else {
            return DbStatus::NullPointer;
        };
        match lab.world.submit_ticks(ticks) {
            Ok(()) => DbStatus::Ok,
            Err(e) => fail(DbStatus::EngineError, e),
        }
    })
}

/// Create a custom GPU Turbo Pond with configurable capacity (up to 16,384),
/// initial population, and per-organism GPU mutable DNA evolution.
#[unsafe(no_mangle)]
pub extern "C" fn db_resident_lab_create_turbo(
    seed: u32,
    capacity: u32,
    initial_plants: u32,
    initial_animals: u32,
    mutation_per_million: u32,
    destination: *mut *mut Lab,
) -> DbStatus {
    ffi_guard("create gpu turbo pond", || {
        let Some(out) = (unsafe { destination.as_mut() }) else {
            return DbStatus::NullPointer;
        };
        *out = std::ptr::null_mut();
        match PreparedResidentStarter::build_turbo_pond_checkpoint(
            seed,
            capacity as usize,
            initial_plants as usize,
            initial_animals as usize,
            mutation_per_million,
        ) {
            Ok(c) => write_world(out, LabProfile::TurboPond, c),
            Err(e) => fail(DbStatus::InvalidConfig, e),
        }
    })
}

#[unsafe(no_mangle)]
pub extern "C" fn db_resident_lab_frame(handle: *mut Lab, output: *mut DbBuffer) -> DbStatus {
    ffi_guard("display resident lab", || {
        let (Some(lab), Some(out)) = (unsafe { handle.as_mut() }, unsafe { output.as_mut() })
        else {
            return DbStatus::NullPointer;
        };
        *out = DbBuffer::default();
        match lab.world.lab_frame() {
            Ok(frame) => match serde_json::to_vec(&frame) {
                Ok(bytes) => write_buffer(out, bytes),
                Err(e) => fail(DbStatus::EngineError, e),
            },
            Err(e) => fail(DbStatus::EngineError, e),
        }
    })
}

#[unsafe(no_mangle)]
pub extern "C" fn db_resident_lab_checkpoint(handle: *mut Lab, output: *mut DbBuffer) -> DbStatus {
    ffi_guard("capture resident lab checkpoint", || {
        let (Some(lab), Some(out)) = (unsafe { handle.as_mut() }, unsafe { output.as_mut() })
        else {
            return DbStatus::NullPointer;
        };
        *out = DbBuffer::default();
        match save_bytes(lab) {
            Ok(bytes) => write_buffer(out, bytes),
            Err(e) => fail(DbStatus::EngineError, e),
        }
    })
}

#[unsafe(no_mangle)]
pub extern "C" fn db_resident_lab_slot_dna(
    handle: *mut Lab,
    slot: u32,
    output: *mut DbBuffer,
) -> DbStatus {
    ffi_guard("inspect resident lab slot dna", || {
        let (Some(lab), Some(out)) = (unsafe { handle.as_mut() }, unsafe { output.as_mut() })
        else {
            return DbStatus::NullPointer;
        };
        *out = DbBuffer::default();
        match lab.world.read_slot_dna(slot) {
            Ok(dna) => write_buffer(out, dna.into_bytes()),
            Err(e) => fail(DbStatus::EngineError, e),
        }
    })
}

#[cfg(test)]
mod tests {
    use super::*;
    use crate::ffi::{DbBuffer, db_buffer_free};
    use serde_json::Value;

    fn read(lab: *mut Lab, render: bool) -> Vec<u8> {
        let mut buffer = DbBuffer::default();
        assert_eq!(
            if render {
                db_resident_lab_frame(lab, &mut buffer)
            } else {
                db_resident_lab_checkpoint(lab, &mut buffer)
            },
            DbStatus::Ok
        );
        let bytes = unsafe { slice::from_raw_parts(buffer.data, buffer.len) }.to_vec();
        assert_eq!(db_buffer_free(&mut buffer), DbStatus::Ok);
        bytes
    }

    #[test]
    #[ignore = "real device resident lab frame and separate format smoke"]
    fn resident_lab_abi_keeps_visual_projection_separate_from_save() {
        let mut a = std::ptr::null_mut();
        assert_eq!(db_resident_lab_create(37, &mut a), DbStatus::Ok);
        let initial: Value = serde_json::from_slice(&read(a, true)).unwrap();
        assert_eq!(initial["frame"]["cells"].as_array().unwrap().len(), 400);
        assert_eq!(initial["frame"]["tick"], 0);
        assert_eq!(initial["live_packets"], 0);
        let original_bytes = initial["io"]["downloaded_bytes"].as_u64().unwrap();
        assert_eq!(db_resident_lab_advance(a, 16), DbStatus::Ok);
        let draw: Value = serde_json::from_slice(&read(a, true)).unwrap();
        assert_eq!(draw["frame"]["tick"], 16);
        assert_eq!(draw["io"]["simulation_submissions"], 1);
        assert_eq!(draw["io"]["maps"], 2);
        assert_eq!(draw["io"]["checkpoint_submissions"], 0);
        assert_eq!(
            draw["io"]["downloaded_bytes"].as_u64().unwrap(),
            2 * original_bytes
        );
        let actual = draw["packets"].as_array().unwrap();
        assert!(!actual.is_empty());
        let state = read(a, false);
        let saved = decode_lab(&state).unwrap();
        assert_eq!(actual.len(), saved.flights.len());
        for packet in actual {
            assert!(saved.flights.iter().any(|p| {
                p.owner as u64 == packet["owner"].as_u64().unwrap()
                    && p.phase as u64 == packet["phase"].as_u64().unwrap()
                    && (p.position[0] * 100. - packet["position"][0].as_f64().unwrap() as f32).abs()
                        < 0.001
            }));
        }
        let mut b = std::ptr::null_mut();
        assert_eq!(
            db_resident_lab_restore(state.as_ptr(), state.len(), &mut b),
            DbStatus::Ok
        );
        assert_eq!(read(b, false), state);
        let wrong = b"not the laboratory";
        let mut refuser = std::ptr::null_mut();
        assert_eq!(
            db_resident_lab_restore(wrong.as_ptr(), wrong.len(), &mut refuser),
            DbStatus::InvalidConfig
        );
        assert!(refuser.is_null());
        assert_eq!(read(a, false), state);
        assert_eq!(db_resident_lab_destroy(b), DbStatus::Ok);
        assert_eq!(db_resident_lab_destroy(a), DbStatus::Ok);
        eprintln!(
            "actual resident lab cap 512, frame {original_bytes}B once, real {}",
            actual.len()
        );
    }
}
