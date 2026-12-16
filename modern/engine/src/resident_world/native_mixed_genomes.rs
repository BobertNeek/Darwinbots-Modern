//! Native source corpus plus an actual heterogeneous resident device world.
use super::*;
use crate::{TokenClass, dna_tokens::block_token, sysvar_address};
use serde_json::{Value, json};
use std::collections::{BTreeMap, BTreeSet};
use std::path::{Path, PathBuf};

const SPINNER: &str =
    include_str!("../../../../Installer/bots/league/18-Drifting Spinner1 (F2)(Jez)-25.10.03.txt");
const HUNTER: &str = include_str!("../../../../Installer/bots/Animal_Minimalis.txt");
const ALGA: &str = include_str!("../../../../Installer/bots/Alga_Minimalis.txt");
const CONNUBIALIS: &str =
    include_str!("../../../../Installer/bots/Animal_Minimalis_Connubialis.txt");
const TEST: &str =
    "resident_world::native_mixed_genomes::shipped_mixed_genomes_use_live_ports_and_reopen";

fn src(s: &str, plant: bool) -> ResidentGenome {
    ResidentGenome {
        dna: LegacyDna::parse(s).unwrap(),
        autotroph: plant,
    }
}
fn result(r: Result<Vec<i32>, EngineError>) -> Value {
    match r {
        Ok(_) => json!({"admitted":true}),
        Err(e) => json!({"admitted":false,"reason":e.to_string()}),
    }
}
fn class(a: i32) -> &'static str {
    let at = |xs: &[&str]| xs.iter().any(|v| sysvar_address(v) == Some(a));
    if at(&["up", "dn", "dx", "sx", "aimdx", "aimsx", "setaim", "fixpos"]) {
        "motion"
    } else if at(&[
        "shoot", "shootval", "backshot", "aimshoot", "vshoot", "mkvirus", "venval", "vloc",
    ]) {
        "projectile_or_genetic_packet"
    } else if at(&["repro", "sexrepro", "mrepro"]) {
        "lifecycle"
    } else if at(&[
        "mkchlr",
        "rmchlr",
        "mkslime",
        "mkshell",
        "strbody",
        "fdbody",
        "strvenom",
        "strpoison",
    ]) {
        "material"
    } else if at(&[
        "tie",
        "deltie",
        "tienum",
        "tieloc",
        "tieval",
        "sharenrg",
        "shareslime",
        "sharewaste",
        "readtie",
        "stifftie",
    ]) {
        "ties_or_peer_resource"
    } else if at(&["memloc", "tmemloc", "tmemval", "delgene"]) {
        "memory_or_genome_write"
    } else if (521..=541).contains(&a) || a == 511 {
        "perception_configuration"
    } else {
        "other_or_register"
    }
}

fn corpus(dir: &Path, paths: &mut Vec<PathBuf>) {
    for p in std::fs::read_dir(dir).unwrap() {
        let p = p.unwrap().path();
        if p.is_dir() {
            corpus(&p, paths);
        } else if p
            .extension()
            .and_then(|x| x.to_str())
            .is_some_and(|e| e.eq_ignore_ascii_case("txt"))
        {
            paths.push(p);
        }
    }
}

#[test]
#[ignore = "read-only inventory of authentic shipped genome files via parser"]
fn inventory_native_installer_opcodes() {
    let d = PathBuf::from(std::env::var_os("DB2_MIXED_DNA").unwrap());
    let out = PathBuf::from(std::env::var_os("DB2_MIXED_OUT").unwrap());
    let mut files = Vec::new();
    corpus(&d, &mut files);
    files.sort();
    let mut table = Vec::new();
    for f in files {
        let raw = std::fs::read(&f).unwrap();
        let s = String::from_utf8_lossy(&raw);
        let label = f.strip_prefix(&d).unwrap().to_str().unwrap();
        let dna = match LegacyDna::parse(&s) {
            Ok(x) => x,
            Err(e) => {
                table.push(json!({"source":label,"parser_error":e.to_string()}));
                continue;
            }
        };
        let mut families = BTreeMap::new();
        let mut operations = BTreeSet::new();
        let mut ports = BTreeMap::new();
        let mut unknown_store = 0;
        let mut shot_kinds = BTreeSet::new();
        let blocks = dna.blocks();
        for (i, &b) in blocks.iter().enumerate() {
            *families.entry(format!("{:?}", b.class)).or_insert(0usize) += 1;
            if let Some(t) = block_token(b) {
                operations.insert(t);
            }
            if b.class == TokenClass::Store {
                if i > 0 && blocks[i - 1].class == TokenClass::Number {
                    let a = blocks[i - 1].value;
                    let maps: &mut BTreeSet<String> = ports.entry(class(a)).or_default();
                    maps.insert(crate::sysvars::sysvar_name(a).unwrap_or_else(|| format!("#{a}")));
                    if Some(a) == sysvar_address("shoot")
                        && i >= 2
                        && blocks[i - 2].class == TokenClass::Number
                    {
                        shot_kinds.insert(blocks[i - 2].value);
                    }
                } else {
                    unknown_store += 1;
                }
            }
        }
        let warnings: Vec<_> = dna
            .compatibility_warnings()
            .iter()
            .map(|w| format!("{w:?}"))
            .collect();
        let block_count = blocks.len();
        let games = [ResidentGenome {
            autotroph: label.starts_with("Alga"),
            dna,
        }];
        table.push(json!({"source":label,"bytes":raw.len(),"non_utf8_input":matches!(s,std::borrow::Cow::Owned(_)),
            "blocks":block_count, "canonical_classes":families,"operations":operations,
            "effects":ports,"nonliteral_preceding_store_operand":unknown_store,
            "literal_shot_candidates":shot_kinds,"warnings":warnings,
            "base":result(super::genome::compile(&games)),
            "fixed_ports":result(super::genome::compile_fixed_ports(&games))}));
    }
    std::fs::write(
        out.join("inventory.json"),
        serde_json::to_vec_pretty(&table).unwrap(),
    )
    .unwrap();
}

fn b(genome: u32, x: f32, y: f32) -> ResidentBody {
    ResidentBody {
        genome,
        position: [x, y],
        heading: 0.,
        age: 4,
        energy: 1500,
        stock: 10000,
        radius: 1.142788,
        alive: 1,
        generation: 1,
        ..Default::default()
    }
}

fn mix() -> (ResidentConfig, Vec<ResidentGenome>, Vec<ResidentBody>) {
    let cfg = ResidentConfig {
        extent: [132., 96.],
        native_fixed_ports: true,
        sight: 14.4,
        bite_reach: 4.4,
        acceleration: 0.01,
        upkeep: 0,
        photosynthesis: 0,
        mutation_per_million: 0,
        drag: 1.,
        maximum_speed: 0.6,
        native_scale: Some(ResidentNativeScale {
            native_units_per_device: 100.,
            max_contact_diameter: 10.24,
            ambient_impulse: 0.,
            plant_body_permille: 0,
        }),
        geometry: ResidentGeometry::CellBitsets,
        feeding: ResidentFeeding::NativeEnergyFlight,
        flight_rule: ResidentFlightRule::StaticNativeDose,
        launch_phase: ResidentLaunchPhase::PostMotion,
        ..Default::default()
    };
    let g = vec![src(SPINNER, false), src(HUNTER, false), src(ALGA, true)];
    let mut rows = vec![ResidentBody::default(); 130];
    for (id, a) in [
        (2, b(0, 20., 20.)),
        (3, b(2, 26., 15.)), // normal eye1 and .aimsx
        (66, b(0, 55., 20.)),
        (67, b(2, 61., 25.)),  // mirrored
        (129, b(0, 90., 20.)), // quiet control high GPU workgroup
        (5, b(1, 20., 65.)),
        (6, b(2, 26., 60.)), // stock animal, same peripheral
        (69, b(0, 55., 65.)),
        (70, b(2, 58.35, 65.)), // genuine central cue + reverse thrust
        (11, b(1, 90., 65.)),
        (12, b(2, 93.35, 65.)), // genuine stock central cue
    ] {
        rows[id] = a;
    }
    (cfg, g, rows)
}

fn read(w: &mut ResidentWorld) -> ResidentCheckpoint {
    let out = w.checkpoint().unwrap();
    assert_eq!(out.fault, 0);
    out.checkpoint
}

fn submit(w: &mut ResidentWorld, n: u32) -> ResidentCheckpoint {
    let a = w.io();
    w.submit_ticks(n).unwrap();
    let b = w.io();
    assert_eq!(
        (a.maps, a.waits, a.frame_reads),
        (b.maps, b.waits, b.frame_reads)
    );
    assert_eq!(b.simulation_submissions, a.simulation_submissions + 1);
    assert_eq!(b.setup_upload_bytes, a.setup_upload_bytes);
    read(w)
}

fn wrapped_signed(v: f32) -> f32 {
    if v > std::f32::consts::PI {
        v - std::f32::consts::TAU
    } else {
        v
    }
}

fn close(v: f32, n: f32) {
    assert!((v - n).abs() < 0.000025, "actual {v}, expected {n}");
}

#[test]
#[ignore = "real distinct native source inputs, actual device dispatch and reopen"]
fn shipped_mixed_genomes_use_live_ports_and_reopen() {
    let output = PathBuf::from(std::env::var_os("DB2_MIXED_OUT").unwrap());
    let path = output.join("mixed-cut.t01.json");
    if std::env::var_os("DB2_MIXED_FRESH").is_some() {
        let data = std::fs::read(&path).unwrap();
        let c: ResidentCheckpoint = serde_json::from_slice(&data).unwrap();
        assert_eq!((c.version, c.tick), (21, 1));
        let mut w = ResidentWorld::restore(c).unwrap();
        assert_eq!(serde_json::to_vec(&read(&mut w)).unwrap(), data);
        std::fs::write(
            output.join("mixed-continuation.fresh.json"),
            serde_json::to_vec(&submit(&mut w, 32)).unwrap(),
        )
        .unwrap();
        return;
    }
    let (cfg, g, bodies) = mix();
    let compile = super::genome::compile_fixed_ports(&g).unwrap();
    assert_eq!([compile[4], compile[10], compile[16]], [0b1111, 0, 0]);
    assert_ne!(g[0].dna.blocks(), g[1].dna.blocks());
    assert!(matches!(
        super::genome::compile(&g),
        Err(EngineError::Invariant(_))
    ));
    // Unsupported real source, unsupported dormant projectile, dynamic shoot,
    // dynamic custom state, and old path: fail before attempting adapter init.
    let bad = [
        src(CONNUBIALIS, false),
        src(
            include_str!(
                "../../../../Installer/bots/league/21-Efficient Bot (F1)(Shen)-01.09.04.txt"
            ),
            false,
        ),
        src("cond *.nrg 32000 > start -8 .shoot store stop end", false),
        src("start *.nrg .shoot store stop end", false),
        src("start 1 909 store stop end", false),
        src("start 1 .eye5width store stop end", false),
    ];
    for genome in bad {
        assert!(matches!(
            ResidentWorld::new(
                cfg,
                vec![genome, g[1].clone(), g[2].clone()],
                bodies.clone()
            ),
            Err(EngineError::Invariant(_))
        ));
    }
    let mut exact = cfg;
    exact.native_fixed_ports = false;
    assert!(matches!(
        ResidentWorld::new(exact, g.clone(), bodies.clone()),
        Err(EngineError::Invariant(_))
    ));
    let mut world = ResidentWorld::new(cfg, g.clone(), bodies.clone()).unwrap();
    let first = submit(&mut world, 1);
    assert_eq!((first.tick, first.version), (1, 21));
    assert_eq!(first.counts.dna_runs, 11);
    let headings = [2, 66, 129, 5].map(|i| wrapped_signed(first.bodies[i].heading));
    close(headings[0], -0.26);
    close(headings[1], 0.26);
    close(headings[2], 0.26);
    assert!(headings[3] >= 0.);
    let vx = [69, 11].map(|i| first.bodies[i].velocity[0]);
    close(vx[0], 0.20);
    close(vx[1], 0.0);
    let initial_shooters: BTreeSet<_> = first
        .flights
        .iter()
        .filter(|f| f.phase == 1)
        .map(|f| f.owner)
        .collect();
    assert_eq!(initial_shooters, BTreeSet::from([11, 69]));
    let geometry = ResidentConfig {
        geometry: ResidentGeometry::Exhaustive,
        ..cfg
    };
    let mut every = ResidentWorld::new(geometry, g, bodies).unwrap();
    let expected = submit(&mut every, 1);
    assert_eq!(expected.bodies, first.bodies);
    assert_eq!(expected.flights, first.flights);
    std::fs::write(&path, serde_json::to_vec(&first).unwrap()).unwrap();
    let mut mislabeled = first.clone();
    mislabeled.version = VERSION;
    assert!(matches!(
        ResidentWorld::restore(mislabeled),
        Err(EngineError::Invariant(_))
    ));
    let report = std::process::Command::new(std::env::current_exe().unwrap())
        .args(["--exact", TEST, "--ignored", "--nocapture"])
        .env("DB2_MIXED_FRESH", "1")
        .output()
        .unwrap();
    assert!(
        report.status.success(),
        "{}\n{}",
        String::from_utf8_lossy(&report.stdout),
        String::from_utf8_lossy(&report.stderr)
    );
    let last = submit(&mut world, 32);
    assert_eq!(last.tick, 33);
    assert!(
        last.flight_totals.donor_impacts >= 2
            && last.flight_totals.returns_arrived >= 2
            && last.counts.feed_units > 0
    );
    assert!(last.bodies[2].alive != 0 && last.bodies[5].alive != 0);
    assert_eq!(
        serde_json::to_vec(&last).unwrap(),
        std::fs::read(output.join("mixed-continuation.fresh.json")).unwrap()
    );
    eprintln!(
        "native sectors/controls {headings:?}, mixed genuine central velocities {vx:?}, first {initial_shooters:?}, end {:?}, actual paid {}",
        last.flight_totals, last.counts.feed_units
    );
    std::fs::write(output.join("device-mixed.json"),serde_json::to_vec_pretty(&json!({
        "adapter":world.adapter().name,"headings":headings,"central_velocities":vx,"initial_shooters":initial_shooters,
        "actual_transport":last.flight_totals,"paid_energy":last.counts.feed_units,"fresh_process_exact":true,
        "initial_native_program_blocks":[first.genomes[0].dna.blocks().len(),first.genomes[1].dna.blocks().len()],
        "mask":[compile[4],compile[10],compile[16]],"per_tick_host_maps":0
    })).unwrap()).unwrap();
}
