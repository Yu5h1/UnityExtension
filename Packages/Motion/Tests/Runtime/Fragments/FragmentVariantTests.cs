// Exercise impact selection without an Editor bake, a source collider or the demo panels.
using System;
using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace Yu5h1Lib.Tests
{
    public sealed class FragmentVariantTests
    {
        private readonly List<FragmentData> assets = new();
        private readonly Vector3 left = new(.2f, .2f, 0f), right = new(.7f, .2f, 0f);
        private Scene scene;
        private Mesh mesh;
        private FragmentEffect effect;
        private Transform moving;

        private void Create(bool skinned = false)
        {
            scene = SceneManager.CreateScene("Fragment impact " + Guid.NewGuid());
            var host = new GameObject("Hit target");
            SceneManager.MoveGameObjectToScene(host, scene);
            var template = new GameObject("One fragment");
            SceneManager.MoveGameObjectToScene(template, scene);
            template.SetActive(false);
            var piece = GameObject.CreatePrimitive(PrimitiveType.Cube);
            piece.transform.SetParent(template.transform, false);
            piece.GetComponent<BoxCollider>().size = new Vector3(.1f, .045f, .1f);
            piece.AddComponent<Rigidbody>();
            mesh = new Mesh
            {
                vertices = new[]
                {
                    Vector3.zero, Vector3.right, Vector3.up, Vector3.forward,
                    Vector3.right + Vector3.forward, Vector3.up + Vector3.forward
                },
                triangles = new[] { 3, 5, 4, 0, 2, 1 }
            };
            mesh.RecalculateNormals();
            piece.GetComponent<MeshFilter>().sharedMesh = mesh;
            var material = piece.GetComponent<MeshRenderer>().sharedMaterial;
            Renderer source;
            if (skinned)
            {
                var stay = new BoneWeight { boneIndex0 = 0, weight0 = 1f };
                var move = new BoneWeight { boneIndex0 = 1, weight0 = 1f };
                mesh.bindposes = new[] { Matrix4x4.identity, Matrix4x4.identity };
                mesh.boneWeights = new[] { stay, move, stay, stay, move, stay };
                var skin = host.AddComponent<SkinnedMeshRenderer>();
                moving = new GameObject("Stretch").transform;
                moving.SetParent(host.transform, false);
                skin.rootBone = host.transform;
                skin.bones = new[] { host.transform, moving };
                skin.sharedMesh = mesh;
                source = skin;
            }
            else
            {
                host.AddComponent<MeshFilter>().sharedMesh = mesh;
                source = host.AddComponent<MeshRenderer>();
            }
            source.sharedMaterial = material;
            effect = host.AddComponent<FragmentEffect>();
            effect.Configure(source, Bake(), FragmentMotion.Physics3D);
            effect.SetPool(1, 1, 1, 4);
            effect.Hold = true;
            effect.AdditionalGroups = new[]
            {
                new FragmentGroupSettings { Data = Bake(), Motion = FragmentMotion.Physics3D, OverrideLaunch = true, Speed = 7f }
            };
            effect.Variants = new[]
            {
                new FragmentVariant { Label = "Left", Center = left, Main = Bake(), Detail = Bake() },
                new FragmentVariant { Label = "Right", Center = right, Main = Bake(), Detail = Bake() }
            };

            FragmentData Bake()
            {
                var data = ScriptableObject.CreateInstance<FragmentData>();
                assets.Add(data);
                data.Configure(source, template);
                return data;
            }
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            if (scene.IsValid() && scene.isLoaded) yield return SceneManager.UnloadSceneAsync(scene);
            foreach (var asset in assets) Object.Destroy(asset);
            assets.Clear();
            if (mesh) Object.Destroy(mesh);
        }

        [Test]
        public void RayPicksFrontTriangleWithoutReplacingEitherDefaultRecipe()
        {
            Create();
            var t = effect.transform;
            t.SetPositionAndRotation(new Vector3(2f, 1f, -3f), Quaternion.Euler(30f, 65f, 12f));
            var defaults = effect.AdditionalGroups;
            var primary = effect.Data;
            var detail = defaults[0].Data;
            var hit = new FragmentHit(Vector3.zero, Vector3.up, 3f)
                { velocity = Vector3.right, angularVelocity = Vector3.up };
            int commits = 0;
            var miss = new Ray(t.TransformPoint(Vector3.left), t.forward);
            Assert.IsFalse(effect.TryPlayNearest(miss, ref hit, out _, () => commits++));
            Assert.IsNull(effect.LastError);
            Assert.AreEqual(0, effect.AvailableCount + effect.ActiveCount + commits);
            Assert.AreEqual(Vector3.zero, hit.point);
            var ray = new Ray(t.TransformPoint(right + Vector3.back), t.forward);
            Assert.IsTrue(effect.TryPlayNearest(ray, ref hit, out var play, () => commits++), effect.LastError);
            Assert.AreEqual(1, commits);
            Assert.AreEqual(1, effect.LastVariantIndex);
            Assert.Less(Vector3.Distance(t.TransformPoint(right), hit.point), 1e-5f);
            Assert.Less(Vector3.Distance(-t.forward, hit.normal), 1e-5f);
            Assert.Less(Vector3.Distance(right, effect.LastImpactLocal), 1e-5f);
            Assert.AreEqual(hit.point, hit.center);
            Assert.AreEqual(Vector3.right, hit.velocity);
            Assert.AreEqual(Vector3.up, hit.angularVelocity);
            Assert.AreEqual(3f, hit.strength);
            Assert.AreSame(effect.Variants[1].Main, effect.GetPlaybackData(0));
            Assert.AreSame(effect.Variants[1].Detail, effect.GetPlaybackData(1));
            Assert.IsFalse(effect.Prepare());
            Assert.AreEqual(1, effect.GetActiveCount(0));
            Assert.AreEqual(1, effect.GetActiveCount(1));
            Assert.AreSame(primary, effect.Data);
            Assert.AreSame(defaults, effect.AdditionalGroups);
            Assert.AreSame(detail, defaults[0].Data);
            Assert.AreEqual(7f, defaults[0].Speed);
            var root = play.Root;
            var small = play.GetGroup(1).Root;
            Assert.IsTrue(play.Cancel());
            Assert.IsTrue(effect.TryPlayVariant(1, hit, out play), effect.LastError);
            Assert.AreSame(root, play.Root);
            Assert.AreSame(small, play.GetGroup(1).Root);
            Assert.IsTrue(play.Cancel());
            Assert.IsTrue(effect.TryPlay(hit, out play), effect.LastError);
            Assert.AreEqual(-1, effect.LastVariantIndex);
            Assert.AreSame(primary, effect.GetPlaybackData(0));
            Assert.AreSame(detail, effect.GetPlaybackData(1));
            Assert.IsTrue(play.Cancel());
        }

        [Test]
        public void AnimatedRayAndWorldContactChooseInBindSpaceWithOneCapturePerPlay()
        {
            Create(true);
            moving.localPosition = Vector3.right * 3f;
            var point = new Vector3(.8f, .2f, 0f);
            var hit = new FragmentHit(point, Vector3.back);
            var ray = new Ray(point + Vector3.back, Vector3.forward);
            Assert.IsTrue(effect.TryPlayNearest(ray, ref hit, out var play), effect.LastError);
            Assert.AreEqual(1, effect.SkinCaptureCount);
            Assert.AreEqual(0, effect.LastVariantIndex);
            Assert.Less(Vector3.Distance(left, effect.LastImpactLocal), 1e-5f);
            Assert.IsTrue(play.Cancel());
            hit.point += Vector3.back * .2f;
            Assert.IsTrue(effect.TryPlayNearest(hit, out play), effect.LastError);
            Assert.AreEqual(2, effect.SkinCaptureCount);
            Assert.AreEqual(0, effect.LastVariantIndex);
            Assert.Less(Vector3.Distance(left, effect.LastImpactLocal), 1e-5f);
            Assert.IsTrue(play.Cancel());
        }

        [Test]
        public void InvalidVariantAndInsufficientBudgetDoNotCommitOrBreakOrdinaryPlayback()
        {
            Create();
            int commits = 0;
            var hit = new FragmentHit(new Vector3(.9f, .3f, 0f), Vector3.back);
            Assert.IsFalse(effect.TryPlayVariant(2, hit, out _, () => commits++));
            var previous = effect.Variants[1].Detail;
            effect.Variants[1].Detail = null;
            Assert.IsFalse(effect.TryPlayNearest(hit, out _, () => commits++));
            effect.Variants[1].Detail = previous;
            effect.SetPool(1, 1, 1, 1);
            Assert.IsFalse(effect.TryPlayNearest(hit, out _, () => commits++));
            Assert.AreEqual(0, commits + effect.ActiveCount + effect.GetActiveCount(1));
            effect.SetPool(1, 1, 1, 2);
            Assert.IsTrue(effect.TryPlayNearest(hit, out var play), effect.LastError);
            Assert.Less(Vector3.Distance(new Vector3(.8f, .2f, 0f), effect.LastImpactLocal), 1e-5f);
            Assert.IsTrue(play.Cancel());
            effect.Variants = null;
            Assert.IsFalse(effect.TryPlayNearest(hit, out _));
            Assert.IsTrue(effect.TryPlay(hit, out play), effect.LastError);
            Assert.IsTrue(play.Cancel());
        }

        [Test]
        public void RetiredImpactPairsReturnGpuSlotsWithoutDiscardingTheScenePool()
        {
            if (!SystemInfo.supportsComputeShaders || !SystemInfo.supportsAsyncGPUReadback)
                Assert.Ignore("Compute shaders and async readback required.");
            Create();
            var floor = GameObject.CreatePrimitive(PrimitiveType.Cube);
            SceneManager.MoveGameObjectToScene(floor, scene);
            floor.transform.position = Vector3.down * .5f;
            floor.transform.localScale = new Vector3(30f, 1f, 30f);
            var world = floor.AddComponent<FragmentParticleWorld>();
            Assert.IsTrue(world.Configure(4, floor.GetComponent<BoxCollider>()));
            effect.ParticleWorld = world;
            effect.Motion = FragmentMotion.PhysicsParticles;
            var group = effect.AdditionalGroups[0];
            group.Motion = effect.Motion;
            group.ParticleWorld = world;
            var hit = new FragmentHit(left, Vector3.up);
            Assert.IsTrue(effect.TryPlay(hit, out var ordinary), effect.LastError);
            var baseline = ordinary.Root;
            Assert.IsTrue(ordinary.Cancel());
            Assert.AreEqual(2, world.ReservedCount);
            var miss = new Ray(Vector3.left, Vector3.forward);
            Assert.IsFalse(effect.TryPlayNearest(miss, ref hit, out _));
            Assert.AreEqual(2, world.ReservedCount);
            for (int i = 0; i < 12; i++)
            {
                Assert.IsTrue(effect.TryPlayVariant(i % 2, hit, out var play), effect.LastError);
                Assert.AreEqual(4, world.ReservedCount);
                Assert.AreEqual(2, world.ActiveCount);
                Assert.IsTrue(play.Cancel());
                Assert.AreEqual(0, world.ActiveCount);
            }
            Assert.IsTrue(effect.TryPlayNearest(hit, out var active), effect.LastError);
            effect.Variants = null;
            Assert.IsTrue(active.IsActive);
            Assert.AreEqual(4, world.ReservedCount);
            Assert.IsTrue(active.Cancel());
            Assert.AreEqual(2, world.ReservedCount);
            Assert.IsTrue(effect.TryPlay(hit, out ordinary), effect.LastError);
            Assert.AreSame(baseline, ordinary.Root);
            Assert.IsTrue(ordinary.Cancel());
        }
    }
}
