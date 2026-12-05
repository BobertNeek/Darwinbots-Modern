//! A two-organism, ordinary native CPU encounter. The evaluator never awards a
//! point for DNA syntax: actual, identified game transactions must pay the player.
use darwinbots_engine::campaign_leviathan::{
    LEVIATHAN_CHECKPOINT_BYTES, LEVIATHAN_CHECKPOINT_SHA256, LEVIATHAN_NAME, LeviathanVerdict,
    MAX_CANDIDATE_DNA_BYTES, PLAYER_NAME, prepare_leviathan_source,
};
use darwinbots_engine::{
    BackendPreference, Engine, EngineConfig, OrganismId, OrganismSnapshot, RestrictionColumn,
    SaveFile, ShotSettings, Snapshot, SpeciesDefinition, VegetationSettings,
};
use serde_json::{Value, json};
use std::{env, fs, io::Write, path::Path};

type R<T> = Result<T, Box<dyn std::error::Error>>;
const QUIET: &str = "start stop end";
const SHELTER: &str = "cond *.shell 600 < start 100 .mkshell store stop cond *.poison 380 < start 100 .mkpoison store stop end";
fn bounded(p: &str, limit: usize) -> R<Vec<u8>> {
    use std::io::Read;
    let file = fs::File::open(p)?;
    if !file.metadata()?.is_file() {
        return Err("expected a regular file".into());
    }
    let mut v = Vec::new();
    file.take(limit as u64 + 1).read_to_end(&mut v)?;
    if v.len() > limit {
        return Err("input exceeds the campaign size limit".into());
    }
    Ok(v)
}
fn live(s: &Snapshot, id: OrganismId) -> Option<&OrganismSnapshot> {
    s.organisms
        .iter()
        .find(|o| o.id == id && !o.flags.corpse && !o.flags.dead)
}
fn spawn(w: &mut Engine, name: &str, source: &str, x: f32, energy: i32) -> R<OrganismId> {
    let sp = w.register_species(SpeciesDefinition {
        name: name.into(),
        minimum_population: 0,
        reseed: false,
        restrictions: Some(RestrictionColumn {
            disable_mutations: true,
            ..Default::default()
        }),
        ..Default::default()
    });
    let dna = w.load_dna_source(source)?;
    Ok(*w
        .spawn_species_batch(dna, sp, [[x, 1000.]], energy)?
        .first()
        .ok_or("spawn refused")?)
}
fn author(path: &Path, seed: u64) -> R<Value> {
    let mut w = Engine::new_native(EngineConfig {
        seed,
        world_width: 3000.,
        world_height: 2000.,
        organism_capacity: 16,
        vegetable_population_cap: 0,
        backend: BackendPreference::Cpu,
        allow_cpu_fallback: false,
        brownian_motion: 0.,
        shots: ShotSettings {
            feeding_proportional: false,
            feeding_fixed_power: 80,
            ..Default::default()
        },
        vegetation: VegetationSettings {
            minimum_chloroplast_equivalents: 0,
            repopulation_amount: 0,
            ..Default::default()
        },
        ..Default::default()
    })?;
    w.set_ties_enabled(true);
    w.update_mutation_settings(false, 0., &[])?;
    let a = spawn(&mut w, PLAYER_NAME, QUIET, 1000., 3500)?;
    let b = spawn(&mut w, LEVIATHAN_NAME, SHELTER, 1150., 14000)?;
    w.set_organism_aim(a, 0)?;
    w.set_organism_aim(b, 628)?;
    for _ in 0..45 {
        w.tick()?;
        if live(w.snapshot(), b).is_some_and(|o| o.shell >= 550 && o.poison >= 340) {
            break;
        }
    }
    let s = w.snapshot();
    let boss = live(s, b).ok_or("boss absent")?;
    if boss.shell < 550 || boss.poison < 300 {
        return Err(format!(
            "defense not built shell {}, poison {}",
            boss.shell, boss.poison
        )
        .into());
    }
    let bytes = SaveFile::encode(&w)?;
    let reopened = SaveFile::decode(&bytes)?;
    if live(reopened.snapshot(), a).is_none() || live(reopened.snapshot(), b).is_none() {
        return Err("authoring reopen did not preserve both robots".into());
    }
    let mut out = fs::OpenOptions::new()
        .write(true)
        .create_new(true)
        .open(path)?;
    out.write_all(&bytes)?;
    Ok(
        json!({"schema":"leviathan.draft.v1","seed":seed,"tick":s.tick,"actors":[a,b],"shell":boss.shell,"poison":boss.poison,"body":boss.body,"energy":boss.energy,"bytes":bytes.len()}),
    )
}
fn evaluate(bytes: &[u8], source: &str) -> R<Value> {
    let (mut engine, mut observer) = prepare_leviathan_source(bytes, source)?;
    let mut frames = Vec::new();
    while observer.verdict() == LeviathanVerdict::InProgress {
        let before = observer.capture_pre_tick(engine.snapshot())?;
        let trace = engine.tick_with_trace()?;
        frames.push(observer.advance(before, engine.snapshot(), &trace)?);
    }
    let passed = matches!(observer.verdict(), LeviathanVerdict::Won { .. });
    Ok(json!({
        "schema": "leviathan.native-observer.v2",
        "fixture_sha256": LEVIATHAN_CHECKPOINT_SHA256,
        "score": u8::from(passed),
        "passed": passed,
        "progress": observer.progress(),
        "frames": frames,
    }))
}
fn main() -> R<()> {
    let args: Vec<_> = env::args().skip(1).collect();
    let v = match args.as_slice() {
        [op, p, n] if op == "draft" => author(Path::new(p), n.parse()?)?,
        [op, p, d] if op == "score" => evaluate(
            &bounded(p, LEVIATHAN_CHECKPOINT_BYTES)?,
            std::str::from_utf8(&bounded(d, MAX_CANDIDATE_DNA_BYTES)?)?,
        )?,
        _ => {
            return Err(
                "usage: darwinbots-leviathan draft NEW.db3s SEED | score ROOM.db3s DNA.txt".into(),
            );
        }
    };
    println!("{}", serde_json::to_string(&v)?);
    Ok(())
}

#[cfg(test)]
mod tests {
    use super::*;
    use darwinbots_engine::{
        CycleTrace,
        campaign_leviathan::{LEVIATHAN_TICK_LIMIT, LeviathanLoss},
    };

    const CONTROL_DNA: &[(&str, &str)] = &[
        ("quiet", QUIET),
        ("energy shot", "start -1 .shoot store stop end"),
        ("body shot", "start -6 .shoot store stop end"),
        ("tie only", "cond *.numties 0 = start 1 .tie store stop end"),
    ];

    fn sealed_pond() -> Vec<u8> {
        let directory = tempfile::tempdir().unwrap();
        let path = directory.path().join("pond.db3s");
        author(&path, 1729).unwrap();
        fs::read(path).unwrap()
    }

    #[test]
    fn all_four_controls_lose_at_same_extended_deadline() {
        let checkpoint = sealed_pond();
        for (name, source) in CONTROL_DNA {
            let r = evaluate(&checkpoint, source).unwrap();
            assert!(!r["passed"].as_bool().unwrap(), "{name}");
            assert_eq!(r["progress"]["elapsed"], LEVIATHAN_TICK_LIMIT, "{name}");
            assert_eq!(
                r["progress"]["verdict"],
                serde_json::to_value(LeviathanVerdict::Lost {
                    reason: LeviathanLoss::Deadline
                })
                .unwrap(),
                "{name}"
            );
            assert_eq!(r["progress"]["first_payment_tick"], Value::Null, "{name}");
        }
    }

    #[test]
    fn intact_checkpoint_and_committed_snapshot_required() {
        let checkpoint = sealed_pond();
        let mut bytes = checkpoint.clone();
        bytes[64] ^= 1;
        assert!(prepare_leviathan_source(&bytes, QUIET).is_err());

        let (mut engine, mut observer) = prepare_leviathan_source(&checkpoint, QUIET).unwrap();
        let pre = observer.capture_pre_tick(engine.snapshot()).unwrap();
        let another_pre = observer.capture_pre_tick(engine.snapshot()).unwrap();
        let cloned = observer.clone();
        let trace = engine.tick_with_trace().unwrap();
        let unpublished = CycleTrace {
            tick: trace.tick,
            events: Vec::new(),
        };
        assert!(
            observer
                .advance(pre, engine.snapshot(), &unpublished)
                .is_err()
        );
        assert_eq!(cloned.progress(), observer.progress());
        observer
            .advance(another_pre, engine.snapshot(), &trace)
            .unwrap();
        assert_eq!(observer.progress().elapsed, 1);
        assert_eq!(cloned.progress().elapsed, 0);
    }
}
