#!/usr/bin/env python3
"""Time native exact CPU, exact GPU, and snapshot GPU on the same full-engine workload."""
import argparse
import hashlib
import json
import os
from pathlib import Path
import statistics
import subprocess


def digest(path):
    with path.open("rb") as f:
        return hashlib.file_digest(f, "sha256").hexdigest()


def main():
    p = argparse.ArgumentParser(description=__doc__)
    p.add_argument("--cli", required=True, type=Path)
    p.add_argument("--bot", type=Path, default=Path(__file__).resolve().parents[2] /
                   "Installer/bots/Animal_Minimalis.txt")
    p.add_argument("--population", type=int, default=1024)
    p.add_argument("--ticks", type=int, default=48)
    p.add_argument("--warmup", type=int, default=5)
    p.add_argument("--rounds", type=int, default=6)
    p.add_argument("--seed", type=int, default=1)
    p.add_argument("--allow-software", action="store_true")
    a = p.parse_args()
    if min(a.population, a.ticks, a.warmup, a.rounds) < 1:
        p.error("population, ticks, warmup and rounds must be positive")
    args = [str(a.cli.resolve()), "bench", "--bot", str(a.bot), "--population", str(a.population),
            "--warmup-ticks", str(a.warmup), "--ticks", str(a.ticks), "--seed", str(a.seed), "--verify"]
    modes = ("cpu", "gpu-exact", "gpu-snapshot")
    rows = {mode: [] for mode in modes}
    for i in range(a.rounds):
        # Three-way crossover. Each backend gets each ordinal equally over three rounds.
        for mode in modes[i % 3:] + modes[:i % 3]:
            env = os.environ.copy()
            env.pop("DB2_GPU_VISION", None)
            if mode == "gpu-snapshot":
                env["DB2_GPU_VISION"] = "snapshot"
            backend = "cpu" if mode == "cpu" else "gpu"
            r = json.loads(subprocess.check_output(args + ["--backend", backend], env=env, text=True))
            if r["backend"].lower() != backend:
                p.exit(1, f"Unexpected fallback: {mode} -> {r['backend']}\n")
            if mode != "cpu":
                adapter = r["gpu_adapter"]
                if adapter["device_type"] not in ("DiscreteGpu", "IntegratedGpu") and not a.allow_software:
                    p.exit(1, f"Not physical hardware: {adapter}\n")
            expected = ({"dispatches": a.warmup + a.ticks, "exact_ticks": 0}
                        if mode == "gpu-snapshot" else None)
            if r.get("snapshot_vision") != expected:
                p.exit(1, f"Unexpected execution profile: {r.get('snapshot_vision')}\n")
            rows[mode].append(r)
    for mode in modes:
        if len({r["final_snapshot_hash"] for r in rows[mode]}) > 1:
            p.exit(1, f"Unstable replay within {mode}\n")
    if rows["cpu"][0]["final_snapshot_hash"] != rows["gpu-exact"][0]["final_snapshot_hash"]:
        p.exit(1, "The default exact backends diverged\n")
    med = {m: statistics.median(r["ticks_per_second"] for r in rs) for m, rs in rows.items()}
    sense = {m: statistics.median(r["phase_ms"]["sensing"] for r in rs) for m, rs in rows.items()}
    gpu = rows["gpu-snapshot"][0]["gpu_adapter"]
    print(json.dumps({"binary_sha256": digest(a.cli), "bot_sha256": digest(a.bot),
                      "args": vars(a), "adapter": gpu, "physical_gpu": gpu["device_type"] in
                      ("DiscreteGpu", "IntegratedGpu"), "median_ticks_per_second": med,
                      "median_last_tick_sensing_ms": sense, "snapshot_over_cpu": med["gpu-snapshot"]/med["cpu"],
                      "samples": rows}, default=str, indent=2))


if __name__ == "__main__":
    main()
