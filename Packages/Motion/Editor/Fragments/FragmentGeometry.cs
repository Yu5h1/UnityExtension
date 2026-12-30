// Closed shells, source samples and the original parallel cutter shared by the two editor workflows.
using System;
using System.Collections.Generic;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Yu5h1Lib.EditorExtension
{
    internal static partial class FragmentGeometry
    {
        /// <summary>
        ///   Returns transient, centred meshes owned by the caller. Disconnected shells are separate pieces even if
        ///   that exceeds the requested count. One plane can also separate several limbs in the same operation.
        /// </summary>
        internal static Piece[] Cut(Mesh source, int targetPieces, bool skinned = true)
        {
            var parts = ReadShells(source, targetPieces, skinned);
            var channels = new Channels(source, skinned);
            while (parts.Count < targetPieces)
            {
                int largest = 0;
                for (int i = 1; i < parts.Count; i++)
                    if (parts[i].Span > parts[largest].Span) largest = i;
                var replacements = parts[largest].Split();
                parts.RemoveAt(largest);
                parts.InsertRange(largest, replacements);
            }

            return BuildPieces(channels, parts);
        }

        private static List<Solid> ReadShells(Mesh source, int targetPieces, bool skinned)
        {
            if (!source || !source.isReadable || source.vertexCount == 0 || source.subMeshCount == 0)
                throw new ArgumentException("Select a readable, non-empty source mesh.", nameof(source));
            if (targetPieces < 1) throw new ArgumentOutOfRangeException(nameof(targetPieces));
            return ClosedParts(ReadFaces(source), -1, skinned ? source : null);
        }

        private static Piece[] BuildPieces(Channels channels, List<Solid> parts)
        {
            var pieces = new Piece[parts.Count];
            try
            {
                for (int i = 0; i < parts.Count; i++) pieces[i] = channels.Build(parts[i], i);
                return pieces;
            }
            catch
            {
                foreach (var piece in pieces)
                    if (piece != null && piece.Mesh) Object.DestroyImmediate(piece.Mesh);
                throw;
            }
        }

        private static List<Face> ReadFaces(Mesh mesh)
        {
            var positions = mesh.vertices;
            var faces = new List<Face>();
            for (int slot = 0; slot < mesh.subMeshCount; slot++)
            {
                if (mesh.GetTopology(slot) != MeshTopology.Triangles)
                    throw new ArgumentException($"Submesh {slot} must have triangle topology.");
                var indices = mesh.GetTriangles(slot, true);
                for (int i = 0; i < indices.Length; i += 3)
                {
                    var a = positions[indices[i]];
                    var b = positions[indices[i + 1]];
                    var c = positions[indices[i + 2]];
                    float square = Vector3.Cross(b - a, c - a).sqrMagnitude;
                    if (!(square > 0f) || !float.IsFinite(square))
                        throw new ArgumentException($"Source triangle {faces.Count} is degenerate or non-finite.");
                    faces.Add(new Face(slot, 0, new[]
                    {
                        new Sample(a, Vector3.right, faces.Count),
                        new Sample(b, Vector3.up, faces.Count),
                        new Sample(c, Vector3.forward, faces.Count)
                    }));
                }
            }
            if (faces.Count == 0) throw new ArgumentException("The source has no triangles.");
            return faces;
        }

        private readonly struct Sample
        {
            internal readonly Vector3 Position, Weights;
            internal readonly int Triangle;

            internal Sample(Vector3 position, Vector3 weights, int triangle)
            {
                Position = position;
                Weights = weights;
                Triangle = triangle;
            }

            /// <summary>Canonical edge direction keeps both faces bit-identical at hard normals and UV seams.</summary>
            internal static Sample Cross(Sample a, Sample b, int axis, float plane)
            {
                if (a.Position[axis] > b.Position[axis]) (a, b) = (b, a);
                float t = (plane - a.Position[axis]) / (b.Position[axis] - a.Position[axis]);
                var point = Vector3.LerpUnclamped(a.Position, b.Position, t);
                point[axis] = plane;
                return new Sample(point, Vector3.LerpUnclamped(a.Weights, b.Weights, t), a.Triangle);
            }
        }

        private sealed class Face
        {
            internal readonly int Slot, Cap;
            internal readonly Sample[] Ring;
            internal readonly Vector3 PlaneNormal;

            internal Face(int slot, int cap, Sample[] ring, Vector3 planeNormal = default)
            {
                Slot = slot;
                Cap = cap;
                Ring = ring;
                PlaneNormal = planeNormal;
            }

            internal void Clip(int axis, float plane, List<Face> low, List<Face> high, Section cut)
            {
                int below = 0;
                foreach (var p in Ring)
                    if (p.Position[axis] < plane) below++;
                if (below == 0 || below == Ring.Length)
                {
                    (below == 0 ? high : low).Add(this);
                    return;
                }
                if (Cap != 0) throw new InvalidOperationException("Parallel cuts cannot cross an existing cap.");
                var left = new List<Sample>(below + 2);
                var right = new List<Sample>(Ring.Length - below + 2);
                Sample enter = default, exit = default;
                var previous = Ring[Ring.Length - 1];
                foreach (var p in Ring)
                {
                    bool lower = p.Position[axis] < plane;
                    if ((previous.Position[axis] < plane) != lower)
                    {
                        var hit = Sample.Cross(previous, p, axis, plane);
                        left.Add(hit);
                        right.Add(hit);
                        if (lower) enter = hit;
                        else exit = hit;
                    }
                    (lower ? left : right).Add(p);
                    previous = p;
                }
                low.Add(new Face(Slot, 0, left.ToArray()));
                high.Add(new Face(Slot, 0, right.ToArray()));
                cut.Add(enter, exit);
            }
        }

        /// <summary>Match exact positions only for incidence. Each face keeps its own source indices and attributes.</summary>
        private static List<Solid> ClosedParts(List<Face> faces, int axis, Mesh source = null)
        {
            var edges = new Dictionary<(Vector3, Vector3), int>();
            var parents = new int[faces.Count];
            int Root(int index)
            {
                while (parents[index] != index) index = parents[index] = parents[parents[index]];
                return index;
            }
            for (int i = 0; i < faces.Count; i++)
            {
                parents[i] = i;
                var ring = faces[i].Ring;
                Vector3 a = ring[ring.Length - 1].Position;
                foreach (var vertex in ring)
                {
                    var b = vertex.Position;
                    if (a.Equals(b) || !edges.TryAdd((a, b), i))
                        throw new InvalidOperationException($"Degenerate, non-manifold or inconsistent edge at face {i}.");
                    if (edges.TryGetValue((b, a), out int opposite))
                        parents[Root(i)] = Root(opposite);
                    a = b;
                }
            }
            foreach (var edge in edges)
                if (!edges.ContainsKey((edge.Key.Item2, edge.Key.Item1)))
                    throw new InvalidOperationException($"Open surface at face {edge.Value}. Close all boundaries before cutting.");
            if (source) ValidateWelds(source, faces, edges);

            var components = new Dictionary<int, List<Face>>();
            var ordered = new List<List<Face>>();
            for (int i = 0; i < faces.Count; i++)
            {
                int id = Root(i);
                if (!components.TryGetValue(id, out var group))
                {
                    components.Add(id, group = new List<Face>());
                    ordered.Add(group);
                }
                group.Add(faces[i]);
            }
            return ordered.ConvertAll(group => new Solid(group, axis));
        }

        private sealed class Solid
        {
            private static readonly float[] Fractions = { .5f, .47f, .53f, .41f, .59f, .34f, .66f };
            internal readonly List<Face> Faces;
            internal readonly int Axis;
            internal readonly Bounds Box;
            private readonly double volume6;
            internal double SignedVolume => volume6 / 6;
            internal float Span => Box.size[Axis];

            internal Solid(List<Face> faces, int axis)
            {
                Faces = faces;
                var origin = faces[0].Ring[0].Position;
                var bounds = new Bounds(origin, Vector3.zero);
                foreach (var face in faces)
                {
                    var ring = face.Ring;
                    foreach (var sample in ring) bounds.Encapsulate(sample.Position);
                    var a = ring[0].Position - origin;
                    for (int i = 2; i < ring.Length; i++)
                        volume6 += Determinant(a, ring[i - 1].Position - origin, ring[i].Position - origin);
                }
                Box = bounds;
                if (axis < 0)
                {
                    axis = bounds.size.x >= bounds.size.y ? 0 : 1;
                    if (bounds.size.z > bounds.size[axis]) axis = 2;
                }
                Axis = axis;
                if (!(Math.Abs(volume6) > 1e-12 * Span * Span * Span))
                    throw new InvalidOperationException("The shell encloses no measurable volume.");
            }

            private static double Determinant(Vector3 a, Vector3 b, Vector3 c) =>
                a.x * ((double)b.y * c.z - (double)b.z * c.y) +
                a.y * ((double)b.z * c.x - (double)b.x * c.z) +
                a.z * ((double)b.x * c.y - (double)b.y * c.x);

            /// <summary>Prefer central cuts, moving away from coplanar patches and small cross sections such as fingers.</summary>
            internal List<Solid> Split()
            {
                List<Solid> fallback = null;
                string failure = "All candidate planes meet an existing vertex or coplanar face.";
                foreach (float fraction in Fractions)
                {
                    float plane = Box.min[Axis] + Span * fraction;
                    if (TouchesVertex(plane)) continue;
                    var low = new List<Face>();
                    var high = new List<Face>();
                    var section = new Section(Axis, Math.Sign(volume6));
                    try
                    {
                        foreach (var face in Faces) face.Clip(Axis, plane, low, high, section);
                        section.Close(low, high);
                    }
                    catch (InvalidSection error)
                    {
                        failure = error.Message;
                        continue;
                    }
                    var parts = ClosedParts(low, Axis);
                    parts.AddRange(ClosedParts(high, Axis));
                    double total = 0;
                    foreach (var solid in parts)
                    {
                        if (Math.Sign(solid.volume6) != Math.Sign(volume6))
                            throw new InvalidOperationException("A cut reversed a fragment's orientation.");
                        total += solid.volume6;
                    }
                    if (parts.Count < 2 || Math.Abs(total - volume6) > Math.Abs(volume6) * 5e-5)
                        throw new InvalidOperationException("The cut failed to conserve closed volume.");
                    if (section.SmallestArea >= Span * Span * 0.0006) return parts;
                    if (fallback == null || parts.Count < fallback.Count) fallback = parts;
                }
                return fallback ?? throw new InvalidOperationException($"Cannot safely cap this shell. {failure}");
            }

            private bool TouchesVertex(float plane)
            {
                foreach (var face in Faces)
                    foreach (var p in face.Ring)
                        if (Mathf.Abs(p.Position[Axis] - plane) <= Span * 1e-5f) return true;
                return false;
            }
        }
    }
}
