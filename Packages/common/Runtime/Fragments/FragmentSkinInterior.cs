// Interior cut points need four source vertices. Resolve them at bake time and store only sparse fourth weights.
using System;
using System.Collections.Generic;
using UnityEngine;

namespace Yu5h1Lib
{
    public sealed partial class FragmentSkinMap
    {
        [Serializable]
        internal struct Interior
        {
            public int Vertex, D;
            public float Weight;
        }

        /// <summary>Returns the four source vertex indices and weights for a baked interior point.</summary>
        public bool TryGetInteriorBinding(int piece, int vertex, out int a, out int b, out int c, out int d,
            out Vector4 weights)
        {
            a = b = c = d = -1;
            weights = default;
            if (_pieces == null || (uint)piece >= _pieces.Length) return false;
            var data = _pieces[piece];
            if (data.Interiors == null || data.Vertices == null || (uint)vertex >= data.Vertices.Length) return false;
            int low = 0, high = data.Interiors.Length - 1;
            while (low <= high)
            {
                int mid = (low + high) / 2;
                var extra = data.Interiors[mid];
                if (vertex < extra.Vertex) high = mid - 1;
                else if (vertex > extra.Vertex) low = mid + 1;
                else
                {
                    var sample = data.Vertices[vertex];
                    a = sample.A;
                    b = sample.B;
                    c = sample.C;
                    d = extra.D;
                    weights = sample.Weights;
                    weights.w = extra.Weight;
                    return true;
                }
            }
            return false;
        }

        private sealed partial class Surface
        {
            private Dictionary<(Vector3, Vector3), int> edgeOwners;
            private readonly Dictionary<int, List<int>> shells = new();
            private readonly Dictionary<(int, Vector3), (Sample sample, int d, float weight)> bindings = new();

            /// <summary>
            ///   Recover exactly the shell identified by the map, including duplicated UV seams. Following
            ///   opposite edges keeps a touching or nearby animated part out of the interpolation.
            /// </summary>
            private List<int> Shell(int first)
            {
                if (shells.TryGetValue(first, out var faces)) return faces;
                if (edgeOwners == null)
                {
                    edgeOwners = new Dictionary<(Vector3, Vector3), int>();
                    for (int i = 0; i < triangles.Length; i += 3)
                    for (int j = 0; j < 3; j++)
                    {
                        var a = vertices[triangles[i + j]];
                        var b = vertices[triangles[i + (j + 1) % 3]];
                        if (a.Equals(b) || !edgeOwners.TryAdd((a, b), i))
                            throw new ArgumentException($"Interior skin binding requires a manifold shell at triangle {i / 3}.");
                    }
                }
                int start = first * 3;
                faces = new List<int> { start };
                var seen = new HashSet<int> { start };
                for (int i = 0; i < faces.Count; i++)
                for (int j = 0; j < 3; j++)
                {
                    var a = vertices[triangles[faces[i] + j]];
                    var b = vertices[triangles[faces[i] + (j + 1) % 3]];
                    if (!edgeOwners.TryGetValue((b, a), out int next))
                        throw new ArgumentException($"Interior skin binding requires a closed shell at triangle {faces[i] / 3}.");
                    if (seen.Add(next)) faces.Add(next);
                }
                faces.Sort();
                shells.Add(first, faces);
                return faces;
            }

            /// <summary>
            ///   Cast from the closest shell vertex through the point. The first opposite triangle and
            ///   the anchor enclose it. The closest hit has the smallest fourth barycentric weight.
            ///   Ordered source faces and a shared bind position give separate groups identical samples.
            /// </summary>
            private (Sample sample, int d, float weight) BindInterior(int first, Vector3 point, Mesh mesh, int vertex)
            {
                if (bindings.TryGetValue((first, point), out var result)) return result;
                var faces = Shell(first);
                int d = -1;
                float distance = float.PositiveInfinity;
                foreach (int face in faces)
                for (int j = 0; j < 3; j++)
                {
                    int index = triangles[face + j];
                    float squared = (vertices[index] - point).sqrMagnitude;
                    if (!(squared < distance)) continue;
                    d = index;
                    distance = squared;
                }
                if (d < 0 || !(distance > 0f)) throw InvalidMap(mesh, vertex);
                Vector3 offset = vertices[d] - point;
                double best = double.PositiveInfinity;
                foreach (int face in faces)
                {
                    int a = triangles[face], b = triangles[face + 1], c = triangles[face + 2];
                    if (a == d || b == d || c == d) continue;
                    var x = vertices[a] - point;
                    var y = vertices[b] - point;
                    var z = vertices[c] - point;
                    double u = Volume(y, z, offset), v = -Volume(x, z, offset);
                    double w = Volume(x, y, offset), t = -Volume(x, y, z);
                    double total = u + v + w + t;
                    if (total == 0d) continue;
                    u /= total;
                    v /= total;
                    w /= total;
                    t /= total;
                    if (!(u >= -1e-7 && v >= -1e-7 && w >= -1e-7 && t >= 0d && t < best && t < 1d))
                        continue;
                    u = Math.Max(0d, u);
                    v = Math.Max(0d, v);
                    w = Math.Max(0d, w);
                    double scale = 1d / (u + v + w + t);
                    var weights = new Vector3((float)(u * scale), (float)(v * scale), (float)(w * scale));
                    float fourth = (float)(t * scale);
                    var rest = vertices[a] * weights.x + vertices[b] * weights.y + vertices[c] * weights.z + vertices[d] * fourth;
                    if (!((rest - point).sqrMagnitude <= tolerance * tolerance)) continue;
                    best = t;
                    result = (new Sample { A = a, B = b, C = c, Weights = weights }, d, fourth);
                }
                if (double.IsPositiveInfinity(best))
                    throw new ArgumentException($"Skin piece '{mesh.name}' vertex {vertex} cannot be bound inside shell {first}.");
                bindings.Add((first, point), result);
                return result;
            }

            private static double Volume(Vector3 a, Vector3 b, Vector3 c) =>
                a.x * ((double)b.y * c.z - (double)b.z * c.y) +
                a.y * ((double)b.z * c.x - (double)b.x * c.z) +
                a.z * ((double)b.x * c.y - (double)b.y * c.x);
        }
    }
}
