// Synthetic, separately animated shells make cross-shell interpolation and cut-only mapping errors observable.
using System;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Yu5h1Lib.Tests
{
    public sealed class FragmentVoronoiBindingTests
    {
        private static readonly Vector3[] Points =
        {
            new(.25f, .25f, .125f), new(.375f, .25f, .125f), new(.25f, .25f, .25f)
        };

        private readonly List<Mesh> meshes = new();
        private SkinnedMeshRenderer skin;
        private Transform left, right;
        private GameObject host;

        [SetUp]
        public void SetUp()
        {
            host = new GameObject("Interior binding");
            skin = host.AddComponent<SkinnedMeshRenderer>();
            left = new GameObject("Left").transform;
            right = new GameObject("Right").transform;
            left.SetParent(host.transform, false);
            right.SetParent(host.transform, false);
            var far = new Vector3(.25f, .25f, -.01f);
            var l = new BoneWeight { boneIndex0 = 0, weight0 = 1f };
            var r = new BoneWeight { boneIndex0 = 1, weight0 = 1f };
            var blend = new BoneWeight { boneIndex0 = 0, weight0 = .5f, boneIndex1 = 1, weight1 = .5f };
            var source = new Mesh
            {
                vertices = new[]
                {
                    Vector3.zero, Vector3.right, Vector3.up, Vector3.forward,
                    far, far + Vector3.right, far + Vector3.up, far + Vector3.back
                },
                triangles = new[]
                {
                    0, 2, 1, 0, 1, 3, 0, 3, 2, 1, 2, 3,
                    4, 5, 6, 4, 7, 5, 4, 6, 7, 5, 7, 6
                },
                bindposes = new[] { Matrix4x4.identity, Matrix4x4.identity },
                boneWeights = new[] { l, l, l, blend, r, r, r, r }
            };
            meshes.Add(source);
            source.RecalculateNormals();
            skin.rootBone = host.transform;
            skin.bones = new[] { left, right };
            skin.sharedMesh = source;
        }

        [TearDown]
        public void TearDown()
        {
            Object.DestroyImmediate(host);
            foreach (var mesh in meshes) Object.DestroyImmediate(mesh);
            meshes.Clear();
        }

        private MeshFilter Cut(Vector3 pivot, Vector3[] points, int shell = 0)
        {
            var group = new GameObject("Group");
            group.transform.SetParent(host.transform, false);
            group.SetActive(false);
            var piece = GameObject.CreatePrimitive(PrimitiveType.Cube);
            piece.transform.SetParent(group.transform, false);
            piece.transform.localPosition = pivot;
            Object.DestroyImmediate(piece.GetComponent<BoxCollider>());
            var renderer = piece.GetComponent<MeshRenderer>();
            renderer.sharedMaterials = new[] { renderer.sharedMaterial, renderer.sharedMaterial };
            var mesh = new Mesh { vertices = Array.ConvertAll(points, p => p - pivot), subMeshCount = 2 };
            meshes.Add(mesh);
            mesh.SetTriangles(Array.Empty<int>(), 0);
            mesh.SetTriangles(new[] { 0, 1, 2 }, 1);
            mesh.RecalculateNormals();
            FragmentSkinMap.WriteSourceMap(mesh, new[] { ~shell, ~shell, ~shell }, points, 0, true);
            var filter = piece.GetComponent<MeshFilter>();
            filter.sharedMesh = mesh;
            return filter;
        }

        private FragmentSkinMap Bake(MeshFilter filter) =>
            FragmentSkinMap.Create(skin.sharedMesh, filter.transform.parent.gameObject);

        private static Vector3 Vertex(MeshFilter piece, int index) =>
            piece.transform.TransformPoint(piece.sharedMesh.vertices[index]);

        [Test]
        public void CutOnlyGroupsShareBindingsAndFollowBothBonesWithoutSamplingTheCloserSecondShell()
        {
            var a = Cut(Vector3.zero, Points);
            var b = Cut(new Vector3(.17f, -.03f, .123f), Points);
            var map = JsonUtility.FromJson<FragmentSkinMap>(JsonUtility.ToJson(Bake(a)));
            var other = Bake(b);
            var ids = new List<int>();
            var positions = new List<Vector3>();
            Assert.IsTrue(FragmentSkinMap.TryReadSourceMap(a.sharedMesh, ids, positions, out int exterior, out bool fit));
            Assert.AreEqual(0, exterior);
            Assert.IsTrue(fit);
            CollectionAssert.AreEqual(new[] { -1, -1, -1 }, ids);
            CollectionAssert.AreEqual(Points, positions);
            Assert.IsFalse(map.TryGetInteriorBinding(0, -1, out _, out _, out _, out _, out _));
            for (int i = 0; i < Points.Length; i++)
            {
                Assert.IsTrue(map.TryGetInteriorBinding(0, i, out int x, out int y, out int z, out int d, out var w));
                Assert.IsTrue(other.TryGetInteriorBinding(0, i, out int u, out int v, out int t, out int e, out var s));
                CollectionAssert.AreEquivalent(new[] { 0, 1, 2, 3 }, new[] { x, y, z, d });
                CollectionAssert.AreEqual(new[] { x, y, z, d }, new[] { u, v, t, e });
                Assert.AreEqual(w, s);
                Assert.Greater(Mathf.Min(w.x, w.y, w.z, w.w), 0f);
                Assert.AreEqual(1f, w.x + w.y + w.z + w.w, 1e-6f);
            }
            using var first = new FragmentSkinPiece(a, map, 0);
            using var second = new FragmentSkinPiece(b, other, 0);
            using var pose = new FragmentSkinPose(skin);
            foreach (var move in new[] { Vector3.zero, Vector3.up * .2f, Vector3.left * .3f })
            {
                left.localPosition = move;
                right.localPosition = -move;
                pose.Capture(skin);
                first.Apply(pose);
                second.Apply(pose);
                for (int i = 0; i < Points.Length; i++)
                {
                    var expected = Points[i] + move * (1f - Points[i].z);
                    Assert.Less(Vector3.Distance(expected, Vertex(a, i)), 1e-5f);
                    Assert.Less(Vector3.Distance(Vertex(a, i), Vertex(b, i)), 1e-5f);
                }
                var normal = Vector3.Cross(Vertex(a, 1) - Vertex(a, 0), Vertex(a, 2) - Vertex(a, 0)).normalized;
                foreach (var n in a.sharedMesh.normals) Assert.Greater(Vector3.Dot(n, normal), .9999f);
            }
        }

        [Test]
        public void ShellOrdinalSelectsTheSecondClosedPart()
        {
            var points = Array.ConvertAll(Points, p => new Vector3(p.x + .1f, p.y + .1f, -p.z));
            var map = Bake(Cut(Vector3.zero, points, 4));
            Assert.IsTrue(map.TryGetInteriorBinding(0, 1, out int a, out int b, out int c, out int d, out _));
            CollectionAssert.AreEquivalent(new[] { 4, 5, 6, 7 }, new[] { a, b, c, d });
        }

        [Test]
        public void CollapsedCutLeavesLastPoseIntactAndCanRetry()
        {
            var cut = Cut(Vector3.zero, Points);
            using var piece = new FragmentSkinPiece(cut, Bake(cut), 0);
            using var pose = new FragmentSkinPose(skin);
            pose.Capture(skin);
            piece.Apply(pose);
            var vertices = cut.sharedMesh.vertices;
            var center = cut.transform.localPosition;
            right.localPosition = Vector3.back * 2f;
            pose.Capture(skin);
            Assert.IsFalse(piece.TryApply(pose, FragmentMotion.Procedural, out var reason));
            StringAssert.Contains("collapsed cut", reason);
            Assert.AreEqual(center, cut.transform.localPosition);
            CollectionAssert.AreEqual(vertices, cut.sharedMesh.vertices);
            right.localPosition = Vector3.right;
            pose.Capture(skin);
            piece.Apply(pose);
            Assert.Less(Vector3.Distance(Points[0] + Vector3.right * .0625f, Vertex(cut, 0)), 1e-5f);
        }

        [Test]
        public void InvalidTagsExteriorInteriorsAndOutOfShellPositionsFailClosed()
        {
            var cut = Cut(Vector3.zero, Points);
            var tags = new List<Vector4>();
            cut.sharedMesh.GetUVs(6, tags);
            var header = tags[0];
            header.w = 34871f;
            tags[0] = header;
            cut.sharedMesh.SetUVs(6, tags);
            Assert.Throws<ArgumentException>(() => Bake(cut));
            var invalid = new Mesh { vertices = Points };
            meshes.Add(invalid);
            Assert.Throws<ArgumentException>(() =>
                FragmentSkinMap.WriteSourceMap(invalid, new[] { -1, -1, -1 }, Points, 1));
            var outside = Cut(Vector3.zero, new[] { Vector3.one, Points[1], Points[2] });
            Assert.Throws<ArgumentException>(() => Bake(outside));
        }

        [Test]
        public void LegacyTriangleOnlyDataStillInterpretsZeroExteriorAsManual()
        {
            var map = JsonUtility.FromJson<FragmentSkinMap>(
                "{\"_vertexCount\":8,\"_pieces\":[{\"ExteriorCount\":0,\"Vertices\":[" +
                "{\"A\":0,\"Weights\":{\"x\":1}},{\"A\":1,\"Weights\":{\"x\":1}},{\"A\":2,\"Weights\":{\"x\":1}}]}]}");
            var cut = Cut(Vector3.zero, Points);
            Assert.IsFalse(map.TryGetInteriorBinding(0, 0, out _, out _, out _, out _, out _));
            using var piece = new FragmentSkinPiece(cut, map, 0);
            using var pose = new FragmentSkinPose(skin);
            pose.Capture(skin);
            piece.Apply(pose);
            Assert.Less(Vector3.Distance(Vector3.right, Vertex(cut, 1)), 1e-5f);
            Assert.Less(Vector3.Distance(skin.sharedMesh.normals[0], cut.sharedMesh.normals[0]), 1e-5f);
        }
    }
}
