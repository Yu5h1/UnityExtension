// Cut meshes carry surface provenance or a shell and bind-space position until baking resolves vertex indices.
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Yu5h1Lib
{
    public sealed partial class FragmentSkinMap
    {
        private const float TriangleTag = 34871f, InteriorTag = 34872f;
        private const int MaxExactIndex = 1 << 24;

        /// <summary>
        ///   Writes a triangle ordinal (source Mesh.triangles order) and barycentric weights to empty
        ///   TexCoord6 and TexCoord7. For a point inside a closed shell, supply the bitwise complement
        ///   of its first triangle ordinal and the shared, uncentered source-local bind position instead.
        ///   Exterior vertices precede cut vertices. The last submesh is reserved for the cut.
        ///   Opting in to particle fitting
        ///   allows a parked four-point layout to be replaced when the sampled box changes.
        /// </summary>
        public static void WriteSourceMap(Mesh piece, IReadOnlyList<int> sourceTriangles,
            IReadOnlyList<Vector3> barycentrics, int exteriorVertexCount, bool fitParticleProxy = false)
        {
            if (!piece || !piece.isReadable || piece.vertexCount == 0 ||
                sourceTriangles?.Count != piece.vertexCount || barycentrics?.Count != piece.vertexCount ||
                exteriorVertexCount < 0 || exteriorVertexCount > piece.vertexCount || exteriorVertexCount > MaxExactIndex)
                throw new ArgumentException("Provide a readable mesh, one source triangle and weights per vertex, and the exterior vertex count.");
            if (piece.HasVertexAttribute(VertexAttribute.TexCoord6) || piece.HasVertexAttribute(VertexAttribute.TexCoord7))
                throw new ArgumentException($"Mesh '{piece.name}' already uses TexCoord6 or TexCoord7.");
            var ids = new Vector4[piece.vertexCount];
            var weights = new Vector4[ids.Length];
            for (int i = 0; i < ids.Length; i++)
            {
                var w = barycentrics[i];
                var face = sourceTriangles[i];
                if (!ValidEntry(face, w, i >= exteriorVertexCount))
                    throw InvalidMap(piece, i);
                float tag = face < 0 ? InteriorTag : TriangleTag;
                ids[i] = new Vector4(face, exteriorVertexCount, fitParticleProxy ? 1f : 0f, tag);
                weights[i] = new Vector4(w.x, w.y, w.z, -tag);
            }
            piece.SetUVs(6, ids);
            piece.SetUVs(7, weights);
        }

        /// <summary>
        ///   Reads the precut mesh's explicit mapping. Negative ordinals denote a shell and a bind
        ///   position as described in WriteSourceMap. Returns false for unmarked legacy geometry.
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
            if (!ids.Exists(v => v.w == TriangleTag || v.w == InteriorTag) &&
                !weights.Exists(v => v.w == -TriangleTag || v.w == -InteriorTag)) return false;
            if (ids.Count != piece.vertexCount || weights.Count != piece.vertexCount) throw InvalidMap(piece, 0);
            var header = ids[0];
            if (header.y < 0 || header.y > piece.vertexCount || header.y != (int)header.y ||
                header.z != 0f && header.z != 1f) throw InvalidMap(piece, 0);
            for (int i = 0; i < ids.Count; i++)
            {
                var id = ids[i];
                var w = weights[i];
                float tag = id.x < 0 ? InteriorTag : TriangleTag;
                if (id.w != tag || id.y != header.y || id.z != header.z || w.w != -tag ||
                    id.x != (int)id.x || !ValidEntry((int)id.x, w, i >= header.y))
                    throw InvalidMap(piece, i);
                sourceTriangles.Add((int)id.x);
                barycentrics.Add(w);
            }
            exteriorVertexCount = (int)header.y;
            fitParticleProxy = header.z == 1f;
            return true;
        }

        private static bool ValidEntry(int face, Vector3 v, bool cut) =>
            face < 0 ? cut && face >= -MaxExactIndex && float.IsFinite(v.sqrMagnitude) :
            face <= MaxExactIndex && v.x >= -1e-5f && v.y >= -1e-5f && v.z >= -1e-5f &&
            Mathf.Abs(v.x + v.y + v.z - 1f) <= 1e-5f;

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
                List<Vector3> weights, int exterior, out Interior[] interiors)
            {
                var transform = Matrix4x4.TRS(piece.localPosition, piece.localRotation, piece.localScale);
                if (!float.IsFinite(transform.determinant) || transform.determinant <= 0f)
                    throw new ArgumentException($"Bake invalid or reflected transforms into skin piece '{piece.name}'.");
                var points = mesh.vertices;
                var samples = new Sample[points.Length];
                List<Interior> extra = null;
                for (int i = 0; i < points.Length; i++)
                {
                    var point = transform.MultiplyPoint3x4(points[i]);
                    if (faces[i] < 0)
                    {
                        if (~faces[i] >= triangles.Length / 3 ||
                            !((point - weights[i]).sqrMagnitude <= tolerance * tolerance))
                            throw InvalidMap(mesh, i);
                        var binding = BindInterior(~faces[i], weights[i], mesh, i);
                        samples[i] = binding.sample;
                        (extra ??= new List<Interior>()).Add(new Interior { Vertex = i, D = binding.d, Weight = binding.weight });
                        continue;
                    }
                    if (faces[i] >= triangles.Length / 3) throw InvalidMap(mesh, i);
                    int t = 3 * faces[i];
                    int a = triangles[t], b = triangles[t + 1], c = triangles[t + 2];
                    var w = weights[i];
                    var delta = point - (vertices[a] * w.x + vertices[b] * w.y + vertices[c] * w.z);
                    if (!(delta.sqrMagnitude <= tolerance * tolerance)) throw InvalidMap(mesh, i);
                    samples[i] = new Sample { A = a, B = b, C = c, Weights = w };
                }
                interiors = extra?.ToArray();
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
