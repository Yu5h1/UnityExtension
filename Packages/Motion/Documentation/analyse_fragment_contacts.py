"""Decode the fixed 5C sweep fixture (Python 3.10+). See FragmentMixedContacts.md."""
import csv
import math
import struct
import sys
import xml.etree.ElementTree as ET
from collections import Counter
from pathlib import Path

R = 1 / 64
H = .040
W = 2.
EPS = .00001
DT = .020
ANGLE = math.radians(12)
PHASES = ("predict", "collide", "match", "velocity")


def load(path, steps, phases=PHASES):
    groups = []
    with path.open("rb") as f:
        assert f.read(4) == (b"2PC5" if "stabilize" in phases else b"0PC5")
        poses = [(0., 1., 0., 0., 1.)] + list(struct.iter_unpack("<5f", f.read(20*steps)))
        count, = struct.unpack("<i", f.read(4))
        for i in range(count):
            name = f.read(f.read(1)[0]).decode("ascii")
            size, = struct.unpack("<i", f.read(4))
            groups.extend((i, name, j) for j in range(size))
        data = list(struct.iter_unpack("<9f", f.read()))
    assert len(data) == len(groups) * (1 + steps * len(phases))
    return groups, data, poses


def local(p, box):
    y, rx, ry, ux, uy = box
    return (rx*p[0]+ry*(p[1]-y), ux*p[0]+uy*(p[1]-y), p[2])


def contact(q):
    delta = [q[i] - min(h, max(-h, q[i])) for i, h in enumerate((W, H, 4.5))]
    distance = math.hypot(*delta)
    if distance > 1e-7:
        return distance - R, [d / distance for d in delta]
    gaps = [h - abs(q[i]) for i, h in enumerate((W, H, 4.5))]
    axis = gaps.index(min(gaps))
    normal = [0., 0., 0.]
    normal[axis] = 1. if q[axis] >= 0. else -1.
    return -gaps[axis] - R, normal


def crossing(a, b, old_box, box):
    """Interpolate the centre in world space and the plate angle in time; corrections use a fixed plate."""
    start = math.atan2(old_box[2], old_box[1])
    turn = math.atan2(box[2], box[1]) - start
    lo, hi = 0., 1.
    for _ in range(32):
        u = (lo + hi) * .5
        point = [x + u*(y-x) for x, y in zip(a[:3], b[:3])]
        angle = start + u*turn
        c, s = math.cos(angle), math.sin(angle)
        q = local(point, (old_box[0]+u*(box[0]-old_box[0]), c, s, -s, c))
        if q[1] >= 0.:
            lo = u
        else:
            hi = u
    margin = min(W-abs(q[0]), 4.5-abs(q[2]))
    zone = ("face" if margin > EPS else "outside" if margin < -R-EPS
            else "rim" if -R+EPS < margin < -EPS else "boundary")
    return zone, margin, u


def clear_path(a, b, pose_a, pose_b, depth=0):
    """Conservative clearance for a reconstructed interval. Failure leaves clearance unproven."""
    start = math.atan2(pose_a[2], pose_a[1])
    turn = math.atan2(pose_b[2], pose_b[1]) - start
    x = (a[0], a[1]-pose_a[0], a[2])
    y = (b[0], b[1]-pose_b[0], b[2])
    error = (turn*turn*max(math.hypot(*x), math.hypot(*y)) + 2*abs(turn)*math.dist(x, y))/8
    p, q = local(a, pose_a), local(b, pose_b)
    for v, w in ((p, q), (q, p)):
        gap, n = contact(v)
        if gap < -EPS:
            return False
        other = sum(k*t - abs(k)*ext for k,t,ext in zip(n, w, (W,H,4.5))) - R
        if min(gap, other) - error >= -EPS:
            return True
    if depth >= 10:
        return False
    mid = tuple((aa+bb)/2 for aa,bb in zip(a[:3],b[:3]))
    c, s = math.cos(start+turn/2), math.sin(start+turn/2)
    pose = ((pose_a[0]+pose_b[0])/2, c, s, -s, c)
    return (clear_path(a, mid, pose_a, pose, depth+1) and
            clear_path(mid, b, pose, pose_b, depth+1))


def evaluate(key, groups, data, poses, stages, members, phases=PHASES):
    motion, steps, mixed, match = key
    lift = .08 if motion else 0.
    h = DT/steps
    counts = Counter()
    flips = set()
    group_set = set()
    face_groups = set()
    crossed_at_start = set()
    for slot, (group, name, member) in enumerate(groups):
        samples = data[slot::len(groups)]
        a = samples[0]
        old_box = poses[0]
        old = local(a, old_box)
        first = None
        inward = None
        loss = None
        hit = False
        min_gap = float("inf")
        switches = 0
        zones = set()
        assert math.hypot(*a[6:9]) < .001
        for frame, b in enumerate(samples[1:]):
            step = frame // len(phases) + 1
            phase = phases[frame % len(phases)]
            box = poses[step]
            q = local(b, box)
            gap, normal = contact(q)
            min_gap = min(min_gap, gap)
            c, s = box[4], -box[3]
            vy = c*b[7] - s*b[6]
            effective = (c*(b[1]-b[4]) - s*(b[0]-b[3])) / h
            plate_v = (lift*c + ANGLE*q[0])/DT
            transition, margin, fraction = '', '', ''
            if old[1] >= 0. > q[1]:
                transition, margin, fraction = crossing(a, b, old_box, box)
                switches += 1
                zones.add(transition)
                if first is None:
                    first = (step, phase, transition, margin, fraction, old[1], q[1])
            if phase == "predict":
                hit = gap < -EPS
            if phase == "collide":
                after_contact = effective
                separated = gap >= -EPS
            if phase == "match":
                if hit and separated and gap < -EPS and loss is None:
                    loss = step
                if hit and after_contact >= -.001 and effective < -.001 and inward is None:
                    inward = step
            stages.writerow((*key, group, name, member, step, phase, *b, *q, gap, *normal,
                             vy, effective, plate_v, effective-plate_v, transition, margin, fraction, *box))
            a, old, old_box = b, q, box
        inside = abs(q[0]) <= W and abs(q[2]) <= 4.5
        flipped = inside and q[1] < 0.
        route = next((z for z in ("face","rim","boundary","outside") if z in zones), "")
        clear = False
        if route == "outside" and min_gap >= -EPS:
            seq = [poses[0]] + [box for box in poses[1:] for _ in phases]
            clear = all(clear_path(*args) for args in zip(samples, samples[1:], seq, seq[1:]))
        if route == "face":
            face_groups.add(group)
        if route:
            counts["any_" + route] += 1
        if flipped:
            counts["path_" + route] += 1
            counts["clearEnd"] += clear
            assert first
            flips.add(group)
            group_set.add((name, group))
            counts["endBehind"] += 1
            counts["end_" + first[2]] += 1
        if first:
            if first[:2] == (1, "predict"):
                crossed_at_start.add(group)
            counts[first[2]] += 1
            counts[first[1]] += 1
        counts["multiple"] += switches > 1
        counts["outsideBehind"] += not inside and q[1] < 0.
        counts["loss"] += loss is not None
        counts["inward"] += inward is not None
        counts["inwardAtFirstMatch"] += inward == 1 and loss == 1
        members.writerow((*key, group, name, member, *samples[0][:3], *q, flipped, switches,
                          *(first or ("",)*7), loss or "", inward or "", min_gap, route, clear))
    rows = dict(zip(("motion","steps","mixed","match"), key))
    rows.update(flips=len(flips), total=len(set(i for i, _, _ in groups)))
    rows["groupsWithFace"] = len(face_groups)
    rows["flippedWithFace"] = len(flips & face_groups)
    for name in ("Sphere", "Block", "Strip", "Flake", "Irregular"):
        rows[name] = sum(s == name for s, _ in group_set)
    for field in ("endBehind","outsideBehind","face","rim","outside","boundary",
                  "end_face","end_rim","end_outside","end_boundary","predict","collide",
                  "matchStage","velocity","multiple","loss","inward","inwardAtFirstMatch","any_face","any_rim","any_outside","any_boundary",
                  "path_face","path_rim","path_outside","path_boundary","clearEnd"):
        rows[field] = counts["match" if field == "matchStage" else field]
    rows["firstPredictGroups"] = len(crossed_at_start)
    rows["firstPredictFlips"] = len(flips & crossed_at_start)
    return rows


def quality(groups, data, poses, phases):
    """Post-matching quality over every substep, retaining the final-state measures separately."""
    width = len(groups)
    pairs = [(i, j, math.dist(data[i][:3], data[j][:3])) for i, a in enumerate(groups)
             for j in range(i) if groups[j][0] == a[0]]
    peak = inward = outgoing = penetration = strain = max_gap = impulse = 0.
    for step, box in enumerate(poses[1:], 1):
        offset = step * len(phases) * width
        state = data[offset:offset+width]
        nearest = {}
        end_depth = 0.
        for i, p in enumerate(state):
            gap, _ = contact(local(p, box))
            group = groups[i][0]
            nearest[group] = min(nearest.get(group, math.inf), gap)
            end_depth = max(end_depth, -gap)
            peak = max(peak, math.hypot(*p[6:9]))
            vn = box[3]*p[6] + box[4]*p[7]
            inward = max(inward, -vn)
            outgoing = max(outgoing, vn)
            if "stabilize" in phases:
                matched = data[offset-2*width+i]
                impulse = max(impulse, math.dist(matched[:3], p[:3]))
        max_gap = max(max_gap, max(nearest.values()))
        penetration = max(penetration, end_depth)
        for i, j, rest in pairs:
            strain = max(strain, abs(math.dist(state[i][:3], state[j][:3])/rest - 1))
    return dict(peakSpeed=peak, peakInward=inward, peakOutward=outgoing,
                peakResidualM=penetration, finalResidualM=end_depth, maxGroupGapM=max_gap,
                maxStrain=strain, maxShiftM=impulse)


def main(root, out, p2=False, sweep=False):
    phases = ("predict", "collide", "match", "stabilize", "velocity") if p2 else PHASES
    tag = "P3" if sweep else "P2" if p2 else "Contact"
    folder = root/"trace"/tag.lower() if p2 else root/"trace"
    out.mkdir(exist_ok=False)
    xml = ET.parse(root / "EditMode.xml").findall(".//test-case")
    assert xml and all(t.get("result") == "Passed" for t in xml)
    lines = "\n".join(t.findtext("output","") for t in xml).splitlines()
    costs = {}
    flips = {}
    for line in lines:
        if not line.startswith((tag+"Trace ", tag+"Cost ")):
            continue
        fields = dict(word.split("=") for word in line.split()[1:])
        k = int(fields["motion"]), int(fields["steps"])
        if line.startswith(tag+"Cost "):
            costs[k] = fields
        else:
            flips[(*k, fields["mixed"]=="True", fields["match"]=="True")] = int(fields["flipped"].split("/")[0])
    assert len(flips)==36 and len(costs)==9
    summaries = []
    base = "motion steps mixed match group shape member "
    starts = {}
    with (out/"stages.csv").open("x", newline="") as sf, (out/"members.csv").open("x", newline="") as mf:
        stages, members = csv.writer(sf), csv.writer(mf)
        stages.writerow((base+"step phase x y z px py pz vx vy vz lx ly lz gap nx ny nz storedVn effectiveVn plateVn relativeVn crossing margin fraction plateY rx ry ux uy").split())
        members.writerow((base+"x0 y0 z0 lx ly lz flipped crossings firstStep firstStage zone margin fraction beforeY afterY loss inward minimumGap route clear").split())
        for key in sorted(flips):
            motion, steps, mixed, match = key
            path = folder/("sweep-"+"-".join(map(str,key))+".bin")
            groups, data, poses = load(path, steps, phases)
            assert len(groups) == (192 if mixed else 13)
            assert abs(poses[-1][0] - (.08 if motion else 0.)) < EPS
            assert abs(math.atan2(poses[-1][2], poses[-1][1]) - ANGLE) < EPS
            origin = [p[:3] for p in data[:len(groups)]]
            ref = starts.setdefault((motion,mixed), origin)
            assert len(ref) == len(origin) and max(map(math.dist, origin, ref)) < EPS
            row = evaluate(key, groups, data, poses, stages, members, phases)
            assert row["flips"] == flips[key]
            cost = costs[motion,steps] if mixed and match else {}
            if cost:
                assert int(cost["flipped"]) == row["flips"]
            for name in ("gpuSamples", "gpuP95ms", "submitP95ms", "bytesPerStep"):
                row[name] = cost.get(name,"")
            if p2:
                row["stabilizeStage"] = row["face"] + row["outside"] + row["rim"] + row["boundary"] - sum(
                    row[k] for k in ("predict", "collide", "matchStage", "velocity"))
                original_groups, original, prior_poses = load(root/"trace"/path.name, steps)
                assert groups == original_groups and prior_poses == poses
                assert original[:len(groups)] == data[:len(groups)]
                if not match and not sweep:
                    without_extra = [p for i,p in enumerate(data)
                                     if i < len(groups) or (i//len(groups)-1) % 5 != 3]
                    assert without_extra == original
            row.update(quality(groups, data, poses, phases))
            summaries.append(row)
    with (out/"summary.csv").open("x",newline="") as f:
        writer = csv.DictWriter(f, fieldnames=summaries[0], lineterminator="\n")
        writer.writeheader()
        writer.writerows(summaries)
    return summaries


if __name__ == "__main__":
    source, output = Path(sys.argv[1]), Path(sys.argv[2])
    before = main(source, output)
    if (source/"trace"/"p2").is_dir():
        after = main(source, output/"p2", True)
        with (output/"paired.csv").open("x", newline="") as f:
            fields = ("motion steps mixed match flips total groupsWithFace flippedWithFace "
                      "firstPredictGroups firstPredictFlips Block Strip Flake Irregular peakSpeed "
                      "peakInward peakOutward peakResidualM finalResidualM maxGroupGapM maxStrain "
                      "maxShiftM gpuSamples gpuP95ms submitP95ms bytesPerStep").split()
            writer = csv.writer(f, lineterminator="\n")
            writer.writerow(["stabilize", *fields])
            for a, b in zip(before, after, strict=True):
                assert all(a[k] == b[k] for k in fields[:4])
                for enabled, row in ((False, a), (True, b)):
                    writer.writerow([enabled, *(row[k] for k in fields)])
        if (source/"trace"/"p3").is_dir():
            from analyse_plate_sweep import compare
            swept = main(source, output/"p3", True, True)
            compare(source, output, after, swept)
