//! Genuine native asset and two auditable private-store VM controls, one dispatch.
use super::*;
use crate::Engine;
use serde_json::json;
use std::path::PathBuf;
const CASE: &str =
    "resident_world::private_vm_proof::committed_computed_stores_and_native_material";
const CORPUS: &str =
    include_str!("../../../../Installer/bots/league/17-D. Blinder (F2)-01.03.04.txt");
const SPINNER: &str =
    include_str!("../../../../Installer/bots/league/18-Drifting Spinner1 (F2)(Jez)-25.10.03.txt");
const MINIMALIS: &str = include_str!("../../../../Installer/bots/Animal_Minimalis.txt");
const ALGA: &str = include_str!("../../../../Installer/bots/Alga_Minimalis.txt");
const BODY_NATIVE: &[u8] = include_bytes!("../../tests/fixtures/db24832-body-start-48032.sim");

fn prog(s: &str, autotroph: bool) -> ResidentGenome {
    ResidentGenome {
        dna: LegacyDna::parse(s).unwrap(),
        autotroph,
    }
}
fn setup() -> (ResidentConfig, Vec<ResidentGenome>, Vec<ResidentBody>) {
    let cfg = ResidentConfig {
        native_fixed_ports: true,
        native_private_vm: true,
        extent: [140., 110.],
        sight: 14.4,
        bite_reach: 4.4,
        acceleration: 0.025,
        drag: 1.,
        maximum_speed: 0.6,
        upkeep: 0,
        photosynthesis: 0,
        mutation_per_million: 0,
        geometry: ResidentGeometry::CellBitsets,
        native_scale: Some(ResidentNativeScale {
            native_units_per_device: 100.,
            max_contact_diameter: 10.24,
            ambient_impulse: 0.,
            plant_body_permille: 0,
        }),
        feeding: ResidentFeeding::NativeEnergyFlight,
        flight_rule: ResidentFlightRule::StaticNativeDose,
        launch_phase: ResidentLaunchPhase::PostMotion,
        ..Default::default()
    };
    let n = Engine::from_native_sim(BODY_NATIVE).unwrap();
    let native_actor = n.snapshot().organisms[0].id;
    let live_material = n.dna(native_actor).unwrap().clone();
    assert!(
        live_material
            .blocks()
            .iter()
            .any(|x| x.value == crate::sysvar_address("strbody").unwrap())
    );
    let genomes = vec![
        // Author controls with different actual bounded effects. Neither is passed
        // off as an unmodified installed genotype.
        prog(
            "start *80 1 add 80 store *80 2 rnd 81 add store *80 .up store *.up 2 add .up store stop end",
            false,
        ),
        prog(
            "start 80 inc *80 3 mult 82 store *82 -1 mult .dn store 20 .aimsx store stop end",
            false,
        ),
        ResidentGenome {
            dna: live_material,
            autotroph: false,
        },
        prog(SPINNER, false),
        prog(MINIMALIS, false),
        prog(ALGA, true),
        prog(
            "cond *.robage 4 = start 80 inc 25 .repro store stop end",
            false,
        ),
    ];
    let mut bodies = vec![ResidentBody::default(); 146];
    for (id, role, x, y) in [
        (3, 0, 15., 15.),
        (71, 1, 55., 15.),
        (13, 2, 98., 15.),
        (132, 3, 20., 70.),
        (19, 4, 60., 70.),
        (20, 5, 63.35, 70.),
        (8, 5, 23.35, 70.),
        (136, 6, 108., 76.),
    ] {
        bodies[id] = ResidentBody {
            position: [x, y],
            radius: 1.142788,
            energy: 1500,
            stock: 10000,
            alive: 1,
            generation: 1,
            genome: role,
            age: 4,
            ..Default::default()
        };
    }
    (cfg, genomes, bodies)
}

fn read(w: &mut ResidentWorld) -> ResidentCheckpoint {
    let v = w.checkpoint().unwrap();
    assert_eq!(v.fault, 0);
    v.checkpoint
}
fn go(w: &mut ResidentWorld, n: u32) -> ResidentCheckpoint {
    let a = w.io();
    w.submit_ticks(n).unwrap();
    let b = w.io();
    assert_eq!(
        (a.maps, a.waits, a.frame_reads, a.setup_upload_bytes),
        (b.maps, b.waits, b.frame_reads, b.setup_upload_bytes)
    );
    assert_eq!(b.simulation_submissions, a.simulation_submissions + 1);
    read(w)
}
fn each(c: &ResidentCheckpoint, id: usize) -> &[i32] {
    &c.private_vm[id * PRIVATE_VM_WORDS..(id + 1) * PRIVATE_VM_WORDS]
}
fn mass(c: &ResidentCheckpoint) -> i64 {
    c.bodies
        .iter()
        .map(|b| i64::from(b.energy + b.stock + b.chloroplasts + b.slime_tenths))
        .chain(c.flights.iter().map(|f| i64::from(f.payload)))
        .sum()
}
fn signed(x: f32) -> f32 {
    if x > std::f32::consts::PI {
        x - std::f32::consts::TAU
    } else {
        x
    }
}

#[test]
#[ignore = "actual persistent device VM plus authentic extracted native material role"]
fn committed_computed_stores_and_native_material() {
    let out = PathBuf::from(std::env::var_os("DB2_PRIVATE_OUT").unwrap());
    let path = out.join("private-at-cut.json");
    if std::env::var_os("DB2_PRIVATE_CHILD").is_some() {
        let data = std::fs::read(&path).unwrap();
        let cut: ResidentCheckpoint = serde_json::from_slice(&data).unwrap();
        assert_eq!((cut.version, cut.tick, each(&cut, 3)[40]), (22, 1, 1));
        let mut w = ResidentWorld::restore(cut).unwrap();
        assert_eq!(serde_json::to_vec(&read(&mut w)).unwrap(), data);
        std::fs::write(
            out.join("private-continued.fresh.json"),
            serde_json::to_vec(&go(&mut w, 32)).unwrap(),
        )
        .unwrap();
        return;
    }
    let (c, g, b) = setup();
    assert_eq!(resident_version(&c), 22);
    let e = super::genome::compile_private_vm(&g).unwrap();
    assert_eq!(
        [e[4] & (1 << 8), e[10] & (1 << 8), e[16] & (1 << 9)],
        [256, 256, 512]
    );
    for src in [
        CORPUS, // still requires cross-actor dynamically targeted memory effects
        "start 99 10 rnd 95 add store stop end",
        "start 1 40 rnd 80 add inc stop end",
        "start *.nrg .shoot store stop end",
        "start 1 7 2 mult store stop end",
    ] {
        let d = prog(src, false);
        let mut gg = g.clone();
        gg[0] = d;
        assert!(matches!(
            ResidentWorld::new(c, gg, b.clone()),
            Err(EngineError::Invariant(_))
        ));
    }
    let mut old = c;
    old.native_private_vm = false;
    assert!(matches!(
        ResidentWorld::new(old, g.clone(), b.clone()),
        Err(EngineError::Invariant(_))
    ));
    let mut w = ResidentWorld::new(c, g.clone(), b.clone()).unwrap();
    let first = go(&mut w, 1);
    assert_eq!((first.version, first.tick), (22, 1));
    assert_eq!(first.private_vm.len(), 146 * 64);
    assert_eq!(each(&first, 3)[40], 1);
    assert_eq!(each(&first, 3)[41..44].iter().sum::<i32>(), 1);
    assert_eq!((each(&first, 71)[40], each(&first, 71)[42]), (1, 3));
    assert!(first.bodies[3].velocity[0] > 0.07 && first.bodies[71].velocity[0] > 0.07);
    assert!((signed(first.bodies[71].heading) + 0.1).abs() < 0.00003);
    assert_eq!(
        (first.bodies[13].energy, first.bodies[13].stock),
        (1495, 10005)
    );
    assert_eq!(each(&first, 136)[40], 1);
    assert_eq!(first.counts.births, 1);
    let kids: Vec<_> = first
        .bodies
        .iter()
        .enumerate()
        .filter(|(i, k)| k.alive == 1 && b[*i].alive == 0)
        .collect();
    assert_eq!(kids.len(), 1);
    assert!(each(&first, kids[0].0).iter().all(|&x| x == 0));
    assert_eq!(
        first
            .flights
            .iter()
            .filter(|f| f.phase == 1)
            .map(|f| f.owner)
            .collect::<std::collections::BTreeSet<_>>(),
        std::collections::BTreeSet::from([19, 132])
    );
    let initial: i64 = b.iter().map(|r| i64::from(r.energy + r.stock)).sum();
    assert_eq!(
        mass(&first) + i64::from(first.counts.removal_units),
        initial
    );

    let payload = serde_json::to_vec(&first).unwrap();
    std::fs::write(&path, &payload).unwrap();
    let mut denied = first.clone();
    denied.private_vm[63] = 1;
    assert!(matches!(
        ResidentWorld::restore(denied),
        Err(EngineError::Invariant(_))
    ));
    let mut denied = first.clone();
    denied.private_vm.pop();
    assert!(matches!(
        ResidentWorld::restore(denied),
        Err(EngineError::Invariant(_))
    ));
    let mut denied = first.clone();
    denied.private_vm[13 * PRIVATE_VM_WORDS] = 1; // real body fixture has no local RAM authority
    assert!(matches!(
        ResidentWorld::restore(denied),
        Err(EngineError::Invariant(_))
    ));
    let mut denied = first.clone();
    denied.config.mutation_per_million = 1;
    assert!(matches!(
        ResidentWorld::restore(denied),
        Err(EngineError::Invariant(_))
    ));
    let mut denied = first.clone();
    denied.bodies[3].allele_delta = 1;
    assert!(matches!(
        ResidentWorld::restore(denied),
        Err(EngineError::Invariant(_))
    ));
    let mut denied = first.clone();
    denied.version = 21;
    assert!(matches!(
        ResidentWorld::restore(denied),
        Err(EngineError::Invariant(_))
    ));
    let mut retire = first.clone();
    retire.bodies[3].energy = 0;
    let mut dead = ResidentWorld::restore(retire).unwrap();
    let after = go(&mut dead, 1);
    assert_eq!(after.bodies[3].alive, 0);
    assert!(each(&after, 3).iter().all(|&x| x == 0));
    let fresh = std::process::Command::new(std::env::current_exe().unwrap())
        .args(["--exact", CASE, "--ignored", "--nocapture"])
        .env("DB2_PRIVATE_CHILD", "1")
        .output()
        .unwrap();
    assert!(
        fresh.status.success(),
        "{}\n{}",
        String::from_utf8_lossy(&fresh.stdout),
        String::from_utf8_lossy(&fresh.stderr)
    );
    let late = go(&mut w, 32);
    assert_eq!(late.tick, 33);
    assert_eq!(
        (each(&late, 3)[40], each(&late, 71)[40], each(&late, 71)[42]),
        (33, 33, 99)
    );
    assert!(each(&late, 3)[41..44].iter().any(|&x| x > 1));
    assert!(late.counts.feed_units > 0 && late.flight_totals.returns_arrived >= 2);
    assert_eq!(
        (late.bodies[13].energy, late.bodies[13].stock),
        (1335, 10165)
    );
    assert_eq!(mass(&late) + i64::from(late.counts.removal_units), initial);
    assert_eq!(
        serde_json::to_vec(&late).unwrap(),
        std::fs::read(out.join("private-continued.fresh.json")).unwrap()
    );
    eprintln!(
        "actual private states: counters 33/33, indirect locals {:?}; native body asset 1500→{}; {} real paid energy",
        &each(&late, 3)[41..44],
        late.bodies[13].energy,
        late.counts.feed_units
    );
    std::fs::write(out.join("private-result.json"),serde_json::to_vec_pretty(&json!({
        "scope":"two authored bounded private VM controls, unedited shipped Spinner & Minimalis & Alga, and actual native saved fixture body program",
        "storage_words_per_slot":64,"memory": [each(&late,3)[40..44].to_vec(),each(&late,71)[40..44].to_vec()],
        "native_fixture_body_gain":[1500-late.bodies[13].energy,late.bodies[13].stock-10000],
        "paid":late.counts.feed_units,"reopened_at":1,"continued_to":33,"compute_host_maps":0,"own_credits_conserved":true,
        "spawn_private_zeroed":true,"death_private_zeroed":true
    })).unwrap()).unwrap();
}
