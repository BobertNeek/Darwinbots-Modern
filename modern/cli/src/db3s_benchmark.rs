use clap::ValueEnum;
use darwinbots_engine::{
    BackendKind, BackendPreference, Engine, EngineConfig, SaveFile, SpeciesDefinition,
};
use serde_json::{Value, json};
use std::{error::Error, fs, path::Path, time::Instant};

#[derive(Clone, Copy, Debug, ValueEnum)]
pub(crate) enum Backend {
    Cpu,
    Gpu,
    Compare,
    GpuResident,
}

const RESIDENT_UNAVAILABLE: &str = "This build has no GPU-resident DB3S executor. Its GPU physics backend reads state back to the CPU.";
const POPULATIONS: [usize; 3] = [200, 1_000, 5_000];
const SEED: u64 = 38_112;
const FIELD_SIZE: f32 = 64_000.0;

pub(crate) fn run(
    directory: &Path,
    ticks: u32,
    warmup_ticks: u32,
    repeats: u32,
    backend: Backend,
) -> Result<Value, Box<dyn Error>> {
    if matches!(backend, Backend::GpuResident) {
        return Err(RESIDENT_UNAVAILABLE.into());
    }

    if matches!(backend, Backend::Compare) {
        let cpu_workloads = run_backend(directory, ticks, warmup_ticks, repeats, BackendPreference::Cpu)?;
        let gpu_section = match run_backend(directory, ticks, warmup_ticks, repeats, BackendPreference::Gpu) {
            Ok(workloads) => {
                let speedups = cpu_workloads
                    .iter()
                    .zip(workloads.iter())
                    .map(|(cpu, gpu)| {
                        let cpu_tps = cpu["median_ticks_per_second"].as_f64().unwrap_or(0.0);
                        let gpu_tps = gpu["median_ticks_per_second"].as_f64().unwrap_or(0.0);
                        json!({
                            "initial_population": cpu["initial_population"],
                            "cpu_median_tps": cpu_tps,
                            "gpu_median_tps": gpu_tps,
                            "gpu_over_cpu_ratio": if cpu_tps > 0.0 { gpu_tps / cpu_tps } else { 0.0 },
                            "state_hash_matches": cpu["final_state_hash"] == gpu["final_state_hash"],
                        })
                    })
                    .collect::<Vec<_>>();
                json!({ "status": "ok", "workloads": workloads, "comparison": speedups })
            }
            Err(error) => json!({ "status": "unavailable", "reason": error.to_string() }),
        };
        return Ok(json!({
            "schema": "darwinbots.bench-db3s.v1",
            "backend": "compare",
            "gpu_resident": { "status": "unavailable", "reason": RESIDENT_UNAVAILABLE },
            "time_scope": "native engine tick batches with final snapshot publication; excludes loads, warmup, JSON and rendering",
            "build_profile": if cfg!(debug_assertions) { "debug" } else { "release" },
            "ticks_per_sample": ticks,
            "warmup_ticks": warmup_ticks,
            "cpu_workloads": cpu_workloads,
            "gpu_hybrid": gpu_section,
        }));
    }

    let preference = match backend {
        Backend::Gpu => BackendPreference::Gpu,
        _ => BackendPreference::Cpu,
    };
    let workloads = run_backend(directory, ticks, warmup_ticks, repeats, preference)?;
    Ok(json!({
        "schema": "darwinbots.bench-db3s.v1",
        "backend": if matches!(preference, BackendPreference::Gpu) { "gpu" } else { "cpu" },
        "gpu_resident": { "status": "unavailable", "reason": RESIDENT_UNAVAILABLE },
        "time_scope": "native engine tick batches with final snapshot publication; excludes loads, warmup, JSON and rendering",
        "build_profile": if cfg!(debug_assertions) { "debug" } else { "release" },
        "ticks_per_sample": ticks,
        "warmup_ticks": warmup_ticks,
        "workloads": workloads,
    }))
}

fn run_backend(
    directory: &Path,
    ticks: u32,
    warmup_ticks: u32,
    repeats: u32,
    preference: BackendPreference,
) -> Result<Vec<Value>, Box<dyn Error>> {
    POPULATIONS
        .into_iter()
        .map(|population| {
            let filename = format!("mixed-{population}.db3s");
            let bytes = fs::read(directory.join(&filename))?;
            measure(&bytes, population, ticks, warmup_ticks, repeats, preference)
                .map_err(|error| format!("{filename}: {error}").into())
        })
        .collect::<Result<Vec<_>, Box<dyn Error>>>()
}

pub(crate) fn write_fixtures(directory: &Path, bots: &Path) -> Result<Value, Box<dyn Error>> {
    let outputs = POPULATIONS.map(|population| directory.join(format!("mixed-{population}.db3s")));
    if outputs.iter().any(|path| path.exists()) {
        return Err("benchmark fixtures already exist; choose a new directory".into());
    }
    let mut written = Vec::new();
    fs::create_dir_all(directory)?;
    for (population, path) in POPULATIONS.into_iter().zip(outputs) {
        let engine = stock_fixture(population, bots)?;
        crate::native_comparison::write_new(&path, &SaveFile::encode(&engine)?)?;
        written.push(json!({
            "path": path,
            "population": population,
            "initial_state_hash": crate::snapshot_hash(&engine)?,
        }));
    }
    Ok(json!({"schema": "darwinbots.bench-db3s-fixtures.v1", "seed": SEED, "fixtures": written}))
}

fn stock_fixture(population: usize, bots: &Path) -> Result<Engine, Box<dyn Error>> {
    let mut engine = Engine::new_native(EngineConfig {
        seed: SEED,
        backend: BackendPreference::Cpu,
        organism_capacity: 12_000,
        vegetable_population_cap: 6_000,
        world_width: FIELD_SIZE,
        world_height: FIELD_SIZE,
        ..EngineConfig::default()
    })?;
    let pairs = crate::probe::grid_positions(population / 2, FIELD_SIZE, FIELD_SIZE);
    for (name, vegetable, energy, offset) in [
        ("Alga_Minimalis_Chloroplastus.txt", true, 10_000, 220.0),
        ("Animal_Minimalis.txt", false, 4_000, -220.0),
    ] {
        let bot = crate::dna_source::read(&engine, &bots.join(name))?;
        if !bot.dna.compatibility_warnings().is_empty() {
            return Err(format!("{name}: {}", bot.dna.compatibility_warnings().join("; ")).into());
        }
        let species = engine.register_species(SpeciesDefinition {
            name: bot.name,
            vegetable,
            minimum_population: 0,
            reseed: false,
            mutation_profile: bot.mutation_profile,
            ..SpeciesDefinition::default()
        });
        engine.spawn_species_batch(
            bot.dna,
            species,
            pairs.iter().map(|&[x, y]| [x + offset, y]),
            energy,
        )?;
        engine.retain_species_template_source(species, bot.source)?;
    }
    engine.validate_invariants()?;
    Ok(engine)
}

fn measure(
    bytes: &[u8],
    expected_population: usize,
    ticks: u32,
    warmup_ticks: u32,
    repeats: u32,
    preference: BackendPreference,
) -> Result<Value, Box<dyn Error>> {
    let expected_kind = match preference {
        BackendPreference::Gpu => BackendKind::Gpu,
        _ => BackendKind::Cpu,
    };
    let mut samples = Vec::new();
    let mut rates = Vec::new();
    let mut expected_final_hash = None;
    let mut initial_hash = String::new();
    for _ in 0..repeats {
        let mut engine = SaveFile::decode_db3s_with_backend(bytes, preference)?;
        let initial = engine.snapshot();
        let vegetables = initial
            .organisms
            .iter()
            .filter(|bot| {
                bot.vegetable && bot.flags.exists && !bot.flags.corpse && !bot.flags.hidden
            })
            .count();
        if initial.native_cycle.is_none()
            || engine.backend() != expected_kind
            || engine.population() != expected_population
            || vegetables != expected_population / 2
        {
            return Err(format!(
                "expected a native checkpoint with {expected_population} live robots, half plants; found {} robots and {vegetables} plants",
                engine.population()
            )
            .into());
        }
        if initial_hash.is_empty() {
            initial_hash = crate::snapshot_hash(&engine)?;
        }
        let initial_tick = initial.tick;
        engine.tick_many(warmup_ticks)?;
        let after_warmup = engine.snapshot();
        if after_warmup.tick.checked_sub(initial_tick) != Some(u64::from(warmup_ticks)) {
            return Err("checkpoint did not commit the requested warmup ticks".into());
        }
        let start_tick = after_warmup.tick;
        let start_population = after_warmup.stats.population;
        let starting_births = after_warmup.stats.births;
        let starting_shots = after_warmup.stats.shots_fired;
        let starting_impacts = after_warmup.stats.projectile_impacts;
        let starting_feeds = after_warmup.stats.feeding_events;
        let started = Instant::now();
        engine.tick_many(ticks)?;
        let elapsed = started.elapsed().as_secs_f64().max(f64::EPSILON);
        let final_snapshot = engine.snapshot();
        if final_snapshot.tick.checked_sub(start_tick) != Some(u64::from(ticks)) {
            return Err("checkpoint did not commit the requested measured ticks".into());
        }
        engine.validate_invariants()?;
        let final_hash = crate::snapshot_hash(&engine)?;
        match &expected_final_hash {
            Some(expected) if expected != &final_hash => {
                return Err("replayed samples produced different final state fingerprints".into());
            }
            None => expected_final_hash = Some(final_hash),
            _ => {}
        }

        let rate = f64::from(ticks) / elapsed;
        rates.push(rate);
        samples.push(json!({
            "elapsed_seconds": elapsed,
            "ticks_per_second": rate,
            "start_tick": start_tick,
            "end_tick": final_snapshot.tick,
            "start_population": start_population,
            "end_population": final_snapshot.stats.population,
            "births": final_snapshot.stats.births.saturating_sub(starting_births),
            "shots_fired": final_snapshot.stats.shots_fired.saturating_sub(starting_shots),
            "projectile_impacts": final_snapshot.stats.projectile_impacts.saturating_sub(starting_impacts),
            "feeding_events": final_snapshot.stats.feeding_events.saturating_sub(starting_feeds),
        }));
    }

    rates.sort_by(f64::total_cmp);
    let middle = rates.len() / 2;
    let median = (rates[(rates.len() - 1) / 2] + rates[middle]) / 2.0;
    Ok(json!({
        "initial_population": expected_population,
        "initial_state_hash": initial_hash,
        "final_state_hash": expected_final_hash,
        "median_ticks_per_second": median,
        "samples": samples,
    }))
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn replays_a_mixed_native_checkpoint_without_advancing_the_input() {
        let mut engine = Engine::new_native(EngineConfig {
            backend: BackendPreference::Cpu,
            ..EngineConfig::testing()
        })
        .unwrap();
        let animals = engine.register_species(SpeciesDefinition::default());
        let plants = engine.register_species(SpeciesDefinition {
            name: "Plants".into(),
            vegetable: true,
            ..SpeciesDefinition::default()
        });
        let dna = engine.load_dna_source("start stop end").unwrap();
        engine
            .spawn_species_batch(dna.clone(), animals, [[500.0, 500.0], [900.0, 500.0]], 4000)
            .unwrap();
        engine
            .spawn_species_batch(dna, plants, [[500.0, 900.0], [900.0, 900.0]], 4000)
            .unwrap();
        let checkpoint = SaveFile::encode(&engine).unwrap();
        let result = measure(&checkpoint, 4, 2, 1, 2, BackendPreference::Cpu).unwrap();
        assert_eq!(result["initial_population"], 4);
        assert!(result["final_state_hash"].is_string());
        for sample in result["samples"].as_array().unwrap() {
            assert_eq!(sample["start_tick"], 1);
            assert_eq!(sample["end_tick"], 3);
            assert!(sample["ticks_per_second"].as_f64().unwrap() > 0.0);
        }
        assert_eq!(SaveFile::decode(&checkpoint).unwrap().snapshot().tick, 0);
        assert!(measure(&checkpoint, 6, 2, 1, 1, BackendPreference::Cpu).is_err());
    }

    #[test]
    fn resident_benchmark_rejects_the_hybrid_backend_before_reading_fixtures() {
        let error = run(Path::new("missing"), 1, 0, 1, Backend::GpuResident).unwrap_err();
        assert_eq!(error.to_string(), RESIDENT_UNAVAILABLE);
    }

    #[test]
    fn stock_fixture_exercises_combat_and_reproduction_in_the_default_window() {
        let bots = Path::new(env!("CARGO_MANIFEST_DIR")).join("../../Installer/bots");
        let checkpoint = SaveFile::encode(&stock_fixture(200, &bots).unwrap()).unwrap();
        let result = measure(&checkpoint, 200, 16, 0, 1, BackendPreference::Cpu).unwrap();
        let sample = &result["samples"][0];
        assert!(sample["births"].as_u64().unwrap() > 0, "{sample}");
        assert!(sample["feeding_events"].as_u64().unwrap() > 0, "{sample}");
    }
}
