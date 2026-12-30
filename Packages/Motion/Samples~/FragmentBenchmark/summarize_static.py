"""Validate and pool three non-capture, rotated static fragment runs in -fragmentFirst order."""
import csv
import math
import sys
from collections import defaultdict
from pathlib import Path

MODELS = ("Vessel", "Basalt")
MODES = ("Rigidbody", "PhysicsParticles", "Hybrid")
KEYS = tuple((model, mode) for model in MODELS for mode in MODES)
SAMPLES = tuple((run, frame) for run in range(4) for frame in range(120 if run < 3 else 100))
HEADER = ("model,mode,primary,secondary,gpu,cap_faces,frames,wall_p50_ms,wall_p95_ms,wall_p99_ms,"
          "replays,replay_wall_p95_ms,replay_call_p95_ms,pose_samples,pose_lag_p95_steps,"
          "prewarm_max_ms,first_hit_max_ms,pose_error_max_mm,min_center_mm,moved,raised,reused,"
          "active_after_return,captures,refits").split(",")


def require(condition, source):
    if not condition:
        raise ValueError(f"Missing or invalid evidence: {source}")


def read(path):
    with path.open(encoding="utf-8-sig", newline="") as file:
        return list(csv.DictReader(file))


def topology(row):
    return tuple(int(row[key]) for key in ("primary", "secondary", "cap_faces"))


def check_proof(row, mode, label):
    main, detail, caps = topology(row)
    total = main + detail
    gpu = {"Rigidbody": 0, "PhysicsParticles": total, "Hybrid": detail}[mode]
    steps = 165 if gpu else 0
    require(main > 0 and detail > 0 and caps > 0 and caps % 2 == 0 and int(row["gpu"]) == gpu and
            int(row["steps"]) == steps and int(row["readback_steps"]) == steps and
            all(int(row[key]) == total for key in ("moved", "raised", "reused")) and
            all(int(row[key]) == 0 for key in ("active", "captures", "refits")), label)
    error, warm, first_hit, depth = (float(row[k]) for k in ("pose_error_mm", "warm_ms", "first_hit_ms", "min_center_mm"))
    require(0 <= error <= 0.1 and 0 < warm < math.inf and 0 < first_hit < math.inf and -1 <= depth < math.inf, label)


def check_samples(rows, gpu, label):
    require(tuple((int(row["run"]), int(row["frame"])) for row in rows) == SAMPLES, label)
    fresh = set()
    for row in rows:
        wall, launch = float(row["wall_ms"]), float(row["launch_ms"])
        run, lag = int(row["run"]), int(row["lag_steps"])
        hit = run == 3 or int(row["frame"]) == 0
        require(0 < wall < math.inf and 0 <= launch <= wall and (launch > 0) == hit, label)
        if lag >= 0:
            require(gpu and run < 3 and lag <= int(row["frame"]), label)
            fresh.add(run)
        else:
            require(lag == -1, label)
    require(fresh == ({0, 1, 2} if gpu else set()), label)


def load(paths):
    require(len(paths) == 3, "expected three CSVs ordered by -fragmentFirst 0, 1, 2")
    timings, proofs = defaultdict(list), defaultdict(list)
    devices = set()
    for first, path in enumerate(paths):
        log = path.with_suffix(".log").read_text(encoding="utf-8")
        setup = [line for line in log.splitlines() if line.startswith("[StaticBench] ") and " fixed=" in line]
        suffix = f" fixed=0.02 first={first} shots=False"
        require(len(setup) == 1 and setup[0].endswith(suffix) and log.count("[StaticBench] Done errors=0 ") == 1 and
                log.count("[StaticBench] Switch Vessel/Basalt/Vessel OK") == 1, path)
        devices.add(setup[0][:-len(suffix)])
        batch = read(path)
        checks = read(Path(str(path) + ".proof.csv"))
        require(len(batch) == 6 * len(SAMPLES) and len(checks) == 6 and
                all(int(r["first"]) == first for r in batch + checks), path)
        for i, row in enumerate(checks):
            model = MODELS[i // 3]
            mode = MODES[(first + i // 3 + i) % 3]
            key = model, mode
            label = f"{path} {model} {mode}"
            samples = batch[i * len(SAMPLES):(i + 1) * len(SAMPLES)]
            require(log.count(f"[StaticBench] {model} {mode} verified pieces=") == 1 and
                    all((r["model"], r["mode"]) == key for r in [row, *samples]), label)
            check_proof(row, mode, label)
            check_samples(samples, int(row["gpu"]), label)
            timings[key].extend(samples)
            proofs[key].append(row)
    require(len(devices) == 1, "mixed Unity versions, hardware, graphics APIs or resolutions")
    for model in MODELS:
        require(len({topology(r) for mode in MODES for r in proofs[model, mode]}) == 1, f"mixed geometry for {model}")
    return timings, proofs


def percentile(values, p=95):
    numbers = sorted(values)
    return numbers[math.ceil(p * len(numbers) / 100) - 1] if numbers else ""


def summary(key, rows, tests):
    normal = [float(r["wall_ms"]) for r in rows if int(r["run"]) < 3]
    replay = [r for r in rows if int(r["run"]) == 3]
    lag = [int(r["lag_steps"]) for r in rows if int(r["lag_steps"]) >= 0]
    row = tests[0]
    return [*key, *(row[k] for k in ("primary", "secondary", "gpu", "cap_faces")), len(normal),
            *(percentile(normal, p) for p in (50, 95, 99)), len(replay),
            *(percentile(float(r[k]) for r in replay) for k in ("wall_ms", "launch_ms")),
            len(lag), percentile(lag),
            *(max(float(r[k]) for r in tests) for k in ("warm_ms", "first_hit_ms", "pose_error_mm")),
            min(float(r["min_center_mm"]) for r in tests),
            *(row[k] for k in ("moved", "raised", "reused", "active", "captures", "refits"))]


if __name__ == "__main__":
    frames, evidence = load([Path(p) for p in sys.argv[1:]])
    writer = csv.writer(sys.stdout, lineterminator="\n")
    writer.writerow(HEADER)
    for pair in KEYS:
        writer.writerow(summary(pair, frames[pair], evidence[pair]))
