# Experimental native snapshot eyes

The ordinary native CPU and GPU modes still use sequential, legacy optics.
To select the new geometry path, explicitly set `DB2_GPU_VISION=snapshot`,
select the GPU physics backend, and start or reopen the world. The option is
process-local: use the same setting on reopen for experimental replay; saves
still use the normal format. CPU-only play never needs the shader.

For a reproducible release benchmark:

    DB2_GPU_VISION=snapshot darwinbots-cli bench --backend gpu --population 1024 --bot Installer/bots/Animal_Minimalis.txt --warmup-ticks 5 --ticks 48 --seed 1 --verify

Compare with the same arguments without the variable on GPU and CPU. Check
the emitted adapter, actual backend, and `snapshot_vision.dispatches` (includes
warmup). `exact_ticks` counts scene-level fallback. Use multiple interleaved
runs on the real card for speed. Software Vulkan is a correctness lane, not
evidence of speed on an RTX. The existing byte-identical benchmark remains
for default exact modes only.

A native tick snapshots eye geometry after the position pass, reuses the CPU's
populated spatial cells, and dispatches 32 shader lanes per observer. Each
lane rates candidate bodies against all nine configurable eyes. Workgroup
reduction returns deterministic strength/target pairs (36 bytes per slot, one
readback for the whole batch). Live reference values, shape comparisons,
DNA, collisions, metabolism, births and deaths remain on the existing paths.
GPU ties prefer the lower slot rather than VB packed-bucket order; geometry
uses the snapshot, not changes made mid actor loop. A disappearing/reused
target falls back to live geometry. Occluding shapes, empty scenes and more
than 65,535 slots use legacy eyes. No approximation is made to skip physics
or thin out the population. Benchmark health and ecological outcomes, not
equivalence of long-run trajectories.

`python modern/scripts/bench_snapshot_eyes.py --cli <release-cli>` alternates all
three modes, rejects silent fallback, checks within-mode repeatability and
requires a physical GPU unless `--allow-software` is explicitly passed.
This timing gate alone does not establish ecological parity.
