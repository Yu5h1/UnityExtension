// Duplicating a point for UVs or hard normals is safe only when both copies follow the same animation.
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Yu5h1Lib.EditorExtension
{
    internal static partial class FragmentGeometry
    {
        /// <summary>Each directed edge checks its first endpoint. A point contact alone is not a weld.</summary>
        private static void ValidateWelds(Mesh mesh, List<Face> faces, Dictionary<(Vector3, Vector3), int> edges)
        {
            bool skinned = mesh.HasVertexAttribute(VertexAttribute.BlendWeight);
            if (!skinned && mesh.blendShapeCount == 0) return;
            var indices = mesh.triangles;
            int Index(int triangle, Vector3 point)
            {
                var ring = faces[triangle].Ring;
                int corner = ring[0].Position.Equals(point) ? 0 : ring[1].Position.Equals(point) ? 1 : 2;
                return indices[3 * triangle + corner];
            }

            var welds = new List<(int, int)>();
            foreach (var edge in edges)
            {
                var (from, to) = edge.Key;
                int a = Index(edge.Value, from);
                int b = Index(edges[(to, from)], from);
                if (a != b) welds.Add((a, b));
            }
            if (welds.Count == 0) return;
            if (skinned) CheckWeights(mesh, welds);
            if (mesh.blendShapeCount == 0) return;
            var offsets = new Vector3[mesh.vertexCount];
            float tolerance = Mathf.Max(1e-7f, mesh.bounds.size.magnitude * 1e-6f);
            for (int shape = 0; shape < mesh.blendShapeCount; shape++)
                for (int frame = 0; frame < mesh.GetBlendShapeFrameCount(shape); frame++)
                {
                    mesh.GetBlendShapeFrameVertices(shape, frame, offsets, null, null);
                    foreach (var (a, b) in welds)
                        if (!((offsets[a] - offsets[b]).sqrMagnitude <= tolerance * tolerance))
                            throw new InvalidOperationException($"Seam vertices {a} and {b} move apart in blend shape " +
                                $"'{mesh.GetBlendShapeName(shape)}', frame {frame}. Match their position deltas before cutting.");
                }
        }

        /// <summary>Compare total influence per bone across all weights, allowing one step of 16-bit quantization.</summary>
        private static void CheckWeights(Mesh mesh, List<(int, int)> welds)
        {
            var counts = mesh.GetBonesPerVertex();
            var weights = mesh.GetAllBoneWeights();
            if (counts.Length != mesh.vertexCount) throw new InvalidOperationException("Invalid bone weight counts.");
            var starts = new int[counts.Length + 1];
            for (int i = 0; i < counts.Length; i++) starts[i + 1] = starts[i] + counts[i];
            if (starts[counts.Length] != weights.Length) throw new InvalidOperationException("Invalid bone weight data.");

            var differences = new Dictionary<int, double>();
            void Accumulate(int vertex, double sign)
            {
                for (int i = starts[vertex]; i < starts[vertex + 1]; i++)
                {
                    var influence = weights[i];
                    differences.TryGetValue(influence.boneIndex, out double current);
                    differences[influence.boneIndex] = current + sign * influence.weight;
                }
            }

            foreach (var (a, b) in welds)
            {
                differences.Clear();
                Accumulate(a, 1);
                Accumulate(b, -1);
                foreach (var value in differences)
                    if (!(Math.Abs(value.Value) <= 2e-5))
                        throw new InvalidOperationException($"Seam vertices {a} and {b} have different bone weights " +
                            $"for bone {value.Key}. Match the seam weights before cutting.");
            }
        }
    }
}
