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
