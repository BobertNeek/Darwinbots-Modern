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

// Move the same target around the same observer rather than sampling only a crowded,
// default-eyed culture. Custom eyes and crossing the 0/2π bearing seam use different GPU math.
#[test]
#[ignore = "requires DB2_GPU_VISION=snapshot and a Vulkan adapter"]
fn configured_eyes_remain_directional_across_bearings() {
    assert_eq!(std::env::var("DB2_GPU_VISION").as_deref(), Ok("snapshot"));
    for (name, program) in [
        ("standard", "start stop"),
        ("aimed", "start 314 .eye5dir store stop"),
        (
            "asymmetric",
            "start -80 .eye2width store 180 .eye8dir store stop",
        ),
    ] {
        let mut engines = [BackendPreference::Cpu, BackendPreference::Gpu].map(|backend| {
            let mut e = Engine::new_native(EngineConfig {
                backend,
                allow_cpu_fallback: false,
                world_width: 8000.0,
                world_height: 6000.0,
                ..EngineConfig::testing()
            })
            .unwrap();
            let observer = e
                .spawn_at(LegacyDna::parse(program).unwrap(), [3500.0, 3000.0])
                .unwrap();
            e.set_organism_aim(observer, 0).unwrap();
            let target = e
                .spawn_at(LegacyDna::parse("start stop").unwrap(), [4200.0, 3000.0])
                .unwrap();
            (e, observer, target)
        });
        let mut hits = 0;
        let mut misses = 0;
        for degrees in [
            -155.0_f32, -94.0, -60.0, -32.0, -18.0, -8.0, -2.0, 2.0, 8.0, 18.0, 32.0, 60.0, 94.0,
            155.0,
        ] {
            let a = degrees.to_radians();
            let position = [3500.0 + 720.0 * a.cos(), 3000.0 - 720.0 * a.sin()];
            let mut flags = [[false; 9]; 2];
            for (row, (e, o, t)) in engines.iter_mut().enumerate() {
                e.move_organism(*t, position).unwrap();
                e.tick_many(2).unwrap();
                for i in 0..9 {
                    let value = e.memory_at(*o, 501 + i).unwrap();
                    assert!((0..=32000).contains(&value));
                    flags[row][i as usize] = value > 0;
                }
            }
            hits += flags[0].iter().filter(|v| **v).count();
            misses += flags[0].iter().filter(|v| !**v).count();
            // Away from ambiguous edges, changing sectors or shape must not discard
            // a target from every eye, invent a target, or move it across the whole view.
            assert_eq!(
                flags[0].contains(&true),
                flags[1].contains(&true),
                "{name} {degrees}: {flags:?}"
            );
            for i in 0..9 {
                if flags[0][i] {
                    assert!(
                        flags[1][i.saturating_sub(1)..=(i + 1).min(8)].contains(&true),
                        "{name} {degrees}: lost CPU eye {i}, {flags:?}"
                    );
                } else if flags[1][i] {
                    assert!(
                        flags[0][i.saturating_sub(1)..=(i + 1).min(8)].contains(&true),
                        "{name} {degrees}: phantom GPU eye {i}, {flags:?}"
                    );
                }
            }
        }
        assert!(hits > 0 && misses > 0);
        assert_eq!(engines[1].0.snapshot_vision_counts(), Some((28, 0)));
    }
}
