"""Validate and summarize Kiln and Vector screen-space hits across the three starting modes."""
import csv
import math
from pathlib import Path
import re
import statistics
import sys

MODES = ("Rigidbody", "PhysicsParticles", "Hybrid")
CASES = (("Vessel", "Rest"), ("Basalt", "Rest"), ("Vector", "Run"), ("Vector", "Strike"))
HEADER = ("model,pose,mode,hits,frames,replays,min_count,max_count,near_mean_m3,middle_mean_m3,far_mean_m3,"
          "near_smaller,ascending,max_offset_m,pose_max_mm,cold_median_ms,median_frame95_ms,median_replay95_ms,"
          "median_call95_ms,peak_sampled_private_mib,peak_sampled_managed_mib,max_impact_slots,max_lag_steps,remaining")


def check(ok, where):
    if not ok:
        raise ValueError(where)


def read(folder, tag):
    devices, geometry, batches = set(), {}, []
    for demo in ("kiln", "vector"):
        for first in range(3):
            path = folder / f"{demo}{tag}-{first}"
            log = path.with_suffix(".log").read_text(encoding="utf-8")
            matches = re.findall(r"^\[Impact\] (.+?) first=(\d) shots=False", log, re.MULTILINE)
            check(len(matches) == 1 and int(matches[0][1]) == first and
                  log.count("[Impact] Done errors=0") == 1 and log.count("five hits OK") == 6, path)
            devices.add(matches[0][0])
            live = re.findall(r"^\[Impact\] Live (\w+) (\w+) error_mm=([\d.,]+)", log, re.MULTILINE)
            expected = {(pose, mode) for pose in ("Run", "Strike") for mode in MODES} if demo == "vector" else set()
            check(len(live) == len(expected) and {(clip, mode) for clip, mode, _ in live} == expected and
                  all(0 <= float(error.replace(",", ".")) <= .1 for _, _, error in live), f"Live pose: {path}")
            with path.with_suffix(".csv").open(encoding="utf-8-sig", newline="") as stream:
                rows = list(csv.DictReader(stream))
            check(len(rows) == 30, path)
            for i, r in enumerate(rows):
                model, pose = CASES[(0 if demo == "kiln" else 2) + i // 15]
                mode = MODES[(first + i // 5 + i // 15) % 3]
                index = (first + i) % 5
                where = f"{path} {model} {pose} {mode} {index}"
                check((r["model"], r["pose"], r["mode"], int(r["index"]), int(r["first"])) ==
                      (model, pose, mode, index, first), where)
                count, detail = int(r["count"]), int(r["detail"])
                gpu = {"Rigidbody": 0, "PhysicsParticles": count, "Hybrid": detail}[mode]
                check(0 < detail < count and int(r["active"]) == 0 and int(r["gpu"]) == gpu and
                      int(r["reserved"]) - int(r["baseline"]) == gpu and int(r["frames"]) == 100 and
                      int(r["replays"]) == 40 and ((int(r["max_lag"]) >= 0) == (gpu > 0)), where)
                check(0 <= float(r["pose_mm"]) <= .1 and 0 <= float(r["offset"]) < math.inf and
                      all(0 < float(r[k]) < math.inf for k in ("near", "middle", "far", "cold_ms", "frame95_ms",
                          "replay95_ms", "call95_ms", "private_before", "private_live", "private_after", "managed_after")), where)
                key = model, pose, index
                check(float(r["near"]) < float(r["middle"]) < float(r["far"]), f"Density gradient: {where}")
                pattern = tuple(r[k] for k in ("label", "count", "detail", "near", "middle", "far"))
                check(geometry.setdefault(key, pattern) == pattern, f"Geometry changed: {where}")
            batches.extend(rows)
    check(len(devices) == 1 and len(geometry) == 20, "Mixed devices or missing cases")
    return batches


def summarize(rows, model, pose, mode):
    group = [r for r in rows if (r["model"], r["pose"], r["mode"]) == (model, pose, mode)]
    check(len(group) == 15, (model, pose, mode))

    def values(k):
        return [float(r[k]) for r in group]

    counts = list(map(int, values("count")))
    near, mid, far = (values(k) for k in ("near", "middle", "far"))
    return [model, pose, mode, len(group), int(sum(values("frames"))), int(sum(values("replays"))),
            min(counts), max(counts), *(round(statistics.mean(col), 9) for col in (near, mid, far)),
            sum(n < f for n, f in zip(near, far)), sum(n < m < f for n, m, f in zip(near, mid, far)),
            max(values("offset")), max(values("pose_mm")),
            *(statistics.median(values(k)) for k in ("cold_ms", "frame95_ms", "replay95_ms", "call95_ms")),
            round(max(max(values(k)) for k in ("private_before", "private_live", "private_after")) / 1048576, 3),
            round(max(values("managed_after")) / 1048576, 3), int(max(values("gpu"))), int(max(values("max_lag"))),
            int(max(values("active")))]


if __name__ == "__main__":
    data = read(Path(sys.argv[1]), sys.argv[2])
    output = csv.writer(sys.stdout, lineterminator="\n")
    output.writerow(HEADER.split(","))
    for case in CASES:
        for motion in MODES:
            output.writerow(summarize(data, *case, motion))
