"""Summarize three runs of the same Relay or cut rig in -fragmentFirst order."""
import csv
import math
import sys
from pathlib import Path

MODES = ("Rigidbody", "PhysicsParticles", "Hybrid")
HEADER = ("mode,pose,frames,wall_p50_ms,wall_p95_ms,wall_p99_ms,replays,replay_wall_p95_ms,"
          "replay_call_p95_ms,bake_p95_ms,pose_samples,pose_lag_p95_steps,prewarm_min_ms,"
          "prewarm_max_ms,first_call_max_ms,animation_m,pose_difference_m,match_max_mm,"
          "min_center_y_mm,moved,raised,active_after_return")
CUT_COUNTS = ("primary", "secondary", "vertices", "triangles", "multi_vertices", "source_slots",
              "outer_faces", "split_faces", "cap_faces", "cross_group_pairs")
CUT_HEADER = (*CUT_COUNTS, "multi_motion_min_m", "blend_delta_min_m", "coverage_error_max",
              "overlap_max", "uv_error_max", "seam_max_mm", "alternate_match_max_mm", "alternate_hits",
              "refits", "refit_hits", "alternate_call_mean_ms", "refit_call_mean_ms", "readback_max_m")


def read(path):
    with path.open(encoding="utf-8-sig", newline="") as stream:
        return list(csv.DictReader(stream))


def cut_profile(row):
    counts = tuple(int(row[k]) for k in CUT_COUNTS)
    major, minor, vertices, faces, multi, slots, outer, split, caps, pairs = counts
    if not (major > 0 and minor > 0 and (vertices, faces, multi) == (2858, 5024, 1856) and
            slots > 0 and 0 < split <= faces and outer >= faces + split and
            caps % 2 == 0 and 0 < pairs <= caps // 2):
        raise ValueError(f"Invalid cut topology {counts}")
    gpu, hits, refits, changed = (int(row[k]) for k in ("gpu", "alternate_hits", "refits", "refit_hits"))
    delta = float(row["readback_m"])
    if not (float(row["multi_motion_m"]) > .01 and float(row["blend_delta_m"]) > .001 and
            0 <= float(row["coverage_error"]) <= 1e-5 and 0 <= float(row["overlap"]) <= 1e-5 and
            0 <= float(row["uv_error"]) <= .0001 and 0 <= float(row["seam_mm"]) <= .1 and
            0 <= float(row["alternate_match_mm"]) <= .1 and hits == 12 and
            0 <= changed <= hits and changed <= refits <= changed * gpu and
            (row["mode"] != "PhysicsParticles" or changed > 0) and
            (.001 < delta <= .25 if gpu else delta == 0) and
            0 <= float(row["refit_call_sum_ms"]) <= float(row["alternate_call_sum_ms"])):
        raise ValueError(f"Invalid deformation, seams or alternating poses for {row['mode']} {row['phase']}")
    return counts


def load(paths):
    if len(paths) != 3:
        raise ValueError("Supply the three CSV files in starting-mode order (0, 1, 2).")
    timings, proofs = [], []
    setups = set()
    expected = {(mode, pose) for mode in MODES for pose in (0.18, 0.68)}
    frames = {(run, frame) for run in range(4) for frame in range(100 if run == 3 else 120)}
    for i, path in enumerate(paths):
        log = path.with_suffix(".log").read_text(encoding="utf-8")
        setup = [line for line in log.splitlines() if line.startswith("[SkinBench] ") and " fixed=" in line]
        if len(setup) != 1 or " shots=True" in setup[0]:
            raise ValueError(f"Missing hardware details or screenshot run for {path}")
        setups.add(setup[0].rsplit(" first=", 1)[0])
        if "[SkinBench] Done errors=0" not in log or log.count("[SkinBench] Strike ") != 4:
            raise ValueError(f"Incomplete player log for {path}")
        batch = read(path)
        proof = read(Path(str(path) + ".proof.csv"))
        if len(proof) != 6 or {(r["mode"], float(r["phase"])) for r in proof} != expected:
            raise ValueError(f"Missing pose or mode in {path}")
        if "multi_vertices" in proof[0]:
            for mode in MODES:
                for clip in ("Run", "Strike"):
                    if log.count(f"[SkinBench] Sweep {clip} {mode} hits=32 ") != 1:
                        raise ValueError(f"Missing {clip} sweep for {mode} in {path}")
        if len(batch) != 2760 or any(int(r["first_mode"]) != i for r in batch + proof):
            raise ValueError(f"Incomplete run or wrong starting mode in {path}")
        for r in proof:
            mode = r["mode"]
            group = select(batch, mode, float(r["phase"]))
            if {(int(s["run"]), int(s["frame"])) for s in group} != frames:
                raise ValueError(f"Missing frames for {mode} in {path}")
            if "multi_vertices" in r:
                counts = cut_profile(r)
                major, minor = counts[:2]
            else:
                major, minor = 15, 32
                counts = (major, minor, 2192, 4020)
            total = major + minor
            gpu = {"Rigidbody": 0, "PhysicsParticles": total, "Hybrid": minor}[mode]
            if not (tuple(int(r[k]) for k in CUT_COUNTS[:4]) == counts[:4] and
                    int(r["gpu"]) == gpu and int(r["raised"]) == int(r["moved"]) == total and
                    int(r["active"]) == 0 and float(r["min_center_y_m"]) >= -0.001 and
                    float(r["animation_m"]) > 0.01 and 0 <= float(r["match_mm"]) <= 0.1):
                raise ValueError(f"Invalid character or motion in {path}: {mode}")
        timings.extend(batch)
        proofs.extend(proof)
    if len(setups) != 1:
        raise ValueError("Cannot mix hardware, versions, resolutions or cutting methods")
    if len({tuple(r.get(k) for k in CUT_COUNTS) for r in proofs}) != 1:
        raise ValueError("Cannot mix different characters, group layouts or cut topology")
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
    if mode != "Rigidbody" and not lag:
        raise ValueError(f"No pose readback for {mode}")
    result = [mode, pose or "both", len(normal),
            *[percentile(values(normal, "wall_ms"), p) for p in (50, 95, 99)],
            len(burst), percentile(values(burst, "wall_ms")), percentile(values(burst, "launch_ms")),
            percentile(values(burst, "skin_ms")), len(lag), percentile(lag),
            min(values(checks, "warm_ms")), max(values(checks, "warm_ms")), max(values(checks, "first_ms")),
            min(values(checks, "animation_m")), max(values(checks, "phase_delta_m")),
            max(values(checks, "match_mm")), round(min(values(checks, "min_center_y_m")) * 1000, 3),
            min(int(r["moved"]) for r in checks), min(int(r["raised"]) for r in checks),
            max(int(r["active"]) for r in checks)]
    if "multi_vertices" in checks[0]:
        hits, refits, changed = (sum(int(r[k]) for r in checks)
                                 for k in ("alternate_hits", "refits", "refit_hits"))
        result.extend([*(checks[0][k] for k in CUT_COUNTS),
                       min(values(checks, "multi_motion_m")), min(values(checks, "blend_delta_m")),
                       *(max(values(checks, k)) for k in
                         ("coverage_error", "overlap", "uv_error", "seam_mm", "alternate_match_mm")),
                       hits, refits, changed, round(sum(values(checks, "alternate_call_sum_ms")) / hits, 6),
                       round(sum(values(checks, "refit_call_sum_ms")) / changed, 6) if changed else "",
                       max(values(checks, "readback_m"))])
    return result


if __name__ == "__main__":
    rows, proofs = load(list(map(Path, sys.argv[1:])))
    writer = csv.writer(sys.stdout, lineterminator="\n")
    writer.writerow((*HEADER.split(","), *(CUT_HEADER if "multi_vertices" in proofs[0] else ())))
    for pose in (None, 0.18, 0.68):
        for mode in MODES:
            writer.writerow(summary(rows, proofs, mode, pose))
