//! Verify the full native game engine has real hierarchy dispatch and byte-identical
//! optical state/behavior across a fresh-process save/reopen cut, not just a GPU lab.
use darwinbots_engine::{BackendPreference, Engine, EngineConfig, LegacyDna, SaveFile, SpeciesId};
use std::{env, fs, path::Path, process::Command};

#[test]
#[ignore = "requires a Vulkan compute adapter; software mode is correctness-only"]
fn full_native_hierarchy_reopen_is_exact_against_sector_snapshot() {
    if let Ok(kind) = env::var("DB2_QA_HIER_KIND") {
        let out = env::var("DB2_QA_HIER_DIR").unwrap();
        let tree = env::var("DB2_GPU_VISION").as_deref() == Ok("hierarchy");
        if kind == "write" {
            write(Path::new(&out), tree);
        } else {
            read(Path::new(&out), tree);
        }
        return;
    }
    let temp = tempfile::tempdir().unwrap();
    for mode in ["snapshot", "hierarchy"] {
        let dir = temp.path().join(mode);
        fs::create_dir(&dir).unwrap();
        for stage in ["write", "read"] {
            let mut child = Command::new(env::current_exe().unwrap());
            child
                .args([
                    "--exact",
                    "full_native_hierarchy_reopen_is_exact_against_sector_snapshot",
                    "--ignored",
                    "--nocapture",
                ])
                .env("DB2_QA_HIER_KIND", stage)
                .env("DB2_QA_HIER_DIR", &dir)
                .env("DB2_GPU_VISION", mode)
                .env("DB2_CONTACT_PUBLISH", "packet")
                .env("DB2_CONTACT_QUEUE", "packed");
            assert!(child.status().unwrap().success(), "{mode}/{stage}");
        }
    }
    for name in ["world.db3s", "cut.sim", "future.sim"] {
        let a = fs::read(temp.path().join("snapshot").join(name)).unwrap();
        let b = fs::read(temp.path().join("hierarchy").join(name)).unwrap();
        assert!(
            a == b,
            "{name} differs, snapshots {}/{} bytes",
            a.len(),
            b.len()
        );
    }
}
fn verify(e: &Engine, tree: bool, t: u64) {
    assert_eq!(e.snapshot_vision_counts(), Some((t, 0)));
    if tree {
        assert_eq!(e.hierarchy_vision_counts(), Some((t, 0)));
    } else {
        assert_eq!(e.hierarchy_vision_counts(), None);
    }
    e.validate_invariants().unwrap();
}
fn write(path: &Path, tree: bool) {
    let mut e = Engine::new_native(EngineConfig {
        backend: BackendPreference::Gpu,
        allow_cpu_fallback: false,
        organism_capacity: 2048,
        world_width: 16000.,
        world_height: 12000.,
        ..EngineConfig::testing()
    })
    .unwrap();
    let dna = LegacyDna::parse("start 14 .up store 31 .out1 store stop").unwrap();
    let poses = (0..1600).map(|i| [7700. + (i % 40) as f32 * 14., 5720. + (i / 40) as f32 * 14.]);
    let ids = e
        .spawn_species_batch(dna, SpeciesId::default(), poses, 4000)
        .unwrap();
    let before = e.organism(ids[0]).unwrap().position;
    e.tick_many(4).unwrap();
    verify(&e, tree, 4);
    assert_ne!(e.organism(ids[0]).unwrap().position, before);
    assert!(
        ids.iter().any(|&id| e.memory_at(id, 810).unwrap() > 0),
        "expected contact/peer output"
    );
    fs::write(path.join("world.db3s"), SaveFile::encode(&e).unwrap()).unwrap();
    fs::write(path.join("cut.sim"), e.export_native_sim().unwrap()).unwrap();
    e.tick_many(3).unwrap();
    verify(&e, tree, 7);
    fs::write(path.join("future.sim"), e.export_native_sim().unwrap()).unwrap();
}
fn read(path: &Path, tree: bool) {
    let mut e = SaveFile::decode(&fs::read(path.join("world.db3s")).unwrap()).unwrap();
    assert!(e.export_native_sim().unwrap() == fs::read(path.join("cut.sim")).unwrap());
    e.tick_many(3).unwrap();
    verify(&e, tree, 3);
    assert!(e.export_native_sim().unwrap() == fs::read(path.join("future.sim")).unwrap());
}

// Public game commands and two separate processes: exercise actual admission crossover
// with removed slots mid-roster, not a shader fixture or a reconstruction of its input.
#[test]
#[ignore = "live GPU compute contract; software GPU is sufficient for correctness only"]
fn hierarchy_adapts_to_moving_games_with_noncontiguous_slots() {
    use darwinbots_engine::OrganismId;
    let name = "hierarchy_adapts_to_moving_games_with_noncontiguous_slots";
    let counts = |e: &Engine, total, tree, sector| {
        e.validate_invariants().unwrap();
        assert_eq!(e.snapshot_vision_counts(), Some((total, 0)));
        if env::var("DB2_GPU_VISION").as_deref() == Ok("hierarchy") {
            assert_eq!(e.hierarchy_vision_counts(), Some((tree, sector)));
        } else {
            assert_eq!(e.hierarchy_vision_counts(), None);
        }
    };
    let regather = |e: &mut Engine, ids: &[OrganismId]| {
        for (n, &id) in ids.iter().take(120).enumerate() {
            e.move_organism(
                id,
                [7670. + (n % 15) as f32 * 12., 5770. + (n / 15) as f32 * 12.],
            )
            .unwrap();
        }
    };
    if let Ok(stage) = env::var("DB2_QA_ADAPT_STAGE") {
        let dir = std::path::PathBuf::from(env::var_os("DB2_QA_ADAPT_DIR").unwrap());
        if stage == "write" {
            let mut e = Engine::new_native(EngineConfig {
                backend: BackendPreference::Gpu,
                allow_cpu_fallback: false,
                organism_capacity: 2048,
                world_width: 16000.,
                world_height: 12000.,
                ..EngineConfig::testing()
            })
            .unwrap();
            let dna = LegacyDna::parse("start 14 .up store 31 .out1 store stop").unwrap();
            let mut ids = e
                .spawn_species_batch(
                    dna,
                    SpeciesId::default(),
                    (0..1600)
                        .map(|i| [7700. + (i % 40) as f32 * 14., 5720. + (i / 40) as f32 * 14.]),
                    4000,
                )
                .unwrap();
            let gone: Vec<_> = ids.iter().copied().skip(4).step_by(173).collect();
            e.remove_many(&gone).unwrap();
            ids.retain(|i| !gone.contains(i));
            assert!(ids.len() > 1536 && ids.windows(2).any(|p| p[1].slot() > p[0].slot() + 1));
            let old = e.organism(ids[0]).unwrap().position;
            e.tick_many(2).unwrap();
            counts(&e, 2, 2, 0);
            assert_ne!(e.organism(ids[0]).unwrap().position, old);
            assert!(ids.iter().any(|&id| e.memory_at(id, 810).unwrap() > 0));
            for (n, &id) in ids.iter().take(120).enumerate() {
                e.move_organism(
                    id,
                    [
                        400. + (n % 12) as f32 * 1260.,
                        400. + (n / 12) as f32 * 1130.,
                    ],
                )
                .unwrap();
            }
            e.tick_many(2).unwrap();
            counts(&e, 4, 2, 2);
            fs::write(dir.join("ids.json"), serde_json::to_vec(&ids).unwrap()).unwrap();
            fs::write(dir.join("mid.db3s"), SaveFile::encode(&e).unwrap()).unwrap();
            fs::write(dir.join("mid.sim"), e.export_native_sim().unwrap()).unwrap();
            regather(&mut e, &ids);
            e.tick_many(2).unwrap();
            counts(&e, 6, 4, 2);
            fs::write(dir.join("final.sim"), e.export_native_sim().unwrap()).unwrap();
            println!(
                "{} live; {} deleted holes; observed 2 dense, 2 dispersed, 2 dense decision ticks",
                ids.len(),
                gone.len()
            );
        } else {
            let mut e = SaveFile::decode(&fs::read(dir.join("mid.db3s")).unwrap()).unwrap();
            assert!(e.export_native_sim().unwrap() == fs::read(dir.join("mid.sim")).unwrap());
            let ids: Vec<OrganismId> =
                serde_json::from_slice(&fs::read(dir.join("ids.json")).unwrap()).unwrap();
            regather(&mut e, &ids);
            e.tick_many(2).unwrap();
            counts(&e, 2, 2, 0);
            assert!(e.export_native_sim().unwrap() == fs::read(dir.join("final.sim")).unwrap());
        }
        return;
    }
    let tmp = tempfile::tempdir().unwrap();
    for mode in ["snapshot", "hierarchy"] {
        let dir = tmp.path().join(mode);
        fs::create_dir(&dir).unwrap();
        for stage in ["write", "read"] {
            assert!(
                Command::new(env::current_exe().unwrap())
                    .args(["--exact", name, "--ignored", "--nocapture"])
                    .env("DB2_GPU_VISION", mode)
                    .env("DB2_CONTACT_PUBLISH", "packet")
                    .env("DB2_CONTACT_QUEUE", "packed")
                    .env("DB2_QA_ADAPT_DIR", &dir)
                    .env("DB2_QA_ADAPT_STAGE", stage)
                    .status()
                    .unwrap()
                    .success(),
                "{mode}:{stage}"
            );
        }
    }
    for f in ["ids.json", "mid.sim", "mid.db3s", "final.sim"] {
        let old = fs::read(tmp.path().join("snapshot").join(f)).unwrap();
        let new = fs::read(tmp.path().join("hierarchy").join(f)).unwrap();
        assert!(
            old == new,
            "matched native state diverged in {f} ({} vs {} bytes)",
            old.len(),
            new.len()
        );
        println!("snapshot == hierarchy, {f}: {} bytes", old.len());
    }
}
