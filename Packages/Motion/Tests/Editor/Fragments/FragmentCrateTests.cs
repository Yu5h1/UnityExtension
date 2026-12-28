// Exercises the actual generated scene. SessionState carries only its unique asset folder across domain reloads.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Yu5h1Lib.EditorExtension;

namespace Yu5h1Lib.Tests
{
    public sealed class FragmentCrateTests
    {
        private const string FolderKey = "Yu5h1Lib.Tests.FragmentCrate.Folder";
        private const string Prefix = "Assets/FragmentCrateTest_";

        private sealed class GroundContact : MonoBehaviour
        {
            public int Contacts { get; private set; }

            private void OnCollisionEnter(Collision hit)
            {
                if (hit.rigidbody)
                    Contacts++;
            }
        }

        private static string Build()
        {
            if (Application.isBatchMode && SceneManager.sceneCount == 1 &&
                SceneManager.GetActiveScene().path.IsEmpty())
                EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            string folder = Prefix + Guid.NewGuid().ToString("N");
            SessionState.SetString(FolderKey, folder);
            return FragmentCrateSample.Create(folder);
        }

        [UnityTearDown]
        public IEnumerator CleanUp()
        {
            if (EditorApplication.isPlaying)
                yield return new ExitPlayMode();

            string folder = SessionState.GetString(FolderKey, "");
            SessionState.EraseString(FolderKey);
            if (folder.StartsWith(Prefix, StringComparison.Ordinal) &&
                Guid.TryParseExact(folder.Substring(Prefix.Length), "N", out _) &&
                AssetDatabase.IsValidFolder(folder))
                Assert.That(AssetDatabase.DeleteAsset(folder), Is.True);
        }

        private static FragmentEffect GetEffect(Scene scene) => scene.GetRootGameObjects()
            .Select(go => go.GetComponent<FragmentEffect>()).Single(effect => effect);

        [Test]
        public void LegacyWorldConfigurationLeavesTheNewContactOptionsOff()
        {
            var world = GameObjectUtility.Create<FragmentParticleWorld>();
            try
            {
                var floor = world.gameObject.AddComponent<BoxCollider>();
                Assert.That(world.InterpolateColliders || world.StabilizeRigidContacts || world.SweepPlateContacts, Is.False);
                Assert.That(world.Configure(8, floor, true, true, true, 0.35f, true), Is.True);
                foreach (float invalid in new[] { -1f, float.PositiveInfinity, float.NaN })
                {
                    Assert.That(world.Configure(8, floor, false, false, false, invalid), Is.False);
                    Assert.That(world.Damping, Is.EqualTo(0.35f));
                    Assert.That(world.SettleOnStaticPlates, Is.True);
                }
                Assert.That(world.Configure(8, floor, false, true, false), Is.True);
                Assert.That(world.Damping, Is.Zero);
                Assert.That(world.SettleOnStaticPlates, Is.False);
                Assert.That(world.StabilizeRigidContacts && !world.SweepPlateContacts, Is.True);
                Assert.That(world.Configure(8, floor, false, false, true), Is.True);
                Assert.That(!world.StabilizeRigidContacts && world.SweepPlateContacts, Is.True);
                Assert.That(world.Configure(8, floor, true), Is.True);
                Assert.That(world.InterpolateColliders, Is.True);
                Assert.That(world.StabilizeRigidContacts || world.SweepPlateContacts, Is.False);
                Assert.That(world.Configure(8, floor), Is.True);
                Assert.That(world.InterpolateColliders || world.StabilizeRigidContacts || world.SweepPlateContacts, Is.False);
                world.MarkFloorTeleported();
                Assert.That(world.Ready, Is.False);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(world.gameObject);
            }
        }

        [Test]
        public void SavedSampleMatchesTheCutGeometryAndPreviewLeavesNoLiveCopies()
        {
            string previous = SceneManager.GetActiveScene().path;
            string path = Build();
            Assert.That(SceneManager.GetActiveScene().path, Is.EqualTo(previous));
            var scene = EditorSceneManager.OpenPreviewScene(path);
            try
            {
                var effect = GetEffect(scene);
                var data = effect.Data;
                Assert.That(effect.Source, Is.SameAs(effect.GetComponent<MeshRenderer>()));
                Assert.That(data.PieceCount, Is.EqualTo(14));
                Assert.That(data.Supports(FragmentMotion.Physics3D), Is.True);
                Assert.That(data.Supports(FragmentMotion.PhysicsParticles), Is.True);
                Assert.That(data.Supports(FragmentMotion.Procedural), Is.True);
                Assert.That(data.Supports(FragmentMotion.Physics2D), Is.False);
                Assert.That(FragmentBaker.IsStale(data, effect.Source, effect.PiecesRoot, out var reason), Is.False, reason);
                CheckRecipeChanges(scene, effect);
                var assembled = effect.GetComponent<MeshFilter>().sharedMesh;
                var opaque = effect.GetComponent<MeshRenderer>().sharedMaterial;
                var fade = effect.GetComponent<FragmentCrateDemo>().ArcMaterial;
                Assert.That(opaque.renderQueue, Is.LessThan((int)RenderQueue.Transparent));
                Assert.That(opaque.GetFloat("_ZWrite"), Is.EqualTo(1f));
                Assert.That(fade.renderQueue, Is.EqualTo((int)RenderQueue.Transparent));
                Assert.That(fade.mainTexture, Is.SameAs(opaque.mainTexture));
                var sizes = new HashSet<Vector3>();
                int vertex = 0;
                var vertices = assembled.vertices;
                foreach (Transform piece in data.Template.transform)
                {
                    Assert.That(piece.GetComponent<MeshRenderer>().sharedMaterial, Is.SameAs(opaque));
                    var mesh = piece.GetComponent<MeshFilter>().sharedMesh;
                    var collider = piece.GetComponent<BoxCollider>();
                    Assert.That(Vector3.Distance(collider.size, mesh.bounds.size), Is.LessThan(0.0001f));
                    Assert.That(Vector3.Distance(collider.center, mesh.bounds.center), Is.LessThan(0.0001f));
                    sizes.Add(collider.size);
                    foreach (var position in mesh.vertices)
                        Assert.That(Vector3.Distance(piece.TransformPoint(position), vertices[vertex++]), Is.LessThan(0.0001f));
                }
                Assert.That(vertex, Is.EqualTo(assembled.vertexCount));
                Assert.That(sizes.Count, Is.GreaterThanOrEqualTo(4));
                CheckChipLayouts(effect, opaque);

                int notifications = 0;
                effect.OnPrepared.AddListener(() => notifications++);
                effect.OnPlay.AddListener(_ => notifications++);
                Transform copy;
                using (var preview = new FragmentPreview(effect, effect.Seed))
                {
                    copy = preview.Root;
                    Assert.That(copy.gameObject.scene, Is.Not.EqualTo(scene));
                    Assert.That(copy.GetComponentsInChildren<Renderer>().Length, Is.EqualTo(data.PieceCount));
                    Assert.That(copy.GetComponentsInChildren<Collider>(), Is.Empty);
                    Assert.That(copy.GetComponentsInChildren<MonoBehaviour>(), Is.Empty);
                    var panel = copy.GetChild(0);
                    var initial = panel.position;
                    preview.Play();
                    preview.Sample(0.15f);
                    Assert.That(Vector3.Distance(initial, panel.position), Is.GreaterThan(0.005f));
                    preview.Sample(0f);
                    Assert.That(Vector3.Distance(initial, panel.position), Is.LessThan(0.0001f));
                }
                Assert.That(!copy, Is.True);
                Assert.That(effect.ActiveCount + effect.AvailableCount + notifications, Is.Zero);
                Assert.That(effect.GetComponent<Renderer>().enabled && effect.GetComponent<Collider>().enabled, Is.True);
            }
            finally
            {
                EditorSceneManager.ClosePreviewScene(scene);
            }
        }

        private static void CheckChipLayouts(FragmentEffect effect, Material timber)
        {
            var crate = effect.GetComponent<FragmentCrateDemo>();
            var attached = effect.gameObject.scene.GetRootGameObjects()
                .SelectMany(root => root.GetComponentsInChildren<FragmentEffect>(true));
            Assert.That(attached.Single(), Is.SameAs(effect));
            Assert.That(effect.AdditionalGroups, Has.Length.EqualTo(1));
            var chips = effect.AdditionalGroups[0];
            Assert.That(chips.Enabled || chips.Optional || chips.OverrideLaunch || chips.OverrideLifetime, Is.False);
            Assert.That(chips.ParticleWorld, Is.SameAs(effect.ParticleWorld));
            Assert.That(effect.Motion, Is.EqualTo(FragmentMotion.Physics3D));
            var world = effect.ParticleWorld;
            Assert.That(world.Capacity, Is.EqualTo(700));
            Assert.That(world.Damping, Is.EqualTo(0.35f));
            Assert.That(world.SettleOnStaticPlates, Is.True);
            Assert.That(world.Floor, Is.SameAs(effect.gameObject.scene.GetRootGameObjects()
                .Single(go => go != effect.gameObject && go.TryGetComponent<BoxCollider>(out _)).GetComponent<BoxCollider>()));
            Assert.That(world.InterpolateColliders && world.StabilizeRigidContacts && world.SweepPlateContacts, Is.True);
            Assert.That(FragmentCrateDemo.DebrisCounts, Is.EqualTo(new[] { 0, 32, 128, 512 }));
            using var serialized = new SerializedObject(crate);
            var sets = serialized.FindProperty("_sets");
            Assert.That(sets.arraySize, Is.EqualTo(3));
            var size = new Vector3(0.1f, 0.045f, 0.1f);
            var positions = new List<Vector3>();
            Mesh mesh = null;
            for (int i = 0; i < sets.arraySize; ++i)
            {
                var item = sets.GetArrayElementAtIndex(i);
                var data = (FragmentData)item.FindPropertyRelative("data").objectReferenceValue;
                var pieces = (GameObject)item.FindPropertyRelative("pieces").objectReferenceValue;
                if (i == 0)
                {
                    Assert.That(chips.Data, Is.SameAs(data));
                    Assert.That(chips.PiecesRoot, Is.SameAs(pieces));
                }
                Assert.That(data.PieceCount, Is.EqualTo(FragmentCrateDemo.DebrisCounts[i + 1]));
                Assert.That(FragmentBaker.IsStale(data, effect.Source, pieces, out var reason), Is.False, reason);
                Assert.That(data.Supports(FragmentMotion.Physics3D), Is.True);
                Assert.That(data.Supports(FragmentMotion.PhysicsParticles), Is.True);
                for (int j = 0; j < data.PieceCount; j++)
                {
                    var chip = data.Template.transform.GetChild(j);
                    mesh ??= chip.GetComponent<MeshFilter>().sharedMesh;
                    Assert.That(chip.GetComponent<MeshFilter>().sharedMesh, Is.SameAs(mesh));
                    Assert.That(chip.GetComponent<MeshRenderer>().sharedMaterial, Is.SameAs(timber));
                    Assert.That(chip.GetComponent<BoxCollider>().size, Is.EqualTo(size));
                    var at = chip.localPosition;
                    if (j < positions.Count)
                    {
                        Assert.That(at, Is.EqualTo(positions[j]));
                        continue;
                    }
                    Assert.That(Mathf.Abs(at.x) + size.x / 2, Is.LessThan(0.897f));
                    Assert.That(Mathf.Abs(at.y) + size.y / 2, Is.LessThan(0.7f));
                    Assert.That(Mathf.Abs(at.z) + size.z / 2, Is.LessThan(0.6f));
                    var bounds = new Bounds(at, size);
                    foreach (var previous in positions)
                        if (bounds.Intersects(new Bounds(previous, size)))
                            Assert.Fail($"Chip {j} intersects the chip at {previous}.");
                    positions.Add(at);
                }
            }
        }

        private static void CheckRecipeChanges(Scene scene, FragmentEffect effect)
        {
            Assert.That(FragmentEffect.CheckRecipe, Is.Not.Null);
            Assert.That(FragmentEffect.CheckRecipe(effect), Is.Null);
            var original = effect.PiecesRoot;
            var modified = UnityEngine.Object.Instantiate(original);
            try
            {
                SceneManager.MoveGameObjectToScene(modified, scene);
                modified.transform.GetChild(0).localPosition += Vector3.up;
                effect.PiecesRoot = modified;
                Assert.That(FragmentEffect.CheckRecipe(effect), Is.Not.Empty);
                Assert.DoesNotThrow(() => new FragmentRecipeCheck().OnProcessScene(scene, null));
                Assert.Throws<BuildFailedException>(() => FragmentRecipeCheck.ValidateScene(scene));
                effect.PiecesRoot = null;
                Assert.That(FragmentEffect.CheckRecipe(effect), Is.Null);
                Assert.DoesNotThrow(() => FragmentRecipeCheck.ValidateScene(scene));
            }
            finally
            {
                effect.PiecesRoot = original;
                UnityEngine.Object.DestroyImmediate(modified);
            }
        }

        [UnityTest]
        public IEnumerator ImpactLandsPushesResetsAndReplaysTheSameBoards()
        {
            Build();
            yield return new EnterPlayMode();
            yield return ExerciseCrate();
            yield return new ExitPlayMode();
        }

        [UnityTest]
        public IEnumerator ComparisonReusesBothGroupsAndRollsBackRejectedHits()
        {
            Build();
            yield return new EnterPlayMode();
            yield return ExerciseComparison();
            yield return new ExitPlayMode();
        }

        private static IEnumerator ExerciseComparison()
        {
            string path = SessionState.GetString(FolderKey, "") + "/Fragment Crate.unity";
            var scene = EditorSceneManager.LoadSceneInPlayMode(path,
                new LoadSceneParameters(LoadSceneMode.Additive, LocalPhysicsMode.Physics3D));
            yield return null;
            var effect = GetEffect(scene);
            var crate = effect.GetComponent<FragmentCrateDemo>();
            var chips = effect.AdditionalGroups.Single();
            var world = effect.ParticleWorld;
            crate.ShowControls = false;
            Assert.That(crate.Mode, Is.EqualTo(FragmentCrateMode.Rigidbody));
            int plays = 0, recycled = 0, completed = 0, damages = 0, breaks = 0;
            int lastPlayed = 0, lastRecycled = 0;
            effect.OnPlay.AddListener(id => { plays++; lastPlayed = id; });
            effect.OnRecycled.AddListener((id, _) => { recycled++; lastRecycled = id; });
            effect.OnComplete.AddListener(_ => completed++);
            crate.Damaged += _ => damages++;
            crate.Broken += () => breaks++;
            Assert.That(world.Ready, Is.False);
            Assert.That(crate.Select(FragmentCrateMode.Rigidbody, 31), Is.False);
            Assert.That(crate.Select(FragmentCrateMode.Rigidbody, 32), Is.True, crate.LastError);
            effect.SetPool(0, 1, 1, 45);
            Assert.That(crate.Strike(), Is.False, "A 45-body budget cannot admit the required 14 + 32 pieces.");
            Assert.That(crate.LastError, Is.Not.Empty);
            Assert.That(plays + recycled + completed + damages + breaks, Is.Zero);
            Assert.That(crate.DamageCount + crate.BreakCount + crate.ActivePieces, Is.Zero);
            Assert.That(effect.GetActiveCount(0) + effect.GetActiveCount(1), Is.Zero);
            Assert.That(crate.Health, Is.EqualTo(FragmentCrateDemo.Integrity));
            Assert.That(crate.GetComponent<Renderer>().enabled && crate.GetComponent<Collider>().enabled, Is.True);

            bool gpu = SystemInfo.supportsComputeShaders && SystemInfo.supportsAsyncGPUReadback;
            effect.Seed = 72;
            foreach (FragmentCrateMode mode in Enum.GetValues(typeof(FragmentCrateMode)))
            foreach (int count in FragmentCrateDemo.DebrisCounts)
            {
                plays = recycled = completed = damages = breaks = 0;
                bool particleBoards = mode == FragmentCrateMode.PhysicsParticles;
                bool particleChips = mode != FragmentCrateMode.Rigidbody && count != 0;
                int simulated = (particleBoards ? 14 : 0) + (particleChips ? count : 0);
                string label = $"Crate {mode} boards=14 chips={count} particleGroups={simulated}";
                Assert.That(crate.Select(mode, count), Is.True, crate.LastError);
                Assert.That(effect.Motion == FragmentMotion.PhysicsParticles, Is.EqualTo(particleBoards));
                Assert.That(chips.Motion == FragmentMotion.PhysicsParticles, Is.EqualTo(particleChips));
                Assert.That(chips.Enabled, Is.EqualTo(count != 0));
                Assert.That(chips.Optional, Is.False);
                if (simulated > 0 && !gpu)
                {
                    Assert.That(crate.PrepareComparison(), Is.False);
                    Assert.That(crate.Strike(), Is.False);
                    Assert.That(crate.LastError, Is.Not.Empty);
                    Assert.That(crate.ActivePieces + crate.DamageCount + crate.BreakCount, Is.Zero);
                    Assert.That(plays + recycled + completed + damages + breaks, Is.Zero);
                    Debug.Log($"{label} PASS unsupported GPU rejected, step={world.StepCount} readback={world.ReadbackStep}");
                    continue;
                }
                Assert.That(crate.PrepareComparison(), Is.True, crate.LastError);
                Assert.That(effect.GetAvailableCount(0), Is.EqualTo(1));
                if (count != 0)
                    Assert.That(effect.GetAvailableCount(1), Is.EqualTo(1));
                if (mode == FragmentCrateMode.Rigidbody)
                    Assert.That(world.Ready, Is.False);
                Assert.That(crate.Strike(), Is.True, crate.LastError);
                Assert.That(crate.Strike(), Is.False);
                Assert.That(crate.DamageCount, Is.EqualTo(1));
                Assert.That(crate.BreakCount, Is.EqualTo(1));
                Assert.That((plays, damages, breaks, recycled, completed), Is.EqualTo((1, 1, 1, 0, 0)));
                Assert.That(crate.ActivePieces, Is.EqualTo(14 + count));
                Assert.That(world.ActiveCount, Is.EqualTo(simulated));
                var first = crate.Playback;
                var main = first.GetGroup(0);
                var second = first.GetGroup(1);
                var boards = first.Root;
                var debris = second.Root;
                Assert.That(lastPlayed, Is.EqualTo(first.Id));
                Assert.That(first.ActiveGroupCount, Is.EqualTo(count == 0 ? 1 : 2));
                Assert.That(first.PieceCount, Is.EqualTo(14 + count));
                Assert.That(main.Root, Is.SameAs(boards));
                Assert.That(main.PieceCount, Is.EqualTo(14));
                Assert.That(second.PieceCount, Is.EqualTo(count));
                Assert.That(second.IsActive, Is.EqualTo(count != 0));
                Assert.That(effect.GetActiveCount(0), Is.EqualTo(1));
                Assert.That(effect.GetActiveCount(1), Is.EqualTo(count == 0 ? 0 : 1));
                if (count != 0)
                {
                    Assert.That(debris.transform.parent, Is.SameAs(boards.transform.parent));
                    var settings = new FragmentPlaybackSettings(effect, chips);
                    Assert.That(settings.Seed, Is.EqualTo(effect.Seed));
                    Assert.That(settings.Direction, Is.EqualTo(effect.Direction));
                    Assert.That(settings.Speed, Is.EqualTo(effect.Speed));
                    Assert.That(settings.Spin, Is.EqualTo(effect.Spin));
                    Assert.That(settings.Duration, Is.EqualTo(effect.Duration));
                    Assert.That(settings.Hold, Is.True);
                }
                Assert.That(crate.Push(), Is.EqualTo(14 + count));
                scene.GetPhysicsScene().Simulate(0.02f);
                int step = world.StepCount;
                int readback = world.ReadbackStep;
                int frame = Time.frameCount;
                double began = Time.realtimeSinceStartupAsDouble;
                string Progress() => $"{label} step={step}->{world.StepCount} readback={readback}->{world.ReadbackStep} " +
                    $"frames={Time.frameCount - frame} wait={Time.realtimeSinceStartupAsDouble - began:F3}s";
                if (simulated > 0)
                {
                    var piece = (particleChips ? debris : boards).transform.GetChild(0);
                    var start = piece.position;
                    float capture = Time.captureDeltaTime;
                    try
                    {
                        Time.captureDeltaTime = Time.fixedDeltaTime;
                        while (world.ReadbackStep < step + 3 && world.Ready &&
                            Time.realtimeSinceStartupAsDouble - began < 5.0)
                            yield return null;
                    }
                    finally
                    {
                        Time.captureDeltaTime = capture;
                    }
                    Assert.That(world.StepCount, Is.GreaterThanOrEqualTo(step + 3),
                        $"{Progress()} FixedUpdate did not advance. {world.LastError}");
                    Assert.That(world.ReadbackStep, Is.GreaterThanOrEqualTo(step + 3),
                        $"{Progress()} GPU readback did not finish. {world.LastError}");
                    Assert.That(Vector3.Distance(start, piece.position), Is.GreaterThan(0.001f), Progress());
                }
                Assert.That(crate.Replay(mode, count), Is.True, crate.LastError);
                Assert.That(crate.Playback.Root, Is.SameAs(boards));
                Assert.That(crate.Playback.GetGroup(1).Root, Is.SameAs(debris));
                Assert.That(first.Cancel() || main.IsActive || second.IsActive, Is.False);
                Assert.That(lastRecycled, Is.EqualTo(first.Id));
                Assert.That(lastPlayed, Is.EqualTo(crate.Playback.Id));
                Assert.That((plays, damages, breaks, recycled, completed), Is.EqualTo((2, 2, 2, 1, 0)));
                Assert.That(crate.ActivePieces, Is.EqualTo(14 + count));
                crate.ResetCrate();
                Assert.That(lastRecycled, Is.EqualTo(lastPlayed));
                Assert.That((plays, damages, breaks, recycled, completed), Is.EqualTo((2, 2, 2, 2, 0)));
                Assert.That(effect.GetActiveCount(0) + effect.GetActiveCount(1), Is.Zero);
                Assert.That(world.ActiveCount + crate.ActivePieces + crate.Push(), Is.Zero);
                Assert.That(crate.GetComponent<Renderer>().enabled && crate.GetComponent<Collider>().enabled, Is.True);
                Debug.Log($"{Progress()} PASS");
            }
            if (gpu)
            {
                Assert.That(world.ReservedCount, Is.EqualTo(14 + 32 + 128 + 512));
                CheckPreparedWorld(world, crate.GetComponent<BoxCollider>());
            }
        }

        /// <summary>Read the actual solver's serialized settings without adding a particle assembly dependency.</summary>
        private static void CheckPreparedWorld(FragmentParticleWorld world, BoxCollider otherFloor)
        {
            var floor = world.Floor;
            Assert.That(world.Configure(1, otherFloor), Is.False);
            Assert.That(world.Configure(1, otherFloor, false, false, false), Is.False);
            Assert.That(world.LastError, Is.Not.Empty);
            Assert.That(world.Ready, Is.True);
            Assert.That(world.Capacity, Is.EqualTo(700));
            Assert.That(world.Floor, Is.SameAs(floor));
            Assert.That(world.InterpolateColliders && world.StabilizeRigidContacts && world.SweepPlateContacts, Is.True);
            Assert.That(world.TryGetComponentInChildren(out MonoBehaviour solver, true), Is.True);
            using var serialized = new SerializedObject(solver);
            var settings = serialized.FindProperty("_settings");
            Assert.That(settings.FindPropertyRelative("substeps").intValue, Is.EqualTo(8));
            Assert.That(settings.FindPropertyRelative("interpolateColliders").boolValue, Is.True);
            Assert.That(settings.FindPropertyRelative("stabilizeRigidContacts").boolValue, Is.True);
            Assert.That(settings.FindPropertyRelative("sweepPlateContacts").boolValue, Is.True);
            Assert.That(settings.FindPropertyRelative("damping").floatValue, Is.EqualTo(0.35f));
            Assert.That(settings.FindPropertyRelative("settleOnStaticPlates").boolValue, Is.True);
            world.MarkFloorTeleported();
        }

        /// <summary>Translation and rotation of an intact crate cannot increase distances between board centres.</summary>
        private static void AssertSpread(Rigidbody[] boards, Vector3[] initial, float minimumGain)
        {
            int pairs = 0, separated = 0;
            for (int i = 0; i < boards.Length; i++)
            for (int j = 0; j < i; j++)
            {
                float before = Vector3.Distance(initial[i], initial[j]);
                float after = Vector3.Distance(boards[i].position, boards[j].position);
                if (after - before >= minimumGain)
                    separated++;
                pairs++;
            }
            Assert.That(separated * 2, Is.GreaterThanOrEqualTo(pairs),
                $"Only {separated}/{pairs} board pairs moved at least {minimumGain} m farther apart.");
        }

        private static IEnumerator ExerciseCrate()
        {
            string path = SessionState.GetString(FolderKey, "") + "/Fragment Crate.unity";
            var scene = EditorSceneManager.LoadSceneInPlayMode(path,
                new LoadSceneParameters(LoadSceneMode.Additive, LocalPhysicsMode.Physics3D));
            yield return null;
            Assert.That(scene.isLoaded, Is.True);
            var physics = scene.GetPhysicsScene();
            var effect = GetEffect(scene);
            var crate = effect.GetComponent<FragmentCrateDemo>();
            var intact = crate.GetComponent<Renderer>();
            var shell = crate.GetComponent<Collider>();
            var floor = scene.GetRootGameObjects().Single(go => go != crate.gameObject && go.TryGetComponent<Collider>(out _));
            var landing = floor.AddComponent<GroundContact>();
            var data = effect.Data;
            int version = data.Version;
            int damages = 0, breaks = 0, plays = 0;
            crate.Damaged += _ => damages++;
            crate.Broken += () => breaks++;
            effect.OnPlay.AddListener(_ => plays++);

            Assert.That(crate.Strike(0.1f), Is.False);
            Assert.That(crate.Health, Is.EqualTo(FragmentCrateDemo.Integrity));
            Assert.That(damages + breaks + plays, Is.Zero);
            Assert.That(crate.Strike(), Is.True, effect.LastError);
            Assert.That(crate.Strike(), Is.False);
            Assert.That(damages, Is.EqualTo(1));
            Assert.That(breaks, Is.EqualTo(1));
            Assert.That(plays, Is.EqualTo(1));
            Assert.That(crate.IsBroken && !intact.enabled && !shell.enabled, Is.True);
            var first = crate.Playback;
            var bodies = first.Root.GetComponentsInChildren<Rigidbody>();
            Assert.That(bodies.Length, Is.EqualTo(data.PieceCount));
            var initial = bodies.Select(body => body.position).ToArray();
            var orientation = bodies.Select(body => body.rotation).ToArray();
            Assert.That(bodies.All(body => body.detectCollisions && !body.isKinematic), Is.True);
            for (int i = 0; i < 12; i++)
                physics.Simulate(0.02f);
            AssertSpread(bodies, initial, 0.35f);
            Assert.That(bodies.Where((body, i) => Mathf.Abs(body.position.z - initial[i].z) > 0.01f).Any(), Is.True);
            Assert.That(bodies.Where((body, i) =>
            {
                var rotation = body.rotation * Quaternion.Inverse(orientation[i]);
                return Mathf.Abs(rotation.x) > 0.005f && Mathf.Abs(rotation.y) > 0.005f;
            }).Any(), Is.True);
            for (int i = 0; i < 108; i++)
                physics.Simulate(0.02f);
            AssertSpread(bodies, initial, 0.5f);
            Assert.That(landing.Contacts, Is.GreaterThan(0), "No board touched the range.");
            Assert.That(bodies.All(body => body.position.y > -0.05f), Is.True);
            float height = bodies.Average(body => body.position.y);
            Assert.That(crate.Push(), Is.EqualTo(data.PieceCount));
            for (int i = 0; i < 8; i++)
                physics.Simulate(0.02f);
            Assert.That(bodies.Average(body => body.position.y), Is.GreaterThan(height + 0.05f));

            crate.ResetCrate();
            Assert.That(first.IsActive || crate.IsBroken, Is.False);
            Assert.That(effect.ActiveCount, Is.Zero);
            Assert.That(shell.enabled && intact.enabled, Is.True);
            Assert.That(crate.Health, Is.EqualTo(FragmentCrateDemo.Integrity));
            Assert.That(crate.Replay(FragmentMotion.Procedural), Is.True, effect.LastError);
            Assert.That(crate.Push(), Is.Zero);
            var arc = crate.Playback.Root.transform.GetChild(0);
            var start = arc.position;
            Assert.That(first.Cancel(), Is.False);
            Assert.That(crate.Playback.IsActive, Is.True);
            float until = Time.realtimeSinceStartup + 3f;
            while (arc && Vector3.Distance(start, arc.position) < 0.001f && Time.realtimeSinceStartup < until)
                yield return null;
            Assert.That(Vector3.Distance(start, arc.position), Is.GreaterThanOrEqualTo(0.001f));
            Assert.That(crate.Replay(FragmentMotion.Physics3D), Is.True, effect.LastError);
            Assert.That(effect.Data, Is.SameAs(data));
            Assert.That(effect.Data.Version, Is.EqualTo(version));
            Assert.That(crate.Playback.PieceCount, Is.EqualTo(data.PieceCount));
            Assert.That(damages, Is.EqualTo(3));
            Assert.That(breaks, Is.EqualTo(3));
            Assert.That(plays, Is.EqualTo(3));
            crate.ResetCrate();
            Assert.That(effect.ActiveCount, Is.Zero);
            Assert.That(crate.Select(FragmentCrateMode.Hybrid, 0), Is.True, crate.LastError);
            Assert.That(crate.PrepareComparison(), Is.True, crate.LastError);
            Assert.That(crate.Strike(), Is.True, crate.LastError);
            Assert.That(crate.Playback.PieceCount, Is.EqualTo(14));
            Assert.That(effect.ParticleWorld.Ready, Is.False);
            Assert.That(effect.ParticleWorld.TryGetComponentInChildren<MonoBehaviour>(out _, true), Is.False);
            crate.ResetCrate();
            CheckLegacyLoad(effect);
        }

        /// <summary>An inactive parent lets the test restore each serialized layout before the sample's first Awake.</summary>
        private static void CheckLegacyLoad(FragmentEffect source)
        {
            var host = new GameObject("Legacy crate layouts");
            host.SetActive(false);
            SceneManager.MoveGameObjectToScene(host, source.gameObject.scene);
            try
            {
                var previous = UnityEngine.Object.Instantiate(source, host.transform, false);
                previous.AdditionalGroups = Array.Empty<FragmentGroupSettings>();
                var oldChild = GameObjectUtility.Create<FragmentEffect>(previous.transform);
                oldChild.enabled = false;
                var original = UnityEngine.Object.Instantiate(source, host.transform, false);
                original.AdditionalGroups = Array.Empty<FragmentGroupSettings>();
                original.GetComponent<FragmentCrateDemo>().ConfigureDebris(Array.Empty<FragmentCrateDemo.DebrisSet>());
                var custom = UnityEngine.Object.Instantiate(source, host.transform, false);
                var authored = new FragmentGroupSettings { Name = "Cedar chips", Data = source.Data, Enabled = false };
                custom.AdditionalGroups = new[] { authored };
                host.SetActive(true);

                var demo = previous.GetComponent<FragmentCrateDemo>();
                Assert.That(previous.AdditionalGroups.Single().Enabled, Is.False);
                Assert.That(demo.Replay(FragmentCrateMode.Rigidbody, 32), Is.True, demo.LastError);
                Assert.That(demo.Playback.PieceCount, Is.EqualTo(46));
                Assert.That(demo.Playback.GetGroup(1).PieceCount, Is.EqualTo(32));
                Assert.That(oldChild.enabled || oldChild.Current.IsActive, Is.False);
                demo.ResetCrate();

                var boardsOnly = original.GetComponent<FragmentCrateDemo>();
                Assert.That(original.AdditionalGroups, Is.Empty);
                Assert.That(boardsOnly.Replay(FragmentMotion.Physics3D), Is.True, boardsOnly.LastError);
                Assert.That(boardsOnly.Playback.PieceCount, Is.EqualTo(14));
                boardsOnly.ResetCrate();
                Assert.That(boardsOnly.Select(FragmentCrateMode.Rigidbody, 32), Is.False);
                Assert.That(custom.GetComponent<FragmentCrateDemo>().Select(FragmentCrateMode.Hybrid, 32), Is.False);
                Assert.That(custom.AdditionalGroups.Single(), Is.SameAs(authored));
                Assert.That(authored.Data, Is.SameAs(source.Data));
                Assert.That(authored.Enabled, Is.False);
            }
            finally
            {
                host.SetActive(false);
                UnityEngine.Object.Destroy(host);
            }
        }
    }
}
