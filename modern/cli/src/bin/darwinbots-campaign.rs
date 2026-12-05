//! Milestone 1 native Nursery runner. Draft commands never qualify a scenario.
use clap::{Parser, Subcommand, ValueEnum};
use darwinbots_engine::nursery::{
    FOUNDER_NAME, HEIGHT, MAX_TICKS, NurseryObserver, NurseryVerdict, START_CHLOROPLASTS,
    START_ENERGY, WIDTH, checkpoint_digest, geometry_changed, in_light, load_attempt, spans,
};
use darwinbots_engine::{
    BackendPreference, Engine, EngineConfig, RestrictionColumn, SaveFile, SpeciesDefinition,
    VegetationSettings,
};
use serde_json::{Value, json};
use std::{
    fs::{File, OpenOptions},
    io::{Read, Write},
    path::{Path, PathBuf},
};

type Outcome<T> = Result<T, Box<dyn std::error::Error>>;

#[derive(Parser)]
#[command(about = "Replay a Darwinbots native campaign objective from a pinned checkpoint")]
struct Args {
    #[command(subcommand)]
    command: Command,
}

#[derive(Clone, Copy, ValueEnum)]
enum Scenario {
    Nursery,
}

#[derive(Subcommand)]
enum Command {
    /// Author a new provisional fixture; never publishes an official manifest.
    Draft {
        scenario: Scenario,
        checkpoint: PathBuf,
        seed: u64,
    },
    /// Replay the submitted classic DNA on a copy of the checkpoint, read-only.
    Evaluate {
        scenario: Scenario,
        #[arg(long)]
        checkpoint: PathBuf,
        #[arg(long)]
        sha256: String,
        #[arg(long)]
        dna: PathBuf,
    },
}

fn main() -> std::process::ExitCode {
    match run(Args::parse()) {
        Ok(record) => {
            println!("{record}");
            std::process::ExitCode::SUCCESS
        }
        Err(error) => {
            eprintln!("Campaign: {error}");
            std::process::ExitCode::FAILURE
        }
    }
}

fn run(args: Args) -> Outcome<Value> {
    match args.command {
        Command::Draft {
            scenario: Scenario::Nursery,
            checkpoint,
            seed,
        } => draft(&checkpoint, seed),
        Command::Evaluate {
            scenario: Scenario::Nursery,
            checkpoint,
            sha256,
            dna,
        } => {
            let bytes = read_bounded(&checkpoint, 8 * 1024 * 1024)?;
            let expected = sha256.to_ascii_lowercase();
            if expected.len() != 64 || !expected.bytes().all(|b| b.is_ascii_hexdigit()) {
                return Err("expected a hexadecimal SHA-256 pin".into());
            }
            let observed = checkpoint_digest(&bytes);
            if expected != observed {
                return Err(format!(
                    "checkpoint SHA-256 mismatch: wanted {expected}, got {observed}"
                )
                .into());
            }
            let source = String::from_utf8(read_bounded(&dna, 16 * 1024)?)?;
            evaluate(&bytes, &observed, &source)
        }
    }
}

fn read_bounded(path: &Path, limit: u64) -> Outcome<Vec<u8>> {
    let file = File::open(path)?;
    if !file.metadata()?.is_file() {
        return Err("expected an ordinary file".into());
    }
    let mut bytes = Vec::new();
    file.take(limit + 1).read_to_end(&mut bytes)?;
    if bytes.len() as u64 > limit {
        return Err(format!("input is larger than {limit} bytes").into());
    }
    Ok(bytes)
}

fn config(seed: u64) -> EngineConfig {
    EngineConfig {
        seed,
        organism_capacity: 16,
        vegetable_population_cap: 16,
        world_width: WIDTH,
        world_height: HEIGHT,
        toroidal_world: false,
        backend: BackendPreference::Cpu,
        allow_cpu_fallback: false,
        brownian_motion: 0.0,
        vegetation: VegetationSettings {
            start_chloroplasts: START_CHLOROPLASTS,
            max_energy_per_tick: 500,
            minimum_chloroplast_equivalents: 0,
            repopulation_amount: 0,
            feeding_to_body: 0.0,
            weather_enabled: true,
            daytime: true,
            ..Default::default()
        },
        ..Default::default()
    }
}

fn draft(path: &Path, seed: u64) -> Outcome<Value> {
    if !path
        .extension()
        .and_then(|ext| ext.to_str())
        .is_some_and(|ext| ext.eq_ignore_ascii_case("db3s"))
    {
        return Err("give the new draft a .db3s filename".into());
    }
    let mut world = Engine::new_native(config(seed))?;
    // Rightward movement and contraction: the chosen left edge initially moves away
    // from the founder. Subsequent random weather changes still belong to the engine.
    world.set_native_sun_change(2);
    world.set_ties_enabled(false);
    let light = world
        .snapshot()
        .native_light_field
        .ok_or("native light band absent")?;
    let start_x = spans(light)
        .filter(|[left, right]| *left > 260.0 && *left < f64::from(WIDTH) - 250.0 && *right > *left)
        .map(|[left, _]| (left - 60.0) as f32)
        .find(|x| !in_light(light, *x))
        .ok_or("this seed has no suitable dark start west of a light-band edge; choose another authoring seed")?;
    let species = world.register_species(SpeciesDefinition {
        name: FOUNDER_NAME.into(),
        vegetable: true,
        minimum_population: 0,
        reseed: false,
        restrictions: Some(RestrictionColumn {
            virus_immune: true,
            disable_mutations: true,
            ..Default::default()
        }),
        ..Default::default()
    });
    let inert = world.load_dna_source("start\nstop\nend\n")?;
    let founder = world
        .spawn_species_batch(inert, species, [[start_x, HEIGHT / 2.0]], START_ENERGY)?
        .into_iter()
        .next()
        .ok_or("native world did not admit the founder")?;
    world.set_organism_aim(founder, 0)?;
    world.update_mutation_settings(false, 0.0, &[])?;
    let bytes = SaveFile::encode(&world)?;
    let reopened = SaveFile::decode(&bytes)?;
    NurseryObserver::admit(&reopened)?;
    // Compare geometry only: occupied_fraction is a separately published census.
    let after = reopened
        .snapshot()
        .native_light_field
        .ok_or("light band lost after decode")?;
    if reopened.read_native_sun_change() != 2 || geometry_changed(light, after) {
        return Err("native shifted-light start changed during DB3S roundtrip".into());
    }
    let mut file = OpenOptions::new().write(true).create_new(true).open(path)?;
    file.write_all(&bytes)?;
    file.sync_all()?;
    Ok(json!({
        "schema": "darwinbots.campaign.draft.v1", "scenario_id": "nursery",
        "qualification": "draft_unqualified", "seed": seed,
        "checkpoint_sha256": checkpoint_digest(&bytes), "start_x": start_x
    }))
}

fn evaluate(bytes: &[u8], digest: &str, source: &str) -> Outcome<Value> {
    let (mut world, mut observer, dna_blocks) = load_attempt(bytes, digest, source)?;
    for _ in 0..MAX_TICKS {
        let trace = world.tick_with_trace()?;
        if observer.observe(world.snapshot(), &trace)?.is_some() {
            break;
        }
    }
    let verdict = observer
        .verdict()
        .ok_or("missing Nursery verdict after complete horizon")?;
    let (won, failure) = match verdict {
        NurseryVerdict::Won => (true, None),
        NurseryVerdict::Lost(reason) => (false, Some(reason)),
    };
    Ok(json!({
        "schema": "darwinbots.campaign.result.v1", "scenario_id": "nursery",
        "checkpoint_sha256": digest, "seed": observer.seed(), "admitted": true,
        "verdict": if won { "won" } else { "lost" },
        "completed_ticks": world.snapshot().tick, "dna_blocks": dna_blocks,
        "objectives": observer.objectives(),
        "diagnostics": {
            "first_pre_birth_geometrically_sunlit_tick": observer.first_pre_birth_sunlit_tick(),
            "max_pre_birth_east_travel": observer.max_pre_birth_east_travel(),
        },
        "failure_reason": failure,
    }))
}

#[cfg(test)]
mod tests {
    use super::*;
    use darwinbots_engine::ffi::{
        DbBuffer, DbStatus, db_buffer_free, db_engine_command_batch, db_engine_snapshot_json,
    };

    #[test]
    fn live_batch_scores_intermediate_commits_and_keeps_progress_out_of_saves() {
        let directory = tempfile::tempdir().unwrap();
        let checkpoint = directory.path().join("nursery.db3s");
        draft(&checkpoint, 38).unwrap();
        let bytes = read_bounded(&checkpoint, 8 * 1024 * 1024).unwrap();
        let digest = checkpoint_digest(&bytes);
        let mut world = SaveFile::decode(&bytes).unwrap();
        let start = json!({
            "type": "load_nursery_attempt", "checkpoint": bytes, "sha256": digest,
            "dna": "start stop end",
        });
        assert_eq!(batch(&mut world, vec![start]), DbStatus::Ok);
        assert_eq!(snapshot(&world)["campaign_progress"]["status"], "running");

        let rejected = batch(
            &mut world,
            vec![
                json!({"type": "tick", "count": 3}),
                json!({"type": "replace_dna", "slot": 10000, "generation": 0, "dna": "end"}),
            ],
        );
        assert_ne!(rejected, DbStatus::Ok);
        assert_eq!(snapshot(&world)["campaign_progress"]["completed_ticks"], 0);
        assert_eq!(world.snapshot().tick, 0);

        assert_eq!(
            batch(&mut world, vec![json!({"type": "tick", "count": 300})]),
            DbStatus::Ok
        );
        let frame = snapshot(&world);
        assert_eq!(frame["tick"], 240);
        assert_eq!(frame["campaign_progress"]["status"], "lost");
        assert_eq!(frame["campaign_progress"]["completed_ticks"], 240);
        assert_eq!(
            frame["campaign_progress"]["reason"],
            "did_not_swim_into_moving_light"
        );
        let reopened = SaveFile::decode(&SaveFile::encode(&world).unwrap()).unwrap();
        assert!(snapshot(&reopened).get("campaign_progress").is_none());
    }

    fn batch(world: &mut Engine, commands: Vec<Value>) -> DbStatus {
        let input = serde_json::to_vec(&json!({"version": 1, "commands": commands})).unwrap();
        let mut output = DbBuffer::default();
        let result = db_engine_command_batch(world, input.as_ptr(), input.len(), &mut output);
        db_buffer_free(&mut output);
        result
    }

    fn snapshot(world: &Engine) -> Value {
        let mut buffer = DbBuffer::default();
        assert_eq!(db_engine_snapshot_json(world, &mut buffer), DbStatus::Ok);
        let value =
            serde_json::from_slice(unsafe { std::slice::from_raw_parts(buffer.data, buffer.len) })
                .unwrap();
        db_buffer_free(&mut buffer);
        value
    }
}
