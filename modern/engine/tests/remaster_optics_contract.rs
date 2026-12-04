//! Behavioral contract across exact and opt-in optics. No equality between backends:
//! test the animal sees what it should and forgets the target when it moves behind.
use darwinbots_engine::{BackendPreference, Engine, EngineConfig, LegacyDna, SaveFile};

fn optics_and_resume(backend: BackendPreference) {
    let mut engine = Engine::new_native(EngineConfig {
        backend,
        allow_cpu_fallback: false,
        world_width: 8000.0,
        world_height: 6000.0,
        ..EngineConfig::testing()
    })
    .unwrap();
    let idle = LegacyDna::parse("start stop").unwrap();
    let observer = engine.spawn_at(idle.clone(), [1500.0, 1500.0]).unwrap();
    engine.set_organism_aim(observer, 0).unwrap();
    engine.tick().unwrap();
    assert_eq!(
        engine.memory(observer, "eye5").unwrap(),
        0,
        "self or phantom target"
    );
    let target = engine.spawn_at(idle, [1950.0, 1500.0]).unwrap();
    engine.tick_many(2).unwrap();
    assert!(
        engine.memory(observer, "eye5").unwrap() > 0,
        "missed single target in front"
    );
    assert_eq!(engine.memory(observer, "refxpos").unwrap(), 1950);
    engine.move_organism(target, [1050.0, 1500.0]).unwrap();
    engine.tick_many(2).unwrap();
    assert_eq!(
        engine.memory(observer, "eye5").unwrap(),
        0,
        "stale target behind viewer"
    );
    assert_eq!(
        engine.memory(observer, "refxpos").unwrap(),
        0,
        "stale reference"
    );
    engine.move_organism(target, [1950.0, 1500.0]).unwrap();
    engine.tick_many(2).unwrap();
    assert!(
        engine.memory(observer, "eye5").unwrap() > 0,
        "did not reacquire"
    );
    engine.validate_invariants().unwrap();

    let checkpoint = SaveFile::encode(&engine).unwrap();
    let mut restored = SaveFile::decode(&checkpoint).unwrap();
    assert_eq!(restored.backend(), engine.backend());
    let native = engine.export_native_sim().unwrap();
    assert_eq!(
        restored.export_native_sim().unwrap(),
        native,
        "reopen altered native state"
    );
    engine.tick().unwrap();
    restored.tick().unwrap();
    restored.validate_invariants().unwrap();
    assert_eq!(
        restored.export_native_sim().unwrap(),
        engine.export_native_sim().unwrap(),
        "next tick after reopen diverged in the same mode"
    );
}

#[test]
fn cpu_optics_contract() {
    optics_and_resume(BackendPreference::Cpu);
}

// Explicit opt-in: expected to fail on a host without a GPU adapter; never silently skip.
#[test]
#[ignore = "requires a Vulkan adapter; software is fine for correctness only"]
fn gpu_optics_contract() {
    optics_and_resume(BackendPreference::Gpu);
}
