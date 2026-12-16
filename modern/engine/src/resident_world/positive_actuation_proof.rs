//! Native-address game actuation via actual device travel, no injected policies.
use super::*;
use std::path::PathBuf;
const CASE: &str = "resident_world::positive_actuation_proof::typed_native_positive_flight_overwrites_before_motion";
const D_BLINDER: &str =
    include_str!("../../../../Installer/bots/league/17-D. Blinder (F2)-01.03.04.txt");

fn config(shot_cost: u32) -> ResidentConfig {
    ResidentConfig {
        native_fixed_ports: true,
        native_private_vm: true,
        native_peer_ports: true,
        native_actuation_shot: true,
        actuation_shot_cost: shot_cost,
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
fn gun(value: i32, aim: i32) -> ResidentGenome {
    dna(&format!(
        "cond *.robage 0 = start {aim} .aimdx store {value} .shootval store 1 .shoot store stop end"
    ))
}
fn cell(genome: u32, pos: [f32; 2], heading: f32, generation: u32) -> ResidentBody {
    ResidentBody {
        genome,
        position: pos,
        heading,
        generation,
        alive: 1,
        energy: 10000,
        stock: 10000,
        radius: 1.142788,
        ..Default::default()
    }
}
fn read(w: &mut ResidentWorld) -> ResidentCheckpoint {
    let r = w.checkpoint().unwrap();
    assert_eq!(r.fault, 0);
    r.checkpoint
}
fn go(w: &mut ResidentWorld, n: u32) -> ResidentCheckpoint {
    let before = w.io();
    w.submit_ticks(n).unwrap();
    let after = w.io();
    assert_eq!(
        (
            before.maps,
            before.waits,
            before.downloaded_bytes,
            before.setup_upload_bytes
        ),
        (
            after.maps,
            after.waits,
            after.downloaded_bytes,
            after.setup_upload_bytes
        )
    );
    assert_eq!(
        after.submitted_tick_requests - before.submitted_tick_requests,
        u64::from(n)
    );
    assert_eq!(
        after.simulation_submissions - before.simulation_submissions,
        1
    );
    read(w)
}
fn similar(f: f32, value: f32) {
    assert!((f - value).abs() < 0.00002, "{f} != {value}");
}
fn total(c: &ResidentCheckpoint) -> i64 {
    i64::from(c.counts.removal_units)
        + i64::from(c.actuation_totals.expense)
        + c.bodies
            .iter()
            .map(|b| i64::from(b.energy + b.stock + b.chloroplasts + b.slime_tenths))
            .chain(
                c.flights
                    .iter()
                    .filter(|p| p.phase == 2)
                    .map(|p| i64::from(p.payload)),
            )
            .sum::<i64>()
}

#[test]
#[ignore = "actual native positive-actuator GPU flight and fresh recovery"]
fn typed_native_positive_flight_overwrites_before_motion() {
    let d = PathBuf::from(std::env::var_os("DB2_ACTUATION_OUT").unwrap());
    let t1_path = d.join("actuation-t1.json");
    if std::env::var_os("DB2_ACTUATION_CHILD").is_some() {
        let raw = std::fs::read(d.join("actuation-t1-uncontested.json")).unwrap();
        let c: ResidentCheckpoint = serde_json::from_slice(&raw).unwrap();
        assert_eq!((c.version, c.tick, c.actuation_totals.launched), (24, 1, 7));
        let mut w = ResidentWorld::restore(c).unwrap();
        assert_eq!(serde_json::to_vec(&read(&mut w)).unwrap(), raw);
        std::fs::write(
            d.join("actuation-t3-fresh.json"),
            serde_json::to_vec(&go(&mut w, 2)).unwrap(),
        )
        .unwrap();
        return;
    }
    let p = std::f32::consts::PI;
    let g = vec![
        gun(37, 0),
        gun(-19, 0),
        gun(0, 0),
        dna("start stop end"),
        dna("start 10 .up store stop end"),
        gun(21, 0),
        gun(-7, 0),
        dna(
            "cond *.robage 0 = start *.eye5 48 store 314 .aimdx store 37 .shootval store 1 .shoot store stop end",
        ),
    ];
    let mut b = vec![ResidentBody::default(); 153];
    for (slot, who, pos, heading) in [
        (0, 0, [10., 22.], 0.),
        (2, 3, [12.45, 22.], 0.),
        (4, 1, [40., 22.], 0.),
        (6, 3, [42.45, 22.], 0.),
        (9, 2, [68., 22.], 0.),
        (11, 4, [70.45, 22.], 0.),
        (14, 2, [98., 22.], p),
        (16, 4, [100.45, 22.], 0.),
        (63, 5, [30., 60.], 0.),
        (128, 6, [34.9, 60.], p),
        (64, 3, [32.45, 60.], 0.),
        (65, 0, [80., 70.], 0.),
        (68, 3, [82.45, 70.], 0.),
        (73, 7, [115., 60.], 0.),
        (74, 3, [119., 60.], 0.),
        (75, 3, [115., 62.45], 0.),
    ] {
        b[slot] = cell(who, pos, heading, slot as u32 + 19);
    }
    b[65].energy = 4;
    let c = config(6);
    for bad in [
        D_BLINDER,
        "start 340 .shoot store stop end",
        "start 1000 .shoot store stop end",
        "start *.eye5 .shoot store stop end",
        "start 1 .shoot store 32 .shootval store -1 .shoot store stop end",
    ] {
        let mut unsupported = g.clone();
        unsupported[0] = dna(bad);
        assert!(matches!(
            ResidentWorld::new(c, unsupported, b.clone()),
            Err(EngineError::Invariant(_))
        ));
    }
    let mut unsafe_cost = c;
    unsafe_cost.actuation_shot_cost = 65;
    assert!(matches!(
        ResidentWorld::new(unsafe_cost, g.clone(), b.clone()),
        Err(EngineError::Invariant(_))
    ));
    let mut w = ResidentWorld::new(c, g.clone(), b.clone()).unwrap();
    let t0 = read(&mut w);
    let t1 = go(&mut w, 1);
    assert_eq!((t1.version, t1.tick), (24, 1));
    assert_eq!(
        t1.actuation_totals,
        ResidentActuationTotals {
            launched: 8,
            delivered: 0,
            competing: 0,
            expired: 0,
            expense: 46,
            ..Default::default()
        }
    );
    assert_eq!(
        (
            t1.bodies[0].energy,
            t1.bodies[4].energy,
            t1.bodies[65].energy,
            t1.bodies[65].alive
        ),
        (9994, 9994, 0, 0)
    );
    assert_eq!(t1.counts.deaths, 1);
    assert!(
        t1.flights
            .iter()
            .all(|f| f.phase == 3 && f.nominal_power == 1 && f.ticks_left == f.initial_ticks)
    );
    assert!(t1.flights.iter().any(|f| f.payload == 0));
    assert_eq!(t1.bodies[2].velocity, [0., 0.]);
    assert_eq!(t1.bodies[6].velocity, [0., 0.]);
    similar(t1.bodies[11].velocity[0], 0.066);
    assert!(
        t1.private_vm[73 * PRIVATE_VM_WORDS + 8] > 0,
        "emitter actually saw the front bystander before turning"
    );
    assert_eq!(total(&t1), total(&t0));
    std::fs::write(&t1_path, serde_json::to_vec(&t1).unwrap()).unwrap();
    let t2 = go(&mut w, 1);
    assert_eq!(
        (t2.actuation_totals.delivered, t2.actuation_totals.competing),
        (6, 1)
    );
    assert_eq!((t2.flights.len(), t2.actuation_totals.expense), (1, 46));
    similar(t2.bodies[2].velocity[0], 0.2442);
    similar(t2.bodies[6].velocity[0], -0.1254);
    similar(t2.bodies[11].velocity[0], 0.066); // actual zero overwrote the next local step
    similar(t2.bodies[16].velocity[0], 0.132); // wrong aim does not suppress movement
    similar(t2.bodies[68].velocity[0], 0.2442); // actual expired owner's in-flight packet survives
    assert_eq!(t2.bodies[74].velocity, [0., 0.]); // original visual source was not a target binding
    similar(t2.bodies[75].velocity[0], 0.2442);
    let one_winner = t2.bodies[64].velocity[0];
    assert!(
        (one_winner - 0.1386).abs() < 0.00002 || (one_winner + 0.0462).abs() < 0.00002,
        "both or no contenders applied: {one_winner}"
    );
    assert_eq!(total(&t2), total(&t0));
    assert_eq!(t2.flight_totals, ResidentFlightTotals::default());
    let t3 = go(&mut w, 1);
    similar(t3.bodies[11].velocity[0], 0.132); // local DNA input not removed beyond the hit tick
    // Exact fresh replay starts with one actual claimant in this fight. The
    // two-launch arm above independently gates unordered valid ownership.
    let mut unopposed = b.clone();
    unopposed[128] = ResidentBody::default();
    let mut replay = ResidentWorld::new(c, g.clone(), unopposed).unwrap();
    let replay_in_flight = go(&mut replay, 1);
    assert_eq!(replay_in_flight.actuation_totals.launched, 7);
    std::fs::write(
        d.join("actuation-t1-uncontested.json"),
        serde_json::to_vec(&replay_in_flight).unwrap(),
    )
    .unwrap();
    let exact_end = go(&mut replay, 2);
    similar(exact_end.bodies[64].velocity[0], 0.1386);
    let child = std::process::Command::new(std::env::current_exe().unwrap())
        .args(["--ignored", "--exact", CASE, "--nocapture"])
        .env("DB2_ACTUATION_CHILD", "1")
        .output()
        .unwrap();
    assert!(
        child.status.success(),
        "{}",
        String::from_utf8_lossy(&child.stderr)
    );
    assert_eq!(
        serde_json::to_vec(&exact_end).unwrap(),
        std::fs::read(d.join("actuation-t3-fresh.json")).unwrap()
    );
    let expired = go(&mut w, 14);
    assert!(expired.flights.is_empty());
    assert_eq!(
        expired.actuation_totals,
        ResidentActuationTotals {
            expired: 1,
            ..t2.actuation_totals
        }
    );
    assert_eq!(total(&expired), total(&t0));

    // Host restore can change the initial spatial population for a counterfactual
    // room. Flights did not preselect the former target. A new generation
    // actually placed in the path can be hit; a replacement outside it cannot.
    let mut clear = t1.clone();
    clear.bodies[2].generation += 1;
    clear.bodies[2].position = [20., 32.];
    let mut moved = ResidentWorld::restore(clear).unwrap();
    assert_eq!(go(&mut moved, 1).bodies[2].velocity, [0., 0.]);
    let mut intercept = t1.clone();
    intercept.bodies[2].generation += 1;
    let replacement_generation = intercept.bodies[2].generation;
    let mut moved = ResidentWorld::restore(intercept).unwrap();
    let x = go(&mut moved, 1);
    assert_eq!(x.bodies[2].generation, replacement_generation);
    similar(x.bodies[2].velocity[0], 0.2442);

    for bad in (0..5).map(|mode| {
        let mut x = t1.clone();
        match mode {
            0 => x.flights[0].nominal_power = 340,
            1 => x.flights[0].payload = 32001,
            2 => x.flights[0].owner_generation = u32::MAX,
            3 => x.actuation_totals.launched -= 1,
            _ => {
                x.version = 23;
                x.config.native_actuation_shot = false;
                x.config.actuation_shot_cost = 0;
            }
        }
        x
    }) {
        assert!(matches!(
            ResidentWorld::restore(bad),
            Err(EngineError::Invariant(_))
        ));
    }
    let zero = config(0);
    let mut original = ResidentWorld::new(zero, g, b).unwrap();
    let y = go(&mut original, 1);
    assert_eq!(
        (
            y.actuation_totals.expense,
            y.bodies[0].energy,
            y.bodies[65].energy
        ),
        (0, 10000, 4)
    );
    std::fs::write(d.join("result.json"),serde_json::to_vec_pretty(&serde_json::json!({
      "mode":24,"positive":t2.bodies[2].velocity[0],"negative":t2.bodies[6].velocity[0],
      "zero_overwrite_vs_wrong_aim":[t2.bodies[11].velocity[0],t2.bodies[16].velocity[0]],
      "one_winner":one_winner,"valid_launch_from_exhausted_owner":t2.bodies[68].velocity[0],
      "before_expiry":t2.actuation_totals,"after_expiry":expired.actuation_totals,
      "native_and_device_unit_scale":100,"energymass_conserved":true,"fresh_after_tick":3,
      "typed_generation_rebind_is_only_physical_impact":replacement_generation,"no_compute_host_maps_waits":true,
      "scope":"static virtual up-address effect only; no arbitrary genome admission or hardware results"
    })).unwrap()).unwrap();
    println!(
        "real typed .up: +0.2442/-0.1254, zero override, short funding, flight restore and first valid claim"
    );
}
