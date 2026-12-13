//! Peer ports are exercised with real native DNA on the device, not host actions.
use super::*;
use std::path::PathBuf;

const CASE: &str = "resident_world::peer_publication_proof::native_peer_ports_publish_then_persist";
const BLINDER: &str =
    include_str!("../../../../Installer/bots/league/17-D. Blinder (F2)-01.03.04.txt");
const WATCH: &str = "start *.in1 41 store *.hit 42 store *.hitup 43 store *.hitdn 44 store *.hitdx 45 store *.hitsx 46 store stop cond *.in1 -13 = start 20 .up store stop cond *.in1 29 = start 4 .up store stop end";

fn config(geometry: ResidentGeometry) -> ResidentConfig {
    ResidentConfig {
        native_fixed_ports: true,
        native_private_vm: true,
        native_peer_ports: true,
        extent: [148., 128.],
        sight: 14.4,
        bite_reach: 4.4,
        acceleration: 0.025,
        drag: 1.,
        maximum_speed: 0.6,
        upkeep: 0,
        photosynthesis: 0,
        mutation_per_million: 0,
        geometry,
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

fn body(genome: u32, position: [f32; 2]) -> ResidentBody {
    ResidentBody {
        position,
        genome,
        alive: 1,
        energy: 2000,
        stock: 10000,
        radius: 1.142788,
        ..Default::default()
    }
}

fn read(w: &mut ResidentWorld) -> ResidentCheckpoint {
    let x = w.checkpoint().unwrap();
    assert_eq!(x.fault, 0);
    x.checkpoint
}

fn go(w: &mut ResidentWorld, n: u32) -> ResidentCheckpoint {
    let a = w.io();
    w.submit_ticks(n).unwrap();
    let b = w.io();
    assert_eq!(
        (
            a.maps,
            a.waits,
            a.downloaded_bytes,
            a.setup_upload_bytes,
            a.frame_reads
        ),
        (
            b.maps,
            b.waits,
            b.downloaded_bytes,
            b.setup_upload_bytes,
            b.frame_reads
        )
    );
    assert_eq!(b.simulation_submissions - a.simulation_submissions, 1);
    assert_eq!(
        b.submitted_tick_requests - a.submitted_tick_requests,
        u64::from(n)
    );
    read(w)
}

fn ram(c: &ResidentCheckpoint, i: usize, address: usize) -> i32 {
    c.private_vm[i * PRIVATE_VM_WORDS + address - 40]
}

fn assert_port(
    c: &ResidentCheckpoint,
    slot: usize,
    from: Option<(usize, u32)>,
    v: i32,
    touch: u32,
) {
    let row = c.peer_state[slot];
    let (n, generation) = from.map_or((0, 0), |(s, g)| (s as u32 + 1, g));
    assert_eq!(
        (row.in1, row.touch, row.source_slot, row.source_generation),
        (v, touch, n, generation),
        "at tick {} slot {slot}",
        c.tick
    );
}

fn programs() -> Vec<ResidentGenome> {
    vec![
        dna(WATCH),
        // Verify read-your-own output, not a read of the prior peer bank.
        dna("start -32000 -13 add .out1 store *.out1 48 store stop end"),
        dna("start 32000 29 add .out1 store stop end"),
        dna("start stop end"),
    ]
}

fn room() -> Vec<ResidentBody> {
    let mut rows = vec![ResidentBody::default(); 143];
    for (slot, genome, position) in [
        (0, 0, [20., 20.]),
        (63, 1, [25., 20.]),
        (13, 2, [29., 20.]),
        (64, 0, [70., 20.]),
        (17, 2, [75., 20.]),
        (5, 1, [79., 20.]),
        (65, 0, [20., 65.]),
        (76, 1, [15., 65.]), // behind, gap
        (66, 0, [70., 65.]),
        (111, 3, [74., 65.]),
        (62, 2, [79., 65.]),
        (67, 0, [105., 50.]),
        (141, 1, [106.8, 50.]), // before move, east
        (68, 0, [105., 88.]),
        (142, 2, [105., 89.8]), // south, touch fallback
        (69, 0, [40., 100.]),
        (71, 2, [38.2, 100.]), // west, touch fallback
        (70, 0, [62., 104.]),
        (72, 1, [62., 102.2]), // north, touch fallback
    ] {
        rows[slot] = body(genome, position);
        rows[slot].generation = slot as u32 * 2 + 1;
    }
    rows
}

#[test]
#[ignore = "requires actual device peer-state dispatch and independent fresh process"]
fn native_peer_ports_publish_then_persist() {
    let out = PathBuf::from(std::env::var_os("DB2_PEER_OUT").unwrap());
    let cut = out.join("peer-t1.json");
    if std::env::var_os("DB2_PEER_CHILD").is_some() {
        let raw = std::fs::read(cut).unwrap();
        let c: ResidentCheckpoint = serde_json::from_slice(&raw).unwrap();
        assert_eq!((c.version, c.tick), (23, 1));
        assert_port(&c, 68, Some((142, 285)), 29, 9);
        let mut d = ResidentWorld::restore(c).unwrap();
        assert_eq!(serde_json::to_vec(&read(&mut d)).unwrap(), raw);
        std::fs::write(
            out.join("peer-t3-fresh.json"),
            serde_json::to_vec(&go(&mut d, 2)).unwrap(),
        )
        .unwrap();
        return;
    }
    let c = config(ResidentGeometry::CellBitsets);
    let b = room();
    let mut invalid_genomes = programs();
    invalid_genomes[1] = dna(BLINDER);
    assert!(matches!(
        ResidentWorld::new(c, invalid_genomes, b.clone()),
        Err(EngineError::Invariant(_))
    ));
    let invalid = [
        "start 1 .in1 store stop end",
        "start 1 .hitup store stop end",
        "start *.shsx 41 store stop end",
        "start 239 .shoot store stop end",
    ];
    for p in invalid {
        let mut g = programs();
        g[1] = dna(p);
        assert!(
            matches!(
                ResidentWorld::new(c, g, b.clone()),
                Err(EngineError::Invariant(_))
            ),
            "{p}"
        );
    }

    let mut d = ResidentWorld::new(c, programs(), b.clone()).unwrap();
    let start = read(&mut d);
    assert!(
        start
            .peer_state
            .iter()
            .all(|r| *r == ResidentPeerState::default())
    );
    let t1 = go(&mut d, 1);
    assert_eq!((t1.version, t1.tick), (23, 1));
    assert_port(&t1, 0, Some((63, 127)), -13, 0);
    assert_port(&t1, 64, Some((17, 35)), 29, 0);
    assert_port(&t1, 65, None, 0, 0);
    assert_port(&t1, 66, Some((111, 223)), 0, 0);
    assert_port(&t1, 67, Some((141, 283)), -13, 3);
    assert_port(&t1, 68, Some((142, 285)), 29, 9);
    assert_port(&t1, 69, Some((71, 143)), 29, 5);
    assert_port(&t1, 70, Some((72, 145)), -13, 17);
    assert_eq!(
        (ram(&t1, 0, 41), ram(&t1, 64, 41), ram(&t1, 67, 43)),
        (0, 0, 0)
    );
    assert_eq!(ram(&t1, 63, 48), -13);
    assert_eq!(
        (t1.bodies[0].velocity, t1.bodies[64].velocity),
        ([0., 0.], [0., 0.])
    );
    std::fs::write(&cut, serde_json::to_vec(&t1).unwrap()).unwrap();
    let second = go(&mut d, 1);
    assert_eq!(
        (
            ram(&second, 0, 41),
            ram(&second, 64, 41),
            ram(&second, 65, 41),
            ram(&second, 66, 41)
        ),
        (-13, 29, 0, 0)
    );
    assert_eq!(
        (
            ram(&second, 67, 43),
            ram(&second, 68, 45),
            ram(&second, 69, 44),
            ram(&second, 70, 46)
        ),
        (1, 1, 1, 1)
    );
    assert!((second.bodies[0].velocity[0] - 0.5).abs() < 0.0001);
    assert!((second.bodies[64].velocity[0] - 0.1).abs() < 0.0001);
    let third = go(&mut d, 1);
    let kid = std::process::Command::new(std::env::current_exe().unwrap())
        .args(["--ignored", "--exact", CASE, "--nocapture"])
        .env("DB2_PEER_CHILD", "1")
        .output()
        .unwrap();
    assert!(
        kid.status.success(),
        "{}",
        String::from_utf8_lossy(&kid.stderr)
    );
    assert_eq!(
        std::fs::read(out.join("peer-t3-fresh.json")).unwrap(),
        serde_json::to_vec(&third).unwrap()
    );

    let mut forged = t1.clone();
    forged.peer_state[0].source_generation += 1;
    assert!(matches!(
        ResidentWorld::restore(forged),
        Err(EngineError::Invariant(_))
    ));
    let mut forged = t1.clone();
    forged.peer_state[66].in1 = 5;
    assert!(matches!(
        ResidentWorld::restore(forged),
        Err(EngineError::Invariant(_))
    ));
    let mut forged = t1.clone();
    forged.config.native_peer_ports = false;
    forged.version = 22;
    assert!(matches!(
        ResidentWorld::restore(forged),
        Err(EngineError::Invariant(_))
    ));

    let other_mode = config(ResidentGeometry::Exhaustive);
    let mut other = ResidentWorld::new(other_mode, programs(), b).unwrap();
    let mut x = go(&mut other, 3);
    x.config.geometry = c.geometry;
    assert_eq!(x, third);

    // Device transition: a real sender completely converts its last unit to
    // body stock, then dies. A different parent takes its slot on that same
    // next tick; the first tick's valid pending word is consumed once.
    let life_dna = vec![
        dna("start 91 .out1 store 1 .strbody store stop end"),
        dna("start *.in1 41 store *.hitdx 45 store stop end"),
        dna("cond *.robage 1 = start 50 .repro store stop end"),
    ];
    let mut life_rows = vec![
        body(0, [40., 42.]),
        body(1, [40., 40.]),
        body(2, [100., 97.]),
    ];
    life_rows[0].energy = 1;
    life_rows[0].generation = 7;
    let mut life = ResidentWorld::new(c, life_dna, life_rows).unwrap();
    let before = go(&mut life, 1);
    assert_eq!(
        (
            before.bodies[0].alive,
            before.bodies[0].energy,
            before.bodies[0].generation
        ),
        (1, 0, 7)
    );
    assert_port(&before, 1, Some((0, 7)), 91, 9);
    let after = go(&mut life, 1);
    assert_eq!(
        (
            after.bodies[0].genome,
            after.bodies[0].alive,
            after.bodies[0].generation
        ),
        (2, 1, 8)
    );
    assert_eq!(after.peer_state[0], ResidentPeerState::default());
    assert_port(&after, 1, None, 0, 9);
    assert_eq!((ram(&before, 1, 41), ram(&after, 1, 41)), (0, 91));
    let drained = go(&mut life, 1);
    assert_eq!(ram(&drained, 1, 41), 0);
    let result = serde_json::json!({"pending":t1.peer_state,"next_velocities":[second.bodies[0].velocity,second.bodies[64].velocity],
        "settled_private_inputs":[ram(&second,0,41),ram(&second,64,41)],"old_generation":before.bodies[0].generation,
        "new_generation":after.bodies[0].generation,"old_word_consumed_once":[ram(&after,1,41),ram(&drained,1,41)],
        "fresh_tick":third.tick,"no_compute_maps_waits":true,"scope":"signal-only v23; unsupported intact D.Blinder"});
    std::fs::write(
        out.join("result.json"),
        serde_json::to_vec_pretty(&result).unwrap(),
    )
    .unwrap();
    println!(
        "native peer timings t1 publish, t2 consume, widths +0.5/+0.1, contact and recycle + fresh replay"
    );
}
