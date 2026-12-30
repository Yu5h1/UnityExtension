// Validate the same geometric contract on both sides of the mesh/skinned authoring boundary.
using System;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using Yu5h1Lib.EditorExtension;
using static Yu5h1Lib.Tests.FragmentGeometryTests;
using Object = UnityEngine.Object;
using Vertex = System.ValueTuple<int, UnityEngine.Vector3>;

namespace Yu5h1Lib.Tests
{
    public sealed class FragmentVoronoiGeometryTests
    {
        private readonly List<FragmentGeometry.Piece> owned = new();
        private Mesh source;

        [TearDown]
        public void CleanUp()
        {
            foreach (var piece in owned)
                if (piece.Mesh) Object.DestroyImmediate(piece.Mesh);
            owned.Clear();
            if (source) Object.DestroyImmediate(source);
        }

        private FragmentGeometry.Piece[] Cut(int count, bool skinned = true, int seed = 1234)
        {
            var pieces = FragmentGeometry.CutVoronoi(source, count, skinned, seed);
            owned.AddRange(pieces);
            return pieces;
        }

        [Test]
        public void SeedIsRepeatableAcrossRenderersAndChangesThePartition()
        {
            source = Voxels(Vector3.one, true, Vector3Int.zero);
            var first = Cut(16);
            var second = Cut(16, false);
            var other = Cut(16, true, 987);
            Assert.AreEqual(16, first.Length);
            Assert.AreEqual(first.Length, second.Length);
            Assert.AreNotEqual(first[0].Volume, other[0].Volume);
            for (int i = 0; i < first.Length; i++)
            {
                var a = first[i];
                var b = second[i];
                Assert.AreEqual(a.Center, b.Center);
                Assert.AreEqual(a.Volume, b.Volume);
                CollectionAssert.AreEqual(a.Mesh.vertices, b.Mesh.vertices);
                CollectionAssert.AreEqual(a.Mesh.triangles, b.Mesh.triangles);
                CollectionAssert.AreEqual(a.Mesh.uv, b.Mesh.uv);
                Assert.IsNull(b.SourceTriangles);
                Assert.IsNull(b.Barycentrics);
            }
        }

        [Test]
        public void EveryExteriorTriangleIsCoveredOnceAndObliqueCapsArePaired()
        {
            source = Voxels(Vector3.one, true, Vector3Int.zero);
            var points = source.vertices;
            var original = source.triangles;
            var tex = source.uv;
            var areas = new float[original.Length / 3];
            var caps = new Dictionary<(Vertex, Vertex, Vertex), (Vector3 Normal, Vector2 A, Vector2 B, Vector2 C)>();
            var normals = new List<Vector3>();
            double volume = 0;
            int internalPoints = 0;
            foreach (var piece in Cut(16))
            {
                var mesh = piece.Mesh;
                var vertices = mesh.vertices;
                var directions = mesh.normals;
                var uv = mesh.uv;
                Vertex Id(int i) => (piece.SourceTriangles[i], piece.Barycentrics[i]);
                Assert.AreEqual(3, mesh.subMeshCount);
                Assert.AreEqual(piece.Volume, CheckClosed(mesh), 1e-5);
                volume += piece.Volume;
                for (int i = 0; i < vertices.Length; i++)
                {
                    var (triangle, w) = Id(i);
                    var p = vertices[i] + piece.Center;
                    if (triangle < 0)
                    {
                        Assert.AreEqual(0, ~triangle);
                        Assert.GreaterOrEqual(i, piece.ExteriorVertexCount);
                        Assert.Less(Vector3.Distance(w, p), 1e-6f);
                        internalPoints++;
                        continue;
                    }
                    int a = original[3 * triangle], b = original[3 * triangle + 1], c = original[3 * triangle + 2];
                    Assert.AreEqual(1f, w.x + w.y + w.z, 1e-6f);
                    Assert.Less(Vector3.Distance(points[a] * w.x + points[b] * w.y + points[c] * w.z, p), 1e-6f);
                    if (i < piece.ExteriorVertexCount)
                        Assert.Less(Vector2.Distance(tex[a] * w.x + tex[b] * w.y + tex[c] * w.z, uv[i]), 1e-6f);
                }
                for (int slot = 0; slot < mesh.subMeshCount; slot++)
                {
                    var indices = mesh.GetTriangles(slot);
                    for (int i = 0; i < indices.Length; i += 3)
                    {
                        int a = indices[i], b = indices[i + 1], c = indices[i + 2];
                        var cross = Vector3.Cross(vertices[b] - vertices[a], vertices[c] - vertices[a]);
                        Assert.Greater(Vector3.Dot(cross, directions[a]), 0);
                        if (slot < 2)
                        {
                            int face = piece.SourceTriangles[a];
                            Assert.AreEqual(face, piece.SourceTriangles[b]);
                            Assert.AreEqual(face, piece.SourceTriangles[c]);
                            Assert.AreEqual(slot, face < source.GetIndexCount(0) / 3 ? 0 : 1);
                            areas[face] += cross.magnitude * .5f;
                            continue;
                        }
                        Assert.GreaterOrEqual(Math.Min(a, Math.Min(b, c)), piece.ExteriorVertexCount);
                        var reverse = (Id(a), Id(c), Id(b));
                        if (caps.TryGetValue(reverse, out var other))
                        {
                            Assert.AreEqual(-other.Normal, directions[a]);
                            Assert.AreEqual(other.A, uv[a]);
                            Assert.AreEqual(other.B, uv[c]);
                            Assert.AreEqual(other.C, uv[b]);
                            caps.Remove(reverse);
                        }
                        else caps.Add((Id(a), Id(b), Id(c)), (directions[a], uv[a], uv[b], uv[c]));
                        normals.Add(directions[a]);
                    }
                }
            }
            Assert.IsEmpty(caps);
            Assert.Greater(internalPoints, 0);
            Assert.AreEqual(1, volume, 1e-5);
            foreach (var area in areas) Assert.AreEqual(.5f, area, 1e-5f);
            // Require genuinely three-dimensional cuts, excluding parallel planes and extruded 2D cells.
            var first = normals[0];
            var second = normals.Find(n => Vector3.Cross(first, n).sqrMagnitude > .25f);
            var axis = Vector3.Cross(first, second);
            Assert.IsTrue(normals.Exists(n => Mathf.Abs(Vector3.Dot(axis, n)) > .25f));
        }

        [Test]
        public void FullyEnclosedCellsHaveNoFabricatedSourceTriangle()
        {
            source = Voxels(Vector3.one, true, Vector3Int.zero);
            var pieces = Cut(64);
            var cell = Array.Find(pieces, p => p.ExteriorVertexCount == 0);
            Assert.IsNotNull(cell);
            Assert.Greater(CheckClosed(cell.Mesh), 0);
            Assert.IsTrue(Array.TrueForAll(cell.SourceTriangles, t => t == ~0));
            Assert.AreEqual(0, cell.Mesh.GetIndexCount(0) + cell.Mesh.GetIndexCount(1));
            Assert.Greater(cell.Mesh.GetIndexCount(2), 0);
        }

        [Test]
        public void ConcaveShellAndDetachedBlockStaySeparateAndConserveVolume()
        {
            source = Voxels(new Vector3(1, 1, 2), true,
                new Vector3Int(0, 0, 0), new Vector3Int(1, 0, 0), new Vector3Int(2, 0, 0),
                new Vector3Int(0, 1, 0), new Vector3Int(2, 1, 0),
                new Vector3Int(0, 2, 0), new Vector3Int(2, 2, 0), new Vector3Int(5, 0, 0));
            var pieces = Cut(10);
            Assert.GreaterOrEqual(pieces.Length, 10);
            double near = 0, far = 0;
            foreach (var p in pieces)
            {
                Assert.AreEqual(CheckClosed(p.Mesh), p.Volume, 1e-5);
                if (p.Center.x > 4) far += p.Volume;
                else near += p.Volume;
            }
            Assert.AreEqual(14, near, 1e-4);
            Assert.AreEqual(2, far, 1e-5);
        }

        [Test]
        public void ExcessiveCountsAndOpenSurfacesAreRejectedBeforeOutput()
        {
            source = Voxels(Vector3.one, true, Vector3Int.zero);
            Assert.Throws<ArgumentOutOfRangeException>(() => Cut(0));
            Assert.Throws<ArgumentOutOfRangeException>(() => Cut(int.MaxValue));
            var indices = source.triangles;
            Array.Resize(ref indices, indices.Length - 3);
            source.triangles = indices;
            var error = Assert.Throws<InvalidOperationException>(() => Cut(4));
            StringAssert.Contains("Open", error.Message);
            Assert.IsEmpty(owned);
        }
    }
}
