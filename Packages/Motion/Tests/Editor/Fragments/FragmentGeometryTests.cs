// Exercise the cutter independently of baking and simulation, including hard seams, limbs and holes.
using System;
using System.Collections.Generic;
using NUnit.Framework;
using Unity.Collections;
using UnityEngine;
using UnityEngine.Rendering;
using Yu5h1Lib.EditorExtension;
using Object = UnityEngine.Object;

namespace Yu5h1Lib.Tests
{
    public sealed class FragmentGeometryTests
    {
        private Mesh source;
        private FragmentGeometry.Piece[] pieces;

        [TearDown]
        public void CleanUp()
        {
            if (pieces != null)
                foreach (var piece in pieces)
                    if (piece.Mesh) Object.DestroyImmediate(piece.Mesh);
            pieces = null;
            if (source) Object.DestroyImmediate(source);
        }

        [Test]
        public void WeightedSeamsKeepEachMaterialAndSourceTriangleThroughRepeatedCuts()
        {
            source = Voxels(new Vector3(2, 1, 5), true, Vector3Int.zero);
            pieces = FragmentGeometry.Cut(source, 4);
            Assert.AreEqual(4, pieces.Length);
            int[] originals = source.triangles;
            int secondSlot = (int)source.GetIndexCount(0) / 3;
            var points = source.vertices;
            var tex = source.uv;
            var normals = source.normals;
            var areas = new float[originals.Length / 3];
            float capArea = 0, volume = 0;
            var unmatched = new HashSet<(Vector3, Vector3, Vector3)>();
            foreach (var piece in pieces)
            {
                var mesh = piece.Mesh;
                var vertices = mesh.vertices;
                var uv = mesh.uv;
                var directions = mesh.normals;
                Assert.AreEqual(3, mesh.subMeshCount);
                Assert.AreEqual(mesh.vertexCount, piece.SourceTriangles.Length);
                Assert.AreEqual(mesh.vertexCount, piece.Barycentrics.Length);
                Assert.Less(piece.ExteriorVertexCount, vertices.Length);
                volume += CheckClosed(mesh);
                for (int i = 0; i < vertices.Length; i++)
                {
                    int offset = 3 * piece.SourceTriangles[i];
                    int a = originals[offset], b = originals[offset + 1], c = originals[offset + 2];
                    var w = piece.Barycentrics[i];
                    Assert.AreEqual(1f, w.x + w.y + w.z, 1e-6f);
                    Assert.GreaterOrEqual(Mathf.Min(w.x, w.y, w.z), 0f);
                    var expected = points[a] * w.x + points[b] * w.y + points[c] * w.z;
                    Assert.Less(Vector3.Distance(expected, vertices[i] + piece.Center), 1e-5f);
                    if (i >= piece.ExteriorVertexCount) continue;
                    Assert.Less(Vector2.Distance(tex[a] * w.x + tex[b] * w.y + tex[c] * w.z, uv[i]), 1e-5f);
                    Assert.AreEqual(normals[a], directions[i]);
                }
                for (int slot = 0; slot < mesh.subMeshCount; slot++)
                {
                    var indices = mesh.GetTriangles(slot);
                    for (int i = 0; i < indices.Length; i += 3)
                    {
                        int a = indices[i], b = indices[i + 1], c = indices[i + 2];
                        var cross = Vector3.Cross(vertices[b] - vertices[a], vertices[c] - vertices[a]);
                        Assert.Greater(Vector3.Dot(cross, directions[a]), 0f);
                        if (slot != 2)
                        {
                            int face = piece.SourceTriangles[a];
                            Assert.AreEqual(face, piece.SourceTriangles[b]);
                            Assert.AreEqual(face, piece.SourceTriangles[c]);
                            Assert.AreEqual(slot, face < secondSlot ? 0 : 1);
                            areas[face] += cross.magnitude * .5f;
                            continue;
                        }
                        Assert.GreaterOrEqual(Math.Min(a, Math.Min(b, c)), piece.ExteriorVertexCount);
                        capArea += cross.magnitude * .5f;
                        var u = vertices[a] + piece.Center;
                        var v = vertices[b] + piece.Center;
                        var w = vertices[c] + piece.Center;
                        if (!unmatched.Remove((u, w, v))) Assert.IsTrue(unmatched.Add((u, v, w)));
                    }
                }
            }
            Assert.IsEmpty(unmatched);
            Assert.AreEqual(12f, capArea, 1e-4f);
            Assert.AreEqual(10f, volume, 1e-4f);
            for (int i = 0; i < areas.Length; i++)
            {
                var p = points[originals[3 * i]];
                var q = points[originals[3 * i + 1]];
                var r = points[originals[3 * i + 2]];
                Assert.AreEqual(Vector3.Cross(q - p, r - p).magnitude * .5f, areas[i], 1e-5f);
            }
        }

        [Test]
        public void ReorderedWeightsAreValidButAChangedSixthInfluenceSplitsTheSeam()
        {
            // SetBoneWeights needs a fresh layout without the fixed-width legacy weight stream.
            source = Voxels(Vector3.one, true, Vector3Int.zero);
            var cube = source;
            source = new Mesh { vertices = cube.vertices, triangles = cube.triangles };
            UnityEngine.Object.DestroyImmediate(cube);
            var bind = new Matrix4x4[7];
            for (int i = 0; i < bind.Length; i++) bind[i] = Matrix4x4.identity;
            source.bindposes = bind;
            var counts = new byte[source.vertexCount];
            var values = new[] { .28f, .23f, .16f, .16f, .10f, .07f };
            var weights = new BoneWeight1[source.vertexCount * values.Length];
            for (int i = 0; i < counts.Length; i++)
            {
                counts[i] = (byte)values.Length;
                for (int j = 0; j < values.Length; j++)
                    weights[i * values.Length + j] = new BoneWeight1
                    {
                        boneIndex = i == 0 && (j == 2 || j == 3) ? 5 - j : j,
                        weight = values[j]
                    };
            }
            using var sizes = new NativeArray<byte>(counts, Allocator.Temp);
            using (var valid = new NativeArray<BoneWeight1>(weights, Allocator.Temp)) source.SetBoneWeights(sizes, valid);
            Assert.AreEqual(6, source.GetBonesPerVertex()[0]);
            pieces = FragmentGeometry.Cut(source, 2);
            Assert.AreEqual(2, pieces.Length);
            weights[5].boneIndex = 6;
            using var invalid = new NativeArray<BoneWeight1>(weights, Allocator.Temp);
            source.SetBoneWeights(sizes, invalid);
            var error = Assert.Throws<InvalidOperationException>(() => FragmentGeometry.Cut(source, 2));
            StringAssert.Contains("bone weights", error.Message);
        }

        [Test]
        public void BlendShapeWeldsCheckAllFramesAndIgnoreTinyPositionNoise()
        {
            source = Voxels(Vector3.one, true, Vector3Int.zero);
            var delta = new Vector3[source.vertexCount];
            delta[0] = Vector3.right * 1e-7f;
            source.AddBlendShapeFrame("Smile", 50f, delta, null, null);
            pieces = FragmentGeometry.Cut(source, 2);
            delta[0] = Vector3.right * .01f;
            source.AddBlendShapeFrame("Smile", 100f, delta, null, null);
            var error = Assert.Throws<InvalidOperationException>(() => FragmentGeometry.Cut(source, 2));
            StringAssert.Contains("Smile", error.Message);
            StringAssert.Contains("frame 1", error.Message);
        }

        [Test]
        public void ExteriorKeepsTangentHandednessVertexColorsAndAuxiliaryUvDimensions()
        {
            source = Voxels(Vector3.one, true, Vector3Int.zero);
            var colors = new Color[source.vertexCount];
            var tangents = new Vector4[source.vertexCount];
            var layer1 = new List<Vector3>();
            var layer5 = new List<Vector4>();
            var normals = source.normals;
            for (int i = 0; i < colors.Length; i++)
            {
                float u = i / (float)colors.Length;
                colors[i] = new Color(u, .3f, 1f - u, .8f);
                tangents[i] = Mathf.Abs(normals[i].x) > .5f ? Vector3.up : Vector3.right;
                tangents[i].w = -1f;
                layer1.Add(new Vector3(1, 2, u));
                layer5.Add(new Vector4(3, u, 4, 1f - u));
            }
            source.colors = colors;
            source.tangents = tangents;
            source.SetUVs(1, layer1);
            source.SetUVs(5, layer5);
            var ix = source.triangles;
            pieces = FragmentGeometry.Cut(source, 2);
            foreach (var piece in pieces)
            {
                var mesh = piece.Mesh;
                Assert.AreEqual(3, mesh.GetVertexAttributeDimension(VertexAttribute.TexCoord1));
                Assert.AreEqual(4, mesh.GetVertexAttributeDimension(VertexAttribute.TexCoord5));
                Assert.IsFalse(mesh.HasVertexAttribute(VertexAttribute.TexCoord6));
                Assert.IsFalse(mesh.HasVertexAttribute(VertexAttribute.TexCoord7));
                var color = mesh.colors;
                var basis = mesh.tangents;
                var uv1 = new List<Vector3>();
                var uv5 = new List<Vector4>();
                mesh.GetUVs(1, uv1);
                mesh.GetUVs(5, uv5);
                for (int i = 0; i < piece.ExteriorVertexCount; i++)
                {
                    var w = piece.Barycentrics[i];
                    int start = piece.SourceTriangles[i] * 3;
                    int a = ix[start], b = ix[start + 1], c = ix[start + 2];
                    Assert.AreEqual(tangents[a], basis[i]);
                    Assert.AreEqual(colors[a] * w.x + colors[b] * w.y + colors[c] * w.z, color[i]);
                    Assert.AreEqual(layer1[a] * w.x + layer1[b] * w.y + layer1[c] * w.z, uv1[i]);
                    Assert.AreEqual(layer5[a] * w.x + layer5[b] * w.y + layer5[c] * w.z, uv5[i]);
                }
            }
        }

        [TestCase(6)]
        [TestCase(7)]
        public void ReservedChannelsCannotBeSilentlyReplaced(int slot)
        {
            source = Voxels(Vector3.one, true, Vector3Int.zero);
            var before = new List<Vector2>(source.uv);
            source.SetUVs(slot, before);
            var error = Assert.Throws<ArgumentException>(() => FragmentGeometry.Cut(source, 2));
            StringAssert.Contains("reserved", error.Message);
            var after = new List<Vector2>();
            source.GetUVs(slot, after);
            CollectionAssert.AreEqual(before, after);
        }

        [Test]
        public void SeparateLegsNeverBridgeTheGapAndAnUntouchedShellHasAnEmptyCapSlot()
        {
            var cells = new List<Vector3Int> { new(1, 4, 0), new(5, 4, 0) };
            for (int i = 0; i < 5; i++)
            {
                cells.Add(new Vector3Int(0, i, 0));
                cells.Add(new Vector3Int(2, i, 0));
            }
            source = Voxels(Vector3.one, false, cells.ToArray());
            pieces = FragmentGeometry.Cut(source, 3);
            Assert.AreEqual(4, pieces.Length);
            int untouched = 0;
            float volume = 0;
            foreach (var piece in pieces)
            {
                volume += CheckClosed(piece.Mesh);
                var caps = piece.Mesh.GetTriangles(2);
                var points = piece.Mesh.vertices;
                if (caps.Length == 0)
                {
                    Assert.AreEqual(piece.ExteriorVertexCount, piece.Mesh.vertexCount);
                    untouched++;
                }
                for (int i = 0; i < caps.Length; i += 3)
                {
                    float x = points[caps[i]].x + piece.Center.x;
                    for (int k = 1; k < 3; k++)
                        Assert.AreEqual(x < 1.5f, points[caps[i + k]].x + piece.Center.x < 1.5f);
                }
            }
            Assert.AreEqual(1, untouched);
            Assert.AreEqual(12f, volume, 1e-4f);
        }

        [Test]
        public void ConcaveContourKeepsItsRecess()
        {
            source = Voxels(new Vector3(1, 1, 4), true, Vector3Int.zero, Vector3Int.right, Vector3Int.up);
            pieces = FragmentGeometry.Cut(source, 2);
            Assert.AreEqual(2, pieces.Length);
            foreach (var piece in pieces)
            {
                Assert.AreEqual(6f, CheckClosed(piece.Mesh), 1e-4f);
                var caps = piece.Mesh.GetTriangles(2);
                var vertices = piece.Mesh.vertices;
                float area = 0;
                for (int i = 0; i < caps.Length; i += 3)
                {
                    var a = vertices[caps[i]];
                    var b = vertices[caps[i + 1]];
                    var c = vertices[caps[i + 2]];
                    var center = (a + b + c) / 3f + piece.Center;
                    Assert.IsFalse(center.x > 1f && center.y > 1f);
                    area += Vector3.Cross(b - a, c - a).magnitude * .5f;
                }
                Assert.AreEqual(3f, area, 1e-5f);
            }
        }

        [Test]
        public void CoplanarRingMovesTheCutAndPreservesWinding()
        {
            source = Voxels(new Vector3(1, 1, 3), true, Vector3Int.zero, new Vector3Int(0, 0, 1));
            pieces = FragmentGeometry.Cut(source, 2);
            float sum = 0;
            foreach (var piece in pieces)
            {
                sum += CheckClosed(piece.Mesh);
                var vertices = piece.Mesh.vertices;
                foreach (int index in piece.Mesh.GetTriangles(2))
                    Assert.Greater(Mathf.Abs(vertices[index].z + piece.Center.z - 3f), 1e-4f);
            }
            Assert.AreEqual(6f, sum, 1e-4f);
        }

        [Test]
        public void NestedContoursAreReportedInsteadOfFillingTheHole()
        {
            var cells = new List<Vector3Int>();
            for (int x = 0; x < 3; x++)
                for (int y = 0; y < 3; y++)
                    if (x != 1 || y != 1) cells.Add(new Vector3Int(x, y, 0));
            source = Voxels(new Vector3(1, 1, 6), false, cells.ToArray());
            var error = Assert.Throws<InvalidOperationException>(() => pieces = FragmentGeometry.Cut(source, 2));
            StringAssert.Contains("hole", error.Message);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void OpenOrReversedFaceCannotProduceAnAsset(bool reversed)
        {
            source = Voxels(Vector3.one, true, Vector3Int.zero);
            var indices = source.triangles;
            if (reversed) (indices[0], indices[1]) = (indices[1], indices[0]);
            else Array.Resize(ref indices, indices.Length - 3);
            source.triangles = indices;
            var error = Assert.Throws<InvalidOperationException>(() => pieces = FragmentGeometry.Cut(source, 2));
            StringAssert.Contains(reversed ? "inconsistent" : "Open", error.Message);
        }

        internal static float CheckClosed(Mesh mesh)
        {
            var edges = new HashSet<(Vector3, Vector3)>();
            var p = mesh.vertices;
            var ix = mesh.triangles;
            float volume = 0;
            for (int i = 0; i < ix.Length; i += 3)
            {
                var a = p[ix[i]];
                var b = p[ix[i + 1]];
                var c = p[ix[i + 2]];
                Assert.Greater(Vector3.Cross(b - a, c - a).sqrMagnitude, 0f);
                Assert.IsTrue(edges.Add((a, b)) && edges.Add((b, c)) && edges.Add((c, a)));
                volume += Vector3.Dot(a, Vector3.Cross(b, c)) / 6f;
            }
            foreach (var (a, b) in edges) Assert.IsTrue(edges.Contains((b, a)));
            Assert.Greater(volume, 0);
            return volume;
        }

        /// <summary>Each quad has its own render vertices with a UV seam and a hard normal.</summary>
        internal static Mesh Voxels(Vector3 scale, bool textured, params Vector3Int[] cells)
        {
            var occupied = new HashSet<Vector3Int>(cells);
            var vertices = new List<Vector3>();
            var normals = new List<Vector3>();
            var tex = new List<Vector2>();
            var weights = new List<BoneWeight>();
            var slots = new[] { new List<int>(), new List<int>() };
            foreach (var cell in cells)
                for (int axis = 0; axis < 3; axis++)
                    for (int sign = -1; sign <= 1; sign += 2)
                    {
                        var direction = Vector3Int.zero;
                        direction[axis] = sign;
                        if (occupied.Contains(cell + direction)) continue;
                        int start = vertices.Count;
                        foreach (var uv in new[] { Vector2.zero, Vector2.right, Vector2.one, Vector2.up })
                        {
                            Vector3 p = cell;
                            if (sign > 0) p[axis]++;
                            p[(axis + 1) % 3] += uv.x;
                            p[(axis + 2) % 3] += uv.y;
                            vertices.Add(Vector3.Scale(scale, p));
                            normals.Add(direction);
                            tex.Add(uv);
                            weights.Add(new BoneWeight { boneIndex0 = 1, weight0 = .7f, boneIndex1 = 0, weight1 = .3f });
                        }
                        var slot = slots[axis % 2];
                        foreach (int index in sign > 0 ? new[] { 0, 1, 2, 0, 2, 3 } : new[] { 0, 2, 1, 0, 3, 2 })
                            slot.Add(start + index);
                    }
            var mesh = new Mesh { bindposes = new[] { Matrix4x4.identity, Matrix4x4.identity } };
            mesh.SetVertices(vertices);
            mesh.SetNormals(normals);
            if (textured) mesh.SetUVs(0, tex);
            mesh.boneWeights = weights.ToArray();
            mesh.subMeshCount = 2;
            mesh.SetTriangles(slots[0], 0);
            mesh.SetTriangles(slots[1], 1);
            return mesh;
        }
    }
}
