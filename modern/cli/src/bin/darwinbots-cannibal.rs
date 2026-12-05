//! Native, headless paired-room prototype. No simulator or save ABI changes.
use clap::{Parser, Subcommand};
use darwinbots_engine::{
    BackendPreference, CycleEvent, CyclePhase, Engine, EngineConfig, OrganismId, RestrictionColumn,
    SaveFile, SpeciesDefinition,
    campaign_cannibal::{
        Arm, ArmVerdict, FOUNDER_NAME as KIN, MAX_CHECKPOINT_BYTES, MAX_DNA_BYTES,
        RIVAL_NAME as RIVAL, STRANGER_NAME as FOOD, prepare_arm, reduce_pair,
    },
};
use serde_json::{Value, json};
use std::{
    fs,
    io::{Read, Write},
    path::{Path, PathBuf},
};
type R<T> = Result<T, Box<dyn std::error::Error>>;
const MARK: &str = "start\n73 .out1 store\nstop\nend\n";
const PREY: &str = "start\n37 .out1 store\nstop\nend\n";
#[derive(Parser)]
struct Args {
    #[command(subcommand)]
    command: Cmd,
}
#[derive(Subcommand)]
enum Cmd {
    Draft {
        checkpoint: PathBuf,
        #[arg(default_value_t = 73)]
        seed: u64,
    },
    Score {
        checkpoint: PathBuf,
        dna: PathBuf,
    },
}
fn main() -> R<()> {
    let record = match Args::parse().command {
        Cmd::Draft { checkpoint, seed } => draft(&checkpoint, seed)?,
        Cmd::Score { checkpoint, dna } => {
            let raw = read_bounded(&checkpoint, MAX_CHECKPOINT_BYTES)?;
            let source = String::from_utf8(read_bounded(&dna, MAX_DNA_BYTES)?)?;
            let kin = run_arm(&raw, &source, Arm::Kin)?;
            let stranger = run_arm(&raw, &source, Arm::Stranger)?;
            serde_json::to_value(reduce_pair(&kin, &stranger)?)?
        }
    };
    println!("{}", serde_json::to_string_pretty(&record)?);
    Ok(())
}
fn spawn(w: &mut Engine, name: &str, src: &str, x: f32, energy: i32) -> R<OrganismId> {
    let sp = w.register_species(SpeciesDefinition {
        name: name.into(),
        minimum_population: 0,
        reseed: false,
        restrictions: Some(RestrictionColumn {
            disable_mutations: true,
            fixed_in_place: true,
            ..Default::default()
        }),
        ..Default::default()
    });
    let dna = w.load_dna_source(src)?;
    Ok(w.spawn_species_batch(dna, sp, [[x, 1000.]], energy)?[0])
}
fn draft(file: &Path, seed: u64) -> R<Value> {
    let mut w = Engine::new_native(EngineConfig {
        seed,
        world_width: 4000.,
        world_height: 3000.,
        organism_capacity: 16,
        brownian_motion: 0.,
        toroidal_world: false,
        backend: BackendPreference::Cpu,
        allow_cpu_fallback: false,
        ..Default::default()
    })?;
    w.update_mutation_settings(false, 0., &[])?;
    w.set_ties_enabled(false);
    let p = spawn(&mut w, KIN, MARK, 2000., 6000)?;
    let sign = if seed % 2 == 1 { 1. } else { -1. };
    w.set_organism_aim(p, if sign > 0. { 0 } else { 628 })?;
    w.set_organism_memory(p, 300, 30)?;
    let mut born = None;
    for _ in 0..8 {
        let t = w.tick_with_trace()?;
        for e in t.events {
            if let CycleEvent::Effect {
                phase: CyclePhase::CommitBirthsDeaths,
                source: Some(id),
                target,
                kind,
                ..
            } = e
                && id == p
                && kind == "birth_resources_transferred"
            {
                born = Some((target, w.snapshot().tick));
            }
        }
        if born.is_some() {
            break;
        }
    }
    let (c, bt) = born.ok_or("no natural birth from staged native repro")?;
    if w.organism(c)?.parent_absolute_id != w.organism(p)?.unique_id {
        return Err("birth lineage mismatch".into());
    }
    let s = spawn(&mut w, FOOD, PREY, 2000. - sign * 175., 2400)?;
    let r = spawn(&mut w, RIVAL, MARK, 2000. - sign * 355., 3000)?;
    w.move_organism(c, [2000. + sign * 175., 1000.])?;
    w.set_organism_aim(r, if sign > 0. { 0 } else { 628 })?;
    w.set_organism_aim(p, 314)?;
    for _ in 0..6 {
        w.tick()?;
    }
    if w.memory(p, "eye5")? != 0 {
        return Err("parent not facing empty water before replay".into());
    }
    let bytes = SaveFile::encode(&w)?;
    let reopened = SaveFile::decode(&bytes)?;
    if SaveFile::encode(&reopened)? != bytes {
        return Err("checkpoint not an exact cold round trip".into());
    };
    let ids = [p, c, s, r].map(|b| w.organism(b).unwrap().unique_id);
    let mut out = fs::OpenOptions::new()
        .create_new(true)
        .write(true)
        .open(file)?;
    out.write_all(&bytes)?;
    out.sync_all()?;
    Ok(
        json!({"seed":seed,"native_birth_tick":bt,"tick":w.snapshot().tick,"parent_child_stranger_rival_ids":ids,"db3s_bytes":bytes.len()}),
    )
}

fn read_bounded(path: &Path, maximum: usize) -> R<Vec<u8>> {
    let file = fs::File::open(path)?;
    if !file.metadata()?.is_file() {
        return Err("expected a regular input file".into());
    }
    let mut bytes = Vec::new();
    file.take(maximum as u64 + 1).read_to_end(&mut bytes)?;
    if bytes.len() > maximum {
        return Err("input file exceeds Cannibal size limit".into());
    }
    Ok(bytes)
}

fn run_arm(raw: &[u8], src: &str, arm: Arm) -> R<ArmVerdict> {
    let (mut world, mut observer) = prepare_arm(raw, src, arm)?;
    loop {
        if let Some(verdict) = observer.verdict() {
            return Ok(verdict.clone());
        }
        let pre = observer.capture(&world)?;
        let trace = world.tick_with_trace()?;
        observer.advance(pre, world.snapshot(), &trace)?;
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    use darwinbots_engine::{
        CycleTrace,
        campaign_cannibal::{ArmFailure, ArmOutcome, CannibalError, MAX_TICKS, Stop},
    };

    const INERT: &str = "start\nstop\nend\n";

    fn fixture(seed: u64) -> Vec<u8> {
        let dir = tempfile::tempdir().unwrap();
        let file = dir.path().join("world.db3s");
        draft(&file, seed).unwrap();
        fs::read(&file).unwrap()
    }

    #[test]
    fn rejects_invalid_save_dna_and_admission() {
        let raw = fixture(73);
        for bad in [b"broken".as_slice(), &raw[..9]] {
            assert!(prepare_arm(bad, INERT, Arm::Kin).is_err());
        }
        assert!(matches!(
            prepare_arm(&raw, "  ", Arm::Kin),
            Err(CannibalError::Input(_))
        ));
        assert!(matches!(
            prepare_arm(&raw, &" ".repeat(MAX_DNA_BYTES + 1), Arm::Kin),
            Err(CannibalError::Input(_))
        ));
        let mut wrong_world = SaveFile::decode(&raw).unwrap();
        let child = wrong_world
            .snapshot()
            .organisms
            .iter()
            .find(|bot| bot.parent_absolute_id != 0)
            .unwrap()
            .id;
        wrong_world.move_organism(child, [1800.0, 1000.0]).unwrap();
        assert!(matches!(
            prepare_arm(&SaveFile::encode(&wrong_world).unwrap(), INERT, Arm::Kin),
            Err(CannibalError::Checkpoint(_))
        ));
    }

    #[test]
    fn rejects_uncommitted_duplicate_and_cross_arm_samples_without_advancing() {
        let raw = fixture(73);
        let (mut world, mut observer) = prepare_arm(&raw, INERT, Arm::Kin).unwrap();
        let (wrong_world, foreign_observer) = prepare_arm(&raw, INERT, Arm::Stranger).unwrap();
        let foreign = foreign_observer.capture(&wrong_world).unwrap();
        assert!(observer.capture(&wrong_world).is_err());

        assert_eq!(world.organism(observer.starter_id()).unwrap().unique_id, 1);
        let initial = observer.progress();
        assert!(observer.verdict().is_none());
        let captured = observer.capture(&world).unwrap();
        let fake = CycleTrace {
            tick: world.snapshot().tick,
            events: vec![],
        };
        assert!(observer.advance(captured, world.snapshot(), &fake).is_err());

        let without_trace = observer.capture(&world).unwrap();
        let proper = observer.capture(&world).unwrap();
        let duplicate = observer.capture(&world).unwrap();
        let trace = world.tick_with_trace().unwrap();
        let fake = CycleTrace {
            tick: trace.tick,
            events: vec![],
        };
        assert!(
            observer
                .advance(without_trace, world.snapshot(), &fake)
                .is_err()
        );
        assert!(observer.advance(foreign, world.snapshot(), &trace).is_err());
        assert_eq!(observer.progress(), initial);

        assert_eq!(
            observer
                .advance(proper, world.snapshot(), &trace)
                .unwrap()
                .committed_ticks,
            1
        );
        assert!(
            observer
                .advance(duplicate, world.snapshot(), &trace)
                .is_err()
        );
        assert_eq!(observer.progress().committed_ticks, 1);
    }

    #[test]
    fn cloned_observer_replays_same_commit_and_freezes_at_horizon() {
        let raw = fixture(73);
        let (mut world, mut observer) = prepare_arm(&raw, INERT, Arm::Kin).unwrap();
        let mut copy = observer.clone();
        let original_token = observer.capture(&world).unwrap();
        let copy_token = copy.capture(&world).unwrap();
        let trace = world.tick_with_trace().unwrap();
        let initial_step = observer
            .advance(original_token, world.snapshot(), &trace)
            .unwrap();
        assert_eq!(
            copy.advance(copy_token, world.snapshot(), &trace).unwrap(),
            initial_step
        );
        for _ in 1..MAX_TICKS {
            let original_token = observer.capture(&world).unwrap();
            let copy_token = copy.capture(&world).unwrap();
            let trace = world.tick_with_trace().unwrap();
            let step = observer
                .advance(original_token, world.snapshot(), &trace)
                .unwrap();
            assert_eq!(
                copy.advance(copy_token, world.snapshot(), &trace).unwrap(),
                step
            );
        }
        let finish = observer.verdict().unwrap();
        assert_eq!(finish.stop(), Stop::Horizon);
        assert!(finish.passed());
        assert_eq!(finish.receipt(), copy.verdict().unwrap().receipt());
        assert!(observer.capture(&world).is_err());
    }

    #[test]
    fn live_batch_pauses_between_arms_and_reopen_clears_the_score() {
        use darwinbots_engine::ffi::{
            DbBuffer, DbStatus, db_buffer_free, db_engine_command_batch, db_engine_snapshot_json,
            db_last_error_json,
        };

        // Authoring a new draft is valid, but the campaign-intake test must use the shipped seal.
        let raw = include_bytes!("../../../campaign/m1/cannibal/pond.db3s").as_slice();
        let sha256 = darwinbots_engine::nursery::checkpoint_digest(raw);
        let mut world = SaveFile::decode(raw).unwrap();
        let starting_tick = world.snapshot().tick;
        let send = |world: &mut Engine, command: Value| {
            let input = serde_json::to_vec(&json!({"version": 1, "commands": [command]})).unwrap();
            let mut response = DbBuffer::default();
            let status = db_engine_command_batch(world, input.as_ptr(), input.len(), &mut response);
            let error = if status == DbStatus::Ok {
                None
            } else {
                let mut detail = DbBuffer::default();
                let json_status = db_last_error_json(&mut detail);
                let message = if json_status == DbStatus::Ok {
                    let bytes = unsafe { std::slice::from_raw_parts(detail.data, detail.len) };
                    String::from_utf8_lossy(bytes).into_owned()
                } else {
                    format!("could not read the structured FFI error: {json_status:?}")
                };
                db_buffer_free(&mut detail);
                Some((status, message))
            };
            db_buffer_free(&mut response);
            error.map_or(Ok(()), Err)
        };
        let progress = |world: &Engine| {
            let mut buffer = DbBuffer::default();
            assert_eq!(db_engine_snapshot_json(world, &mut buffer), DbStatus::Ok);
            let bytes = unsafe { std::slice::from_raw_parts(buffer.data, buffer.len) };
            let snapshot: Value = serde_json::from_slice(bytes).unwrap();
            db_buffer_free(&mut buffer);
            snapshot["campaign_progress"].clone()
        };
        let start = json!({
            "type": "load_campaign_attempt",
            "scenario": "cannibal",
            "checkpoint": raw,
            "sha256": sha256,
            "dna": INERT,
        });
        let mut rejected = start.clone();
        rejected["sha256"] = json!("0".repeat(64));
        let (status, detail) = send(&mut world, rejected).expect_err("unsealed submission");
        assert_eq!(status, DbStatus::EngineError);
        let detail: Value = serde_json::from_str(&detail).expect("structured FFI error");
        assert_eq!(detail["code"], "invalid_save_data");
        assert_eq!(
            detail["message"],
            "save data is invalid: Cannibal checkpoint SHA-256 mismatch"
        );
        assert!(progress(&world).is_null());

        send(&mut world, start).expect("load the sealed Cannibal checkpoint");
        let next = json!({"type": "continue_campaign_attempt"});
        send(&mut world, next.clone()).expect_err("cannot continue before the kin trial");
        assert_eq!(world.snapshot().tick, starting_tick);
        let tick = json!({"type": "tick", "count": 100});
        send(&mut world, tick.clone()).expect("score the kin trial");
        assert_eq!(world.snapshot().tick, starting_tick + u64::from(MAX_TICKS));
        assert_eq!(progress(&world)["status"], "intermission");
        assert_eq!(progress(&world)["protected_offspring"], true);
        send(&mut world, tick.clone()).expect("stay at intermission");
        assert_eq!(world.snapshot().tick, starting_tick + u64::from(MAX_TICKS));

        send(&mut world, next).expect("open the stranger trial");
        assert_eq!(world.snapshot().tick, starting_tick);
        assert_eq!(progress(&world)["cannibal"]["arm"], "stranger");
        send(&mut world, tick).expect("score the stranger trial");
        assert_eq!(progress(&world)["status"], "lost");
        assert_eq!(progress(&world)["reason"], "no_stranger_hit");

        let reopened = SaveFile::decode(&SaveFile::encode(&world).unwrap()).unwrap();
        assert_eq!(reopened.snapshot().tick, world.snapshot().tick);
        assert!(progress(&reopened).is_null());
    }

    #[test]
    fn paired_reducer_requires_correct_order_identical_dna_and_exact_checkpoint() {
        let raw = fixture(73);
        let mirrored = fixture(74);
        let kin = run_arm(&raw, INERT, Arm::Kin).unwrap();
        let stranger = run_arm(&raw, INERT, Arm::Stranger).unwrap();
        assert_eq!(kin.outcome(), ArmOutcome::Passed);
        assert_eq!(
            stranger.outcome(),
            ArmOutcome::Failed(ArmFailure::NoStrangerHit)
        );
        assert!(!reduce_pair(&kin, &stranger).unwrap().pass);
        assert!(reduce_pair(&stranger, &kin).is_err());
        assert!(reduce_pair(&kin, &kin).is_err());
        let other_dna = run_arm(&raw, "start\nstop\nend\n\n", Arm::Stranger).unwrap();
        assert!(reduce_pair(&kin, &other_dna).is_err());
        let other_world = run_arm(&mirrored, INERT, Arm::Stranger).unwrap();
        assert!(reduce_pair(&kin, &other_world).is_err());
    }
}
