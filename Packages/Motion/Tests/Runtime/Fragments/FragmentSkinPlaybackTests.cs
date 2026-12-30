// Two bones move a triangle whose cut contains both an edge midpoint and an interior point.
using System;
using System.Collections;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace Yu5h1Lib.Tests
{
    public sealed class FragmentSkinPlaybackTests
    {
        private readonly FragmentHit hit = new(Vector3.zero, Vector3.up);
        private readonly Vector3[] rest = { Vector3.zero, Vector3.right * 2, Vector3.up * 2 };
        private readonly Vector3 middle = new(0.5f, 1f, 0f);
        private Scene scene;
        private FragmentData data;
        private Mesh source, left, right;
        private Material material;
        private FragmentEffect first;
        private Transform bone;

        [SetUp]
        public void SetUp()
        {
            scene = SceneManager.CreateScene("Fragment skin " + Guid.NewGuid());
            var template = new GameObject("Pieces");
            SceneManager.MoveGameObjectToScene(template, scene);
            template.SetActive(false);
            var cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
            material = cube.GetComponent<MeshRenderer>().sharedMaterial;
            Object.Destroy(cube);
            data = ScriptableObject.CreateInstance<FragmentData>();
            source = new Mesh
            {
                vertices = rest,
                triangles = new[] { 0, 1, 2 },
                uv = new[] { Vector2.zero, Vector2.right, Vector2.up },
                bindposes = new[] { Matrix4x4.identity, Matrix4x4.identity },
                boneWeights = new[] { Weight(0), Weight(1), Weight(0) }
            };
            source.RecalculateNormals();
            source.RecalculateTangents();
            left = Piece(template, false, new[] { rest[0], Vector3.right, middle, rest[2] }, new[] { 0, 1, 2, 0, 2, 3 });
            right = Piece(template, true, new[] { Vector3.right, rest[1], rest[2], middle }, new[] { 0, 1, 3, 1, 2, 3 });
            first = Host(out bone);
            data.Configure(first.Source, template);
        }

        private static BoneWeight Weight(int index) => new() { boneIndex0 = index, weight0 = 1f };

        private Mesh Piece(GameObject template, bool transformed, Vector3[] points, int[] triangles)
        {
            var filter = GameObjectUtility.Create<MeshFilter>(template.transform);
            var piece = filter.transform;
            if (transformed)
            {
                piece.localRotation = Quaternion.Euler(0, 0, 30);
                piece.localPosition = Vector3.right;
                piece.localScale = new Vector3(2, 1, 1);
            }
            var uv = Array.ConvertAll(points, p => (Vector2)p * 0.5f);
            var mesh = new Mesh { vertices = Array.ConvertAll(points, p => piece.InverseTransformPoint(p)), triangles = triangles, uv = uv };
            mesh.RecalculateNormals();
            mesh.RecalculateTangents();
            filter.sharedMesh = mesh;
            filter.gameObject.AddComponent<MeshRenderer>().sharedMaterial = material;
            return mesh;
        }

        private FragmentEffect Host(out Transform moving)
        {
            var skin = GameObjectUtility.Create<SkinnedMeshRenderer>();
            SceneManager.MoveGameObjectToScene(skin.gameObject, scene);
            skin.transform.SetPositionAndRotation(new Vector3(2, -1, 3), Quaternion.Euler(12, 30, 7));
            moving = new GameObject("Moving").transform;
            moving.SetParent(skin.transform, false);
            skin.rootBone = skin.transform;
            skin.bones = new[] { skin.transform, moving };
            skin.sharedMesh = source;
            skin.sharedMaterial = material;
            var effect = skin.gameObject.AddComponent<FragmentEffect>();
            effect.Configure(skin, data, FragmentMotion.Procedural);
            effect.Hold = true;
            effect.SetPool(1, 2, 2);
            return effect;
        }

        [UnityTearDown]
        public IEnumerator CleanUp()
        {
            if (scene.isLoaded) yield return SceneManager.UnloadSceneAsync(scene);
            Object.Destroy(data);
            Object.Destroy(source);
            Object.Destroy(left);
            Object.Destroy(right);
        }

        private static MeshFilter Filter(GameObject root, int i) => root.transform.GetChild(i).GetComponent<MeshFilter>();

        private void CheckPose(GameObject root, Transform origin, Vector3 delta)
        {
            var a = Filter(root, 0);
            var b = Filter(root, 1);
            Vector3 At(MeshFilter filter, int i) => filter.transform.TransformPoint(filter.sharedMesh.vertices[i]);
            void Close(Vector3 actual, Vector3 point) =>
                Assert.Less(Vector3.Distance(actual, origin.TransformPoint(point)), 0.00002f);
            Close(At(a, 0), rest[0]);
            Close(At(b, 1), rest[1] + delta);
            Close(At(a, 3), rest[2]);
            Close(At(b, 2), rest[2]);
            Close(At(a, 1), Vector3.right + 0.5f * delta);
            Close(At(b, 0), Vector3.right + 0.5f * delta);
            Close(At(a, 2), middle + 0.25f * delta);
            Close(At(b, 3), middle + 0.25f * delta);
            CollectionAssert.AreEqual(right.uv, b.sharedMesh.uv);
            CollectionAssert.AreEqual(right.triangles, b.sharedMesh.triangles);
        }

        [Test]
        public void OneCaptureAcrossGroupsSurvivesDisableAndConcurrentPoses()
        {
            var second = Host(out var otherBone);
            var original = left.vertices;
            first.AdditionalGroups = new[] { new FragmentGroupSettings { Data = data, Motion = FragmentMotion.Procedural } };
            Assert.IsTrue(first.Prepare(), first.LastError);
            Assert.AreEqual(0, first.SkinCaptureCount);
            var offset = new Vector3(0, 0.2f, 1);
            bone.localPosition = offset;
            Assert.IsTrue(first.TryPlay(hit, out var one, () =>
            {
                bone.localPosition = Vector3.down;
                first.gameObject.SetActive(false);
            }), first.LastError);
            Assert.AreEqual(1, first.SkinCaptureCount);
            otherBone.localPosition = Vector3.up;
            Assert.IsTrue(second.TryPlay(hit, out var two), second.LastError);
            var borrowed = Filter(one.Root, 0).sharedMesh;
            Assert.AreNotSame(left, borrowed);
            Assert.AreNotSame(borrowed, Filter(one.GetGroup(1).Root, 0).sharedMesh);
            Assert.AreNotSame(borrowed, Filter(two.Root, 0).sharedMesh);
            CheckPose(one.Root, first.transform, offset);
            CheckPose(one.GetGroup(1).Root, first.transform, offset);
            CheckPose(two.Root, second.transform, Vector3.up);
            Assert.IsTrue(one.Cancel());
            first.gameObject.SetActive(true);
            first.Source = second.Source;
            otherBone.localPosition = Vector3.back;
            Assert.IsTrue(first.TryPlay(hit, out var next), first.LastError);
            Assert.AreSame(borrowed, Filter(next.Root, 0).sharedMesh);
            CheckPose(next.Root, second.transform, Vector3.back);
            CheckPose(two.Root, second.transform, Vector3.up);
            CollectionAssert.AreEqual(rest, source.vertices);
            CollectionAssert.AreEqual(original, left.vertices);
            Assert.IsTrue(next.Cancel());
            Assert.IsTrue(two.Cancel());
            Assert.AreEqual(0, second.ActiveCount);
        }

        private void ConfigureBlendedCut()
        {
            var blended = new BoneWeight { boneIndex0 = 0, weight0 = 0.5f, boneIndex1 = 1, weight1 = 0.5f };
            source.Clear();
            source.vertices = new[] { rest[0], rest[1], rest[2], rest[0], rest[1], rest[2] };
            source.triangles = new[] { 0, 1, 2, 3, 4, 5 };
            source.uv = new[] { Vector2.zero, Vector2.right, Vector2.up, Vector2.zero, Vector2.right, Vector2.up };
            source.bindposes = new[] { Matrix4x4.identity, Matrix4x4.identity };
            source.boneWeights = new[] { Weight(0), Weight(0), Weight(0), Weight(0), blended, Weight(0) };
            source.RecalculateNormals();
            source.RecalculateTangents();
            left.Clear();
            left.vertices = new[] { rest[0], Vector3.right, rest[2], rest[0], Vector3.right, rest[2] };
            left.uv = Array.ConvertAll(left.vertices, p => (Vector2)p * 0.5f);
            left.subMeshCount = 2;
            left.SetTriangles(new[] { 0, 1, 2 }, 0);
            left.SetTriangles(new[] { 3, 5, 4 }, 1);
            left.RecalculateNormals();
            left.RecalculateTangents();
            var half = new Vector3(0.5f, 0.5f, 0f);
            FragmentSkinMap.WriteSourceMap(left, new[] { 1, 1, 1, 1, 1, 1 },
                new[] { Vector3.right, half, Vector3.forward, Vector3.right, half, Vector3.forward }, 3);
            Filter(data.Template, 0).GetComponent<MeshRenderer>().sharedMaterials = new[] { material, material };
            data.Configure(first.Source, data.Template);
        }

        [Test]
        public void CollapsedCutWithoutSourceNormalsOrTangentsFailsBeforeCommit()
        {
            ConfigureBlendedCut();
            source.normals = Array.Empty<Vector3>();
            source.tangents = Array.Empty<Vector4>();
            Assert.IsEmpty(source.normals);
            Assert.IsEmpty(source.tangents);
            first.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            var weights = source.boneWeights;
            weights[4] = Weight(1);
            source.boneWeights = weights;
            bone.localPosition = -rest[1];
            Assert.IsFalse(first.TryPlay(hit, out _, () => first.gameObject.SetActive(false)));
            StringAssert.Contains("collapsed cut", first.LastError);
            Assert.IsTrue(first.gameObject.activeSelf);
            Assert.AreEqual(0, first.ActiveCount);
            bone.localPosition = Vector3.zero;
            Assert.IsTrue(first.TryPlay(hit, out var play), first.LastError);
            Assert.Less(Filter(play.Root, 0).sharedMesh.normals[3].z, -0.9999f);
            Assert.IsTrue(play.Cancel());
        }

        [Test]
        public void ExplicitFaceUsesBlendedWeightsAndUpdatesOnlyTheCutNormals()
        {
            ConfigureBlendedCut();
            foreach (float distance in new[] { 2f, -3f })
            {
                bone.localPosition = Vector3.forward * distance;
                Assert.IsTrue(first.TryPlay(hit, out var play), first.LastError);
                var filter = Filter(play.Root, 0);
                var mesh = filter.sharedMesh;
                var p = mesh.vertices;
                var expected = first.transform.TransformPoint(Vector3.right + Vector3.forward * (0.25f * distance));
                Assert.Less(Vector3.Distance(filter.transform.TransformPoint(p[1]), expected), 0.00002f);
                Assert.AreEqual(p[1], p[4]);
                var normal = Vector3.Cross(p[5] - p[3], p[4] - p[3]).normalized;
                Assert.Greater(Vector3.Dot(mesh.normals[0], Vector3.forward), 0.9999f);
                Assert.Greater(Vector3.Dot(mesh.normals[3], normal), 0.9999f);
                Assert.Less(Mathf.Abs(Vector3.Dot(mesh.tangents[3], normal)), 0.00002f);
                Assert.AreEqual(2, filter.GetComponent<MeshRenderer>().sharedMaterials.Length);
                Assert.IsTrue(play.Cancel());
            }
        }

        [UnityTest]
        public IEnumerator FittedParticlesReuseCapacityAndIgnorePreviousPoseReadbacks()
        {
            if (!SystemInfo.supportsComputeShaders || !SystemInfo.supportsAsyncGPUReadback)
                Assert.Ignore("Compute shaders and async readback required.");
            ConfigurePhysicalPieces();
            var other = Filter(data.Template, 1);
            other.gameObject.SetActive(false);
            other.transform.SetParent(null, false);
            var piece = Filter(data.Template, 0);
            EnableParticleFit();
            var floor = GameObject.CreatePrimitive(PrimitiveType.Cube);
            SceneManager.MoveGameObjectToScene(floor, scene);
            floor.transform.position = Vector3.down * 100f;
            var world = floor.AddComponent<FragmentParticleWorld>();
            Assert.IsTrue(world.Configure(1, floor.GetComponent<BoxCollider>()));
            first.Motion = FragmentMotion.PhysicsParticles;
            first.ParticleWorld = world;
            first.Speed = first.Spin = 0f;
            Assert.IsTrue(first.Prepare(), first.LastError);
            Assert.AreEqual(1, world.ReservedCount);
            var sizes = new[] { 1f, 1.4f, 1.42f, 1f, 1.4f };
            var refits = new[] { 0, 1, 1, 2, 3 };
            GameObject borrowed = null;
            for (int i = 0; i < sizes.Length; ++i)
            {
                bone.localScale = Vector3.one * sizes[i];
                bone.localPosition = Vector3.right * (i % 2 == 0 ? 5f : -5f);
                Assert.IsTrue(first.TryPlay(hit, out var play), first.LastError);
                if (i == 0) borrowed = play.Root;
                Assert.AreSame(borrowed, play.Root);
                Assert.AreEqual(refits[i], world.RefitCount);
                Assert.AreEqual(1, world.ActiveCount);
                Assert.AreEqual(1, world.ReservedCount);
                var body = Filter(play.Root, 0);
                float width = piece.GetComponent<BoxCollider>().size.x * (i == 2 ? sizes[1] : sizes[i]);
                Assert.AreEqual(width, body.GetComponent<BoxCollider>().size.x, 0.00002f);
                float x = bone.TransformPoint(piece.transform.localPosition).x;
                int step = world.StepCount;
                float timeout = Time.realtimeSinceStartup + 5f;
                while (world.ReadbackStep < step + 2 && Time.realtimeSinceStartup < timeout)
                {
                    yield return null;
                    Assert.AreEqual(x, body.transform.position.x, 0.005f);
                }
                Assert.GreaterOrEqual(world.ReadbackStep, step + 2, world.LastError);
                Assert.IsTrue(play.Cancel());
                Assert.AreEqual(0, world.ActiveCount);
                Assert.AreEqual(1, world.ReservedCount);
            }
        }

        private void EnableParticleFit()
        {
            foreach (Transform piece in data.Template.transform)
            {
                var mesh = piece.GetComponent<MeshFilter>().sharedMesh;
                piece.GetComponent<MeshRenderer>().sharedMaterials = new[] { material, material };
                mesh.subMeshCount = 2;
                mesh.SetTriangles(Array.Empty<int>(), 1);
                FragmentSkinMap.WriteSourceMap(mesh, new int[mesh.vertexCount],
                    Array.ConvertAll(mesh.uv, uv => new Vector3(1f - uv.x - uv.y, uv.x, uv.y)), mesh.vertexCount, true);
            }
            data.Configure(first.Source, data.Template);
        }

        [Test]
        public void RefittedGroupReturnsAllSlotsWhenAnotherRequiredGroupFails()
        {
            if (!SystemInfo.supportsComputeShaders || !SystemInfo.supportsAsyncGPUReadback)
                Assert.Ignore("Compute shaders and async readback required.");
            ConfigurePhysicalPieces();
            var fixedData = ScriptableObject.CreateInstance<FragmentData>();
            try
            {
                fixedData.Configure(first.Source, data.Template);
                EnableParticleFit();
                var floor = GameObject.CreatePrimitive(PrimitiveType.Cube);
                SceneManager.MoveGameObjectToScene(floor, scene);
                var world = floor.AddComponent<FragmentParticleWorld>();
                Assert.IsTrue(world.Configure(4, floor.GetComponent<BoxCollider>()));
                first.Motion = FragmentMotion.PhysicsParticles;
                first.ParticleWorld = world;
                first.AdditionalGroups = new[]
                {
                    new FragmentGroupSettings { Data = fixedData, Motion = FragmentMotion.PhysicsParticles, ParticleWorld = world }
                };
                Assert.IsTrue(first.Prepare(), first.LastError);
                bone.localScale = Vector3.one * 1.4f;
                Assert.IsFalse(first.TryPlay(hit, out _, () => first.gameObject.SetActive(false)));
                StringAssert.Contains("four-point proxy", first.LastError);
                Assert.IsTrue(first.gameObject.activeSelf);
                Assert.AreEqual(2, world.RefitCount);
                Assert.AreEqual(0, world.ActiveCount);
                Assert.AreEqual(4, world.ReservedCount);
                Assert.AreEqual(1, first.GetAvailableCount(0));
                Assert.AreEqual(1, first.GetAvailableCount(1));
                bone.localScale = Vector3.one;
                Assert.IsTrue(first.TryPlay(hit, out var play), first.LastError);
                Assert.AreEqual(4, world.RefitCount);
                Assert.AreEqual(4, world.ActiveCount);
                Assert.IsTrue(play.Cancel());
                Assert.AreEqual(0, world.ActiveCount);
                Assert.AreEqual(4, world.ReservedCount);
            }
            finally { Object.Destroy(fixedData); }
        }

        [Test]
        public void RigidbodyFitsTheAnimatedFrameAndRestoresTheAuthoredBoxOnReuse()
        {
            ConfigurePhysicalPieces();
            bone.SetLocalPositionAndRotation(Vector3.back, Quaternion.Euler(21f, -47f, 15f));
            bone.localScale = Vector3.one * 1.4f;
            Assert.IsTrue(first.TryPlay(hit, out var play), first.LastError);
            CheckPhysicalPose(play.Root, true);
            var borrowed = Filter(play.Root, 0);
            var proxy = borrowed.GetComponent<BoxCollider>();
            proxy.center = Vector3.down;
            proxy.size = Vector3.one * 3f;
            Assert.IsTrue(play.Cancel());
            bone.SetLocalPositionAndRotation(Vector3.up, Quaternion.Euler(43f, 22f, 120f));
            bone.localScale = Vector3.one;
            Assert.IsTrue(first.TryPlay(hit, out var next), first.LastError);
            Assert.AreSame(borrowed, Filter(next.Root, 0));
            CheckPhysicalPose(next.Root, true);
            Assert.IsTrue(next.Cancel());
        }

        [Test]
        public void CollapsedSkinRejectsTheHitWithoutHidingTheSource()
        {
            ConfigurePhysicalPieces();
            source.boneWeights = new[] { Weight(0), Weight(1), Weight(0) };
            bone.localPosition = -rest[1];
            Assert.IsFalse(first.TryPlay(hit, out _, () => first.gameObject.SetActive(false)));
            StringAssert.Contains("collapsed", first.LastError);
            Assert.IsTrue(first.gameObject.activeSelf);
            Assert.AreEqual(0, first.ActiveCount);
            bone.localPosition = Vector3.up;
            Assert.IsTrue(first.TryPlay(hit, out var next), first.LastError);
            CheckPose(next.Root, first.transform, bone.localPosition);
            Assert.IsTrue(next.Cancel());
        }

        [Test]
        public void HybridRejectsDeformedGpuProxyBeforeCommitThenReusesBothGroups()
        {
            if (!SystemInfo.supportsComputeShaders || !SystemInfo.supportsAsyncGPUReadback)
                Assert.Ignore("Compute shaders and async readback required.");
            ConfigurePhysicalPieces();
            var floor = GameObject.CreatePrimitive(PrimitiveType.Cube);
            SceneManager.MoveGameObjectToScene(floor, scene);
            var world = floor.AddComponent<FragmentParticleWorld>();
            Assert.IsTrue(world.Configure(2, floor.GetComponent<BoxCollider>()));
            first.AdditionalGroups = new[]
            {
                new FragmentGroupSettings { Data = data, Motion = FragmentMotion.PhysicsParticles, ParticleWorld = world }
            };
            int starts = 0;
            first.OnPlay.AddListener(_ => ++starts);
            Assert.IsTrue(first.Prepare(), first.LastError);
            Assert.AreEqual(2, world.ReservedCount);
            bone.localScale = Vector3.one * 1.4f;
            Assert.IsFalse(first.TryPlay(hit, out _, () => first.gameObject.SetActive(false)));
            StringAssert.Contains("four-point proxy", first.LastError);
            Assert.IsTrue(first.gameObject.activeSelf);
            Assert.AreEqual(0, starts);
            Assert.AreEqual(0, world.ActiveCount);
            Assert.AreEqual(0, first.GetActiveCount(0));
            Assert.AreEqual(0, first.GetActiveCount(1));
            Assert.AreEqual(1, first.GetAvailableCount(0));
            Assert.AreEqual(1, first.GetAvailableCount(1));
            Assert.AreEqual(2, world.ReservedCount);
            bone.SetLocalPositionAndRotation(Vector3.forward, Quaternion.Euler(-45f, 35f, 72f));
            bone.localScale = Vector3.one;
            Assert.IsTrue(first.TryPlay(hit, out var play), first.LastError);
            Assert.AreEqual(2, first.SkinCaptureCount);
            Assert.AreEqual(1, starts);
            Assert.AreEqual(2, world.ActiveCount);
            CheckPhysicalPose(play.Root, true);
            CheckPhysicalPose(play.GetGroup(1).Root, false);
            Assert.IsTrue(play.Cancel());
            Assert.AreEqual(0, world.ActiveCount);
            Assert.AreEqual(2, world.ReservedCount);
        }

        private void ConfigurePhysicalPieces()
        {
            source.boneWeights = new[] { Weight(1), Weight(1), Weight(1) };
            foreach (Transform piece in data.Template.transform)
            {
                var mesh = piece.GetComponent<MeshFilter>().sharedMesh;
                var center = mesh.bounds.center;
                piece.localPosition += piece.localRotation * Vector3.Scale(piece.localScale, center);
                mesh.vertices = Array.ConvertAll(mesh.vertices, p => Vector3.Scale(piece.localScale, p - center));
                mesh.RecalculateBounds();
                piece.localScale = Vector3.one;
                piece.gameObject.AddComponent<Rigidbody>();
                var box = piece.gameObject.AddComponent<BoxCollider>();
                box.center = Vector3.zero;
                box.size = mesh.bounds.size + Vector3.forward * 0.1f;
            }
            data.Configure(first.Source, data.Template);
            first.Motion = FragmentMotion.Physics3D;
        }

        private void CheckPhysicalPose(GameObject root, bool native)
        {
            CheckPose(root, bone, Vector3.zero);
            for (int i = 0; i < data.PieceCount; ++i)
            {
                var authored = data.Template.transform.GetChild(i);
                var filter = Filter(root, i);
                var shape = filter.GetComponent<BoxCollider>();
                Assert.AreEqual(native, shape.enabled);
                Assert.AreEqual(!native, filter.GetComponent<Rigidbody>().isKinematic);
                Assert.AreEqual(Vector3.zero, shape.center);
                Assert.Less(filter.sharedMesh.bounds.center.magnitude, 0.00002f);
                Assert.Less(Vector3.Distance(filter.transform.position, bone.TransformPoint(authored.localPosition)), 0.00002f);
                Assert.Less(Quaternion.Angle(filter.transform.rotation, bone.rotation * authored.localRotation), 0.1f);
                var size = authored.GetComponent<BoxCollider>().size;
                Assert.AreEqual(size.x * bone.localScale.x, shape.size.x, 0.00002f);
                Assert.AreEqual(size.y * bone.localScale.y, shape.size.y, 0.00002f);
                Assert.AreEqual(size.z, shape.size.z, 0.00002f);
            }
        }

        [Test]
        public void PhysicsAndReplacedSourceAssetsFailBeforeCommitOrCapture()
        {
            int commits = 0;
            foreach (var mode in new[] { FragmentMotion.Physics2D, FragmentMotion.Physics3D, FragmentMotion.PhysicsParticles })
            {
                first.Motion = mode;
                Assert.IsFalse(first.TryPlay(hit, out _, () => ++commits));
                StringAssert.Contains("Procedural", first.LastError);
            }
            first.Motion = FragmentMotion.Procedural;
            Assert.IsTrue(first.Prepare(), first.LastError);
            var replacement = Object.Instantiate(source);
            ((SkinnedMeshRenderer)first.Source).sharedMesh = replacement;
            Object.Destroy(replacement);
            Assert.IsFalse(first.TryPlay(hit, out _, () => ++commits));
            Assert.AreEqual(0, commits);
            Assert.AreEqual(0, first.SkinCaptureCount);
        }

        [UnityTest]
        public IEnumerator RepeatedBorrowsMeasureCpuSkinningAndUnloadReleasesBothPieceMeshes()
        {
            var times = new double[100];
            Assert.IsTrue(first.TryPlay(hit, out var initial), first.LastError);
            Mesh a = Filter(initial.Root, 0).sharedMesh, b = Filter(initial.Root, 1).sharedMesh;
            Assert.IsTrue(initial.Cancel());
            for (int i = 0; i < times.Length; ++i)
            {
                bone.localPosition = i % 2 == 0 ? Vector3.forward : Vector3.zero;
                Assert.IsTrue(first.TryPlay(hit, out var current), first.LastError);
                times[i] = first.LastSkinBakeMilliseconds;
                Assert.AreSame(a, Filter(current.Root, 0).sharedMesh);
                Assert.AreSame(b, Filter(current.Root, 1).sharedMesh);
                CheckPose(current.Root, first.transform, bone.localPosition);
                Assert.IsTrue(current.Cancel());
            }
            Assert.AreEqual(101, first.SkinCaptureCount);
            Assert.AreEqual(1, first.AvailableCount);
            Array.Sort(times);
            Assert.Greater(times[99], 0d);
            Debug.Log($"Fragment skin BakeMesh CPU, 3 vertices, 2 bones, 100 warm samples: median {times[49]:F6} ms, p95 {times[94]:F6} ms.");
            yield return SceneManager.UnloadSceneAsync(scene);
            yield return null;
            Assert.IsFalse(a || b);
        }
    }
}
