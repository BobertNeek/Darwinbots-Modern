use super::*;

const ANIMAL: &str = include_str!("../../../../Installer/bots/Animal_Minimalis.txt");
const ALGA: &str = include_str!("../../../../Installer/bots/Alga_Minimalis.txt");
fn programs() -> Vec<ResidentGenome> {
    vec![
        ResidentGenome {
            dna: LegacyDna::parse(ANIMAL).unwrap(),
            autotroph: false,
        },
        ResidentGenome {
            dna: LegacyDna::parse(ALGA).unwrap(),
            autotroph: true,
        },
    ]
}
fn living(genome: u32, position: [f32; 2], heading: f32, energy: i32, stock: i32) -> ResidentBody {
    ResidentBody {
        position,
        heading,
        energy,
        stock,
        genome,
        alive: 1,
        generation: 1,
        ..Default::default()
    }
}
fn mass(bodies: &[ResidentBody]) -> i64 {
    bodies
        .iter()
        .map(|r| {
            i64::from(r.energy)
                + i64::from(r.stock)
                + i64::from(r.chloroplasts)
                + i64::from(r.slime_tenths)
        })
        .sum()
}
fn balance(first: &ResidentCheckpoint, last: &ResidentCheckpoint) {
    assert_eq!(
        mass(&last.bodies)
            + last
                .flights
                .iter()
                .map(|p| i64::from(p.payload))
                .sum::<i64>()
            - mass(&first.bodies)
            - first
                .flights
                .iter()
                .map(|p| i64::from(p.payload))
                .sum::<i64>(),
        i64::from(last.counts.photosynthetic_units - first.counts.photosynthetic_units)
            + i64::from(
                last.environmental_chloroplast_units - first.environmental_chloroplast_units
            )
            - i64::from(last.counts.upkeep_units - first.counts.upkeep_units)
            - i64::from(last.counts.removal_units - first.counts.removal_units)
    );
}

#[test]
fn native_stock_programs_admit_but_unknown_commands_do_not() {
    let source = programs();
    let table = genome::compile(&source).unwrap();
    assert_ne!(
        source[0].dna.occurrence_census_248()[7],
        source[1].dna.occurrence_census_248()[7]
    );
    assert!(table[1] > 30 && table[7] > 8);
    assert!(table[3] >= 0 && table[9] >= 0);
    let bad = ResidentGenome {
        dna: LegacyDna::parse("start 20 .tie store stop end").unwrap(),
        autotroph: false,
    };
    let result = ResidentWorld::new(
        ResidentConfig::default(),
        vec![bad],
        vec![living(0, [3., 3.], 0., 100, 0)],
    );
    assert!(
        result.is_err(),
        "unknown body action could accidentally start GPU"
    );
}

#[test]
fn live_edit_reuses_the_program_but_keeps_the_committed_world_intact() {
    let mut live = ResidentWorld::new(
        ResidentConfig::default(),
        programs(),
        vec![living(0, [47., 50.], 0., 1000, 0)],
    )
    .unwrap();
    let before = live.checkpoint().unwrap().checkpoint;
    let mut edit = before.clone();
    edit.bodies[0].energy += 100;
    let mut candidate = ResidentWorld::restore_with_previous(edit, Some(&live)).unwrap();
    assert!(Arc::ptr_eq(&live.program, &candidate.program));
    assert_eq!(candidate.checkpoint().unwrap().checkpoint.bodies[0].energy, 1100);

    // Discarding a candidate after it has run must leave the original usable.
    candidate.submit_ticks(1).unwrap();
    assert_eq!(candidate.checkpoint().unwrap().checkpoint.tick, 1);
    drop(candidate);
    assert_eq!(live.checkpoint().unwrap().checkpoint, before);
}

#[test]
#[ignore = "requires actual wgpu adapter; no CPU fallback"]
fn native_claims_move_and_consume_first_success_without_debt() {
    let pi = std::f32::consts::PI;
    let mut bodies = vec![
        living(0, [47., 50.], 0., 1000, 0),
        living(0, [53., 50.], pi, 1000, 0),
        living(0, [50., 54.4], 1.5 * pi, 1000, 0), // sees food but cannot make a valid bite
        living(1, [50., 50.], 0., 1000, 18),
        living(0, [87., 55.], 0., 1000, 0),
        living(1, [90., 55.], 0., 1000, 12),
        living(0, [104., 80.], 0., 1000, 0),
    ];
    bodies[6].velocity = [1., 0.];
    let mut world = ResidentWorld::new(ResidentConfig::default(), programs(), bodies).unwrap();
    assert_eq!(world.io().maps, 0);
    let init = world.checkpoint().unwrap();
    assert_eq!(init.checkpoint.tick, 0);
    let host = world.io();
    world.submit_ticks(1).unwrap();
    let queued = world.io();
    assert_eq!(queued.waits, host.waits);
    assert_eq!(queued.maps, host.maps);
    assert_eq!(queued.downloaded_bytes, host.downloaded_bytes);
    assert_eq!(queued.setup_upload_bytes, host.setup_upload_bytes);
    let result = world.checkpoint().unwrap();
    assert_eq!(result.fault, 0);
    let end = result.checkpoint;
    assert_eq!(end.tick, 1);
    assert_eq!(end.counts.dna_runs, 7);
    assert_eq!(
        end.counts.valid_claims, 3,
        "two contenders and one independent consumer"
    );
    assert_eq!(end.counts.grants, 2);
    assert_eq!(end.counts.feed_units, 30);
    assert_eq!(end.bodies[3].stock, 0);
    assert_eq!(end.bodies[5].stock, 0);
    assert_eq!(end.bodies[2].energy, 999, "visible but too far to claim");
    assert_eq!(end.bodies[4].energy, 1011);
    assert_eq!(
        [end.bodies[0].energy, end.bodies[1].energy]
            .into_iter()
            .max(),
        Some(1017)
    );
    assert_eq!(
        [end.bodies[0].energy, end.bodies[1].energy]
            .into_iter()
            .min(),
        Some(999)
    );
    assert!(end.bodies[6].position[0] > 104.);
    assert!(end.counts.movements > 0);
    balance(&init.checkpoint, &end);
    world.submit_ticks(8).unwrap();
    let late = world.checkpoint().unwrap();
    assert_eq!(late.fault, 0);
    assert_eq!(
        late.checkpoint.counts.feed_units, 30,
        "depleted food cannot be consumed again"
    );
}

#[test]
#[ignore = "requires actual wgpu adapter; fail-closed committed state"]
fn failed_tick_never_publishes_partial_stock_or_body_totals() {
    let c = ResidentConfig {
        photosynthesis: 100,
        upkeep: 0,
        ..Default::default()
    };
    let start = vec![
        living(0, [47., 50.], 0., 1000, 0),
        living(1, [50., 50.], 0., MAX_BODY_UNITS - 5, 18),
    ];
    let mut world = ResidentWorld::new(c, programs(), start.clone()).unwrap();
    world.submit_ticks(4).unwrap();
    let state = world.checkpoint().unwrap();
    assert_ne!(state.fault & 2, 0);
    assert_eq!(state.checkpoint.tick, 0);
    assert_eq!(
        state.checkpoint.bodies, start,
        "candidate never becomes authority"
    );
    assert_eq!(state.checkpoint.counts, ResidentCounts::default());
}

#[test]
#[ignore = "run by resident multiseed checkpoint test"]
fn resume_child() {
    let Ok(file) = std::env::var("DB2_RESIDENT_TEST_INPUT") else {
        return;
    };
    let checkpoint: ResidentCheckpoint =
        serde_json::from_slice(&std::fs::read(file).unwrap()).unwrap();
    let mut actual = ResidentWorld::restore(checkpoint.clone()).unwrap();
    assert_eq!(actual.checkpoint().unwrap().checkpoint, checkpoint);
    let start = actual.io();
    actual.submit_ticks(32).unwrap();
    assert_eq!(actual.io().maps, start.maps);
    let end = actual.checkpoint().unwrap();
    assert_eq!(end.fault, 0);
    assert_eq!(end.checkpoint.tick, checkpoint.tick + 32);
    balance(&checkpoint, &end.checkpoint);
    std::fs::write(
        std::env::var("DB2_RESIDENT_TEST_OUTPUT").unwrap(),
        serde_json::to_vec(&end.checkpoint).unwrap(),
    )
    .unwrap();
}

#[test]
#[ignore = "requires actual wgpu adapter; renderer-free 64 resident ticks and cold resume"]
fn fifty_plus_real_ticks_with_native_reproduction_mutation_and_residency() {
    for seed in [3, 31, 199] {
        let c = ResidentConfig {
            seed,
            mutation_per_million: 1_000_000,
            ..Default::default()
        };
        let mut actors = vec![
            living(0, [46., 50.], 0., 30000, 0),
            living(0, [53., 50.], std::f32::consts::PI, 1000, 0),
            living(1, [50., 50.], 0., 12000, 240),
            living(1, [90., 70.], 0., 10000, 200),
            living(0, [10., 10.], 0., 1, 0), // real upkeep sends this agent through death
        ];
        actors.resize(80, ResidentBody::default());
        let mut world = ResidentWorld::new(c, programs(), actors).unwrap();
        let first = world.checkpoint().unwrap();
        let start = world.io();
        let wall = std::time::Instant::now();
        world.submit_ticks(64).unwrap();
        let queued = world.io();
        assert_eq!(
            queued.simulation_submissions - start.simulation_submissions,
            1
        );
        assert_eq!(
            queued.submitted_tick_requests - start.submitted_tick_requests,
            64
        );
        assert_eq!(
            (
                queued.maps,
                queued.waits,
                queued.downloaded_bytes,
                queued.setup_upload_bytes
            ),
            (
                start.maps,
                start.waits,
                start.downloaded_bytes,
                start.setup_upload_bytes
            )
        );
        world.synchronize().unwrap();
        let batch_ms = wall.elapsed().as_secs_f64() * 1000.;
        let checkpoint_clock = std::time::Instant::now();
        let last = world.checkpoint().unwrap();
        let checkpoint_ms = checkpoint_clock.elapsed().as_secs_f64() * 1000.;
        let last = last.checkpoint;
        assert_eq!(last.tick, 64);
        assert!(
            last.counts.dna_runs > 64
                && last.counts.visible_targets > 0
                && last.counts.movements > 0
        );
        assert!(
            last.counts.feed_units > 0
                && last.counts.births > 0
                && last.counts.deaths > 0
                && last.counts.mutations > 0
        );
        assert!(
            last.bodies
                .iter()
                .any(|b| b.alive == 1 && b.lineage_mutations > 0 && b.genome <= 1)
        );
        balance(&first.checkpoint, &last);
        eprintln!(
            "resident 64 ticks seed={seed} batch={batch_ms:.3}ms checkpoint={checkpoint_ms:.3}ms {:?} {:?} {:?}",
            world.adapter(),
            world.io(),
            last.counts
        );
        let area = tempfile::tempdir().unwrap();
        let source = area.path().join("resident-in.json");
        let end = area.path().join("resident-out.json");
        std::fs::write(&source, serde_json::to_vec(&last).unwrap()).unwrap();
        let child = std::process::Command::new(std::env::current_exe().unwrap())
            .arg("resident_world::tests::resume_child")
            .args(["--ignored", "--nocapture", "--test-threads=1"])
            .env("DB2_RESIDENT_TEST_INPUT", &source)
            .env("DB2_RESIDENT_TEST_OUTPUT", &end)
            .output()
            .unwrap();
        assert!(
            child.status.success(),
            "{}",
            String::from_utf8_lossy(&child.stderr)
        );
        let continued: ResidentCheckpoint =
            serde_json::from_slice(&std::fs::read(end).unwrap()).unwrap();
        assert_eq!(continued.tick, 96);
        balance(&last, &continued);
    }
}

#[test]
#[ignore = "requires actual wgpu adapter; checks toroidal cell and slot aliases"]
fn device_cell_bitsets_match_exhaustive_through_seams_and_sparse_slots() {
    let pi = std::f32::consts::PI;
    for (extent, sight) in [([20., 34.], 13.), ([128., 128.], 20.), ([128., 128.], 0.3)] {
        let c = ResidentConfig {
            extent,
            sight,
            bite_reach: sight.min(3.5),
            ..Default::default()
        };
        let mut b = vec![ResidentBody::default(); 72];
        b[1] = living(0, [0.35, 0.35], pi, 1200, 0);
        b[17] = living(1, [extent[0] - 0.35, 0.35], 0., 1000, 900);
        b[34] = living(0, [4., 4.], 1.5 * pi, 1200, 0);
        b[70] = living(1, [4., extent[1] - 0.3], 0., 1000, 900);
        b[71] = living(1, [extent[0] / 2., extent[1] / 2.], 0., 1000, 900);
        let mut exhaustive = ResidentWorld::new(c, programs(), b.clone()).unwrap();
        let mut indexed = ResidentWorld::new(
            ResidentConfig {
                geometry: ResidentGeometry::CellBitsets,
                ..c
            },
            programs(),
            b,
        )
        .unwrap();
        for _ in 0..8 {
            exhaustive.submit_ticks(1).unwrap();
            indexed.submit_ticks(1).unwrap();
            let baseline = exhaustive.checkpoint().unwrap();
            let mut candidate = indexed.checkpoint().unwrap();
            assert_eq!((baseline.fault, candidate.fault), (0, 0));
            assert_eq!(baseline.spatial.grid_insertions, 0);
            assert_eq!(baseline.spatial.candidate_visits, 5 * 71);
            assert_eq!(candidate.spatial.grid_insertions, 5);
            assert!(candidate.spatial.candidate_visits <= 5 * 4);
            candidate.checkpoint.config.geometry = ResidentGeometry::Exhaustive;
            assert_eq!(baseline.checkpoint, candidate.checkpoint);
        }
        let final_state = indexed.checkpoint().unwrap().checkpoint;
        assert!(
            final_state.counts.movements > 0,
            "sub-cell contacts cross the wrap seam"
        );
        if sight > 1. {
            assert!(
                final_state.counts.feed_units > 0,
                "a real across-seam mouth found food"
            );
        }
        let mut reopened = ResidentWorld::restore(final_state.clone()).unwrap();
        assert_eq!(reopened.checkpoint().unwrap().checkpoint, final_state);
        reopened.submit_ticks(8).unwrap();
        let resumed = reopened.checkpoint().unwrap();
        assert_eq!(resumed.fault, 0);
        assert_eq!(resumed.checkpoint.tick, final_state.tick + 8);
        assert_eq!(resumed.spatial.grid_insertions, 5);
        balance(&final_state, &resumed.checkpoint)
    }
}

#[test]
#[ignore = "renderer-free actual-dispatch crossover card; run alone"]
fn actual_world_size_card_exhaustive_and_cell_bitsets() {
    measure_spatial_card(
        [ResidentGeometry::Exhaustive, ResidentGeometry::CellBitsets],
        &[256, 1024, 2048],
        &[37, 721],
    );
}

#[test]
#[ignore = "renderer-free certified dense hash crossover; run alone"]
fn actual_world_size_card_certified_dense_hash() {
    measure_spatial_card(
        [ResidentGeometry::Exhaustive, ResidentGeometry::FineHash],
        &[1024, 2048],
        &[37, 721, 913],
    );
}

fn measure_spatial_card(modes: [ResidentGeometry; 2], sizes: &[usize], seeds: &[u32]) {
    fn seeded_fixture(count: usize, spread: f32, seed: u32) -> Vec<ResidentBody> {
        // Fixture RNG only. All actual decisions come from the resident DNA.
        let mut state = seed;
        let mut next = || {
            state ^= state << 13;
            state ^= state >> 17;
            state ^= state << 5;
            (state >> 8) as f32 / (1_u32 << 24) as f32
        };
        let mut bodies: Vec<_> = (0..count)
            .map(|i| {
                let vegetable = i % 4 != 0;
                let position = [
                    128. + (next() - 0.5) * spread,
                    128. + (next() - 0.5) * spread,
                ];
                living(
                    u32::from(vegetable),
                    position,
                    next() * std::f32::consts::TAU,
                    1000,
                    if vegetable { 500_000 } else { 0 },
                )
            })
            .collect();
        if spread == 256.0 {
            // A real private feeding pair in the far corner; no accidental
            // nearer target makes the sparse card's positive control flaky.
            for b in &mut bodies[2..] {
                if b.position[0] < 21. && b.position[1] < 21. {
                    b.position[0] += 21.;
                }
            }
            bodies[0] = living(0, [10., 10.], 0., 1000, 0);
            bodies[1] = living(1, [13., 10.], 0., 1000, 500_000);
        }
        bodies
    }
    for &count in sizes {
        for (label, spread) in [("dispersed", 256.), ("clustered", 10.)] {
            for (trial, &seed) in seeds.iter().enumerate() {
                let bodies = seeded_fixture(count, spread, seed);
                let config = ResidentConfig {
                    extent: [256., 256.],
                    seed,
                    ..Default::default()
                };
                let mut pair = Vec::new();
                let order = if trial % 2 == 0 {
                    modes
                } else {
                    [modes[1], modes[0]]
                };
                for geometry in order {
                    let mut world = ResidentWorld::new(
                        ResidentConfig { geometry, ..config },
                        programs(),
                        bodies.clone(),
                    )
                    .unwrap();
                    world.submit_ticks(2).unwrap();
                    world.synchronize().unwrap();
                    let start = world.io();
                    let wall = std::time::Instant::now();
                    world.submit_ticks(6).unwrap();
                    world.synchronize().unwrap();
                    let elapsed = wall.elapsed().as_secs_f64() * 1000.;
                    let end = world.io();
                    let result = world.checkpoint().unwrap();
                    assert_eq!(result.fault, 0);
                    assert_eq!(result.checkpoint.tick, 8);
                    assert_eq!(start.maps, end.maps);
                    assert_eq!(start.downloaded_bytes, end.downloaded_bytes);
                    assert_eq!(1, end.simulation_submissions - start.simulation_submissions);
                    assert_eq!(
                        6,
                        end.submitted_tick_requests - start.submitted_tick_requests
                    );
                    assert_eq!(
                        result.spatial.grid_insertions,
                        if geometry != ResidentGeometry::Exhaustive {
                            count as u32
                        } else {
                            0
                        }
                    );
                    if geometry == ResidentGeometry::FineHash {
                        if label == "clustered" {
                            assert!(result.spatial.certified_local_vision > 0);
                        } else {
                            assert!(
                                result.spatial.certified_local_vision < count as u32,
                                "unsearched far peers may not be assumed absent"
                            );
                        }
                    }
                    assert_eq!(result.checkpoint.counts.dna_runs, (8 * count) as u32);
                    assert!(result.checkpoint.counts.feed_units > 0);
                    eprintln!(
                        "resident_spatial count={count} scene={label} seed={seed} mode={geometry:?} six_tick_ms={elapsed:.3} adapter={:?} spatial={:?} feed={}",
                        world.adapter(),
                        result.spatial,
                        result.checkpoint.counts.feed_units
                    );
                    let mut end = result.checkpoint;
                    end.config.geometry = ResidentGeometry::Exhaustive;
                    pair.push(end);
                }
                let one = &pair[0];
                let two = &pair[1];
                assert_eq!(
                    one.counts, two.counts,
                    "{label}/{seed}/{count}: occupancy changed real decisions"
                );
                let different = one.bodies.iter().zip(&two.bodies).position(|(a, b)| a != b);
                assert_eq!(
                    different, None,
                    "{label}/{seed}/{count}: occupancy changed body trajectory at slot {different:?}"
                );
            }
        }
    }
}

#[test]
#[ignore = "requires actual wgpu; exercises shipped light-seeking algae DNA and material conservation"]
fn stock_chloroplast_genome_uses_local_sun_and_keeps_builds_after_reopen() {
    let stock = include_str!("../../../../Installer/bots/Alga_Minimalis_Chloroplastus.txt");
    let genome = ResidentGenome {
        dna: LegacyDna::parse(stock).unwrap(),
        autotroph: true,
    };
    assert!(genome.dna.blocks().len() >= 32);
    let config = ResidentConfig {
        geometry: ResidentGeometry::CellBitsets,
        photosynthesis: 100,
        light_cycle: Some(ResidentLightCycle {
            day_ticks: 2,
            dark_ticks: 2,
            band: [0.2, 0.6],
        }),
        ..Default::default()
    };
    let actors = vec![
        living(0, [15., 50.], 0., 5100, 11), // in the real simulated illumination band
        living(0, [15., 90.], 0., 5100, 11), // same genome, same material, no light
    ];
    let mut world = ResidentWorld::new(config, vec![genome.clone()], actors.clone()).unwrap();
    let first = world.checkpoint().unwrap().checkpoint;
    assert_eq!(
        first.version, 6,
        "state layout requires an explicitly tagged format"
    );
    let mut wrong_version = first.clone();
    wrong_version.version = 5;
    assert!(ResidentWorld::restore(wrong_version).is_err());

    world.submit_ticks(2).unwrap();
    let day = world.checkpoint().unwrap();
    assert_eq!(day.fault, 0);
    assert_eq!(day.spatial.grid_insertions, 2);
    assert_eq!(day.checkpoint.bodies[0].chloroplasts, 320);
    assert_eq!(day.checkpoint.bodies[1].chloroplasts, 0);
    assert!(
        day.checkpoint
            .bodies
            .iter()
            .all(|b| b.slime_tenths > 0 && b.waste > 0 && b.age == 2)
    );
    assert!(day.checkpoint.counts.photosynthetic_units > 0);
    balance(&first, &day.checkpoint);
    world.submit_ticks(2).unwrap();
    let night = world.checkpoint().unwrap();
    assert_eq!(night.fault, 0);
    assert_eq!(night.checkpoint.bodies[0].chloroplasts, 320);
    assert_eq!(
        night.checkpoint.counts.photosynthetic_units,
        day.checkpoint.counts.photosynthetic_units
    );
    balance(&day.checkpoint, &night.checkpoint);
    let old = night.checkpoint;
    let mut restored =
        ResidentWorld::restore(serde_json::from_slice(&serde_json::to_vec(&old).unwrap()).unwrap())
            .unwrap();
    assert_eq!(restored.checkpoint().unwrap().checkpoint, old);
    let host_before = restored.io();
    restored.submit_ticks(2).unwrap();
    let host_after = restored.io();
    assert_eq!(host_after.maps, host_before.maps);
    assert_eq!(
        host_after.simulation_submissions - host_before.simulation_submissions,
        1
    );
    let next_day = restored.checkpoint().unwrap();
    assert_eq!(next_day.fault, 0);
    assert_eq!(next_day.checkpoint.tick, 6);
    assert_eq!(next_day.checkpoint.bodies[0].chloroplasts, 640);
    assert_eq!(next_day.checkpoint.bodies[1].chloroplasts, 0);
    assert!(next_day.checkpoint.counts.photosynthetic_units > old.counts.photosynthetic_units);
    balance(&old, &next_day.checkpoint);

    let permanently_dark = ResidentConfig {
        light_cycle: Some(ResidentLightCycle {
            day_ticks: 0,
            dark_ticks: 1,
            band: [0., 1.],
        }),
        ..config
    };
    let mut negative = ResidentWorld::new(permanently_dark, vec![genome], actors).unwrap();
    negative.submit_ticks(6).unwrap();
    let negative = negative.checkpoint().unwrap();
    assert_eq!(negative.fault, 0);
    assert_eq!(negative.checkpoint.counts.photosynthetic_units, 0);
    assert!(
        negative
            .checkpoint
            .bodies
            .iter()
            .all(|b| b.chloroplasts == 0 && b.slime_tenths > 0)
    );
    balance(&first, &negative.checkpoint);
}

#[test]
#[ignore = "requires actual wgpu adapter; real ties, near certificate and far fallback"]
fn dense_hash_certifies_local_and_verifies_far_and_preserves_slot_ties() {
    let c = ResidentConfig::default();
    let pi = std::f32::consts::PI;
    let mut bodies = vec![ResidentBody::default(); 128];
    bodies[1] = living(0, [50., 50.], 0., 1000, 0);
    bodies[26] = living(1, [50.75, 50.35], 0., 1000, 4000);
    bodies[97] = living(1, [50.75, 49.65], 0., 1000, 4000);
    bodies[50] = living(0, [5., 15.], pi, 1000, 0);
    bodies[70] = living(1, [2., 15.], 0., 1000, 4000);
    let exact = ResidentWorld::new(c, programs(), bodies.clone()).unwrap();
    let hashed = ResidentWorld::new(
        ResidentConfig {
            geometry: ResidentGeometry::FineHash,
            ..c
        },
        programs(),
        bodies,
    )
    .unwrap();
    let mut worlds = [exact, hashed];
    for i in 1..=16 {
        let mut states = Vec::new();
        for world in &mut worlds {
            world.submit_ticks(1).unwrap();
            let result = world.checkpoint().unwrap();
            assert_eq!(result.fault, 0);
            assert_eq!(result.checkpoint.tick, i);
            if result.checkpoint.config.geometry == ResidentGeometry::FineHash {
                assert_eq!(result.spatial.grid_insertions, 5);
                if i == 1 {
                    assert!(result.spatial.certified_local_vision > 0);
                    assert!(
                        result.spatial.certified_local_vision < 5,
                        "distant visible prey must make the query fall back"
                    );
                }
            }
            let mut checkpoint = result.checkpoint;
            checkpoint.config.geometry = ResidentGeometry::Exhaustive;
            states.push(checkpoint);
        }
        assert_eq!(
            states[0], states[1],
            "tick {i} changes ordered contact or selected prey"
        );
        if i == 1 {
            assert_eq!(
                states[0].bodies[26].stock, 3982,
                "exact equal-distance tie must resolve to the original lower slot"
            );
            assert_eq!(states[0].bodies[97].stock, 4000);
            assert_eq!(
                states[0].bodies[70].stock, 3982,
                "a distant first target must still be seen and eaten"
            );
            assert!(
                states[0].bodies[26].position != [50.75, 50.35],
                "actual close contact changed position"
            );
        }
    }
    let cut = worlds[1].checkpoint().unwrap().checkpoint;
    let mut resumed = ResidentWorld::restore(cut.clone()).unwrap();
    assert_eq!(resumed.checkpoint().unwrap().checkpoint, cut);
    resumed.submit_ticks(8).unwrap();
    worlds[1].submit_ticks(8).unwrap();
    let (a, b) = (
        resumed.checkpoint().unwrap(),
        worlds[1].checkpoint().unwrap(),
    );
    assert_eq!((a.fault, b.fault), (0, 0));
    assert_eq!(a.checkpoint, b.checkpoint);
}

#[test]
fn actual_native_fresh_starter_admission_is_deliberate_and_legacy_bytes_stay_separate() {
    let request = ResidentStarterOptions {
        seed: 37,
        experimental_capacity: 512,
        geometry: ResidentGeometry::CellBitsets,
    };
    for capacity in [399, MAX_CAPACITY + 1, 25000] {
        assert!(
            PreparedResidentStarter::new(ResidentStarterOptions {
                experimental_capacity: capacity,
                ..request
            })
            .is_err()
        );
    }
    assert!(
        PreparedResidentStarter::new(ResidentStarterOptions {
            geometry: ResidentGeometry::FineHash,
            ..request
        })
        .is_err()
    );
    let prepared = PreparedResidentStarter::new(request).unwrap();
    let source = prepared.native_reference();
    let initial = prepared.initial_checkpoint();
    assert_eq!(source.configuration().organism_capacity, 25000);
    assert_eq!(source.snapshot().tick, 0);
    assert_eq!(source.snapshot().native_cycle, Some(-1));
    assert_eq!(source.snapshot().world_size, [16_000., 12_000.]);
    assert_eq!(initial.config.extent, [160., 120.]);
    assert_eq!(initial.bodies.len(), 512);
    assert_eq!(initial.tick, 0);
    assert_eq!(
        initial
            .bodies
            .iter()
            .filter(|r| r.alive == 1 && r.genome == 0)
            .count(),
        300
    );
    assert_eq!(
        initial
            .bodies
            .iter()
            .filter(|r| r.alive == 1 && r.genome == 1)
            .count(),
        100
    );
    for native in &source.snapshot().organisms {
        let b = initial.bodies[native.id.slot() as usize];
        for (p, q) in b.position.into_iter().zip(native.position) {
            assert!((p * 100. - q).abs() < 0.002);
        }
        assert_eq!(b.generation, native.generation);
        assert_eq!(b.energy, native.energy);
        assert_eq!(b.stock, native.body * 10);
        assert_eq!(b.chloroplasts, native.chloroplasts);
        assert!((b.radius * 100. - native.radius).abs() < 0.002);
        let native_aim = native.aim as f32 / 200.;
        assert!((b.heading.cos() - native_aim.cos()).abs() < 0.003);
        assert!((b.heading.sin() + native_aim.sin()).abs() < 0.003);
    }
    let regular = crate::SaveFile::encode(source).unwrap();
    let experimental = serde_json::to_vec(initial).unwrap();
    assert!(crate::SaveFile::decode(&regular).is_ok());
    assert!(crate::SaveFile::decode(&experimental).is_err());
    assert!(serde_json::from_slice::<ResidentCheckpoint>(&regular).is_err());
}

#[test]
#[ignore = "real wgpu device full fresh stock Starter, no per-tick host simulation"]
fn native_starter_frame_is_actual_committed_state_and_does_not_change_authority() {
    let request = ResidentStarterOptions {
        seed: 37,
        experimental_capacity: 512,
        geometry: ResidentGeometry::CellBitsets,
    };
    let prepared = PreparedResidentStarter::new(request).unwrap();
    let initial = prepared.initial_checkpoint().clone();
    let mut world = prepared.start().unwrap();
    let opening = world.frame().unwrap();
    assert_eq!(
        (opening.tick, opening.fault, opening.cells.len()),
        (0, 0, 400)
    );
    assert_eq!(opening.world_size, [16_000., 12_000.]);
    assert_eq!(opening.lighting_active_at_next_tick, Some(true));
    assert_eq!(world.io().frame_reads, 1);
    assert_eq!(world.io().checkpoint_submissions, 0);
    let before = world.io();
    world.submit_ticks(96).unwrap();
    let after = world.io();
    assert_eq!(
        after.simulation_submissions - before.simulation_submissions,
        1
    );
    assert_eq!(
        after.submitted_tick_requests - before.submitted_tick_requests,
        96
    );
    assert_eq!(
        (after.maps, after.waits, after.downloaded_bytes),
        (before.maps, before.waits, before.downloaded_bytes)
    );
    let frame = world.frame().unwrap();
    assert_eq!((frame.tick, frame.fault), (96, 0));
    assert_eq!(world.io().frame_reads, 2);
    assert_eq!(world.io().checkpoint_submissions, 0);
    let end = world.checkpoint().unwrap();
    assert_eq!(end.fault, 0);
    assert!(end.checkpoint.counts.movements > 400);
    assert!(end.checkpoint.counts.dna_runs >= 400 * 80);
    assert!(end.checkpoint.counts.photosynthetic_units > 0);
    assert!(end.checkpoint.counts.feed_units > 0);
    balance(&initial, &end.checkpoint);
    for c in &frame.cells {
        let b = end.checkpoint.bodies[c.slot as usize];
        assert_eq!(c.generation, b.generation);
        assert_eq!(c.genome, b.genome);
        assert_eq!(c.energy, b.energy);
        assert_eq!(c.position, b.position.map(|v| 100. * v));
        assert_eq!(c.radius, 100. * b.radius);
    }
    assert_eq!(world.checkpoint().unwrap().checkpoint, end.checkpoint);
    assert_eq!(world.io().frame_reads, 2);
    assert_eq!(world.io().checkpoint_submissions, 2);
    eprintln!("actual resident Starter: {:?}", end.checkpoint.counts);
    let area = tempfile::tempdir().unwrap();
    let input = area.path().join("experimental-starter-v3.json");
    let continued = area.path().join("continued-v3.json");
    std::fs::write(&input, serde_json::to_vec(&end.checkpoint).unwrap()).unwrap();
    let child = std::process::Command::new(std::env::current_exe().unwrap())
        .arg("resident_world::tests::resume_child")
        .args(["--ignored", "--nocapture", "--test-threads=1"])
        .env("DB2_RESIDENT_TEST_INPUT", input)
        .env("DB2_RESIDENT_TEST_OUTPUT", &continued)
        .output()
        .unwrap();
    assert!(
        child.status.success(),
        "{}",
        String::from_utf8_lossy(&child.stderr)
    );
    let reopened: ResidentCheckpoint =
        serde_json::from_slice(&std::fs::read(continued).unwrap()).unwrap();
    assert_eq!(reopened.tick, 128);
    balance(&end.checkpoint, &reopened);
}

#[test]
#[ignore = "real wgpu cross-workgroup storage-bias screen; no per-claim ordering"]
fn dispatch_permutation_preserves_claims_and_changes_persistent_storage_preference() {
    let mut rows = Vec::new();
    // Adjacent and distant slots; non-power-of-two capacity includes holes.
    let pairs = [
        (1, 2, 3),
        (15, 16, 17),
        (63, 64, 65),
        (97, 173, 190),
        (100, 101, 102),
        (127, 169, 208),
    ];
    for geometry in [ResidentGeometry::Exhaustive, ResidentGeometry::CellBitsets] {
        for seed in [37, 721, 913] {
            let c = ResidentConfig {
                extent: [320., 320.],
                seed,
                geometry,
                ..Default::default()
            };
            for tick in [0, 1, 2, 3, 8, 32, 128] {
                let mut b = vec![ResidentBody::default(); 211];
                for (i, (low, high, donor)) in pairs.into_iter().enumerate() {
                    let x = 20. + i as f32 * 46.;
                    b[low] = living(0, [x - 3., 20.], 0., 1000, 0);
                    b[high] = living(0, [x + 3., 20.], std::f32::consts::PI, 1000, 0);
                    b[donor] = living(1, [x, 20.], 0., 1000, 7);
                }
                b[39] = living(0, [40., 90.], 0., 1000, 0);
                b[40] = living(1, [43., 90.], 0., 1000, 11);
                for schedule in [
                    ResidentSettleSchedule::FixedSlots,
                    ResidentSettleSchedule::PermutedWork,
                ] {
                    let source = ResidentCheckpoint {
                        version: VERSION,
                        tick,
                        config: ResidentConfig {
                            settle_schedule: schedule,
                            ..c
                        },
                        genomes: programs(),
                        bodies: b.clone(),
                        flights: Vec::new(),
                        flight_totals: ResidentFlightTotals::default(),
                        environmental_chloroplast_units: 0,
                        private_vm: Vec::new(),
                        peer_state: Vec::new(),
                        actuation_totals: Default::default(),
                        shot_taste: Vec::new(),
                        slot_dna: Vec::new(),
                        obstacles: Vec::new(),
                        biomes: Vec::new(),
                        teleporters: Vec::new(),
                        slot_ext: Vec::new(),
                        scents: Vec::new(),
                        counts: ResidentCounts::default(),
                    };
                    let mut actual = ResidentWorld::restore(source.clone()).unwrap();
                    let host = actual.io();
                    actual.submit_ticks(1).unwrap();
                    assert_eq!(host.maps, actual.io().maps);
                    let result = actual.checkpoint().unwrap();
                    let end = result.checkpoint;
                    assert_eq!((result.fault, end.tick), (0, tick + 1));
                    assert_eq!(end.counts.dna_runs, 20);
                    assert_eq!(end.counts.valid_claims, 13);
                    assert_eq!(end.counts.grants, 7);
                    assert_eq!(end.counts.feed_units, 53);
                    assert_eq!((end.bodies[39].energy, end.bodies[40].stock), (1010, 0));
                    balance(&source, &end);
                    let mut bits = 0u32;
                    for (i, (low, high, donor)) in pairs.into_iter().enumerate() {
                        let e = [end.bodies[low].energy, end.bodies[high].energy];
                        assert!(e == [1006, 999] || e == [999, 1006]);
                        assert_eq!(end.bodies[donor].stock, 0);
                        if e[0] > e[1] {
                            bits |= 1u32 << i;
                        }
                    }
                    eprintln!(
                        "arbitration schedule={schedule:?} geometry={geometry:?} seed={seed} opening_tick={tick} low_slots={bits:06b}"
                    );
                    rows.push((schedule, tick, bits));
                }
            }
        }
    }
    let score = |schedule: ResidentSettleSchedule, parity_only: bool| {
        let mut wins = 0;
        let mut total = 0;
        for &(mode, tick, bits) in &rows {
            if mode == schedule && (!parity_only || tick % 2 == 0) {
                wins += bits.count_ones();
                total += 6;
            }
        }
        (wins, total)
    };
    for same_parity in [false, true] {
        let (wins, count) = score(ResidentSettleSchedule::PermutedWork, same_parity);
        assert!(
            wins * 4 >= count && wins * 4 <= count * 3,
            "storage opportunity is not meaningfully distributed ({wins}/{count}, same_parity={same_parity})"
        );
        eprintln!(
            "lower-slot diagnostic same_parity={same_parity}: fixed {:?}, permuted {wins}/{count}",
            score(ResidentSettleSchedule::FixedSlots, same_parity)
        );
    }
}

#[test]
#[ignore = "actual device flight and returned energy; no direct or synthetic host bite"]
fn native_packets_cross_multiple_device_ticks_and_reopen_midflight() {
    let c = ResidentConfig {
        geometry: ResidentGeometry::CellBitsets,
        feeding: ResidentFeeding::NativeEnergyFlight,
        extent: [128., 128.],
        maximum_speed: 0.6,
        acceleration: 0.,
        upkeep: 0,
        photosynthesis: 0,
        sight: 14.4,
        native_scale: Some(ResidentNativeScale {
            native_units_per_device: 100.,
            max_contact_diameter: 10.24,
            ambient_impulse: 0.,
            plant_body_permille: 0,
        }),
        ..Default::default()
    };
    // Genuine stock-language actions on actual age and vision, one firing
    // opportunity to observe both directions without later repeated stimuli.
    let genes = [
        "cond *.robage 0 = *.eye5 0 > start -1 .shoot store stop end",
        "start stop end",
    ]
    .into_iter()
    .map(|text| ResidentGenome {
        dna: LegacyDna::parse(text).unwrap(),
        autotroph: false,
    })
    .collect();
    let mut actors = vec![
        living(0, [50., 50.], 0., 1000, 10000),
        living(1, [55., 50.], 0., 600, 10000),
    ];
    for b in &mut actors {
        b.radius = 1.142788;
    }
    let mut world = ResidentWorld::new(c, genes, actors).unwrap();
    let origin = world.checkpoint().unwrap().checkpoint;
    world.submit_ticks(3).unwrap();
    let before = world.checkpoint().unwrap();
    assert_eq!((before.fault, before.checkpoint.tick), (0, 3));
    assert_eq!(
        (
            before.checkpoint.bodies[0].energy,
            before.checkpoint.bodies[1].energy
        ),
        (1000, 600)
    );
    assert_eq!(before.checkpoint.flights.len(), 1);
    assert_eq!(before.checkpoint.flights[0].phase, 1);
    assert!(before.checkpoint.flights[0].position[0] > 52.);
    assert_eq!(world.frame().unwrap().tick, 3);
    let reopened =
        serde_json::from_slice(&serde_json::to_vec(&before.checkpoint).unwrap()).unwrap();
    let mut cold = ResidentWorld::restore(reopened).unwrap();
    assert_eq!(cold.checkpoint().unwrap().checkpoint, before.checkpoint);

    world.submit_ticks(4).unwrap();
    cold.submit_ticks(4).unwrap();
    let impact = world.checkpoint().unwrap();
    assert_eq!(impact.checkpoint, cold.checkpoint().unwrap().checkpoint);
    assert_eq!(impact.fault, 0);
    assert_eq!(impact.checkpoint.counts.valid_claims, 1);
    assert_eq!(
        impact.checkpoint.bodies[0].energy, 1000,
        "outbound impact is not receipt"
    );
    assert!(impact.checkpoint.bodies[1].energy < 600);
    assert_eq!(impact.checkpoint.flights.len(), 1);
    assert_eq!(impact.checkpoint.flights[0].phase, 2);
    assert!(impact.checkpoint.flights[0].payload > 0);
    balance(&origin, &impact.checkpoint);
    let area = tempfile::tempdir().unwrap();
    let cut = area.path().join("mid-flight-v5.json");
    let resumed = area.path().join("fresh-process-v5.json");
    std::fs::write(&cut, serde_json::to_vec(&impact.checkpoint).unwrap()).unwrap();
    let child = std::process::Command::new(std::env::current_exe().unwrap())
        .arg("resident_world::tests::resume_child")
        .args(["--ignored", "--nocapture", "--test-threads=1"])
        .env("DB2_RESIDENT_TEST_INPUT", &cut)
        .env("DB2_RESIDENT_TEST_OUTPUT", &resumed)
        .output()
        .unwrap();
    assert!(
        child.status.success(),
        "{}",
        String::from_utf8_lossy(&child.stderr)
    );
    let recovered: ResidentCheckpoint =
        serde_json::from_slice(&std::fs::read(resumed).unwrap()).unwrap();
    assert_eq!(recovered.tick, 39);
    assert!(recovered.flights.is_empty() && recovered.counts.grants == 1);
    balance(&origin, &recovered);
    world.submit_ticks(12).unwrap();
    cold.submit_ticks(12).unwrap();
    let final_state = world.checkpoint().unwrap();
    assert_eq!(
        final_state.checkpoint,
        cold.checkpoint().unwrap().checkpoint
    );
    assert_eq!(final_state.fault, 0);
    assert!(final_state.checkpoint.flights.is_empty());
    assert_eq!(final_state.checkpoint.counts.grants, 1);
    assert!(final_state.checkpoint.bodies[0].energy > 1000);
    assert!(final_state.checkpoint.counts.feed_units > 0);
    balance(&origin, &final_state.checkpoint);
    eprintln!(
        "resident two-flight native-energy witness: at impact {:?} then {:?}",
        impact.checkpoint.counts, final_state.checkpoint.counts
    );
}

#[test]
#[ignore = "genuine matched native Starter ecology witness, not a timing benchmark"]
fn actual_starter_native_flight_and_original_energy_outcomes() {
    for seed in [1, 37, 721] {
        let prepared = PreparedResidentStarter::new(ResidentStarterOptions {
            seed,
            experimental_capacity: 512,
            geometry: ResidentGeometry::CellBitsets,
        })
        .unwrap();
        let (mut ordinary, mut start) = prepared.into_parts();
        start.config.feeding = ResidentFeeding::NativeEnergyFlight;
        let mut resident = ResidentWorld::restore(start.clone()).unwrap();
        let host = resident.io();
        resident.submit_ticks(150).unwrap();
        assert_eq!(resident.io().maps, host.maps);
        assert_eq!(
            resident.io().simulation_submissions - host.simulation_submissions,
            1
        );
        let ready = resident.checkpoint().unwrap();
        assert_eq!((ready.fault, ready.checkpoint.tick), (0, 150));
        let end = ready.checkpoint;
        balance(&start, &end);
        assert!(end.counts.grants > 0 && end.counts.feed_units > 0 && end.counts.deaths > 0);
        ordinary.tick_many(150).unwrap();
        let frame = ordinary.snapshot();
        let stats = &frame.stats;
        let alive = end.bodies.iter().filter(|r| r.alive != 0).count();
        eprintln!(
            "seed={seed}: ordinary population={}, feeds={}, energy={}, deaths={}, births={} | resident population={alive}, feeds={}, energy={}, deaths={}, births={}, packets_in_flight={}",
            frame.organisms.len(),
            stats.feeding_events,
            stats.energy_harvested,
            stats.deaths,
            stats.births,
            end.counts.grants,
            end.counts.feed_units,
            end.counts.deaths,
            end.counts.births,
            end.flights.len()
        );
    }
}

#[test]
#[ignore = "genuine swept recipient and expiry, not immediate stock transfer"]
fn packets_can_miss_or_be_intercepted_by_real_geometry() {
    let c = ResidentConfig {
        geometry: ResidentGeometry::CellBitsets,
        feeding: ResidentFeeding::NativeEnergyFlight,
        extent: [128., 128.],
        maximum_speed: 0.6,
        acceleration: 0.,
        drag: 1.,
        upkeep: 0,
        photosynthesis: 0,
        sight: 14.4,
        native_scale: Some(ResidentNativeScale {
            native_units_per_device: 100.,
            max_contact_diameter: 10.24,
            ambient_impulse: 0.,
            plant_body_permille: 0,
        }),
        ..Default::default()
    };
    let genes: Vec<_> = [
        "cond *.robage 0 = *.eye5 0 > start -1 .shoot store stop end",
        "start stop end",
    ]
    .into_iter()
    .map(|text| ResidentGenome {
        dna: LegacyDna::parse(text).unwrap(),
        autotroph: false,
    })
    .collect();
    for intercept in [false, true] {
        let mut actors = vec![
            living(0, [50., 50.], 0., 1000, 10000),
            living(1, [55., if intercept { 50. } else { 51.3 }], 0., 600, 10000),
        ];
        if intercept {
            let mut passer = living(1, [52., 51.7], 0., 1000, 10000);
            passer.velocity = [0., -0.09];
            actors.push(passer);
        }
        for b in &mut actors {
            b.radius = 1.142788;
        }
        let mut world = ResidentWorld::new(c, genes.clone(), actors).unwrap();
        let opened = world.checkpoint().unwrap();
        world.submit_ticks(1).unwrap();
        let launched = world.checkpoint().unwrap();
        assert_eq!(launched.fault, 0);
        assert_eq!(
            launched.checkpoint.flights.len(),
            1,
            "actual eye drove a native launch"
        );
        world.submit_ticks(28).unwrap();
        let output = world.checkpoint().unwrap();
        assert_eq!(output.fault, 0);
        assert!(output.checkpoint.flights.is_empty());
        if intercept {
            assert_eq!(output.checkpoint.counts.grants, 1);
            assert_eq!(output.checkpoint.bodies[0].energy, 1000);
            assert!(output.checkpoint.bodies[1].energy < 600);
            assert!(
                output.checkpoint.bodies[2].energy > 1000,
                "moving third organism encountered the return path"
            );
        } else {
            assert_eq!(output.checkpoint.counts.valid_claims, 0);
            assert_eq!(output.checkpoint.counts.grants, 0);
            assert_eq!(output.checkpoint.bodies[0].energy, 1000);
            assert_eq!(output.checkpoint.bodies[1].energy, 600);
        }
        balance(&opened.checkpoint, &output.checkpoint);
    }
}

#[test]
#[ignore = "resident real flight-law factorial; native reference and untouched seed"]
fn actual_starter_packet_law_factorial_counts_every_phase() {
    let variants = [
        ResidentFlightRule::StaticLinear,
        ResidentFlightRule::RelativeLinear,
        ResidentFlightRule::StaticNativePower,
        ResidentFlightRule::RelativeNativePower,
    ];
    for seed in [1, 37, 913] {
        let prepared = PreparedResidentStarter::new(ResidentStarterOptions {
            seed,
            experimental_capacity: 512,
            geometry: ResidentGeometry::CellBitsets,
        })
        .unwrap();
        let (mut native, start) = prepared.into_parts();
        native.tick_many(150).unwrap();
        let observed = native.snapshot();
        eprintln!(
            "native seed={seed} n={} shots={} impacts={} effects={} feeds={} energy={} deaths={}",
            observed.organisms.len(),
            observed.stats.shots_fired,
            observed.stats.projectile_impacts,
            observed.stats.projectile_effects,
            observed.stats.feeding_events,
            observed.stats.energy_harvested,
            observed.stats.deaths
        );
        for rule in variants {
            let mut from = start.clone();
            from.config.feeding = ResidentFeeding::NativeEnergyFlight;
            from.config.flight_rule = rule;
            let mut resident = ResidentWorld::restore(from.clone()).unwrap();
            let host = resident.io();
            resident.submit_ticks(150).unwrap();
            assert_eq!(resident.io().maps, host.maps);
            assert_eq!(
                resident.io().simulation_submissions - host.simulation_submissions,
                1
            );
            let result = resident.checkpoint().unwrap();
            assert_eq!((result.fault, result.checkpoint.tick), (0, 150));
            let end = result.checkpoint;
            balance(&from, &end);
            let t = end.flight_totals;
            let pending_outbound = end.flights.iter().filter(|p| p.phase == 1).count() as u32;
            let pending_returns = end.flights.iter().filter(|p| p.phase == 2).count() as u32;
            assert_eq!(
                t.launched,
                t.outbound_expired + t.donor_impacts + pending_outbound
            );
            assert_eq!(
                t.payloads_created,
                t.returns_arrived + t.returns_expired + pending_returns
            );
            let alive = end.bodies.iter().filter(|p| p.alive != 0).count();
            eprintln!(
                "resident seed={seed} rule={rule:?} alive={alive} feeds={} energy={} deaths={} flight={t:?} pending_out={pending_outbound} pending_return={pending_returns}",
                end.counts.grants, end.counts.feed_units, end.counts.deaths
            );
        }
    }
}

#[test]
fn starter_chloroplast_environmental_matter_is_not_donor_energy() {
    let prepared = PreparedResidentStarter::new(ResidentStarterOptions {
        seed: 37,
        experimental_capacity: 512,
        geometry: ResidentGeometry::CellBitsets,
    })
    .unwrap();
    let (_, mut first) = prepared.into_parts();
    first.config.photosynthesis = 0;
    first.bodies.fill(ResidentBody::default());
    first.bodies[0] = living(0, [20., 20.], 0., 1000, 10000);
    first.bodies[1] = living(0, [90., 90.], 0., 90, 10000);
    first.bodies[0].radius = 1.;
    first.bodies[1].radius = 1.;
    let mut paid = ResidentWorld::restore(first.clone()).unwrap();
    paid.submit_ticks(4).unwrap();
    let control = paid.checkpoint().unwrap();
    assert_eq!(control.fault, 0);
    assert_eq!(control.checkpoint.bodies[0].chloroplasts, 640);
    assert!(control.checkpoint.bodies[0].energy < 370);
    assert_eq!(control.checkpoint.environmental_chloroplast_units, 0);
    balance(&first, &control.checkpoint);

    first.config.chloroplast_budget = ResidentChloroplastBudget::StarterZeroCost;
    let mut restored_arena = ResidentWorld::restore(first.clone()).unwrap();
    let initial_io = restored_arena.io();
    restored_arena.submit_ticks(4).unwrap();
    assert_eq!(restored_arena.io().maps, initial_io.maps);
    let observed = restored_arena.checkpoint().unwrap();
    assert_eq!((observed.fault, observed.checkpoint.tick), (0, 4));
    assert_eq!(observed.checkpoint.bodies[0].chloroplasts, 640);
    assert_eq!(observed.checkpoint.environmental_chloroplast_units, 640);
    assert_eq!(observed.checkpoint.bodies[1].chloroplasts, 0);
    assert_eq!(observed.checkpoint.bodies[0].stock, first.bodies[0].stock);
    assert!((990..=1000).contains(&observed.checkpoint.bodies[0].energy));
    balance(&first, &observed.checkpoint);
    let bytes = serde_json::to_vec(&observed.checkpoint).unwrap();
    let mut independent_restore =
        ResidentWorld::restore(serde_json::from_slice(&bytes).unwrap()).unwrap();
    assert_eq!(
        independent_restore.checkpoint().unwrap().checkpoint,
        observed.checkpoint
    );
    independent_restore.submit_ticks(4).unwrap();
    restored_arena.submit_ticks(4).unwrap();
    assert_eq!(
        independent_restore.checkpoint().unwrap().checkpoint,
        restored_arena.checkpoint().unwrap().checkpoint
    );

    let mut overflow = observed.checkpoint;
    overflow.environmental_chloroplast_units = u32::MAX;
    let mut guarded = ResidentWorld::restore(overflow.clone()).unwrap();
    guarded.submit_ticks(1).unwrap();
    let rejected = guarded.checkpoint().unwrap();
    assert_eq!(rejected.fault, 8);
    assert_eq!(rejected.checkpoint, overflow);
    let mut wrong = first;
    wrong.genomes[0] = programs()[0].clone();
    assert!(matches!(
        ResidentWorld::restore(wrong),
        Err(EngineError::Invariant(_))
    ));
}

#[test]
#[ignore = "real native-DNA early packet amount and newborn phase; software GPU"]
fn resident_native_dose_and_post_motion_launch_hold_separate() {
    let custom = [
        "cond *.robage 0 = *.eye5 0 > start -1 .shoot store stop end",
        "start stop end",
    ]
    .into_iter()
    .map(|d| ResidentGenome {
        dna: LegacyDna::parse(d).unwrap(),
        autotroph: false,
    })
    .collect::<Vec<_>>();
    let mut bodies = vec![ResidentBody::default(); 67];
    bodies[4] = living(0, [50., 50.], 0., 1000, 10000);
    bodies[63] = living(1, [51.10, 50.], 0., 900, 10000);
    let mut event = [(0, 0); 4];
    bodies[4].radius = 1.142788;
    bodies[63].radius = 1.142788;
    for (index, (dose, phase)) in [
        (
            ResidentFlightRule::StaticLinear,
            ResidentLaunchPhase::CurrentCut,
        ),
        (
            ResidentFlightRule::StaticNativeDose,
            ResidentLaunchPhase::CurrentCut,
        ),
        (
            ResidentFlightRule::StaticLinear,
            ResidentLaunchPhase::PostMotion,
        ),
        (
            ResidentFlightRule::StaticNativeDose,
            ResidentLaunchPhase::PostMotion,
        ),
    ]
    .into_iter()
    .enumerate()
    {
        let c = ResidentConfig {
            extent: [128., 128.],
            geometry: ResidentGeometry::CellBitsets,
            native_scale: Some(ResidentNativeScale {
                native_units_per_device: 100.,
                max_contact_diameter: 10.24,
                ambient_impulse: 0.,
                plant_body_permille: 0,
            }),
            drag: 1.,
            acceleration: 0.,
            maximum_speed: 0.6,
            upkeep: 0,
            photosynthesis: 0,
            sight: 14.4,
            feeding: ResidentFeeding::NativeEnergyFlight,
            flight_rule: dose,
            launch_phase: phase,
            ..Default::default()
        };
        let mut world = ResidentWorld::new(c, custom.clone(), bodies.clone()).unwrap();
        let start = world.checkpoint().unwrap().checkpoint;
        let pre = world.io();
        world.submit_ticks(1).unwrap();
        assert_eq!(world.io().maps, pre.maps);
        let first = world.checkpoint().unwrap();
        assert_eq!(
            (
                first.fault,
                first.checkpoint.tick,
                first.checkpoint.flight_totals.launched
            ),
            (0, 1, 1)
        );
        assert_eq!(first.checkpoint.flights.len(), 1);
        balance(&start, &first.checkpoint);
        event[index].0 = first.checkpoint.flight_totals.energy_reserved;
        if phase == ResidentLaunchPhase::PostMotion {
            assert_eq!(first.checkpoint.bodies[63].energy, 900);
            assert_eq!(first.checkpoint.flights[0].phase, 1);
            assert_eq!(
                first.checkpoint.flights[0].ticks_left,
                first.checkpoint.flights[0].initial_ticks
            );
        } else {
            assert_eq!(first.checkpoint.flights[0].phase, 2);
        }
        let mut reopened = ResidentWorld::restore(
            serde_json::from_slice(&serde_json::to_vec(&first.checkpoint).unwrap()).unwrap(),
        )
        .unwrap();
        world.submit_ticks(2).unwrap();
        reopened.submit_ticks(2).unwrap();
        let result = world.checkpoint().unwrap();
        assert_eq!(result.fault, 0);
        assert_eq!(result.checkpoint, reopened.checkpoint().unwrap().checkpoint);
        balance(&start, &result.checkpoint);
        event[index].1 = result.checkpoint.flight_totals.energy_reserved;
        assert_eq!(result.checkpoint.flight_totals.donor_impacts, 1);
    }
    eprintln!("(debit after 1 tick, debit after 3) for current/late × old/new={event:?}");
    assert_eq!(event, [(440, 440), (198, 198), (0, 440), (0, 198)]);
}

#[test]
fn turbo_pond_checkpoint_seeds_mutable_dna_and_formats_bytecode() {
    let cp = PreparedResidentStarter::build_turbo_pond_checkpoint(42, 1024, 600, 200, 250_000)
        .unwrap();
    assert_eq!(cp.version, TURBO_MUTABLE_DNA_VERSION);
    assert!(cp.config.mutable_dna);
    assert_eq!(cp.bodies.len(), 1024);
    assert_eq!(cp.slot_dna.len(), 1024 * MUTABLE_DNA_STRIDE);
    // Living plant at slot 0 and living animal at slot 600 both have valid bytecode.
    let plant_row = &cp.slot_dna[0..MUTABLE_DNA_STRIDE];
    let animal_row = &cp.slot_dna[600 * MUTABLE_DNA_STRIDE..601 * MUTABLE_DNA_STRIDE];
    let empty_row = &cp.slot_dna[900 * MUTABLE_DNA_STRIDE..901 * MUTABLE_DNA_STRIDE];
    assert!(plant_row[0] > 10);
    assert!(animal_row[0] > 20);
    assert_eq!(empty_row[0], 0);
    let plant_text = genome::format_bytecode(plant_row);
    let animal_text = genome::format_bytecode(animal_row);
    assert!(plant_text.contains(".mkchlr store"));
    assert!(animal_text.contains(".shoot store"));
    validate(&cp).unwrap();
}

#[test]
#[ignore = "requires actual wgpu adapter; verifies real GPU mutable DNA evolution and 2K turbo throughput"]
fn gpu_turbo_pond_evolves_mutable_dna_reopens_and_benchmarks_2k() {
    let initial =
        PreparedResidentStarter::build_turbo_pond_checkpoint(77, 2048, 1200, 400, 1_000_000)
            .unwrap();
    let founder_plant = initial.slot_dna[0..MUTABLE_DNA_STRIDE].to_vec();
    let founder_animal =
        initial.slot_dna[1200 * MUTABLE_DNA_STRIDE..1201 * MUTABLE_DNA_STRIDE].to_vec();
    let mut world = ResidentWorld::restore(initial).unwrap();
    let wall = std::time::Instant::now();
    // Run 512 ticks in a single GPU batch with zero per-tick CPU readbacks!
    world.submit_ticks(512).unwrap();
    assert_eq!(world.io().maps, 0);
    world.synchronize().unwrap();
    let elapsed_ms = wall.elapsed().as_secs_f64() * 1000.0;
    let cut = world.checkpoint().unwrap();
    assert_eq!(cut.fault, 0, "turbo pond must not fault under mutated DNA");
    assert_eq!(cut.checkpoint.tick, 512);
    assert!(cut.checkpoint.counts.births > 0, "expected births in 512 ticks");
    assert!(
        cut.checkpoint.counts.mutations > 0,
        "expected real GPU DNA mutations"
    );

    // Find a living mutated descendant and verify its GPU bytecode actually diverged.
    let mutant_slot = cut
        .checkpoint
        .bodies
        .iter()
        .enumerate()
        .find(|(_, b)| b.alive != 0 && b.lineage_mutations > 0)
        .map(|(i, _)| i)
        .expect("expected at least one living mutated descendant");
    let mutant_row = &cut.checkpoint.slot_dna
        [mutant_slot * MUTABLE_DNA_STRIDE..(mutant_slot + 1) * MUTABLE_DNA_STRIDE];
    let founder = if cut.checkpoint.bodies[mutant_slot].genome == 0 {
        &founder_plant
    } else {
        &founder_animal
    };
    assert_ne!(
        mutant_row,
        founder.as_slice(),
        "mutated organism bytecode must actually diverge from founder"
    );
    let dna_text = world.read_slot_dna(mutant_slot as u32).unwrap();
    assert!(dna_text.contains("cond") || dna_text.contains("start"));

    // Verify byte-identical JSON checkpoint round-trip and continuation.
    let serialized = serde_json::to_vec(&cut.checkpoint).unwrap();
    let mut reopened =
        ResidentWorld::restore(serde_json::from_slice(&serialized).unwrap()).unwrap();
    assert_eq!(reopened.checkpoint().unwrap().checkpoint, cut.checkpoint);
    reopened.submit_ticks(32).unwrap();
    let after = reopened.checkpoint().unwrap();
    assert_eq!(after.fault, 0);
    assert_eq!(after.checkpoint.tick, 544);
    let ticks_per_sec = 512.0 / (elapsed_ms / 1000.0);
    eprintln!(
        "gpu_turbo_pond_2k adapter={} elapsed_ms={elapsed_ms:.2} ticks_per_sec={ticks_per_sec:.1} births={} mutations={} live={}\nsample_mutated_dna:\n{}",
        world.adapter().name,
        cut.checkpoint.counts.births,
        cut.checkpoint.counts.mutations,
        cut.checkpoint.bodies.iter().filter(|b| b.alive != 0).count(),
        dna_text
    );
}
