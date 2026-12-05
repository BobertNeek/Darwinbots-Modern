# Native GPU throughput gate

## Mixed DB3S workloads

From the repository root, generate the three seeded stock workloads and benchmark them in a release build.

```sh
cargo run --locked --release -p darwinbots-cli -- bench-db3s-fixtures --directory target/mixed-bench
cargo run --locked --release -p darwinbots-cli -- bench-db3s --fixtures target/mixed-bench --backend cpu
```

The generator pairs stock algae and animals in checkpoints starting at 200, 1,000, and 5,000 living bots. Keep the same DB3S files for comparisons. Each sample restores its checkpoint and times the first 16 committed ticks by default, capturing the initial wave of combat and reproduction. Use `--warmup-ticks`, `--ticks`, and `--repeats` to change the sampling window. The JSON includes per-sample throughput, births, shots, and a final snapshot fingerprint. It excludes fixture loading, JSON serialization, and drawing from the timed window.

`--backend gpu-resident` exits with an explicit unavailable result on builds without a resident DB3S executor. The following procedure measures the current hybrid GPU path.

## Hybrid GPU throughput

Use the same **release build**, machine, seed, bot program, worker-thread settings and population for CPU and GPU. The desktop and this benchmark both use the ordered native simulator. Time the entire tick loop, not device dispatch time alone.

```sh
cargo build --locked --release -p darwinbots-cli
python modern/scripts/bench_gpu_remaster.py --cli target/release/darwinbots-cli --population 1024 --ticks 30 --warmup 5 --repeats 5
```

On Windows pass the path to `darwinbots-cli.exe`. Repeat with the target gameplay population and an interactive-sized population; a win at one density is not a general win. The harness alternates backends, checks every final snapshot fingerprint and invariants outside the timed interval, reports individual timings and medians, and refuses CPU fallback. It rejects software adapters by default. For a software-Vulkan rehearsal use `--allow-software`; that can validate the kernel and exported results but **cannot qualify hardware speed**. For save parity (including VM memory), run `cargo test --locked -p darwinbots-engine --test gpu_ffi native_gpu_batch_ticks_match_cpu_publication_and_native_save -- --nocapture` on the same host. Check adapter admission with the harness first: optional-adapter Rust tests skip if none is available.

## What changed

* The mid-cycle motion kernel still computes all positions in one GPU batch. It now works directly on two contiguous arrays (positions and velocities), reusing device and staging buffers across ticks and population changes. Only the 8 position bytes per robot are read back, instead of 16.
* The original native collision pass uses its ordered buckets, not the modern nearest-slot hints. Native snapshot publication also overwrites every projected attribute with authoritative robot state. The old final grid clear/count/scan/scatter/sense dispatch and readback were therefore redundant even for published frames. They were removed **only** from the native path. The non-native path and explicit sensing/grid APIs still run these kernels.
* DNA, contact order, dynamic eyes, mutation RNG, deferred boundary corrections, save content, and CPU fallback were not approximated to improve the timings.

## First cloud result

Eight interleaved release repetitions per combination, whole warm native tick loop, seed 1, Mesa software Vulkan. Median ticks/s (higher is better):

| Fixture | Old CPU | Old GPU path | New CPU | New GPU path |
|---|---:|---:|---:|---:|
| 256 Alga Minimalis, 36 ticks | 318.46 | 238.61 | 306.34 | 286.21 |
| 1,024 Animal Minimalis, 16 ticks | 47.18 | 42.91 | 45.81 | 44.54 |

The GPU path ran 20.0% faster than its own baseline in the first workload and 3.8% faster in the second. The denser result is within the observed spread. Neither proves a GPU-over-CPU win. The independent parity checks covered four additional fixture/seed combinations; native save bytes, fallback and failure rollback have focused tests. [Raw samples and fixture/binary digests](receipts/native-gpu-remaster-lavapipe.json).

The next target is the **native eye candidate search**, not another optimization to position addition. In the 1,024-animal candidate run, the published-cycle median was 10.8 ms in sensing versus 0.47 ms in integration. A GPU broad phase can discard impossible targets before the ordered CPU eye/reference updates, but it must preserve original packed bucket order, radius changes made by earlier actors, and near-threshold cases. Use the unchanged CPU path as the oracle before moving that work.
