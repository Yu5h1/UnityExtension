"""Pack the three Yu5h1Lib GLB fixtures into the editor-only skinned sample.
Usage: python pack_skin_sample.py <AnimationEditor/samples/motion> <new.bytes>
Only the known, uncompressed single-primitive rig and its two clips are supported.
"""
import argparse
import struct
import json
from pathlib import Path


class Fixture:
    def __init__(self, path):
        data = path.read_bytes()
        magic, version, size, count, chunk = struct.unpack_from("<4sIII4s", data)
        if (magic, version, size, chunk) != (b"glTF", 2, len(data), b"JSON"):
            raise ValueError(path)
        self.doc = json.loads(data[20:20 + count])
        self.nodes = self.doc["nodes"]
        self.bin = data[28 + count:]

    def values(self, index):
        a = self.doc["accessors"][index]
        v = self.doc["bufferViews"][a["bufferView"]]
        if "sparse" in a or "byteStride" in v or v["buffer"] != 0:
            raise ValueError("Only tightly packed accessors are supported")
        start = v.get("byteOffset", 0) + a.get("byteOffset", 0)
        fmt = "<" + {"SCALAR": "", "VEC3": "3", "VEC4": "4", "MAT4": "16"}[a["type"]]
        fmt += {5121: "B", 5123: "H", 5125: "I", 5126: "f"}[a["componentType"]]
        return list(struct.iter_unpack(fmt, self.bin[start:start + a["count"] * struct.calcsize(fmt)]))


def pack(out, motion):
    base = Path(__file__).resolve().parents[3]
    model = Fixture(base / "AssetIO" / "Tests" / "Data~" / "punch-character.glb")
    rig = model.doc["skins"][0]["joints"]
    nodes = model.nodes
    parents = {i: k for k, n in enumerate(nodes) for i in n.get("children", [])}
    if rig != list(range(62)) or any({"matrix", "scale", "rotation"} & n.keys() for n in nodes):
        raise ValueError("Expected rest translations in joint order")

    def write(fmt, *args):
        out.write(struct.pack("<" + fmt, *args))

    out.write(b"SKN1")
    write("i", len(rig))
    for i in rig:
        name = nodes[i]["name"].encode("ascii")
        if len(name) > 127 or parents.get(i, -1) >= i:
            raise ValueError("Expected parent-first rig with short joint names")
        write("B", len(name))
        out.write(name)
        write("i3f", parents.get(i, -1), *nodes[i].get("translation", [0, 0, 0]))

    p, = model.doc["meshes"][0]["primitives"]
    points, normals, bones, weights = [model.values(p["attributes"][name])
                                       for name in ("POSITION", "NORMAL", "JOINTS_0", "WEIGHTS_0")]
    write("i", len(points))
    for xyz, normal, bone, weight in zip(points, normals, bones, weights, strict=True):
        if weight != (1, 0, 0, 0):
            raise ValueError("Expected rigid weights")
        write("6fB", *xyz, *normal, bone[0])
    indices = model.values(p["indices"])
    write("i", len(indices))
    for i, in indices:
        write("H", i)
    clips(write, motion, [nodes[i]["name"] for i in rig])


def clips(write, motion, names):
    for filename in ("run.glb", "attack-light.glb"):
        source = Fixture(motion / filename)
        tracks = [names.index(n["name"]) for n in source.nodes]
        if tracks[0] != 0 or len(set(tracks)) != len(tracks):
            raise ValueError(filename)
        animation, = source.doc["animations"]
        channels = [c for c in animation["channels"] if c["target"]["node"] != 0]  # In place
        write("i", len(channels))
        for channel in channels:
            sampler = animation["samplers"][channel["sampler"]]
            if sampler["interpolation"] != "LINEAR":
                raise ValueError(filename)
            times = source.values(sampler["input"])
            keys = source.values(sampler["output"])
            size = {"rotation": 4, "translation": 3}[channel["target"]["path"]]
            write("BBi", tracks[channel["target"]["node"]], size, len(times))
            for (time,), key in zip(times, keys, strict=True):
                write(f"f{size}f", time, *key)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("motion", type=Path)
    parser.add_argument("output", type=Path)
    args = parser.parse_args()
    with args.output.open("xb") as target:
        pack(target, args.motion)
