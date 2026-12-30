"""Compare both cut methods from two sets of rotation runs. See Documentation/FragmentVoronoi.md."""
import csv
import re
import sys
from pathlib import Path

import summarize_skin as skin
import summarize_static as kiln

FIELDS = ("model,method,mode,primary,secondary,gpu,cap_faces,frames,wall_p50_ms,wall_p95_ms,wall_p99_ms,"
          "replays,replay_wall_p95_ms,replay_call_p95_ms,bake_p95_ms,pose_samples,pose_lag_p95_steps,"
          "prewarm_max_ms,first_hit_max_ms,pose_error_max_mm,seam_max_mm,min_center_mm,moved,raised,"
          "active_after_return,cross_group_pairs,alternate_hits,refits,refit_hits").split(",")


def compare(folder, tag):
    profiles = set()
    for method, suffix in (("Parallel", "p"), ("Voronoi", "v")):
        for actor, loader in (("kil", kiln), ("vec", skin)):
            paths = [folder / f"{actor}{suffix}{tag}-{i}.csv" for i in range(3)]
            for path in paths:
                log = path.with_suffix(".log").read_text(encoding="utf-8")
                setup = re.findall(r"^\[(?:Skin|Static)Bench\] (.+?) method=(\w+) ", log, re.MULTILINE)
                if len(setup) != 1 or setup[0][1] != method or " shots=False" not in log:
                    raise ValueError(f"Wrong cut method or screenshot run in {path}")
                profiles.add(setup[0][0])
                marker = "Cut round trips OK" if actor == "kil" else "Cut round trip OK"
                if log.count(marker) != 1 or len(profiles) > 1:
                    raise ValueError(f"Missing switch or mixed devices in {path}")
                if actor == "vec":
                    sweep = re.findall(r"Sweep \w+ \w+ hits=32 error_mm=([\d.]+)", log)
                    if len(sweep) != 6 or max(map(float, sweep)) > .1:
                        raise ValueError(f"Missing or misaligned poses in {path}")
            rows, proof = loader.load(paths)
            if actor == "kil":
                for key in kiln.KEYS:
                    result = dict(zip(kiln.HEADER, kiln.summary(key, rows[key], proof[key]), strict=True))
                    yield dict(result, method=method)
            else:
                for mode in skin.MODES:
                    values = skin.summary(rows, proof, mode, None)
                    header = (*skin.HEADER.split(","), *skin.CUT_HEADER)
                    result = dict(zip(header, values, strict=True))
                    yield dict(result, model="Vector", method=method,
                               gpu=next(r["gpu"] for r in proof if r["mode"] == mode),
                               first_hit_max_ms=result["first_call_max_ms"], pose_error_max_mm=result["match_max_mm"],
                               min_center_mm=result["min_center_y_mm"])


if __name__ == "__main__":
    directory, run_tag = sys.argv[1:]
    results = list(compare(Path(directory), run_tag))
    writer = csv.DictWriter(sys.stdout, FIELDS, extrasaction="ignore", lineterminator="\n")
    writer.writeheader()
    writer.writerows(results)
