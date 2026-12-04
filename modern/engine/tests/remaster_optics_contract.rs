//! Behavioral contract across exact and opt-in optics. No equality between backends:
//! test the animal sees what it should and forgets the target when it moves behind.
use darwinbots_engine::{BackendPreference, Engine, EngineConfig, LegacyDna, Obstacle, SaveFile};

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

    let snapshot = backend == BackendPreference::Gpu
        && std::env::var("DB2_GPU_VISION").as_deref() == Ok("snapshot");
    assert_eq!(engine.snapshot_vision_counts().is_some(), snapshot);
    if snapshot {
        assert_eq!(engine.snapshot_vision_counts(), Some((7, 0)));
    }
    engine
        .add_obstacle(Obstacle::new(42, [1680.0, 1400.0], [1760.0, 1600.0]))
        .unwrap();
    engine.tick().unwrap();
    assert_ne!(
        engine.memory(observer, "refxpos").unwrap(),
        1950,
        "opaque barrier leaked target"
    );
    if snapshot {
        assert_eq!(engine.snapshot_vision_counts(), Some((7, 1)));
    }
    engine.remove_obstacle(42).unwrap();
    engine.tick().unwrap();
    assert_eq!(engine.memory(observer, "refxpos").unwrap(), 1950);
    if snapshot {
        assert_eq!(engine.snapshot_vision_counts(), Some((8, 1)));
    }
    let checkpoint = SaveFile::encode(&engine).unwrap();
    let mut restored = SaveFile::decode(&checkpoint).unwrap();
    assert_eq!(restored.backend(), engine.backend());
    assert_eq!(restored.snapshot_vision_counts().is_some(), snapshot);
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
