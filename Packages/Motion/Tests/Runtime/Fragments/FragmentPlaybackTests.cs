// Runtime contracts also execute in a standalone Player with no KFC scripts.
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
    public sealed class FragmentPlaybackTests
    {
        private Scene scene;
        private FragmentEffect effect;
        private FragmentData data;
        private GameObject template;
        private float timeScale;
        private float captureDelta;
        private readonly FragmentHit hit = new(Vector3.right, Vector3.up);

        private sealed class Shell : MonoBehaviour, IAdapterShell
        {
            public IAdapter adapter { get; set; }
        }

        [SetUp]
        public void SetUp()
        {
            timeScale = Time.timeScale;
            captureDelta = Time.captureDeltaTime;
            scene = SceneManager.CreateScene("Fragment playback " + Guid.NewGuid());
            template = new GameObject("Template");
            SceneManager.MoveGameObjectToScene(template, scene);
            template.SetActive(false);
            var piece = GameObject.CreatePrimitive(PrimitiveType.Cube);
            piece.transform.SetParent(template.transform, false);
            piece.transform.localPosition = Vector3.right;
            piece.AddComponent<Rigidbody>();
            data = ScriptableObject.CreateInstance<FragmentData>();
            effect = Host();
            data.Configure(effect.Source, template);
        }

        private FragmentEffect Host()
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            SceneManager.MoveGameObjectToScene(go, scene);
            go.GetComponent<Collider>().enabled = false;
            var host = go.AddComponent<FragmentEffect>();
            host.Configure(go.GetComponent<MeshRenderer>(), data, FragmentMotion.Physics3D);
            host.SetPool(1, 1, 2, 2);
            host.Hold = true;
            return host;
        }

        [UnityTearDown]
        public IEnumerator CleanUp()
        {
            Time.timeScale = timeScale;
            Time.captureDeltaTime = captureDelta;
            if (scene.isLoaded) yield return SceneManager.UnloadSceneAsync(scene);
            Object.Destroy(data);
        }

        [Test]
        public void ParticlesRequireAPlateAndLocalWorldBeforeCommit()
        {
            effect.Motion = FragmentMotion.PhysicsParticles;
            Assert.IsFalse(data.Supports(effect.Motion));
            var box = template.GetComponentInChildren<BoxCollider>(true);
            box.size = new Vector3(0.1f, 0.045f, 0.1f);
            Assert.IsTrue(data.Supports(effect.Motion));
            bool committed = false;
            Assert.IsFalse(effect.TryPlay(hit, out _, () => committed = true));
            StringAssert.Contains("world", effect.LastError);
            Assert.IsFalse(committed);
            Assert.AreEqual(0, effect.ActiveCount);
        }

        [UnityTest]
        public IEnumerator ParticleReservationsRespectCapacityAndPlaybackGenerations()
        {
            if (!SystemInfo.supportsComputeShaders || !SystemInfo.supportsAsyncGPUReadback)
                Assert.Ignore("Compute shaders and async readback required.");
            Time.captureDeltaTime = Time.fixedDeltaTime;
            var floor = GameObject.CreatePrimitive(PrimitiveType.Cube);
            SceneManager.MoveGameObjectToScene(floor, scene);
            floor.transform.position = Vector3.down * 0.5f;
            floor.transform.localScale = new Vector3(30, 1, 30);
            var world = floor.AddComponent<FragmentParticleWorld>();
            Assert.IsTrue(world.Configure(1, floor.GetComponent<BoxCollider>()));
            var other = floor.AddComponent<ParticleBoxCollider>();
            Assert.IsFalse(world.Prepare());
            StringAssert.Contains("explicit", world.LastError);
            Assert.IsFalse(world.Ready);
            Object.Destroy(other);
            yield return null;
            var box = template.GetComponentInChildren<BoxCollider>(true);
            box.size = new Vector3(0.1f, 0.045f, 0.1f);
            effect.Motion = FragmentMotion.PhysicsParticles;
            effect.ParticleWorld = world;
            effect.transform.position = Vector3.up;
            effect.Speed = effect.Spin = 0;
            effect.SetPool(2, 2, 2, 2);
            Assert.IsFalse(effect.Prepare());
            Assert.AreEqual(0, world.ReservedCount);
            effect.SetPool(1, 1, 2, 2);
            Assert.IsTrue(effect.Prepare(), effect.LastError);
            Assert.AreEqual(1, world.ReservedCount);
            Assert.AreEqual(0, world.ActiveCount);
            Assert.IsTrue(effect.TryPlay(hit, out var first), effect.LastError);
            var root = first.Root;
            var second = Host();
            second.Motion = effect.Motion;
            second.ParticleWorld = world;
            Assert.IsFalse(second.TryPlay(hit, out _));
            Assert.AreEqual(1, world.ActiveCount);
            yield return null;
            Assert.IsTrue(first.Cancel());
            Assert.AreEqual(0, world.ActiveCount);
            for (int i = 0; i < 100; ++i)
            {
                float x = i % 2 == 0 ? 4 : -4;
                effect.transform.position = new Vector3(x, 1, 0);
                Assert.IsTrue(effect.TryPlay(hit, out var next), effect.LastError);
                Assert.AreSame(root, next.Root);
                Assert.AreEqual(0, first.Push(Vector3.left * 100));
                Assert.AreEqual(1, next.Push(Vector3.right));
                int step = world.StepCount;
                float timeout = Time.realtimeSinceStartup + 5f;
                while (world.ReadbackStep < step + 3 && Time.realtimeSinceStartup < timeout)
                {
                    yield return null;
                    Assert.Less(Mathf.Abs(root.transform.GetChild(0).position.x - (x + 1f)), 0.5f);
                }
                Assert.GreaterOrEqual(world.StepCount, step + 3, world.LastError);
                Assert.GreaterOrEqual(world.ReadbackStep, step + 3, world.LastError);
                Assert.AreEqual(x + 1f + (world.ReadbackStep - step) * Time.fixedDeltaTime,
                    root.transform.GetChild(0).position.x, 0.005f);
                Assert.IsTrue(next.Cancel());
                Assert.AreEqual(0, world.ActiveCount);
                Assert.AreEqual(1, world.ReservedCount);
                first = next;
            }
            Object.Destroy(root);
            yield return null;
            Assert.IsTrue(effect.TryPlay(hit, out var repaired), effect.LastError);
            Assert.AreEqual(1, world.ReservedCount);
            Assert.IsTrue(repaired.Cancel());
        }

        [Test]
        public void RebindingAShellAndChangingScaleMustNotUseThePreviousSource()
        {
            var shell = effect.gameObject.AddComponent<Shell>();
            shell.adapter = FragmentSourceResolver.Resolve(effect.Source);
            effect.Source = shell;
            Assert.IsTrue(effect.Prepare(), effect.LastError);
            shell.adapter = null;
            Assert.IsFalse(effect.TryPlay(hit, out _));
            var other = Host().transform;
            shell.adapter = FragmentSourceResolver.Resolve(other.GetComponent<MeshRenderer>());
            other.localScale = new Vector3(1, -1, 1);
            Assert.IsFalse(effect.TryPlay(hit, out _));
            other.localScale = new Vector3(1, 2, 1);
            Assert.IsFalse(effect.Prepare());
            other.localScale = Vector3.one * 2;
            other.position = Vector3.one;
            Assert.IsTrue(effect.TryPlay(hit, out var lease), effect.LastError);
            Assert.AreEqual(other.position, lease.Root.transform.position);
            lease.Cancel();
        }

        [UnityTest]
        public IEnumerator BrokenBodiesAreDiscardedAndTheNextBorrowHasCleanFilters()
        {
            Assert.IsTrue(effect.TryPlay(hit, out var first));
            var piece = first.Root.transform.GetChild(0);
            var body = piece.GetComponent<Rigidbody>();
            var shape = piece.GetComponent<Collider>();
            var filter = piece.GetComponent<MeshFilter>();
            var mesh = filter.sharedMesh;
            filter.sharedMesh = null;
            shape.excludeLayers = -1;
            shape.isTrigger = true;
            body.constraints = RigidbodyConstraints.FreezeAll;
            body.useGravity = false;
            Assert.IsTrue(first.Cancel());
            Assert.IsTrue(effect.TryPlay(hit, out var second));
            Assert.AreSame(piece, second.Root.transform.GetChild(0));
            Assert.AreSame(mesh, filter.sharedMesh);
            Assert.AreEqual(0, shape.excludeLayers.value);
            Assert.IsFalse(shape.isTrigger);
            Assert.IsTrue(body.useGravity);
            Assert.AreEqual(RigidbodyConstraints.None, body.constraints);
            Object.Destroy(body);
            yield return null;
            yield return null;
            Assert.IsFalse(second.IsActive);
            Assert.IsTrue(effect.TryPlay(hit, out var replacement));
            Assert.IsTrue(replacement.Root.GetComponentInChildren<Rigidbody>());
            Object.Destroy(replacement.Root.GetComponentInChildren<MeshFilter>());
            yield return null;
            yield return null;
            Assert.IsFalse(replacement.IsActive);
            Assert.IsTrue(effect.TryPlay(hit, out var final));
            Assert.AreSame(mesh, final.Root.GetComponentInChildren<MeshFilter>().sharedMesh);
            final.Cancel();
        }

        [Test]
        public void ReserveBeforeCommitAndShareOnlyCompatiblePools()
        {
            var second = Host();
            var third = Host();
            Assert.IsTrue(effect.Prepare(), effect.LastError);
            Assert.IsTrue(second.Prepare(), second.LastError);
            Assert.AreEqual(1, effect.AvailableCount);
            int commits = 0;
            Assert.IsTrue(effect.TryPlay(hit, out var a, () => commits++));
            Assert.IsFalse(effect.TryPlay(hit, out _, () => commits++));
            second.SetPool(1, 1, 2, 1);
            Assert.IsFalse(second.TryPlay(hit, out _, () => commits++));
            second.SetPool(1, 1, 2, 2);
            Assert.IsTrue(second.TryPlay(hit, out var b, () => commits++));
            Assert.IsFalse(third.TryPlay(hit, out _, () => commits++));
            Assert.AreEqual(2, commits);
            Assert.AreEqual(2, effect.ActiveCount);
            Assert.AreNotSame(a.Root, b.Root);
            third.Motion = FragmentMotion.Procedural;
            third.SetPool(0, 0, 1, 0);
            Assert.IsTrue(third.TryPlay(hit, out var arc));
            Assert.IsFalse(arc.Root.GetComponentInChildren<Collider>().enabled);
            Assert.IsTrue(arc.Cancel());
            Assert.AreEqual(0, third.AvailableCount);
            Assert.IsTrue(a.Cancel() && b.Cancel());
            Assert.AreEqual(0, effect.ActiveCount);
            Assert.AreEqual(1, effect.AvailableCount);
        }

        [Test]
        public void OneHundredBorrowsRestorePoseColorVelocityAndGeneration()
        {
            int prepares = 0, returns = 0;
            effect.OnPrepared.AddListener(() => prepares++);
            effect.OnRecycled.AddListener((id, reason) => returns++);
            effect.Speed = effect.Spin = 0;
            var movingHit = new FragmentHit(Vector3.zero, Vector3.up)
            {
                velocity = Vector3.right,
                angularVelocity = Vector3.forward
            };
            FragmentPlayback old = default;
            GameObject root = null;
            for (int i = 0; i < 100; i++)
            {
                Assert.IsTrue(effect.Prepare(), effect.LastError);
                Assert.IsTrue(effect.TryPlay(movingHit, out var token), effect.LastError);
                Assert.IsFalse(old.Cancel());
                Assert.IsNull(old.Root);
                if (i == 0) root = token.Root;
                Assert.AreSame(root, token.Root);
                Assert.AreNotEqual(old.Id, token.Id);
                var piece = root.transform.GetChild(0);
                var body = piece.GetComponent<Rigidbody>();
                Assert.AreEqual(Vector3.right, piece.localPosition);
                Assert.AreEqual(Vector3.one, piece.localScale);
                Assert.AreEqual(Vector3.right + Vector3.up, body.linearVelocity);
                Assert.AreEqual(Vector3.forward, body.angularVelocity);
                var renderer = piece.GetComponent<Renderer>();
                Assert.IsTrue(renderer.enabled);
                Assert.AreSame(template.transform.GetChild(0).GetComponent<Renderer>().sharedMaterial, renderer.sharedMaterial);
                body.linearVelocity = Vector3.down * 500;
                piece.localScale = Vector3.one * 3;
                piece.localPosition = Vector3.back;
                renderer.enabled = false;
                Assert.IsTrue(token.Cancel());
                Assert.IsFalse(root.activeSelf || body.detectCollisions || renderer.HasPropertyBlock());
                Assert.IsTrue(body.isKinematic);
                old = token;
            }
            Assert.AreEqual(1, prepares);
            Assert.AreEqual(100, returns);
            effect.Release();
            effect.Source = Host().Source;
            Assert.IsTrue(effect.Prepare());
            Assert.AreEqual(2, prepares);
        }

        [UnityTest]
        public IEnumerator DisabledOwnerFinishesOnceAfterPauseAndRejectsLateCancellation()
        {
            var calls = new List<string>();
            bool cancelled = false;
            effect.Release();
            effect.Duration = 0.05f;
            effect.Hold = false;
            effect.OnPrepared.AddListener(() => calls.Add("prepared"));
            effect.OnPlay.AddListener(id => calls.Add("play " + id));
            effect.OnComplete.AddListener(id =>
            {
                cancelled = effect.Current.Cancel();
                calls.Add("complete " + id);
            });
            effect.OnRecycled.AddListener((id, reason) => calls.Add(reason + " " + id));
            Time.timeScale = 0;
            Assert.IsTrue(effect.TryPlay(hit, out var token, () =>
            {
                calls.Add("commit");
                effect.gameObject.SetActive(false);
            }), effect.LastError);
            yield return null;
            yield return null;
            Assert.IsTrue(token.IsActive);
            Time.timeScale = 1;
            yield return new WaitForSeconds(0.1f);
            Assert.IsFalse(token.IsActive || cancelled);
            CollectionAssert.AreEqual(new[] { "prepared", "commit", "play " + token.Id,
                "complete " + token.Id, "Completed " + token.Id }, calls);
            effect.gameObject.SetActive(true);
            Assert.IsTrue(effect.TryPlay(hit, out var second));
            Assert.IsFalse(token.Cancel());
            Assert.IsTrue(second.Cancel());
            Assert.AreEqual("Cancelled " + second.Id, calls[calls.Count - 1]);
        }

        [UnityTest]
        public IEnumerator SceneUnloadCancelsEvenWhenPaused()
        {
            Time.timeScale = 0;
            FragmentEnd? end = null;
            int callbacks = 0;
            effect.OnRecycled.AddListener((id, reason) => { callbacks++; end = reason; });
            Assert.IsTrue(effect.TryPlay(hit, out var token));
            yield return SceneManager.UnloadSceneAsync(scene);
            Assert.AreEqual(FragmentEnd.SceneUnloaded, end);
            Assert.AreEqual(1, callbacks);
            Assert.IsFalse(token.IsActive || token.Cancel());
        }

        [Test]
        public void BadInputDoesNotCommitAndARebuiltTemplateGetsItsOwnGroup()
        {
            int commits = 0;
            effect.Motion = FragmentMotion.Physics2D;
            Assert.IsFalse(effect.TryPlay(hit, out _, () => commits++));
            Assert.IsNotEmpty(effect.LastError);
            effect.Motion = FragmentMotion.Physics3D;
            Assert.IsTrue(effect.TryPlay(hit, out var first));
            var old = first.Root;
            first.Cancel();
            effect.Source = effect.transform;
            Assert.IsFalse(effect.TryPlay(hit, out _, () => commits++));
            Assert.AreEqual(0, commits);
            effect.Source = effect.GetComponent<Renderer>();
            data.Configure(effect.Source, template);
            Assert.IsTrue(effect.TryPlay(hit, out var second));
            Assert.AreNotSame(old, second.Root);
            second.Cancel();
        }
    }
}
