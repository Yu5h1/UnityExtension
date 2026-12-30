// Pre-cut public meshes carry exact surface provenance until the baker resolves it to vertex indices.
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Yu5h1Lib
{
    public sealed partial class FragmentSkinMap
    {
        private const float TriangleTag = 34871f, WeightTag = -34871f;
        private const int MaxExactIndex = 1 << 24;

        /// <summary>
        ///   Writes one triangle ordinal (in source Mesh.triangles order) and one xyz weight per vertex
        ///   to empty TexCoord6 and TexCoord7. Exterior vertices precede cut duplicates. The last
        ///   submesh is reserved for the cut, even on an uncut piece. Opting in to particle fitting
        ///   allows a parked four-point layout to be replaced when the sampled box changes.
        /// </summary>
        public static void WriteSourceMap(Mesh piece, IReadOnlyList<int> sourceTriangles,
            IReadOnlyList<Vector3> barycentrics, int exteriorVertexCount, bool fitParticleProxy = false)
        {
            if (!piece || !piece.isReadable || piece.vertexCount == 0 ||
                sourceTriangles?.Count != piece.vertexCount || barycentrics?.Count != piece.vertexCount ||
                exteriorVertexCount < 1 || exteriorVertexCount > piece.vertexCount || exteriorVertexCount > MaxExactIndex)
                throw new ArgumentException("Provide a readable mesh, one source triangle and weights per vertex, and the exterior vertex count.");
            if (piece.HasVertexAttribute(VertexAttribute.TexCoord6) || piece.HasVertexAttribute(VertexAttribute.TexCoord7))
                throw new ArgumentException($"Mesh '{piece.name}' already uses TexCoord6 or TexCoord7.");
            var ids = new Vector4[piece.vertexCount];
            var weights = new Vector4[ids.Length];
            for (int i = 0; i < ids.Length; i++)
            {
                var w = barycentrics[i];
                if (sourceTriangles[i] < 0 || sourceTriangles[i] > MaxExactIndex || !ValidWeights(w))
                    throw InvalidMap(piece, i);
                ids[i] = new Vector4(sourceTriangles[i], exteriorVertexCount, fitParticleProxy ? 1f : 0f, TriangleTag);
                weights[i] = new Vector4(w.x, w.y, w.z, WeightTag);
            }
            piece.SetUVs(6, ids);
            piece.SetUVs(7, weights);
        }

        /// <summary>
        ///   Reads the precut mesh's explicit mapping. Returns false for unmarked legacy geometry.
        ///   A damaged or incomplete marked mesh is rejected instead of guessing its original surface.
        /// </summary>
        public static bool TryReadSourceMap(Mesh piece, List<int> sourceTriangles,
            List<Vector3> barycentrics, out int exteriorVertexCount, out bool fitParticleProxy)
        {
            if (!piece || !piece.isReadable || sourceTriangles == null || barycentrics == null)
                throw new ArgumentException("Provide a readable mesh and both destination lists.");
            sourceTriangles.Clear();
            barycentrics.Clear();
            exteriorVertexCount = 0;
            fitParticleProxy = false;
            if (!piece.HasVertexAttribute(VertexAttribute.TexCoord6) && !piece.HasVertexAttribute(VertexAttribute.TexCoord7))
                return false;
            var ids = new List<Vector4>();
            var weights = new List<Vector4>();
            piece.GetUVs(6, ids);
            piece.GetUVs(7, weights);
            if (!ids.Exists(v => v.w == TriangleTag) && !weights.Exists(v => v.w == WeightTag)) return false;
            if (ids.Count != piece.vertexCount || weights.Count != piece.vertexCount) throw InvalidMap(piece, 0);
            var header = ids[0];
            if (header.y < 1 || header.y > piece.vertexCount || header.y != (int)header.y ||
                header.z != 0f && header.z != 1f) throw InvalidMap(piece, 0);
            for (int i = 0; i < ids.Count; i++)
            {
                var id = ids[i];
                var w = weights[i];
                if (id.w != TriangleTag || id.y != header.y || id.z != header.z || w.w != WeightTag ||
                    id.x < 0 || id.x > MaxExactIndex || id.x != (int)id.x || !ValidWeights(w))
                    throw InvalidMap(piece, i);
                sourceTriangles.Add((int)id.x);
                barycentrics.Add(w);
            }
            exteriorVertexCount = (int)header.y;
            fitParticleProxy = header.z == 1f;
            return true;
        }

        private static bool ValidWeights(Vector3 v) =>
            v.x >= -1e-5f && v.y >= -1e-5f && v.z >= -1e-5f && Mathf.Abs(v.x + v.y + v.z - 1f) <= 1e-5f;

        private static ArgumentException InvalidMap(Mesh mesh, int vertex) =>
            new($"Invalid source triangle or barycentric map on '{mesh.name}' at vertex {vertex}. Rebuild the pre-cut mesh.");

        private bool HasMaterials(Transform piece, Mesh mesh, Mesh source)
        {
            if (mesh.subMeshCount != source.subMeshCount + 1) return false;
            slots ??= new List<Material>();
            piece.GetComponent<MeshRenderer>().GetSharedMaterials(slots);
            bool valid = slots.Count == mesh.subMeshCount;
            foreach (var slot in slots)
                if (!slot || !slot.shader) valid = false;
            slots.Clear();
            return valid;
        }

        private sealed partial class Surface
        {
            internal Sample[] Bind(Mesh source, Transform piece, Mesh mesh, List<int> faces,
                List<Vector3> weights, int exterior)
            {
                var transform = Matrix4x4.TRS(piece.localPosition, piece.localRotation, piece.localScale);
                if (!float.IsFinite(transform.determinant) || transform.determinant <= 0f)
                    throw new ArgumentException($"Bake invalid or reflected transforms into skin piece '{piece.name}'.");
                var points = mesh.vertices;
                var samples = new Sample[points.Length];
                for (int i = 0; i < points.Length; i++)
                {
                    if (faces[i] >= triangles.Length / 3) throw InvalidMap(mesh, i);
                    int t = 3 * faces[i];
                    int a = triangles[t], b = triangles[t + 1], c = triangles[t + 2];
                    var w = weights[i];
                    var delta = transform.MultiplyPoint3x4(points[i]) - (vertices[a] * w.x + vertices[b] * w.y + vertices[c] * w.z);
                    if (!(delta.sqrMagnitude <= tolerance * tolerance)) throw InvalidMap(mesh, i);
                    samples[i] = new Sample { A = a, B = b, C = c, Weights = w };
                }
                int first = 0;
                var indices = new List<int>();
                for (int slot = 0; slot < mesh.subMeshCount; ++slot)
                {
                    bool cut = slot == source.subMeshCount;
                    if (mesh.GetTopology(slot) != MeshTopology.Triangles)
                        throw new ArgumentException($"Skin piece '{piece.name}' needs triangles in each submesh.");
                    int end = cut ? first : first + (int)source.GetIndexCount(slot) / 3;
                    mesh.GetTriangles(indices, slot);
                    if (cut && (indices.Count == 0) != (exterior == points.Length))
                        throw new ArgumentException($"Skin piece '{piece.name}' has an inconsistent cut submesh.");
                    foreach (int i in indices)
                        if (cut != (i >= exterior) || !cut && (faces[i] < first || faces[i] >= end))
                            throw new ArgumentException($"Skin piece '{piece.name}' vertex {i} is in the wrong material slot {slot}.");
                    first = end;
                }
                return samples;
            }
        }
    }
}
