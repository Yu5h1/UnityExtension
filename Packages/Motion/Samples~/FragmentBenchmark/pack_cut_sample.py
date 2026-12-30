"""Pack the local AnimationEditor face-character rig and the two Relay clips.
Usage: python -B pack_cut_sample.py <AnimationEditor/samples> <new.bytes>
The face model's mesh bind matrices differ from its skeleton rest transforms.
"""
import argparse
from pathlib import Path
import struct
from pack_skin_sample import Fixture, clips


def pack(out, samples):
    model = Fixture(samples / "face-character.glb")
    skin, = model.doc["skins"]
    rig = skin["joints"]
    nodes = model.nodes
    parents = {i: k for k, n in enumerate(nodes) for i in n.get("children", []) if k in rig}
    if any({"matrix", "scale", "rotation"} & n.keys() for n in nodes):
        raise ValueError("Expected translation-only rest transforms")

    def write(fmt, *args):
        out.write(struct.pack("<" + fmt, *args))

    out.write(b"CUT1")
    write("i", len(rig))
    for i, (joint, bind) in enumerate(zip(rig, model.values(skin["inverseBindMatrices"]), strict=True)):
        name = nodes[joint]["name"].encode("ascii")
        parent = rig.index(parents[joint]) if joint in parents else -1
        if parent >= i or len(name) > 127:
            raise ValueError("Expected a parent-first rig with short names")
        write("B", len(name))
        out.write(name)
        write("i3f16f", parent, *nodes[joint].get("translation", [0, 0, 0]), *bind)

    body, head = model.doc["meshes"]
    primitives = body["primitives"] + head["primitives"]
    write("i", len(primitives))
    for primitive in primitives:
        attrs = primitive["attributes"]
        positions, normals, joints, weights = [model.values(attrs[key]) for key in
                                                ("POSITION", "NORMAL", "JOINTS_0", "WEIGHTS_0")]
        write("ii", primitive["material"], len(positions))
        for p, n, ids, w in zip(positions, normals, joints, weights, strict=True):
            if abs(sum(w) - 1) > 1e-5 or max(ids) >= len(rig) or sorted(w, reverse=True) != list(w):
                raise ValueError("Unexpected skin weights")
            write("6f4B4f", *p, *n, *ids, *w)
        indices = model.values(primitive["indices"])
        write("i", len(indices))
        for index, in indices:
            write("H", index)
    clips(write, samples / "motion", [nodes[i]["name"] for i in rig])


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("samples", type=Path)
    parser.add_argument("output", type=Path)
    args = parser.parse_args()
    with args.output.open("xb") as target:
        pack(target, args.samples)
