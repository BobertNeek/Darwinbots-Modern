//! Independent ordered-contact contract: real shader dispatch, fresh host process,
//! persisted mid-encounter state, and the next four native steps. No timing claims.
//! Run: cargo test -p darwinbots-engine --test remaster_contact_reopen -- --ignored
use darwinbots_engine::{BackendPreference, Engine, EngineConfig, LegacyDna, SaveFile};
use std::{env, fs, path::Path, process::Command};

const CUT: &str = "at-cut.sim";
const PLUS_FOUR: &str = "at-plus-four.sim";
const FULL: &str = "living.db3s";

#[test]
#[ignore = "requires a Vulkan adapter; use the opt-in software or hardware validation lane"]
fn contact_packet_and_ordinary_reopen_the_same_live_world() {
    if let Ok(phase) = env::var("DB2_QA_CUT_PHASE") {
        let directory =
            env::var("DB2_QA_CUT_DIR").expect("child needs its own new output directory");
        if phase == "read" {
            read_cut(Path::new(&directory));
        } else {
            write_cut(Path::new(&directory));
        }
        return;
    }
    // A OnceLock selects ordinary/packet, so each phase of each mode is its own process.
    let temp = tempfile::tempdir().unwrap();
    for mode in ["ordinary", "packet"] {
        let directory = temp.path().join(mode);
        fs::create_dir(&directory).unwrap();
        for phase in ["write", "read"] {
            let mut child = Command::new(env::current_exe().unwrap());
            child
                .args([
                    "--exact",
                    "contact_packet_and_ordinary_reopen_the_same_live_world",
                    "--ignored",
                    "--nocapture",
                ])
                .env("DB2_QA_CUT_DIR", &directory)
                .env("DB2_QA_CUT_PHASE", phase)
                .env("DB2_GPU_VISION", "snapshot")
                .env_remove("DB2_CONTACT_PUBLISH");
            if mode == "packet" {
                child.env("DB2_CONTACT_PUBLISH", "packet");
            }
            assert!(child.status().unwrap().success(), "{mode} {phase} failed");
        }
    }
    for file in [CUT, FULL, PLUS_FOUR] {
        let a = fs::read(temp.path().join("ordinary").join(file)).unwrap();
        let b = fs::read(temp.path().join("packet").join(file)).unwrap();
        assert!(
            a == b,
            "{file}: ordinary and packet disagree ({} / {} bytes)",
            a.len(),
            b.len()
        );
    }
}
fn write_cut(path: &Path) {
    let mut e = Engine::new_native(EngineConfig {
        backend: BackendPreference::Gpu,
        allow_cpu_fallback: false,
        world_width: 5000.,
        world_height: 4500.,
        ..EngineConfig::testing()
    })
    .unwrap();
    let p = LegacyDna::parse("start\n27 .out1 store\nstop").unwrap();
    let q = LegacyDna::parse("start\n-13 .out2 store\nstop").unwrap();
    let mut bots = Vec::new();
    for n in 0..18 {
        let xy = [2110. + (n % 6) as f32 * 6., 2110. + (n / 6) as f32 * 7.];
        let id = e
            .spawn_at(if n % 2 == 0 { p.clone() } else { q.clone() }, xy)
            .unwrap();
        e.set_organism_aim(id, n * 299).unwrap();
        bots.push((id, xy));
    }
    e.tick_many(4).unwrap();
    assert_eq!(e.snapshot_vision_counts(), Some((4, 0)));
    assert!(
        bots.iter().any(|(id, xy)| {
            let r = e.organism(*id).unwrap();
            (r.position[0] - xy[0]).abs() + (r.position[1] - xy[1]).abs() > 10.
        }),
        "overlap control did not resolve"
    );
    assert!(
        bots.iter()
            .any(|(id, _)| e.memory_at(*id, 810).unwrap() != 0
                || e.memory_at(*id, 811).unwrap() != 0),
        "no peer output reached any reference input"
    );
    e.validate_invariants().unwrap();
    fs::write(path.join(CUT), e.export_native_sim().unwrap()).unwrap();
    fs::write(path.join(FULL), SaveFile::encode(&e).unwrap()).unwrap();
    e.tick_many(4).unwrap();
    fs::write(path.join(PLUS_FOUR), e.export_native_sim().unwrap()).unwrap();
}
fn read_cut(path: &Path) {
    let mut e = SaveFile::decode(&fs::read(path.join(FULL)).unwrap()).unwrap();
    assert!(
        e.export_native_sim().unwrap() == fs::read(path.join(CUT)).unwrap(),
        "fresh process altered the native cut"
    );
    e.tick_many(4).unwrap();
    e.validate_invariants().unwrap();
    assert_eq!(e.snapshot_vision_counts(), Some((4, 0)));
    assert!(
        e.export_native_sim().unwrap() == fs::read(path.join(PLUS_FOUR)).unwrap(),
        "reopened future diverged"
    );
}
