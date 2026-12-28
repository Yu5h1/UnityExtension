"""Classify the 5C P2/P3 traces. Solver proposals are not committed particle paths."""
import csv
import math
from collections import defaultdict
from analyse_fragment_contacts import EPS, W, clear_path, contact, crossing, load, local

PHASES = ("predict", "collide", "match", "stabilize", "velocity")


def zone(a, b, u, v):
    """Use both crossing directions, retaining the old angular interpolation."""
    y0, y1 = local(a, u)[1], local(b, v)[1]
    if (y0 < 0) == (y1 < 0):
        return ""
    if y0 < 0:
        return crossing(b, a, v, u)[0]
    return crossing(a, b, u, v)[0]


def stays_on_side(a, b, u, v, depth=0):
    """Bound angular chord error, subdividing possible unsampled double crossings."""
    y0, y1 = local(a, u)[1], local(b, v)[1]
    if (y0 < 0) != (y1 < 0):
        return False
    turn = abs(math.atan2(v[2], v[1]) - math.atan2(u[2], u[1]))
    p, q = (a[0], a[1]-u[0]), (b[0], b[1]-v[0])
    error = (turn*turn*max(math.hypot(*p), math.hypot(*q)) + 2*turn*math.dist(p, q))/8
    if min(abs(y0), abs(y1)) > error:
        return True
    if depth >= 10:
        return False
    mid = tuple((x+y)/2 for x, y in zip(a[:3], b[:3]))
    angle = (math.atan2(v[2], v[1]) + math.atan2(u[2], u[1]))/2
    c, s = math.cos(angle), math.sin(angle)
    pose = ((u[0]+v[0])/2, c, s, -s, c)
    return stays_on_side(a, mid, u, pose, depth+1) and stays_on_side(mid, b, pose, v, depth+1)


def classify(samples, poses, events, identity):
    flags = set()
    minimum = math.inf
    path = samples[::5]
    for step, (a, b, u, v) in enumerate(zip(path, path[1:], poses, poses[1:]), 1):
        pred, hit, match, support, end = samples[5*step-4:5*step+1]
        assert end[:3] == b[:3] == support[:3]
        proposed = zone(a, pred, u, v)
        collided = zone(a, hit, u, v)
        fitted = zone(hit, match, v, v)
        projected = zone(match, support, v, v)
        solved = zone(a, b, u, v)
        x, y, z = local(b, v)
        gap = contact((x, y, z))[0]
        minimum = min(minimum, gap)
        if proposed == "face":
            flags.add("predicted")
            if not any((collided, fitted, projected, solved)) and gap >= -EPS:
                flags.add("blocked")
        if "face" in (collided, fitted, projected):
            flags.add("postFace")
        if fitted == "face":
            flags.add("fitFace")
        if projected == "face":
            flags.add("projectionFace")
        if solved == "face":
            flags.add("through")
        if solved:
            flags.add("changedSide")
        elif not stays_on_side(a, b, u, v):
            flags.add("uncertain")
        if gap < -EPS:
            flags.add("embedded")
        if abs(x) >= W-EPS and abs(gap) <= EPS:
            flags.add("rimTouch")
        if any((proposed, collided, fitted, projected, solved)) or gap < -EPS:
            events.writerow((*identity, step, proposed, collided, fitted, projected, solved, gap))
    if "changedSide" in flags and "through" not in flags:
        if "postFace" not in flags and all(clear_path(*args) for args in zip(path, path[1:], poses, poses[1:])):
            flags.add("bypass")
        else:
            flags.add("uncertain")
    if "through" in flags:
        verdict = "through"
    elif flags & {"postFace", "uncertain", "embedded"}:
        verdict = "unresolved"
    elif "bypass" in flags:
        verdict = "clearBypass"
    elif "blocked" in flags:
        verdict = "intercepted"
    elif "rimTouch" in flags:
        verdict = "rimContact"
    else:
        verdict = "sameSide"
    return verdict, flags, minimum


def compare(root, out, previous, current):
    keys = "motion steps mixed match".split()
    metrics = ("flips total groupsWithFace peakResidualM finalResidualM peakSpeed peakInward "
               "peakOutward maxStrain gpuSamples gpuP95ms submitP95ms bytesPerStep").split()
    labels = ("predicted blocked postFace fitFace projectionFace through changedSide "
              "embedded uncertain bypass rimTouch").split()
    rows = []
    with (out/"events.csv").open("x", newline="") as ef, (out/"routes.csv").open("x", newline="") as rf:
        events, routes = csv.writer(ef), csv.writer(rf)
        identity = ["sweep", *keys, "group", "shape", "member"]
        events.writerow([*identity, "step", "proposed", "afterCollision", "fitted", "projected", "solved", "gap"])
        routes.writerow([*identity, "verdict", "minSolvedGap", *labels])
        for old, new in zip(previous, current, strict=True):
            key = [old[k] for k in keys]
            assert key == [new[k] for k in keys]
            name = "sweep-" + "-".join(map(str, key)) + ".bin"
            for enabled, row, channel in ((False, old, "p2"), (True, new, "p3")):
                groups, data, poses = load(root/"trace"/channel/name, key[1], PHASES)
                start = groups, data[:len(groups)], poses
                if enabled:
                    assert start == initial
                else:
                    initial = start
                by_group, by_particle = defaultdict(set), defaultdict(set)
                for i, info in enumerate(groups):
                    ident = [enabled, *key, *info]
                    verdict, flags, minimum = classify(data[i::len(groups)], poses, events, ident)
                    routes.writerow([*ident, verdict, minimum, *(int(k in flags) for k in labels)])
                    for flag in flags:
                        by_group[flag].add(info[0])
                        by_particle[flag].add(i)
                result = dict(sweep=enabled)
                result.update((k, row[k]) for k in keys + metrics)
                for k in labels:
                    result[k+"Groups"] = len(by_group[k])
                    result[k+"Points"] = len(by_particle[k])
                rows.append(result)
    with (out/"sweep.csv").open("x", newline="") as f:
        writer = csv.DictWriter(f, fieldnames=rows[0], lineterminator="\n")
        writer.writeheader()
        writer.writerows(rows)
