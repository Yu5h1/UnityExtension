// Checks the cut character independently against the source mesh, baked map and live pose.
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEngine;

namespace Yu5h1Lib
{
    /// <summary>Per-scene geometric proof. No mesh reads, comparisons or GPU waits in the timed frame loop.</summary>
    internal sealed class FragmentSkinCutProof
    {
        internal const string Header = ",multi_vertices,multi_motion_m,blend_delta_m,source_slots,outer_faces,split_faces," +
            "cap_faces,cross_group_pairs,coverage_error,overlap,uv_error,seam_mm,alternate_match_mm,alternate_hits," +
            "refits,refit_hits,alternate_call_sum_ms,refit_call_sum_ms,readback_m";
        private const float PositionLimit = .0001f, MapLimit = .00001f;
        private readonly FragmentSkinDemo demo;
        private readonly Vector3[] bind;
        private readonly Vector2[] uv;
        private readonly int[] indices, slots;
        private readonly Material[] materials;
        private readonly BoneWeight[] weights;
        private readonly Matrix4x4[] inverseBind;
        private readonly List<Segment> pieces = new();
        private readonly List<(Vertex left, Vertex right)> seams = new();
        private readonly List<List<Vector2[]>> tiles = new();
        private readonly List<Cap> caps = new();
        private Material lining;
        private int multi, outer, splits, crossGroup, hits, refits, refitHits;
        private float motion, blend, coverage, overlap, uvError, seamError, alternateError, readback;
        private double totalCost, refitCost;

        private sealed class Segment
        {
            internal int group, index;
            internal string name;
            internal readonly List<int> faces = new();
            internal readonly List<Vector3> bary = new();
            internal FragmentSkinMap map;
            internal Material[] materials;
            internal Mesh template;
            internal Vector3[] rest, current;
            internal Transform actor, nativeActor, particleActor;
            internal Vector3 start;
            internal bool gpu;
        }

        private readonly struct Vertex
        {
            internal readonly Segment piece;
            private readonly int index;
            internal Vertex(Segment piece, int index) => (this.piece, this.index) = (piece, index);
            internal Vector3 Rest => piece.rest[index];
            internal Vector3 Current => piece.current[index];

            internal bool SameInteriorBinding(Vertex other)
            {
                int face = piece.faces[index];
                if (face >= 0) return other.piece.faces[other.index] >= 0;
                return face == other.piece.faces[other.index] && piece.bary[index].Equals(other.piece.bary[other.index]) &&
                    piece.map.TryGetInteriorBinding(piece.index, index, out int a, out int b, out int c, out int d, out var w) &&
                    other.piece.map.TryGetInteriorBinding(other.piece.index, other.index,
                        out int e, out int f, out int g, out int h, out var v) &&
                    a == e && b == f && c == g && d == h && w.Equals(v);
            }
        }

        private sealed class Cap
        {
            internal Vertex[] points;
            internal bool paired;
        }

        internal FragmentSkinCutProof(FragmentSkinDemo demo, FragmentVariant variant = null)
        {
            this.demo = demo;
            var source = demo.Source.sharedMesh;
            if (!source.isReadable) throw new InvalidOperationException("The cut sample requires a readable skin.");
            bind = source.vertices;
            uv = source.uv;
            indices = source.triangles;
            slots = new int[indices.Length / 3];
            weights = source.boneWeights;
            inverseBind = source.bindposes;
            materials = demo.Source.sharedMaterials;
            if (materials.Length != source.subMeshCount || uv.Length != bind.Length || weights.Length != bind.Length)
                throw new InvalidOperationException("Missing source UV0, material slots or bone weights.");
            foreach (var w in weights)
                if (w.weight1 > .0001f && w.boneIndex0 != w.boneIndex1) ++multi;
            if (bind.Length != 2858 || slots.Length != 5024 || multi != 1856)
                throw new InvalidOperationException($"Expected 2858 vertices, 5024 faces, 1856 blended. Got {bind.Length}, {slots.Length}, {multi}.");
            int next = 0;
            for (int sub = 0; sub < materials.Length; ++sub)
            {
                if (!materials[sub] || !materials[sub].shader.isSupported || source.GetTopology(sub) != MeshTopology.Triangles)
                    throw new InvalidOperationException($"Bad source material or topology in slot {sub}.");
                int count = (int)source.GetIndexCount(sub) / 3;
                for (int i = 0; i < count; ++i)
                {
                    slots[next++] = sub;
                    tiles.Add(new List<Vector2[]>());
                }
            }
            Read(0, variant?.Main ?? demo.Effect.Data);
            Read(1, variant?.Detail ?? demo.Effect.AdditionalGroups[0].Data);
            CheckCoverage();
            PairCaps();
        }

        /// <summary>Require a moving, blended vertex that the dominant bone alone could not have produced.</summary>
        internal void CheckMotion(Vector3[] before, Vector3[] live)
        {
            motion = blend = 0;
            var bones = demo.Source.bones;
            for (int i = 0; i < weights.Length; ++i)
            {
                var w = weights[i];
                if (w.weight1 <= .0001f || w.boneIndex0 == w.boneIndex1) continue;
                float delta = Vector3.Distance(before[i], live[i]);
                motion = Mathf.Max(motion, delta);
                if (delta <= .01f) continue;
                Vector3 rigid = bones[w.boneIndex0].TransformPoint(inverseBind[w.boneIndex0].MultiplyPoint3x4(bind[i]));
                blend = Mathf.Max(blend, Vector3.Distance(live[i], rigid));
            }
            if (!(motion > .01f && blend > .001f))
                throw new InvalidOperationException($"Blended motion {motion:G6}m must exceed 1cm and dominant-bone deviation {blend:G6}m must exceed 1mm.");
        }

        private void Read(int group, FragmentData data)
        {
            for (int i = 0; i < data.PieceCount; ++i)
            {
                var child = data.Template.transform.GetChild(i);
                var mesh = child.GetComponent<MeshFilter>().sharedMesh;
                var p = new Segment
                {
                    group = group, index = i, name = child.name, template = mesh, map = data.SkinMap,
                    materials = child.GetComponent<MeshRenderer>().sharedMaterials,
                    rest = mesh.vertices, current = new Vector3[mesh.vertexCount]
                };
                pieces.Add(p);
                if (!FragmentSkinMap.TryReadSourceMap(mesh, p.faces, p.bary, out int exterior, out bool fit) ||
                    !fit || p.faces.Count != mesh.vertexCount || p.bary.Count != mesh.vertexCount ||
                    exterior < 0 || exterior > mesh.vertexCount || p.map == null)
                    throw new InvalidOperationException($"{p.name} needs a complete mapped skin and fitParticleProxy.");
                if (mesh.subMeshCount != materials.Length + 1 || p.materials.Length != mesh.subMeshCount)
                    throw new InvalidOperationException($"{p.name} needs every source material and a final cap slot.");
                for (int sub = 0; sub < materials.Length; ++sub)
                    if (p.materials[sub] != materials[sub])
                        throw new InvalidOperationException($"{p.name} changed source material {sub}.");
                if (!lining) lining = p.materials[materials.Length];
                if (!lining || !lining.shader.isSupported || Array.IndexOf(materials, lining) >= 0 ||
                    p.materials[materials.Length] != lining)
                    throw new InvalidOperationException($"{p.name} has no distinct shared cap material.");
                var coords = mesh.uv;
                if (coords.Length != mesh.vertexCount) throw new InvalidOperationException($"{p.name} has no UV0.");
                var matrix = Matrix4x4.TRS(child.localPosition, child.localRotation, child.localScale);
                for (int v = 0; v < mesh.vertexCount; ++v)
                {
                    int face = p.faces[v];
                    Vector3 w = p.bary[v];
                    p.rest[v] = matrix.MultiplyPoint3x4(p.rest[v]);
                    if (face < 0)
                    {
                        if (v < exterior || ~face >= slots.Length ||
                            !p.map.TryGetInteriorBinding(i, v, out int a, out int b, out int c, out int d, out var t) ||
                            (uint)a >= bind.Length || (uint)b >= bind.Length || (uint)c >= bind.Length || (uint)d >= bind.Length ||
                            !(Mathf.Abs(Vector3.Dot(bind[d] - bind[a], Vector3.Cross(bind[b] - bind[a], bind[c] - bind[a]))) > 0f) ||
                            !(Mathf.Min(Mathf.Min(t.x, t.y), Mathf.Min(t.z, t.w)) >= 0f &&
                                Mathf.Abs(t.x + t.y + t.z + t.w - 1f) <= MapLimit))
                            throw new InvalidOperationException($"{p.name} vertex {v} has an invalid interior binding.");
                        Difference(p.rest[v], w, p.name, v);
                        Difference(w, Expected(p, v, bind), p.name, v);
                        continue;
                    }
                    if ((uint)face >= slots.Length || !float.IsFinite(w.sqrMagnitude) ||
                        Mathf.Min(w.x, Mathf.Min(w.y, w.z)) < -MapLimit || Mathf.Abs(w.x + w.y + w.z - 1f) > MapLimit)
                        throw new InvalidOperationException($"{p.name} vertex {v} has invalid source face {face} or weights {w:F7}.");
                    Difference(p.rest[v], Expected(p, v, bind), p.name, v);
                    if (v >= exterior) continue;
                    int k = face * 3;
                    Vector2 expected = uv[indices[k]] * w.x + uv[indices[k + 1]] * w.y + uv[indices[k + 2]] * w.z;
                    float error = Vector2.Distance(expected, coords[v]);
                    if (!(error <= PositionLimit))
                        throw new InvalidOperationException($"{p.name} vertex {v} UV0 error {error:G6} exceeds {PositionLimit}.");
                    uvError = Mathf.Max(uvError, error);
                }
                CheckTriangles(p, exterior);
            }
        }

        private void CheckTriangles(Segment p, int exterior)
        {
            bool split = false;
            var used = new bool[p.rest.Length];
            for (int sub = 0; sub < materials.Length; ++sub)
            {
                var faces = p.template.GetTriangles(sub);
                for (int i = 0; i < faces.Length; i += 3)
                {
                    int a = faces[i], b = faces[i + 1], c = faces[i + 2], face = p.faces[a];
                    if (a >= exterior || b >= exterior || c >= exterior || face != p.faces[b] || face != p.faces[c] || slots[face] != sub)
                        throw new InvalidOperationException($"{p.name} mixed cap, material or source indices on face {face}.");
                    var tile = new Vector2[] { p.bary[a], p.bary[b], p.bary[c] };
                    float area = Side(tile[0], tile[1], tile[2]);
                    if (!(area > 0)) throw new InvalidOperationException($"{p.name} inverted or collapsed source face {face}.");
                    split |= area < 1f - MapLimit;
                    tiles[face].Add(tile);
                    used[a] = used[b] = used[c] = true;
                    ++outer;
                }
            }
            var cap = p.template.GetTriangles(materials.Length);
            if (split && cap.Length == 0) throw new InvalidOperationException($"{p.name} has a split exterior but no cap.");
            for (int i = 0; i < cap.Length; i += 3)
            {
                var points = new Vertex[3];
                for (int j = 0; j < 3; ++j)
                {
                    int v = cap[i + j];
                    if (v < exterior) throw new InvalidOperationException($"{p.name} reuses exterior vertex {v} in the cap.");
                    points[j] = new Vertex(p, v);
                    used[v] = true;
                }
                if (!(Vector3.Cross(points[1].Rest - points[0].Rest, points[2].Rest - points[0].Rest).sqrMagnitude > 0))
                    throw new InvalidOperationException($"{p.name} has a zero-area cap at {i / 3}.");
                caps.Add(new Cap { points = points });
            }
            if (Array.IndexOf(used, false) >= 0)
                throw new InvalidOperationException($"{p.name} has unreferenced vertices in the cut map.");
            CheckClosed(p, exterior);
        }

        /// <summary>Weld split UV and cap copies within a segment only. Every directed edge must have one opposite.</summary>
        private void CheckClosed(Segment p, int exterior)
        {
            var copies = new Dictionary<Vector3, int>();
            var canonical = new int[p.rest.Length];
            for (int v = 0; v < canonical.Length; ++v)
            {
                if (!copies.TryGetValue(p.rest[v], out int first))
                {
                    if (v >= exterior && p.faces[v] >= 0)
                        throw new InvalidOperationException($"{p.name} cap vertex {v} has no exterior copy.");
                    copies.Add(p.rest[v], first = v);
                }
                else AddSeam(new Vertex(p, v), new Vertex(p, first));
                canonical[v] = first;
            }
            var edges = new HashSet<(int from, int to)>();
            var faces = p.template.triangles;
            for (int i = 0; i < faces.Length; i += 3)
            for (int j = 0; j < 3; ++j)
            {
                int a = canonical[faces[i + j]], b = canonical[faces[i + (j + 1) % 3]];
                if (a == b || !edges.Add((a, b)))
                    throw new InvalidOperationException($"{p.name} has a degenerate or duplicate edge {a} to {b}.");
            }
            foreach (var (a, b) in edges)
                if (!edges.Contains((b, a)))
                    throw new InvalidOperationException($"{p.name} has an open edge {a} to {b}.");
        }

        private static bool Near(Vector3 a, Vector3 b) => (a - b).sqrMagnitude <= MapLimit * MapLimit;

        private void AddSeam(Vertex a, Vertex b)
        {
            if (!a.SameInteriorBinding(b))
                throw new InvalidOperationException($"Interior seam {a.piece.name} / {b.piece.name} has inconsistent skin weights.");
            seams.Add((a, b));
        }

        private void PairCaps()
        {
            foreach (var a in caps)
            {
                if (a.paired) continue;
                Segment owner = a.points[0].piece;
                foreach (var b in caps)
                {
                    if (b.paired || b.points[0].piece == owner) continue;
                    for (int k = 0; k < 3; ++k)
                    {
                        if (!Near(a.points[0].Rest, b.points[k].Rest) ||
                            !Near(a.points[1].Rest, b.points[(k + 2) % 3].Rest) ||
                            !Near(a.points[2].Rest, b.points[(k + 1) % 3].Rest)) continue;
                        if (b.points[0].piece.group != owner.group) ++crossGroup;
                        for (int j = 0; j < 3; ++j) AddSeam(a.points[j], b.points[(k + 3 - j) % 3]);
                        a.paired = b.paired = true;
                        break;
                    }
                    if (a.paired) break;
                }
                if (!a.paired) throw new InvalidOperationException($"{owner.name} lacks an opposite cap at {a.points[0].Rest:F6}.");
            }
            if (crossGroup == 0) throw new InvalidOperationException("No paired cap across the two groups.");
        }

        /// <summary>Each source triangle has unit doubled area in its own first two barycentric coordinates.</summary>
        private void CheckCoverage()
        {
            for (int face = 0; face < tiles.Count; ++face)
            {
                var parts = tiles[face];
                double area = 0, common = 0;
                for (int i = 0; i < parts.Count; ++i)
                {
                    var a = parts[i];
                    area += Side(a[0], a[1], a[2]);
                    for (int j = 0; j < i; ++j) common += Intersect(a, parts[j]);
                }
                if (!(Math.Abs(area - 1) <= MapLimit && common <= MapLimit))
                    throw new InvalidOperationException($"Source face {face} covered {area:G8}, overlap {common:G8}, limit {MapLimit}.");
                coverage = Mathf.Max(coverage, (float)Math.Abs(area - 1));
                overlap = Mathf.Max(overlap, (float)common);
                if (parts.Count > 1) ++splits;
            }
            if (splits == 0) throw new InvalidOperationException("No source triangles were split.");
        }

        private static float Side(Vector2 a, Vector2 b, Vector2 p) =>
            (b.x - a.x) * (p.y - a.y) - (b.y - a.y) * (p.x - a.x);

        private static double Intersect(Vector2[] a, Vector2[] b)
        {
            var input = new List<Vector2>(a);
            var output = new List<Vector2>(6);
            for (int side = 0; side < 3 && input.Count > 0; ++side)
            {
                Vector2 u = b[side], v = b[(side + 1) % 3], prev = input[input.Count - 1];
                float from = Side(u, v, prev);
                output.Clear();
                foreach (var point in input)
                {
                    float to = Side(u, v, point);
                    if ((from < 0) != (to < 0)) output.Add(Vector2.LerpUnclamped(prev, point, from / (from - to)));
                    if (to >= 0) output.Add(point);
                    prev = point;
                    from = to;
                }
                (input, output) = (output, input);
            }
            double area = 0;
            for (int i = 2; i < input.Count; ++i) area += Side(input[0], input[i - 1], input[i]);
            return Math.Abs(area);
        }

        private Vector3 Expected(Segment p, int v, Vector3[] source)
        {
            if (p.faces[v] < 0)
            {
                if (!p.map.TryGetInteriorBinding(p.index, v, out int a, out int b, out int c, out int d, out var weights))
                    throw new InvalidOperationException($"{p.name} vertex {v} has no tetrahedron.");
                return source[a] * weights.x + source[b] * weights.y + source[c] * weights.z + source[d] * weights.w;
            }
            int k = p.faces[v] * 3;
            Vector3 w = p.bary[v];
            return source[indices[k]] * w.x + source[indices[k + 1]] * w.y + source[indices[k + 2]] * w.z;
        }

        private static float Difference(Vector3 point, Vector3 expected, string name, int vertex)
        {
            float error = Vector3.Distance(point, expected);
            if (!(error <= PositionLimit))
                throw new InvalidOperationException($"{name} vertex {vertex} error {error * 1000f:G6}mm > {PositionLimit * 1000f}mm.");
            return error;
        }

        internal float Verify(Vector3[] expected)
        {
            float peak = 0;
            foreach (var p in pieces)
            {
                var child = demo.Playback.GetGroup(p.group).Root.transform.GetChild(p.index);
                var mesh = child.GetComponent<MeshFilter>().sharedMesh;
                p.actor = child;
                p.start = child.position;
                p.gpu = child.GetComponent<Rigidbody>().isKinematic;
                var previous = p.gpu ? p.particleActor : p.nativeActor;
                if (previous && previous != child) throw new InvalidOperationException($"{p.name} changed pool instance.");
                if (p.gpu) p.particleActor = child;
                else p.nativeActor = child;
                var actual = child.GetComponent<MeshRenderer>().sharedMaterials;
                if (!mesh || mesh == p.template || mesh.vertexCount != p.faces.Count ||
                    mesh.subMeshCount != p.materials.Length || actual.Length != p.materials.Length)
                    throw new InvalidOperationException($"{p.name} has an unexpected mesh, topology or material count.");
                for (int sub = 0; sub < actual.Length; ++sub)
                {
                    if (actual[sub] != p.materials[sub] ||
                        !mesh.GetTriangles(sub).AsSpan().SequenceEqual(p.template.GetTriangles(sub)))
                        throw new InvalidOperationException($"{p.name} changed material or winding in submesh {sub}.");
                }
                var vertices = mesh.vertices;
                var matrix = child.localToWorldMatrix;
                for (int v = 0; v < vertices.Length; ++v)
                {
                    p.current[v] = matrix.MultiplyPoint3x4(vertices[v]);
                    peak = Mathf.Max(peak, Difference(p.current[v], Expected(p, v, expected), p.name, v));
                }
            }
            foreach (var (left, right) in seams)
            {
                float gap = Vector3.Distance(left.Current, right.Current);
                if (!(gap <= PositionLimit))
                    throw new InvalidOperationException($"Seam {left.piece.name} / {right.piece.name} gap {gap * 1000f:G6}mm > 0.1mm.");
                seamError = Mathf.Max(seamError, gap);
            }
            return peak;
        }

        internal void RecordTransition(int count, double cost, Vector3[] expected, int gpu)
        {
            if (count < 0 || count > gpu) throw new InvalidOperationException($"Invalid GPU refit count {count} for {gpu} slots.");
            alternateError = Mathf.Max(alternateError, Verify(expected));
            ++hits;
            totalCost += cost;
            if (count == 0) return;
            ++refitHits;
            refitCost += cost;
            refits += count;
        }

        internal void CheckReadback()
        {
            foreach (var p in pieces)
            {
                if (!p.gpu) continue;
                float delta = Vector3.Distance(p.actor.position, p.start);
                if (!(delta <= .25f))
                    throw new InvalidOperationException($"{p.name} moved {delta:G6}m > 0.25m on the first GPU step after reuse.");
                readback = Mathf.Max(readback, delta);
            }
            if (!(readback > .001f)) throw new InvalidOperationException("No GPU fragment moved 1mm after the last pose change.");
        }

        internal string Report()
        {
            if (demo.Mode == FragmentCrateMode.PhysicsParticles && refits == 0)
                throw new InvalidOperationException("Alternating the run poses never exercised GPU layout refitting.");
            return FormattableString.Invariant($",{multi},{motion:F7},{blend:F7},{materials.Length},{outer},{splits},{caps.Count},{crossGroup},{coverage:G8},{overlap:G8},{uvError:G8},{seamError * 1000f:F6},{alternateError * 1000f:F6},{hits},{refits},{refitHits},{totalCost:F6},{refitCost:F6},{readback:F7}");
        }
    }
}
#endif
