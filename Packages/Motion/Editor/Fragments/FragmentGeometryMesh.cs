// Exterior polygons keep their original material slots. The last slot belongs only to the cap.
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace Yu5h1Lib.EditorExtension
{
    internal static partial class FragmentGeometry
    {
        internal sealed class Piece
        {
            internal readonly Mesh Mesh;
            internal readonly Vector3 Center;
            internal readonly double Volume;
            // A negative entry encodes ~firstShellTriangle. Its corresponding vector is the uncentred
            // source-space position of an interior Voronoi vertex, identical across all incident pieces.
            internal readonly int[] SourceTriangles;
            internal readonly Vector3[] Barycentrics;
            internal readonly int ExteriorVertexCount;

            internal Piece(Mesh mesh, Vector3 center, int[] sourceTriangles, Vector3[] barycentrics, int exteriorVertexCount,
                double volume)
            {
                Mesh = mesh;
                Center = center;
                Volume = volume;
                SourceTriangles = sourceTriangles;
                Barycentrics = barycentrics;
                ExteriorVertexCount = exteriorVertexCount;
            }
        }

        private sealed class Channels
        {
            private readonly Vector3[] normals;
            private readonly Vector4[] tangents;
            private readonly Color[] colors;
            private readonly List<Vector4>[] uv;
            private readonly int[] dimensions;
            private readonly bool skinned;
            private readonly int[] indices;
            private readonly int slots;

            internal Channels(Mesh mesh, bool skinned)
            {
                this.skinned = skinned;
                uv = new List<Vector4>[skinned ? 6 : 8];
                dimensions = new int[uv.Length];
                normals = mesh.normals;
                tangents = mesh.tangents;
                colors = mesh.colors;
                indices = mesh.triangles;
                slots = mesh.subMeshCount;
                if (skinned && (mesh.HasVertexAttribute(VertexAttribute.TexCoord6) || mesh.HasVertexAttribute(VertexAttribute.TexCoord7)))
                    throw new System.ArgumentException("UV6 and UV7 are reserved for the source triangle map. Move those channels before cutting.");
                for (int i = 0; i < uv.Length; i++)
                {
                    var attribute = (VertexAttribute)((int)VertexAttribute.TexCoord0 + i);
                    if (!mesh.HasVertexAttribute(attribute)) continue;
                    dimensions[i] = mesh.GetVertexAttributeDimension(attribute);
                    if (dimensions[i] < 2 || dimensions[i] > 4)
                        throw new System.ArgumentException($"UV{i} requires two to four components for cutting.");
                    uv[i] = new List<Vector4>(mesh.vertexCount);
                    mesh.GetUVs(i, uv[i]);
                }
            }

            internal Piece Build(Solid solid, int number)
            {
                var positions = new List<Vector3>();
                var directions = new List<Vector3>();
                var coords = new List<Vector4>[uv.Length];
                for (int i = 0; i < uv.Length; i++)
                    if (i == 0 || uv[i] != null) coords[i] = new List<Vector4>();
                var tint = colors.Length > 0 ? new List<Color>() : null;
                var basis = tangents.Length > 0 ? new List<Vector4>() : null;
                var triangles = skinned ? new List<int>() : null;
                var barycentrics = skinned ? new List<Vector3>() : null;
                var submeshes = new List<int>[slots + 1];
                for (int slot = 0; slot <= slots; slot++) submeshes[slot] = new List<int>();
                var center = solid.Box.center;
                int exterior = 0;
                for (int pass = 0; pass < 2; pass++)
                {
                    bool interior = pass == 1;
                    foreach (var face in solid.Faces)
                    {
                        if ((face.Cap != 0) != interior) continue;
                        var ring = face.Ring;
                        var normal = Vector3.zero;
                        var u = Vector3.zero;
                        var v = Vector3.zero;
                        if (interior)
                        {
                            if (face.PlaneNormal.Equals(Vector3.zero))
                            {
                                normal[solid.Axis] = face.Cap;
                                u[(solid.Axis + 1) % 3] = 1;
                                v[(solid.Axis + 2) % 3] = 1;
                            }
                            else
                            {
                                var n = face.PlaneNormal;
                                normal = n * face.Cap;
                                var reference = Mathf.Abs(n.y) < .8f ? Vector3.up : Vector3.forward;
                                u = Vector3.Cross(reference, n).normalized;
                                v = Vector3.Cross(n, u);
                            }
                        }
                        else if (normals.Length == 0)
                        {
                            normal = Vector3.Cross(ring[1].Position - ring[0].Position, ring[2].Position - ring[0].Position);
                            normal /= normal.magnitude;
                        }
                        int first = positions.Count;
                        foreach (var sample in ring)
                        {
                            var point = sample.Position;
                            var weights = sample.Weights;
                            positions.Add(point - center);
                            triangles?.Add(sample.Triangle);
                            barycentrics?.Add(weights);
                            int offset = sample.Triangle < 0 ? 0 : sample.Triangle * 3;
                            int a = indices[offset], b = indices[offset + 1], c = indices[offset + 2];
                            if (interior)
                            {
                                directions.Add(normal);
                                tint?.Add(Color.white);
                                if (basis != null)
                                {
                                    basis.Add(new Vector4(u.x, u.y, u.z, face.Cap));
                                }
                            }
                            else
                            {
                                directions.Add(normals.Length == 0 ? normal :
                                    (normals[a] * weights.x + normals[b] * weights.y + normals[c] * weights.z).normalized);
                                tint?.Add(colors[a] * weights.x + colors[b] * weights.y + colors[c] * weights.z);
                                if (basis != null)
                                {
                                    var t = tangents[a] * weights.x + tangents[b] * weights.y + tangents[c] * weights.z;
                                    Vector4 tangent = ((Vector3)t).normalized;
                                    tangent.w = Mathf.Sign(t.w);
                                    basis.Add(tangent);
                                }
                            }
                            for (int i = 0; i < coords.Length; i++)
                            {
                                if (coords[i] == null) continue;
                                var values = uv[i];
                                Vector4 value = values == null || sample.Triangle < 0 ? Vector4.zero :
                                    values[a] * weights.x + values[b] * weights.y + values[c] * weights.z;
                                if (i == 0 && interior)
                                {
                                    value.x = Vector3.Dot(point, u);
                                    value.y = Vector3.Dot(point, v);
                                }
                                coords[i].Add(value);
                            }
                        }
                        var output = submeshes[interior ? slots : face.Slot];
                        for (int i = 2; i < ring.Length; i++)
                        {
                            output.Add(first);
                            output.Add(first + i - 1);
                            output.Add(first + i);
                        }
                    }
                    if (!interior) exterior = positions.Count;
                }

                var mesh = new Mesh();
                try
                {
                    mesh.name = $"Fragment {number + 1:D3}";
                    if (positions.Count > ushort.MaxValue) mesh.indexFormat = IndexFormat.UInt32;
                    mesh.SetVertices(positions);
                    mesh.SetNormals(directions);
                    if (basis != null) mesh.SetTangents(basis);
                    if (tint != null) mesh.SetColors(tint);
                    for (int i = 0; i < coords.Length; i++)
                    {
                        if (coords[i] == null) continue;
                        if (dimensions[i] == 4) mesh.SetUVs(i, coords[i]);
                        else if (dimensions[i] == 3) mesh.SetUVs(i, coords[i].ConvertAll(v => (Vector3)v));
                        else mesh.SetUVs(i, coords[i].ConvertAll(v => (Vector2)v));
                    }
                    mesh.subMeshCount = submeshes.Length;
                    for (int slot = 0; slot <= slots; slot++) mesh.SetTriangles(submeshes[slot], slot, false);
                    mesh.RecalculateBounds();
                    return new Piece(mesh, center, triangles?.ToArray(), barycentrics?.ToArray(), exterior,
                        System.Math.Abs(solid.SignedVolume));
                }
                catch
                {
                    Object.DestroyImmediate(mesh);
                    throw;
                }
            }
        }
    }
}
