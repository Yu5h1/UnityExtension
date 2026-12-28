"""Reproduce the crate Player summaries using only the Python standard library."""
import csv
import itertools
import math
import re
import sys
from collections import defaultdict
from pathlib import Path

MODES = ("Rigidbody", "PhysicsParticles", "Hybrid")
LOADS = (0, 32, 128, 512)
CONTACTS = ("Legacy", "P2", "P3")


def require(ok, description):
    if not ok:
        raise ValueError(description)


def rank(values, percent=95):
    values = sorted(values)
    return round(values[math.ceil(len(values) * percent / 100) - 1], 6) if values else ""


def save(path, rows):
    with path.open("x", encoding="utf-8", newline="") as out:
        writer = csv.DictWriter(out, rows[0], lineterminator="\n")
        writer.writeheader()
        writer.writerows(rows)


def timing(folder):
    """One row per solver profile, mode and load. Each launch rotates which mode leads."""
    reports, timings = {}, defaultdict(list)
    expected = {(r, f) for r in range(4) for f in range(100 if r == 3 else 200)}
    for profile, order in itertools.product(CONTACTS, range(3)):
        name = f"{profile}{order}"
        path = folder / f"{name}.csv"
        text = path.with_suffix(".log").read_text(encoding="utf-8-sig", errors="replace")
        require("[CrateBench] Done errors=0" in text, name)
        for mode, fields in re.findall(r"\[CrateBench\] (\w+) (chips=.*)", text):
            data = dict(re.findall(r"(\w+)=(\S+)", fields))
            chips = int(data["chips"])
            key = profile, mode, chips, order
            gpu = 0 if mode == "Rigidbody" else chips + (14 if mode == "PhysicsParticles" else 0)
            require(key not in reports and data["contacts"] == profile and int(data["first"]) == order, key)
            require(int(data["reserved"]) == gpu and int(data["active"]) == 0 and int(data["rendered"]) >= 700, key)
            require(abs(int(data["steps"]) - (700 if gpu else 0)) <= 1, key)
            require(int(data["raisedBoards"]) == 14 and int(data["raisedChips"]) == chips, key)
            reports[key] = data
        ids = defaultdict(set)
        with path.open(encoding="utf-8-sig", newline="") as stream:
            for row in csv.DictReader(stream):
                key = profile, row["mode"], int(row["chips"]), order
                tag = int(row["run"]), int(row["frame"])
                require(key in reports and tag not in ids[key] and row["contacts"] == profile
                        and int(row["first_mode"]) == order, (name, key, tag))
                ids[key].add(tag)
                t = float(row["wall_ms"])
                require(t > 0 and math.isfinite(t), key)
                timings[key].append((tag[0], t, int(row["pose_lag_steps"])))
        require(all(mode in MODES and chips in LOADS for _, mode, chips, _ in ids), name)
        require(len(ids) == 12 and all(tags == expected for tags in ids.values()), name)
    require(len(reports) == 108, "Incomplete launches")
    rows = []
    for profile, mode, count in itertools.product(CONTACTS, MODES, LOADS):
        keys = [(profile, mode, count, order) for order in range(3)]
        runs = [reports[k] for k in keys]
        frames = [[t for r, t, _ in timings[k] if r != 3] for k in keys]
        live = sum(frames, [])
        replay = [t for k in keys for r, t, _ in timings[k] if r == 3]
        lag = [l for k in keys for r, _, l in timings[k] if r != 3 and l >= 0]
        rows.append(dict(contacts=profile, mode=mode, chips=count, frames=len(live),
                         wall_p50_ms=rank(live, 50), wall_p95_ms=rank(live), wall_p99_ms=rank(live, 99),
                         low_launch_p95_ms=min(map(rank, frames)), high_launch_p95_ms=max(map(rank, frames)),
                         replays=len(replay), replay_p95_ms=rank(replay), replay_p99_ms=rank(replay, 99),
                         pose_lag_p95_steps=rank(lag), pose_samples=len(lag), reserved=int(runs[0]["reserved"]),
                         min_boards_raised=min(int(r["raisedBoards"]) for r in runs),
                         min_chips_raised=min(int(r["raisedChips"]) for r in runs),
                         **{f"{k}_mm": round(1000 * min(float(r[k]) for r in runs), 4)
                            if count or "Chip" not in k else "" for k in ("minBoard", "minChip", "lastBoard", "lastChip")}))
    return rows


def get_rows(path, label):
    text = path.with_suffix(".log").read_text(encoding="utf-8-sig", errors="replace")
    require(f"[{label}] Done errors=0" in text, path)
    with path.open(encoding="utf-8-sig", newline="") as stream:
        yield from csv.DictReader(stream)


def pieces(chips):
    return {(kind, i) for kind, n in (("board", 14), ("chip", chips)) for i in range(n)}


def resting(folder):
    rows = []
    for contacts in (*CONTACTS, "Raw", "Settle"):
        path = folder / f"rest{contacts}0.csv"
        seen = set()
        values = defaultdict(list)
        for row in get_rows(path, "CrateBench"):
            key = row["mode"], int(row["chips"]), row["kind"]
            tag = (*key, int(row["piece"]))
            travel, turn = float(row["travel_mm"]), float(row["turn_degrees"])
            require(tag not in seen and row["contacts"] == contacts and
                    min(travel, turn) >= 0 and math.isfinite(travel + turn + float(row["end_y_m"])), tag)
            seen.add(tag)
            values[key].append((travel, turn, row))
        require(seen == {(mode, c, k, i) for mode in MODES for c in LOADS for k, i in pieces(c)}, path)
        for (mode, chips, kind), samples in sorted(values.items()):
            travel, turn, data = zip(*samples)
            require(all(r["first_down_region"] in {"none", "inside", "edge", "outside"} and
                        (r["first_down_region"] == "none") == (int(r["first_down_step"]) == -1) and
                        math.isfinite(float(r["end_x_m"]) + float(r["end_z_m"])) for r in data), path)
            rows.append(dict(contacts=contacts, mode=mode, chips=chips, kind=kind, pieces=len(samples),
                             over_1mm=sum(d > 1 for d in travel), travel_p50_mm=rank(travel, 50),
                             travel_p95_mm=rank(travel), travel_max_mm=max(travel),
                             turn_p95_deg=rank(turn), turn_max_deg=max(turn),
                             exited=sum(int(r["first_exit_step"]) > 0 for r in data),
                             returned=sum(int(r["first_return_step"]) > 0 for r in data),
                             below_inside=sum(int(r["first_below_inside_step"]) > 0 for r in data),
                             **{f"down_{s}": sum(r["first_down_region"] == s for r in data)
                                for s in ("inside", "edge", "outside")}))
    return rows


def impact(path, event):
    """Counts refer to probe centres, not independent boxes or solver substeps."""
    log = path.with_suffix(".log").read_text(encoding="utf-8-sig", errors="replace")
    require(f"impactStep=3 dive={event == 'dive'} " in log, path)
    modes = {("Rigidbody", "Native")} | set(itertools.product(MODES[1:], ("B_P2", "B_P2_P3")))
    seen, groups = set(), defaultdict(list)
    for row in get_rows(path, "CrateStability"):
        mode, policy, kind = row["mode"], row["policy"], row["kind"]
        run, step, piece = (int(row[k]) for k in ("run", "step", "piece"))
        tag = mode, policy, run, step, kind, piece
        particle = mode == MODES[1] or (mode == MODES[2] and kind == "chip")
        require(tag not in seen and row["backend"] == ("Motion" if particle else "PhysX") and
                row["solver_step"] == row["readback_step"], tag)
        require(abs(float(row["plate_y_m"]) - (1.08 if event == "lift" and step >= 3 else -0.04)) < 1e-5, tag)
        if step == 3:
            mask = int(row["target_mask"])
            require(0 <= mask < 16 and row["target_mask"] == row["repeat_mask"] == row["reference_mask"]
                    and int(row["target_probes"]) == bin(mask).count("1"), tag)
        seen.add(tag)
        groups[mode, policy, run, kind].append(row)
    require(seen == {(m, p, r, s, k, i) for m, p in modes for r in range(3)
                     for s in range(1, 12) for k, i in pieces(32)}, path)
    rows = []
    for (mode, policy, run, kind), group in sorted(groups.items()):
        def total(key, step=None):
            return sum(int(r[key]) for r in group if step is None or int(r["step"]) == step)

        def peak(key):
            return max(float(r[key]) for r in group)

        rows.append(dict(event=event, mode=mode, policy=policy, run=run, kind=kind, backend=group[0]["backend"],
                         candidates=total("target_probes", 3), impact_inside=total("inside_cross", 3),
                         impact_free=total("free_cross", 3), impact_uncertain=total("uncertain_cross", 3),
                         all_inside=total("inside_cross"), all_free=total("free_cross"),
                         all_uncertain=total("uncertain_cross"), end_back_inside=total("back_inside", 11),
                         end_back_outside=total("back_outside", 11),
                         **{k: peak(k) for k in ("penetration_mm", "probe_speed_mps", "launch_delta_mm",
                                                 "launch_delta_deg", "repeat_delta_mm", "repeat_delta_deg",
                                                 "policy_delta_mm", "policy_delta_deg")}))
    return rows


if __name__ == "__main__":
    if len(sys.argv) != 5:
        sys.exit("Usage: summarize_crate.py <timing-and-rest-folder> <lift.csv> <dive.csv> <new-output-folder>")
    root, lift, dive, dest = map(Path, sys.argv[1:])
    tables = {"Timings": timing(root), "Rest": resting(root),
              "Impacts": impact(lift, "lift") + impact(dive, "dive")}
    dest.mkdir()
    for name, table in tables.items():
        save(dest / f"FragmentCrate{name}.csv", table)
