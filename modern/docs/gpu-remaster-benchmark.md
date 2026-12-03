# Native GPU throughput gate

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
