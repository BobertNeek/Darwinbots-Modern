use super::*;
use std::path::PathBuf;
const CASE: &str =
    "resident_world::virtual_packet_proof::bounded_virtual_packet_sinks_survive_cut_and_recycle";
const BLINDER: &str =
    include_str!("../../../../Installer/bots/league/17-D. Blinder (F2)-01.03.04.txt");
fn config() -> ResidentConfig {
    ResidentConfig {
        native_fixed_ports: true,
        native_private_vm: true,
        native_peer_ports: true,
        native_actuation_shot: true,
        native_virtual_shots: true,
        actuation_shot_cost: 6,
        extent: [148., 128.],
        sight: 14.4,
        bite_reach: 4.4,
        acceleration: 0.0066,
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
    }
}
fn dna(s: &str) -> ResidentGenome {
    ResidentGenome {
        dna: LegacyDna::parse(s).unwrap(),
        autotroph: false,
    }
}
fn shot(k: i32, v: i32) -> ResidentGenome {
    dna(&format!(
        "cond *.robage 0 = start {v} .shootval store {k} .shoot store stop end"
    ))
}
fn body(genome: u32, position: [f32; 2], heading: f32, generation: u32) -> ResidentBody {
    ResidentBody {
        genome,
        position,
        heading,
        generation,
        alive: 1,
        energy: 10000,
        stock: 10000,
        radius: 1.142788,
        ..Default::default()
    }
}
fn checkpoint(w: &mut ResidentWorld) -> ResidentCheckpoint {
    let c = w.checkpoint().unwrap();
    assert_eq!(c.fault, 0);
    c.checkpoint
}
fn go(w: &mut ResidentWorld, n: u32) -> ResidentCheckpoint {
    let a = w.io();
    w.submit_ticks(n).unwrap();
    let b = w.io();
    assert_eq!(
        (b.maps, b.waits, b.downloaded_bytes, b.setup_upload_bytes),
        (a.maps, a.waits, a.downloaded_bytes, a.setup_upload_bytes)
    );
    assert_eq!(
        (
            b.simulation_submissions - a.simulation_submissions,
            b.submitted_tick_requests - a.submitted_tick_requests
        ),
        (1, u64::from(n))
    );
    checkpoint(w)
}
fn ram(r: &ResidentCheckpoint, slot: usize, k: usize) -> i32 {
    r.private_vm[64 * slot + k - 40]
}
fn close(val: f32, wanted: f32) {
    assert!((val - wanted).abs() < 0.00002, "{val} != {wanted}");
}
fn mass(r: &ResidentCheckpoint) -> i64 {
    i64::from(r.counts.removal_units)
        + i64::from(r.actuation_totals.expense)
        + r.bodies
            .iter()
            .map(|b| i64::from(b.energy + b.stock + b.chloroplasts + b.slime_tenths))
            .chain(
                r.flights
                    .iter()
                    .filter(|p| p.phase == 2)
                    .map(|p| i64::from(p.payload)),
            )
            .sum::<i64>()
}
#[test]
#[ignore = "actual device typed game packet sequence and independent restore"]
fn bounded_virtual_packet_sinks_survive_cut_and_recycle() {
    let out = PathBuf::from(std::env::var_os("DB2_VIRTUAL_OUT").unwrap());
    let cut = out.join("uncontested-t1.json");
    if std::env::var_os("DB2_VIRTUAL_CHILD").is_some() {
        let raw = std::fs::read(cut).unwrap();
        let c: ResidentCheckpoint = serde_json::from_slice(&raw).unwrap();
        assert_eq!((c.version, c.tick, c.actuation_totals.launched), (25, 1, 9));
        let mut w = ResidentWorld::restore(c).unwrap();
        assert_eq!(serde_json::to_vec(&checkpoint(&mut w)).unwrap(), raw);
        std::fs::write(
            out.join("uncontested-t4-fresh.json"),
            serde_json::to_vec(&go(&mut w, 3)).unwrap(),
        )
        .unwrap();
        return;
    }
    let p = std::f32::consts::PI;
    let c = config();
    let g = vec![
        shot(45, 37),
        shot(99, -27),
        shot(340, 58),
        shot(1000, 58),
        shot(2, 18),
        shot(4, 9),
        dna("start *45 .up store *.in1 48 store *.shdn 49 store stop end"),
        dna("start *99 .up store stop end"),
        dna("start *.shdn 99 store stop end"),
        dna("start stop end"),
        shot(40, 5),
        shot(40, 7),
        shot(99, 23),
        dna("start 18 .out1 store stop end"),
        dna("start 4 .strbody store *.hitup 46 store stop end"),
        shot(49, 61),
    ];
    let mut rows = vec![ResidentBody::default(); 159];
    for (i, prog, xy, h) in [
        (0, 0, [10., 22.], 0.),
        (1, 6, [12.45, 22.], 0.),
        (2, 13, [17., 22.], 0.),
        (4, 1, [37., 22.], 0.),
        (5, 7, [39.45, 22.], 0.),
        (9, 2, [64., 22.], 0.),
        (11, 8, [66.45, 22.], 0.),
        (13, 3, [91., 22.], 0.),
        (14, 8, [93.45, 22.], 0.),
        (18, 4, [118., 22.], 0.),
        (19, 9, [120.45, 22.], 0.),
        (59, 5, [10., 60.], 0.),
        (60, 9, [12.45, 60.], 0.),
        (63, 10, [32., 65.], 0.),
        (128, 11, [36.9, 65.], p),
        (130, 12, [34.45, 62.55], p * 0.5),
        (64, 9, [34.45, 65.], 0.),
        (134, 15, [69., 65.], 0.),
        (135, 9, [71.45, 65.], 0.),
        (151, 14, [98., 71.], 0.),
        (152, 9, [99.88, 71.], 0.),
    ] {
        rows[i] = body(prog, xy, h, i as u32 + 19);
    }
    for s in [
        BLINDER,
        "start -8 .shoot store stop end",
        "start 239 .shoot store stop end",
        "start *.eye5 .shoot store stop end",
        "start 41 .shoot store 3 .shootval store -1 .shoot store stop end",
    ] {
        let mut bad = g.clone();
        bad[0] = dna(s);
        assert!(matches!(
            ResidentWorld::new(c, bad, rows.clone()),
            Err(EngineError::Invariant(_))
        ));
    }
    let mut w = ResidentWorld::new(c, g.clone(), rows.clone()).unwrap();
    let t0 = checkpoint(&mut w);
    let t1 = go(&mut w, 1);
    assert!(t1.flights.iter().all(|f| f.phase == 3));
    assert_eq!(t1.actuation_totals.launched, 10);
    assert_eq!(t1.actuation_totals.expense, 60);
    assert_eq!(t1.peer_state[1].in1, 18);
    assert_eq!((ram(&t1, 1, 48), ram(&t1, 1, 45)), (0, 0));
    assert_eq!(t1.peer_state[151].touch & 3, 3);
    assert!(
        t1.flights
            .iter()
            .any(|f| f.nominal_power == -8 && f.payload == 58)
    );
    assert!(t1.shot_taste.iter().all(|t| *t == [0; 4]));
    std::fs::write(
        out.join("virtual-t1.json"),
        serde_json::to_vec(&t1).unwrap(),
    )
    .unwrap();
    let t2 = go(&mut w, 1);
    std::fs::write(
        out.join("virtual-t2.json"),
        serde_json::to_vec(&t2).unwrap(),
    )
    .unwrap();
    assert!(t2.flights.is_empty());
    assert_eq!(
        t2.actuation_totals,
        ResidentActuationTotals {
            launched: 10,
            delivered: 7,
            competing: 1,
            expense: 60,
            protected: 1,
            flavor_only: 1,
            ..Default::default()
        }
    );
    assert_eq!(
        (ram(&t2, 1, 45), ram(&t2, 1, 48), ram(&t2, 1, 49)),
        (37, 18, 0)
    );
    assert_eq!(ram(&t2, 5, 99), -27);
    assert_eq!(t2.shot_taste[1], [0, 45, 0, 0]);
    assert_eq!(t2.shot_taste[11], [0, 340, 0, 0]);
    assert_eq!(t2.shot_taste[14], [0, -8, 0, 0]);
    assert_eq!((ram(&t2, 11, 99), ram(&t2, 14, 99)), (0, 0));
    assert_eq!(
        (t2.bodies[1].velocity, t2.bodies[5].velocity),
        ([0., 0.], [0., 0.])
    );
    close(t2.bodies[19].velocity[0], -0.1188);
    close(t2.bodies[60].velocity[1], 0.0594);
    assert!(matches!(ram(&t2, 64, 40), 5 | 7));
    assert_eq!(ram(&t2, 64, 99), 23);
    assert_eq!(ram(&t2, 135, 49), 61); // silent body is an actual persistent recipient
    assert_eq!(
        (
            t2.bodies[151].energy,
            t2.bodies[151].stock,
            ram(&t2, 151, 46)
        ),
        (9992, 10008, 1)
    );
    let t3 = go(&mut w, 1);
    assert_eq!(
        (ram(&t3, 11, 99), ram(&t3, 14, 99), ram(&t3, 1, 49)),
        (340, -8, 45)
    );
    assert_eq!(t3.shot_taste[11], [0; 4]);
    assert_eq!(t3.shot_taste[14], [0; 4]);
    close(t3.bodies[1].velocity[0], 0.2442);
    close(t3.bodies[5].velocity[0], -0.1782);
    assert_eq!(ram(&t3, 135, 49), 61);
    for q in [&t1, &t2, &t3] {
        assert_eq!(mass(q), mass(&t0));
        assert_eq!(q.flight_totals, ResidentFlightTotals::default());
    }
    let mut unopposed = rows;
    unopposed[128] = ResidentBody::default();
    let mut w = ResidentWorld::new(c, g, unopposed).unwrap();
    std::fs::write(&cut, serde_json::to_vec(&go(&mut w, 1)).unwrap()).unwrap();
    let expected = go(&mut w, 3);
    let kid = std::process::Command::new(std::env::current_exe().unwrap())
        .args(["--ignored", "--exact", CASE, "--nocapture"])
        .env("DB2_VIRTUAL_CHILD", "1")
        .output()
        .unwrap();
    assert!(
        kid.status.success(),
        "{}",
        String::from_utf8_lossy(&kid.stderr)
    );
    assert_eq!(
        std::fs::read(out.join("uncontested-t4-fresh.json")).unwrap(),
        serde_json::to_vec(&expected).unwrap()
    );
    for i in 0..3 {
        let mut corrupt = t2.clone();
        match i {
            0 => corrupt.shot_taste[1][0] = 401,
            1 => corrupt.actuation_totals.protected += 1,
            _ => {
                corrupt.config.native_virtual_shots = false;
                corrupt.version = 24;
            }
        }
        assert!(matches!(
            ResidentWorld::restore(corrupt),
            Err(EngineError::Invariant(_))
        ));
    }
    // Write selects a real old recipient that retires before publishing,
    // while a different local parent reuses the same physical slot.
    let grow = vec![
        shot(40, 33),
        dna("start 1 .strbody store stop end"),
        dna("cond *.robage 1 = start 50 .repro store stop end"),
    ];
    let mut before = vec![
        body(0, [20., 20.], 0., 3),
        body(1, [22.45, 20.], 0., 29),
        body(2, [124., 112.], 0., 6),
    ];
    before[1].energy = 1;
    let mut path = ResidentWorld::new(c, grow, before).unwrap();
    let pending = go(&mut path, 1);
    assert_eq!((pending.bodies[1].alive, pending.bodies[1].energy), (1, 0));
    let gone = go(&mut path, 1);
    assert_eq!((gone.bodies[1].generation, gone.bodies[1].genome), (30, 2));
    assert_eq!(
        (
            ram(&gone, 1, 40),
            gone.shot_taste[1],
            gone.actuation_totals.delivered
        ),
        (0, [0; 4], 1)
    );
    std::fs::write(out.join("result.json"),serde_json::to_vec_pretty(&serde_json::json!({
        "mode":25,"private_delayed":[ram(&t2,1,45),ram(&t2,5,99),t3.bodies[1].velocity[0],t3.bodies[5].velocity[0]],
        "same_recipient_distinct_and_contending":[ram(&t2,64,40),ram(&t2,64,99)],
        "nonwrite_taste_and_consume":[t2.shot_taste[11],t2.shot_taste[14]],
        "totals":t2.actuation_totals,"retired_then_reused_generation":gone.bodies[1].generation,
        "no_compute_host_readback":true,"fresh_uncontended_tick":expected.tick
    })).unwrap()).unwrap();
    println!(
        "actual bounded virtual writes, protected/flavor tasting, movement and recycle; v25 fresh replay"
    );
}
