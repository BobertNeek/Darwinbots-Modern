#!/usr/bin/env python3
"""Matched full-engine throughput and parity gate. Run on a release-mode CLI."""
import argparse
import hashlib
import json
import statistics
import subprocess
import sys
from pathlib import Path


def main():
    p = argparse.ArgumentParser(description=__doc__)
    p.add_argument("--cli", type=Path, required=True)
    p.add_argument("--bot", type=Path, default=Path(__file__).resolve().parents[2] / "Installer/bots/Alga_Minimalis.txt")
    p.add_argument("--population", type=int, default=1024)
    p.add_argument("--warmup", type=int, default=3)
    p.add_argument("--ticks", type=int, default=20)
    p.add_argument("--repeats", type=int, default=5)
    p.add_argument("--seed", type=int, default=1)
    p.add_argument("--allow-software", action="store_true", help="parity/rehearsal only; never qualifies hardware speedup")
    a = p.parse_args()
    if min(a.population, a.warmup, a.ticks, a.repeats) < 1:
        p.error("population, warmup, ticks and repeats must be positive")
    rows = {"cpu": [], "gpu": []}
    hashes = set()
    physical = False
    for repeat in range(a.repeats):
        # Alternate order to avoid attributing warm caches / thermal drift to one backend.
        for backend in (("cpu", "gpu") if repeat % 2 == 0 else ("gpu", "cpu")):
            cmd = [str(a.cli.resolve()), "bench", "--bot", str(a.bot), "--population", str(a.population),
                   "--ticks", str(a.ticks), "--warmup-ticks", str(a.warmup), "--seed", str(a.seed),
                   "--backend", backend, "--verify"]
            r = json.loads(subprocess.check_output(cmd, text=True))
            if r["backend"].lower() != backend:
                sys.exit(f"{backend} was requested but {r['backend']} actually ran; no speed claim")
            if backend == "gpu":
                device = r.get("gpu_adapter") or {}
                physical = device.get("device_type") in {"IntegratedGpu", "DiscreteGpu"}
                if not physical and not a.allow_software:
                    sys.exit(f"physical GPU required, got {device}; pass --allow-software only to rehearse")
            hashes.add(r["final_snapshot_hash"])
            if None in hashes or len(hashes) != 1:
                sys.exit(f"snapshot parity or determinism failed: {hashes}; no speed claim")
            rows[backend].append(r)
    med = {b: statistics.median(x["ticks_per_second"] for x in results) for b, results in rows.items()}
    ratio = med["gpu"] / med["cpu"]
    def sha256(path):
        with path.open("rb") as f:
            h = hashlib.sha256()
            for block in iter(lambda: f.read(1024 * 1024), b""):
                h.update(block)
        return h.hexdigest()
    print(json.dumps({"cli_sha256": sha256(a.cli), "bot_sha256": sha256(a.bot),
                      "workload": {k: str(v) if isinstance(v, Path) else v for k, v in vars(a).items()},
                      "samples": rows, "median_ticks_per_second": med, "gpu_to_cpu_ratio": ratio,
                      "physical_gpu": physical, "physical_gpu_won_this_workload": physical and ratio > 1,
                      "snapshot_parity": True}, indent=2))


if __name__ == "__main__":
    main()
