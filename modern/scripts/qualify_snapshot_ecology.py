#!/usr/bin/env python3
"""Independent ecological non-regression screen; never measures hardware throughput.

Compare six same-seed CPU/GPU pairs to the variation of separate CPU seeds.
Require every scored GPU room to dispatch for its entire eligible horizon.
Single-organism senses, exported state, and exact fallback have separate tests.
"""
import argparse
import hashlib
import json
import math
import os
import statistics
import subprocess
from pathlib import Path

METRICS = ("final_population", "candidate_final_population", "vegetable_final_population",
           "intentional_movement_events", "projectile_impacts", "feeding_events", "energy_harvested", "total_energy")
CALIBRATE = (101, 103, 107, 109, 113, 127, 131, 137)
PAIRED = (11, 23, 37, 43, 61, 79)
# Early sparse reacquisition and a busier feeding fixture, distinct from the large timing grid.
FIXTURES = ((14, 49, 80), (32, 112, 100))
BOT_DIR = Path(__file__).resolve().parents[2] / "Installer" / "bots"


def sample(cli, fixture, seed, backend, snapshot):
    n, plants, ticks = fixture
    env = os.environ.copy()
    env.pop("DB2_GPU_VISION", None)
    if snapshot:
        env["DB2_GPU_VISION"] = "snapshot"
    args = [cli, "run", "--bot", str(BOT_DIR / "Animal_Minimalis.txt"), "--population", str(n),
            "--vegetable-bot", str(BOT_DIR / "Alga_Minimalis.txt"), "--vegetable-population", str(plants),
            "--ticks", str(ticks), "--seed", str(seed), "--backend", backend]
    p = subprocess.run(args, env=env, capture_output=True, text=True, check=True)
    row = json.loads(p.stdout)
    if row["backend"].lower() != backend or row["tick"] != ticks or row["starting_population"] != n + plants:
        raise ValueError(f"Wrong backend, population or horizon: {row}")
    optics = row.get("snapshot_vision")
    if snapshot and (not optics or optics.get("dispatches") != ticks or optics.get("exact_ticks") != 0):
        raise ValueError(f"Snapshot optics did not serve every eligible tick: {optics} (wanted {ticks})")
    if not snapshot and optics is not None:
        raise ValueError(f"Exact control unexpectedly ran snapshot optics: {optics}")
    for k in METRICS:
        if not math.isfinite(row[k]) or row[k] < 0:
            raise ValueError(f"{k} invalid: {row[k]}")
    if row["starting_population"] + row["births"] - row["deaths"] != row["final_population"]:
        raise ValueError("Population accounting mismatch")
    return {**{k: row[k] for k in (*METRICS, "births", "deaths", "gpu_adapter")}, "snapshot_vision": optics}


def evaluate(calibration, pairs):
    results = {}
    for k in METRICS:
        baseline = [sample[k] for sample in calibration]
        # Compare median shift across paired seeds with the typical CPU seed-to-seed
        # difference. A seed-independent metric must match. Count rare outcomes
        # through their aggregate too: an inactive candidate cannot "match" by
        # being within a noisy envelope while losing an entire exercised behavior.
        spread = statistics.median(abs(a-b) for i,a in enumerate(baseline) for b in baseline[i+1:])
        deltas = [gpu[k] - cpu[k] for cpu,gpu in pairs]
        shift = statistics.median(deltas)
        exercised = k in ("intentional_movement_events", "projectile_impacts", "feeding_events", "energy_harvested")
        active_control = sum(cpu[k] > 0 for cpu,_ in pairs)
        exercised_lost = exercised and active_control >= len(pairs)//2 and not any(gpu[k] > 0 for _,gpu in pairs)
        # Don't permit equal and opposite extremes to hide in a median shift.
        typical_error = statistics.median(abs(d) for d in deltas)
        results[k] = dict(cpu_pair_spread=spread, paired_median_delta=shift,
                          paired_median_absolute_delta=typical_error, deltas=deltas,
                          exercised_lost=exercised_lost, passed=typical_error <= spread and not exercised_lost)
    return results


def main():
    p = argparse.ArgumentParser(description=__doc__)
    p.add_argument("--cli", type=Path, required=True)
    p.add_argument("--out", type=Path, required=True)
    p.add_argument("--mode", choices=("snapshot","cpu-control"), default="snapshot")
    a = p.parse_args()
    cli = str(a.cli.resolve())
    report = dict(binary_sha256=hashlib.sha256(Path(cli).read_bytes()).hexdigest(), mode=a.mode,
                  calibration_seeds=CALIBRATE, paired_seeds=PAIRED, fixtures=[], passed=True)
    for fixture in FIXTURES:
        calib = [sample(cli, fixture, seed, "cpu", False) for seed in CALIBRATE]
        pairs = [(sample(cli, fixture, seed, "cpu", False),
                  sample(cli, fixture, seed, "gpu" if a.mode == "snapshot" else "cpu", a.mode == "snapshot"))
                 for seed in PAIRED]
        scores = evaluate(calib, pairs)
        report["fixtures"].append(dict(animals=fixture[0], plants=fixture[1], ticks=fixture[2],
                                       calibration=calib, pairs=pairs, scores=scores))
        report["passed"] &= all(s["passed"] for s in scores.values())
    with a.out.open("x") as f:
        json.dump(report, f, indent=2)
    print(json.dumps({"mode": a.mode, "file": str(a.out), "passed": report["passed"],
                      "failed": [[f["animals"], k] for f in report["fixtures"] for k,v in f["scores"].items() if not v["passed"]]}))
    return 0 if report["passed"] else 1


if __name__ == "__main__":
    raise SystemExit(main())
