"""Summarize three rotated Relay player runs. Supply their CSV paths in -fragmentFirst order."""
import csv
import math
import sys
from pathlib import Path

MODES = {"Rigidbody": 0, "PhysicsParticles": 47, "Hybrid": 32}
HEADER = ("mode,pose,frames,wall_p50_ms,wall_p95_ms,wall_p99_ms,replays,replay_wall_p95_ms,"
          "replay_call_p95_ms,bake_p95_ms,pose_samples,pose_lag_p95_steps,prewarm_min_ms,"
          "prewarm_max_ms,first_call_max_ms,animation_m,pose_difference_m,match_max_mm,"
          "min_center_y_mm,moved,raised,active_after_return")


def read(path):
    with path.open(encoding="utf-8-sig", newline="") as stream:
        return list(csv.DictReader(stream))


def load(paths):
    if len(paths) != 3:
        raise ValueError("Supply the three CSV files in starting-mode order (0, 1, 2).")
    timings, proofs = [], []
    expected = {(mode, pose) for mode in MODES for pose in (0.18, 0.68)}
    frames = {(run, frame) for run in range(4) for frame in range(100 if run == 3 else 120)}
    for i, path in enumerate(paths):
        log = path.with_suffix(".log").read_text(encoding="utf-8")
        if "[SkinBench] Done errors=0" not in log or log.count("[SkinBench] Strike ") != 4:
            raise ValueError(f"Incomplete player log for {path}")
        batch = read(path)
        proof = read(Path(str(path) + ".proof.csv"))
        if len(proof) != 6 or {(r["mode"], float(r["phase"])) for r in proof} != expected:
            raise ValueError(f"Missing pose or mode in {path}")
        if len(batch) != 2760 or any(int(r["first_mode"]) != i for r in batch + proof):
            raise ValueError(f"Incomplete run or wrong starting mode in {path}")
        for r in proof:
            mode = r["mode"]
            group = select(batch, mode, float(r["phase"]))
            if {(int(s["run"]), int(s["frame"])) for s in group} != frames:
                raise ValueError(f"Missing frames for {mode} in {path}")
            if not (int(r["primary"]) == 15 and int(r["secondary"]) == 32 and
                    int(r["gpu"]) == MODES[mode] and int(r["vertices"]) == 2192 and
                    int(r["triangles"]) == 4020 and int(r["raised"]) == int(r["moved"]) == 47 and
                    int(r["active"]) == 0 and float(r["min_center_y_m"]) >= -0.001 and
                    float(r["animation_m"]) > 0.01 and 0 <= float(r["match_mm"]) <= 0.1):
                raise ValueError(f"Invalid character or motion in {path}: {mode}")
        timings.extend(batch)
        proofs.extend(proof)
    return timings, proofs


def select(rows, mode, pose):
    return [r for r in rows if r["mode"] == mode and (pose is None or float(r["phase"]) == pose)]


def values(rows, column):
    numbers = [float(r[column]) for r in rows]
    if any(not math.isfinite(n) for n in numbers):
        raise ValueError(f"Non-finite {column}")
    return numbers


def percentile(numbers, percent=95):
    return sorted(numbers)[math.ceil(len(numbers) * percent / 100) - 1] if numbers else ""


def summary(rows, proofs, mode, pose):
    selected = select(rows, mode, pose)
    checks = select(proofs, mode, pose)
    normal = [r for r in selected if int(r["run"]) < 3]
    burst = [r for r in selected if int(r["run"]) == 3]
    lag = [int(v) for v in values(normal, "pose_lag_steps") if v >= 0]
    if MODES[mode] and not lag:
        raise ValueError(f"No pose readback for {mode}")
    return [mode, pose or "both", len(normal),
            *[percentile(values(normal, "wall_ms"), p) for p in (50, 95, 99)],
            len(burst), percentile(values(burst, "wall_ms")), percentile(values(burst, "launch_ms")),
            percentile(values(burst, "skin_ms")), len(lag), percentile(lag),
            min(values(checks, "warm_ms")), max(values(checks, "warm_ms")), max(values(checks, "first_ms")),
            min(values(checks, "animation_m")), max(values(checks, "phase_delta_m")),
            max(values(checks, "match_mm")), round(min(values(checks, "min_center_y_m")) * 1000, 3),
            min(int(r["moved"]) for r in checks), min(int(r["raised"]) for r in checks),
            max(int(r["active"]) for r in checks)]


if __name__ == "__main__":
    rows, proofs = load(list(map(Path, sys.argv[1:])))
    writer = csv.writer(sys.stdout, lineterminator="\n")
    writer.writerow(HEADER.split(","))
    for pose in (None, 0.18, 0.68):
        for mode in MODES:
            writer.writerow(summary(rows, proofs, mode, pose))
