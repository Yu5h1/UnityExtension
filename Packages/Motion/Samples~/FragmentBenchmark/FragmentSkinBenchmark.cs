// Standalone player probe for the generated two-group skinned character. Keep verification outside timing.
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
using System;
using System.Collections;
using System.Globalization;
using System.IO;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using Stopwatch = System.Diagnostics.Stopwatch;

namespace Yu5h1Lib
{
    /// <summary>Pass -fragmentSkinBenchmark new.csv, -fragmentSkinCuts for the cut skin, optionally -fragmentFirst 0|1|2 and -fragmentSkinShots.</summary>
    public sealed class FragmentSkinBenchmark : MonoBehaviour
    {
        private const float Step = 0.02f;
        private const int Runs = 3, Frames = 120, Bursts = 100, Rest = 150, Lift = 15;
        private const float Tolerance = 0.0001f;
        private static readonly double Milliseconds = 1000d / Stopwatch.Frequency;
        private static readonly float[] Phases = { 0.18f, 0.68f };
        private static readonly CultureInfo Format = CultureInfo.InvariantCulture;
        private readonly Vector3[][] reference = new Vector3[2][];
        private readonly Timing[] samples = new Timing[Runs * Frames + Bursts];
        private string path;
        private int first, errors, rendered;
        private bool shots, cuts;
        private FragmentCutMethod method;
        private FragmentSkinCutProof cut;
        private StreamWriter log, proof;
        private Mesh snapshot;
        private FragmentSkinDemo demo;
        private FragmentEffect effect;
        private FragmentParticleWorld world;
        private GameObject primary, secondary;
        private int total, gpu;

        private struct Timing
        {
            internal double frame, launch, bake;
            internal int lag;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Begin()
        {
            string[] args = Environment.GetCommandLineArgs();
            int flag = Array.IndexOf(args, "-fragmentSkinBenchmark");
            if (flag < 0) return;
            int order = Array.IndexOf(args, "-fragmentFirst"), first = 0;
            if (flag + 1 >= args.Length || !args[flag + 1].EndsWith(".csv", StringComparison.OrdinalIgnoreCase) ||
                File.Exists(args[flag + 1]) || File.Exists(args[flag + 1] + ".proof.csv") ||
                (order >= 0 && (order + 1 >= args.Length || !int.TryParse(args[order + 1], out first) || first < 0 || first > 2)))
            {
                Debug.LogError("Supply an unused .csv path and a starting mode from 0 to 2.");
                Application.Quit(2);
                return;
            }
            var runner = GameObjectUtility.Create<FragmentSkinBenchmark>();
            DontDestroyOnLoad(runner.gameObject);
            runner.path = args[flag + 1];
            runner.first = first;
            runner.shots = Array.IndexOf(args, "-fragmentSkinShots") >= 0;
            runner.cuts = Array.IndexOf(args, "-fragmentSkinCuts") >= 0;
            if (Array.IndexOf(args, "-fragmentVoronoi") >= 0)
            {
                runner.cuts = true;
                runner.method = FragmentCutMethod.Voronoi;
            }
            DelayPrewarm(SceneManager.GetActiveScene(), LoadSceneMode.Single);
            SceneManager.sceneLoaded += DelayPrewarm;
        }

        // Keep the default Hybrid Start from allocating GPU slots before selecting the measured mode.
        private static void DelayPrewarm(Scene scene, LoadSceneMode _)
        {
            foreach (var root in scene.GetRootGameObjects())
                if (root.TryGetComponent<FragmentSkinDemo>(out var actor))
                    actor.GetComponent<FragmentEffect>().enabled = false;
        }

        private void Count(Camera camera)
        {
            if (camera.cameraType == CameraType.Game) ++rendered;
        }

        private void Count(ScriptableRenderContext context, Camera camera) => Count(camera);

        private void OnLog(string message, string stack, LogType type)
        {
            if (type == LogType.Error || type == LogType.Exception || type == LogType.Assert) ++errors;
        }

        private IEnumerator Start()
        {
            Application.logMessageReceived += OnLog;
            Camera.onPreRender += Count;
            RenderPipelineManager.beginCameraRendering += Count;
            var run = Run();
            while (true)
            {
                try
                {
                    if (!run.MoveNext()) break;
                }
                catch (Exception exception)
                {
                    ++errors;
                    Debug.LogException(exception);
                    break;
                }
                yield return run.Current;
            }
            Camera.onPreRender -= Count;
            SceneManager.sceneLoaded -= DelayPrewarm;
            RenderPipelineManager.beginCameraRendering -= Count;
            Application.logMessageReceived -= OnLog;
            if (snapshot) Destroy(snapshot);
            log?.Dispose();
            proof?.Dispose();
            Debug.Log($"[SkinBench] Done errors={errors} rendered={rendered}");
            Application.Quit(errors == 0 ? 0 : 1);
        }

        private IEnumerator Run()
        {
            Application.runInBackground = true;
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = -1;
            Time.captureDeltaTime = Time.fixedDeltaTime = Step;
            log = new StreamWriter(File.Open(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read));
            proof = new StreamWriter(File.Open(path + ".proof.csv", FileMode.CreateNew, FileAccess.Write, FileShare.Read));
            snapshot = new Mesh();
            log.WriteLine("mode,phase,run,frame,wall_ms,launch_ms,skin_ms,pose_lag_steps,first_mode");
            proof.WriteLine("mode,phase,primary,secondary,gpu,vertices,triangles,animation_m,phase_delta_m,match_mm," +
                "warm_ms,first_ms,first_skin_ms,moved,raised,min_center_y_m,steps,readback,active,first_mode" +
                (cuts ? FragmentSkinCutProof.Header : ""));
            Debug.Log($"[SkinBench] {Application.unityVersion} {SystemInfo.processorType} {SystemInfo.graphicsDeviceName} " +
                $"{SystemInfo.graphicsDeviceType} {Screen.width}x{Screen.height} method={method} shots={shots} fixed={Step} first={first}");
            for (int i = 0; i < 6; ++i)
            {
                if (i != 0) yield return SceneManager.LoadSceneAsync(0);
                int pose = i / 3;
                var mode = (FragmentCrateMode)((first + i + pose) % 3);
                demo = null;
                foreach (var root in SceneManager.GetActiveScene().GetRootGameObjects())
                    if (root.TryGetComponent<FragmentSkinDemo>(out var instance))
                    {
                        Check(!demo, "Multiple character demos in scene zero.");
                        demo = instance;
                    }
                Check(demo && demo.Effect && demo.Source && demo.Effect.Source == demo.Source, "Missing generated character.");
                demo.ShowControls = false;
                effect = demo.Effect;
                world = effect.ParticleWorld;
                for (int frame = 0; frame < 16; ++frame) yield return null;
                Check(demo.SelectCut(method) && demo.CutMethod == method, "Missing requested cut.");
                var test = Verify(mode, pose, i == 0);
                while (test.MoveNext()) yield return test.Current;
                Check(errors == 0, "Error during proof.");
                var timing = Measure(mode, Phases[pose]);
                while (timing.MoveNext()) yield return timing.Current;
                Check(errors == 0, "Error during timing.");
            }
            SceneManager.sceneLoaded -= DelayPrewarm;
            yield return SceneManager.LoadSceneAsync(0);
            yield return null;
            demo = null;
            foreach (var root in SceneManager.GetActiveScene().GetRootGameObjects())
                if (root.TryGetComponent<FragmentSkinDemo>(out var actor)) demo = actor;
            Check(demo && demo.Mode == FragmentCrateMode.Hybrid && demo.Effect.ParticleWorld.Ready &&
                demo.Effect.GetAvailableCount(0) == 1 && demo.Effect.GetAvailableCount(1) == 1, "Hybrid startup failed.");
            effect = demo.Effect;
            world = effect.ParticleWorld;
            Check(demo.SelectCut(method) && demo.CutMethod == method, "Missing cut after warm startup.");
            if (cuts) cut = new FragmentSkinCutProof(demo);
            int minor = effect.AdditionalGroups[0].Data.PieceCount;
            Check(effect.Data.PieceCount + minor == total, "Changed group sizes after startup.");
            foreach (var mode in new[] { FragmentCrateMode.Hybrid, FragmentCrateMode.Rigidbody,
                FragmentCrateMode.PhysicsParticles, FragmentCrateMode.Hybrid })
            {
                Check(demo.Select(mode) && demo.Source.enabled && !demo.IsBroken && world.ActiveCount == 0,
                    "Switch did not restore the character.");
                Check(demo.SelectClip("Strike"), demo.LastError);
                var start = Capture();
                for (int frame = 0; frame < 11; frame++) yield return null;
                var live = Capture();
                Check(Distance(start, live) > .01f, "No visible Strike motion.");
                cut?.CheckMotion(start, live);
                int count = effect.SkinCaptureCount;
                Check(demo.Strike(), demo.LastError);
                Check(effect.SkinCaptureCount == count + 1 && demo.Playback.ActiveGroupCount == 2 &&
                    world.ActiveCount == (mode == FragmentCrateMode.Rigidbody ? 0 :
                        mode == FragmentCrateMode.Hybrid ? minor : total), "Wrong live Strike routing.");
                Debug.Log($"[SkinBench] Strike {mode} error_mm={Geometry(live) * 1000f:F6}");
                for (int frame = 0; frame < 9; frame++) yield return null;
                Shot("Strike." + mode + "." + count);
                yield return null;
            }
            demo.ResetCharacter();
            Check(!demo.IsBroken && demo.Source.enabled && world.ActiveCount == 0, "Switch cleanup failed.");
            if (cuts)
            {
                var sweep = SweepClips(minor);
                while (sweep.MoveNext()) yield return sweep.Current;
                if (demo.HasVoronoi)
                {
                    var swap = SwitchCuts();
                    while (swap.MoveNext()) yield return swap.Current;
                }
            }
        }

        private IEnumerator SwitchCuts()
        {
            var original = effect.Data;
            Check(demo.Select(FragmentCrateMode.Hybrid) && demo.SelectClip("Strike") && demo.SamplePose(.44f), demo.LastError);
            var pose = Capture();
            Check(demo.Strike(), demo.LastError);
            foreach (var next in new[] { method == FragmentCutMethod.Parallel
                ? FragmentCutMethod.Voronoi : FragmentCutMethod.Parallel, method })
            {
                yield return null;
                var old = demo.Playback;
                var detail = effect.AdditionalGroups[0].Data;
                Check(demo.SelectCut(next) && demo.Mode == FragmentCrateMode.Hybrid && demo.CutMethod == next &&
                    !old.IsActive && !demo.IsBroken && demo.Source.enabled && world.ActiveCount == 0 &&
                    demo.Paused && demo.ClipName == "Strike" && demo.Phase == .44f && Distance(pose, Capture()) < .0001f &&
                    detail != effect.AdditionalGroups[0].Data && (original == effect.Data) == (next == method),
                    "Cut switch lost the frozen pose, leaked a group or kept the old recipe.");
                cut = new FragmentSkinCutProof(demo);
                total = effect.Data.PieceCount + effect.AdditionalGroups[0].Data.PieceCount;
                Check(demo.Strike() && world.ActiveCount == effect.AdditionalGroups[0].Data.PieceCount &&
                    Geometry(pose) <= .0001f, "Wrong pose or physics after a cut switch.");
            }
            demo.ResetCharacter();
            Check(world.ActiveCount == 0 && demo.Source.enabled, "Cut switch leaked bodies.");
            Debug.Log("[SkinBench] Cut round trip OK");
        }

        /// <summary>Sample full animation cycles after timing, including rapid GPU returns between adjacent poses.</summary>
        private IEnumerator SweepClips(int minor)
        {
            const int samples = 32;
            demo.ShowControls = false;
            foreach (var mode in new[] { FragmentCrateMode.Rigidbody, FragmentCrateMode.PhysicsParticles, FragmentCrateMode.Hybrid })
            {
                Check(demo.Select(mode), demo.LastError);
                int expected = mode == FragmentCrateMode.Rigidbody ? 0 : mode == FragmentCrateMode.Hybrid ? minor : total;
                foreach (var name in new[] { "Run", "Strike" })
                {
                    Check(demo.SelectClip(name), demo.LastError);
                    float peak = 0f;
                    for (int i = 0; i < samples; i++)
                    {
                        Check(demo.SamplePose((float)i / samples), demo.LastError);
                        var posed = Capture();
                        int count = effect.SkinCaptureCount;
                        Check(demo.Strike(), $"{name} {mode} {i}: {demo.LastError}");
                        Check(effect.SkinCaptureCount == count + 1 && demo.Playback.PieceCount == total &&
                            world.ActiveCount == expected && !demo.Source.enabled, "Incomplete pose sweep hit.");
                        peak = Mathf.Max(peak, Geometry(posed));
                        yield return null;
                        demo.ResetCharacter();
                        Check(world.ActiveCount == 0 && demo.Source.enabled, "Pose sweep leaked bodies.");
                    }
                    Debug.Log($"[SkinBench] Sweep {name} {mode} hits={samples} error_mm={peak * 1000f:F6}");
                }
            }
        }

        private IEnumerator Verify(FragmentCrateMode mode, int pose, bool firstScene)
        {
            float phase = Phases[pose];
            Check(demo.Select(mode) && demo.Mode == mode, demo.LastError);
            Check(world && world.Floor && !world.Ready && effect.AdditionalGroups.Length == 1 &&
                effect.AdditionalGroups[0].Enabled && !effect.AdditionalGroups[0].Optional, "Invalid initial group configuration.");
            int major = effect.Data.PieceCount, minor = effect.AdditionalGroups[0].Data.PieceCount;
            total = major + minor;
            gpu = mode == FragmentCrateMode.Rigidbody ? 0 : mode == FragmentCrateMode.Hybrid ? minor : total;
            Check(major > 0 && minor > 0 && world.Capacity >= total, "Both groups must fit the particle world.");
            if (!cuts) Check(major == 15 && minor == 32 && demo.Source.bones.Length >= 46, "Expected the 47-piece rig.");
            Check(effect.Motion == (gpu == total ? FragmentMotion.PhysicsParticles : FragmentMotion.Physics3D) &&
                effect.AdditionalGroups[0].Motion == (gpu > 0 ? FragmentMotion.PhysicsParticles : FragmentMotion.Physics3D),
                "Incorrect physics routing.");
            long start = Stopwatch.GetTimestamp();
            effect.enabled = true;
            Check(demo.PrepareComparison(), demo.LastError);
            double warm = Elapsed(start);
            Check(world.ActiveCount == 0 && world.ReservedCount == gpu && world.Ready == (gpu > 0), "Prewarm capacity mismatch.");
            if (cuts) cut = new FragmentSkinCutProof(demo);
            if (firstScene && shots)
            {
                demo.ShowControls = true;
                Check(demo.SelectClip("Strike") && demo.SamplePose(0.44f) && demo.ClipName == "Strike", demo.LastError);
                Shot("Strike44");
                yield return null;
                demo.ShowControls = false;
            }
            Check(demo.SelectClip("Run") && demo.SamplePose(phase), demo.LastError);
            demo.Resume();
            Vector3[] before = Capture();
            for (int frame = 0; frame < 7; ++frame) yield return null;
            Check(!demo.Paused && demo.ClipName == "Run", "Run must be playing before the live strike.");
            Vector3[] live = Capture();
            float animation = Distance(before, live);
            Check(animation > 0.01f, "No visible animation on the live character.");
            cut?.CheckMotion(before, live);
            int captures = effect.SkinCaptureCount;
            start = Stopwatch.GetTimestamp();
            Check(demo.Strike(), demo.LastError);
            double firstHit = Elapsed(start);
            double firstSkin = effect.LastSkinBakeMilliseconds;
            primary = demo.Playback.Root;
            secondary = demo.Playback.GetGroup(1).Root;
            Activated(captures);
            float error = Geometry(live);
            FragmentPlayback old = demo.Playback;
            yield return null;
            Return();
            Check(demo.SamplePose(phase) && demo.Paused && Mathf.Abs(demo.Phase - phase) < 0.0001f, "Cannot freeze Run.");
            string name = $"{mode}.{Mathf.RoundToInt(phase * 100f)}";
            demo.ShowControls = firstScene && shots;
            Shot(name + ".whole");
            yield return null;
            Vector3[] frozen = Capture();
            reference[pose] ??= frozen;
            Check(Distance(reference[pose], frozen) < Tolerance, "Different starting geometry for the same Run pose.");
            float phaseDelta = pose == 0 ? 0f : Distance(reference[0], frozen);
            Check(pose == 0 || phaseDelta > 0.05f, "Both frozen poses look alike.");
            captures = effect.SkinCaptureCount;
            Check(demo.Strike(), demo.LastError);
            Activated(captures);
            Check(!old.IsActive && !old.Cancel(), "A stale playback cancelled a new hit.");
            error = Mathf.Max(error, Geometry(frozen));
            Shot(name + ".hit");
            var pieces = new Rigidbody[total];
            var origin = new Vector3[total];
            var atRest = new float[total];
            var lift = new float[total];
            int next = 0;
            for (int group = 0; group < 2; ++group)
            {
                bool particles = gpu == total || (group == 1 && gpu > 0);
                foreach (Transform child in demo.Playback.GetGroup(group).Root.transform)
                {
                    var body = child.GetComponent<Rigidbody>();
                    var box = child.GetComponent<BoxCollider>();
                    Check(body && body.isKinematic == particles && body.detectCollisions != particles &&
                        box && box.enabled != particles && child.GetComponent<MeshRenderer>().enabled,
                        $"Wrong proxy on {child.name}, expected GPU={particles}.");
                    origin[next] = child.position;
                    pieces[next++] = body;
                }
            }
            Check(next == total, "Unexpected child count.");
            int from = world.StepCount, moved = 0, raised = 0;
            Bounds floor = world.Floor.bounds;
            float minY = float.PositiveInfinity;
            for (int frame = 1; frame <= Rest + Lift; ++frame)
            {
                yield return null;
                demo.ShowControls = false;
                if (gpu != 0)
                {
                    AsyncGPUReadback.WaitAllRequests();
                    Check(world.Ready && world.StepCount == from + frame && world.ReadbackStep == world.StepCount,
                        $"Unsynchronised pose {mode} {frame} expected={from + frame} got={world.StepCount}/{world.ReadbackStep}.");
                }
                for (int i = 0; i < total; ++i)
                {
                    var body = pieces[i];
                    Vector3 p = body.isKinematic ? body.transform.position : body.position;
                    Check(float.IsFinite(p.sqrMagnitude) && p.y >= floor.max.y - .001f && p.x >= floor.min.x &&
                        p.x <= floor.max.x && p.z >= floor.min.z && p.z <= floor.max.z,
                        $"Fragment {i} ({body.name}) escaped the stage at {frame}, position {p:F6}, floor minimum Y={floor.max.y - .001f:F6}.");
                    minY = Mathf.Min(minY, p.y);
                    if (frame == 15)
                    {
                        float distance = Vector3.Distance(origin[i], p);
                        if (distance > .01f) ++moved;
                        else Debug.Log($"[SkinBench] {body.name} movement {distance:F6}m <= 0.01m at step 15.");
                    }
                    if (frame == Rest) atRest[i] = p.y;
                    else if (frame > Rest) lift[i] = Mathf.Max(lift[i], p.y - atRest[i]);
                }
                if (frame == 12) Shot(name + ".spread");
                if (frame == Rest)
                {
                    Shot(name + ".rest");
                    Check(demo.Push() == total, "Missing second impulse.");
                }
            }
            for (int i = 0; i < total; ++i)
                if (lift[i] > 0.02f) ++raised;
                else Debug.Log($"[SkinBench] {pieces[i].name} rise {lift[i]:F6}m <= 0.02m after push.");
            Check(moved == total && raised == total, $"{mode} phase={phase} moved={moved} raised={raised} of {total}.");
            Shot(name + ".push");
            yield return null;
            Return();
            int steps = world.StepCount - from, readback = world.ReadbackStep;
            if (cuts)
            {
                var alternating = Alternate(pose);
                while (alternating.MoveNext()) yield return alternating.Current;
            }
            proof.WriteLine(string.Format(Format,
                "{0},{1:F2},{2},{3},{4},{5},{6},{7:F6},{8:F6},{9:F6},{10:F6},{11:F6},{12:F6},{13},{14},{15:F6},{16},{17},{18},{19}",
                mode, phase, major, minor, gpu, frozen.Length, snapshot.triangles.Length / 3, animation, phaseDelta,
                error * 1000f, warm, firstHit, firstSkin, moved, raised, minY, steps, readback,
                world.ActiveCount, first) + (cuts ? cut.Report() : ""));
            proof.Flush();
            Debug.Log($"[SkinBench] {name} primary={major} secondary={minor} gpu={gpu} animation={animation:F5}m " +
                $"delta={phaseDelta:F5}m match={error * 1000f:F6}mm moved={moved} raised={raised} minY={minY:G6}m");
        }

        /// <summary>Keep one pool across pose changes. Flush the preceding GPU result after renting the next generation.</summary>
        private IEnumerator Alternate(int pose)
        {
            const int hits = 12;
            for (int i = 0; i < hits; ++i)
            {
                if (i > 0) Return();
                float phase = Phases[(pose + i + 1) % 2];
                Check(demo.SamplePose(phase), demo.LastError);
                var expected = Capture();
                int before = world.RefitCount, captures = effect.SkinCaptureCount, step = world.StepCount;
                long start = Stopwatch.GetTimestamp();
                bool ok = demo.Strike();
                double ms = Elapsed(start);
                Check(ok, demo.LastError);
                Activated(captures);
                if (gpu > 0) AsyncGPUReadback.WaitAllRequests();
                cut.RecordTransition(world.RefitCount - before, ms, expected, gpu);
                yield return null;
                if (gpu == 0) continue;
                Check(world.Ready && world.StepCount == step + 1, "Missing GPU step on pose change.");
                if (i == hits - 1)
                {
                    AsyncGPUReadback.WaitAllRequests();
                    Check(world.ReadbackStep == world.StepCount, "Missing GPU result after pose changes.");
                    cut.CheckReadback();
                }
            }
            Return();
        }

        private void Shot(string suffix)
        {
            if (!shots) return;
            string file = path + "." + suffix + ".png";
            Check(!File.Exists(file), "Screenshot already exists: " + file);
            ScreenCapture.CaptureScreenshot(file);
        }

        private Vector3[] Capture()
        {
            Check(demo.Source.enabled && !demo.IsBroken, "Expected the animated character before the strike.");
            demo.Source.BakeMesh(snapshot, false);
            var positions = snapshot.vertices;
            Check(positions.Length >= 1200 && snapshot.triangles.Length >= 2160 * 3, "Incomplete character geometry.");
            ToWorld(positions, demo.Source.transform);
            return positions;
        }

        private static void ToWorld(Vector3[] points, Transform transform)
        {
            Matrix4x4 matrix = transform.localToWorldMatrix;
            for (int i = 0; i < points.Length; ++i)
            {
                points[i] = matrix.MultiplyPoint3x4(points[i]);
                Check(float.IsFinite(points[i].sqrMagnitude), "Invalid mesh geometry.");
            }
        }

        private static float Distance(Vector3[] a, Vector3[] b)
        {
            Check(a.Length == b.Length, "The source mesh changed.");
            float peak = 0;
            for (int i = 0; i < a.Length; ++i)
                peak = Mathf.Max(peak, (a[i] - b[i]).sqrMagnitude);
            return Mathf.Sqrt(peak);
        }

        /// <summary>Match oriented triangles one-to-one against a separate BakeMesh, including duplicate seam vertices.</summary>
        private float Geometry(Vector3[] expected)
        {
            if (cuts) return cut.Verify(expected);
            var faces = snapshot.triangles;
            var used = new bool[faces.Length / 3];
            int count = 0;
            float peak = 0;
            for (int group = 0; group < 2; ++group)
            foreach (Transform piece in demo.Playback.GetGroup(group).Root.transform)
            {
                var mesh = piece.GetComponent<MeshFilter>().sharedMesh;
                var points = mesh.vertices;
                ToWorld(points, piece);
                var indices = mesh.triangles;
                Check(indices.Length > 0, "Empty piece.");
                for (int i = 0; i < indices.Length; i += 3)
                {
                    int index = -1;
                    float best = Tolerance * Tolerance;
                    for (int t = 0; t < faces.Length; t += 3)
                    {
                        if (used[t / 3]) continue;
                        for (int j = 0; j < 3; ++j)
                        {
                            float a = (points[indices[i]] - expected[faces[t + j]]).sqrMagnitude;
                            if (a > best) continue;
                            float b = (points[indices[i + 1]] - expected[faces[t + (j + 1) % 3]]).sqrMagnitude;
                            float c = (points[indices[i + 2]] - expected[faces[t + (j + 2) % 3]]).sqrMagnitude;
                            if (b > best || c > best) continue;
                            best = Mathf.Max(a, Mathf.Max(b, c));
                            index = t / 3;
                        }
                    }
                    if (index < 0)
                        throw new InvalidOperationException($"Unmatched triangle {i / 3} in {piece.name} at phase {demo.Phase}.");
                    used[index] = true;
                    peak = Mathf.Max(peak, best);
                    ++count;
                }
            }
            Check(count == used.Length, "Missing posed triangles.");
            return Mathf.Sqrt(peak);
        }

        private void Activated(int previous)
        {
            var playback = demo.Playback;
            Check(demo.IsBroken && !demo.Source.enabled && playback.ActiveGroupCount == 2 &&
                playback.PieceCount == total && playback.Root == primary && playback.GetGroup(1).Root == secondary &&
                playback.GetGroup(0).PieceCount == effect.Data.PieceCount && effect.LastSkippedGroupCount == 0 &&
                effect.SkinCaptureCount == previous + 1 && world.ReservedCount == gpu && world.ActiveCount == gpu,
                "Unexpected group, pool, or pose capture count.");
        }

        private void Return()
        {
            demo.ResetCharacter();
            Check(!demo.IsBroken && demo.Source.enabled && !primary.activeSelf && !secondary.activeSelf &&
                world.ActiveCount == 0 && world.ReservedCount == gpu && effect.GetActiveCount(0) == 0 &&
                effect.GetActiveCount(1) == 0 && effect.GetAvailableCount(0) == 1 && effect.GetAvailableCount(1) == 1,
                "Character or pooled bodies were not restored.");
        }

        /// <summary>Only normal rendering and asynchronous poses in this loop. Hold one pose for each replay set.</summary>
        private IEnumerator Measure(FragmentCrateMode mode, float phase)
        {
            Check(demo.SamplePose(phase), demo.LastError);
            for (int i = 0; i < 24; ++i) yield return null;
            int cameraStart = rendered, stepStart = world.StepCount, n = 0;
            for (int run = 0; run <= Runs; ++run)
            {
                bool burst = run == Runs;
                int generation = world.StepCount;
                long previous = Stopwatch.GetTimestamp();
                for (int frame = 0; frame < (burst ? Bursts : Frames); ++frame)
                {
                    bool hit = burst || frame == 0;
                    double launch = 0;
                    if (hit)
                    {
                        int captures = effect.SkinCaptureCount;
                        long start = Stopwatch.GetTimestamp();
                        bool valid = burst ? demo.Replay() : demo.Strike();
                        launch = Elapsed(start);
                        Check(valid && Mathf.Abs(demo.Phase - phase) < 0.0001f, demo.LastError ?? "Phase drift.");
                        Activated(captures);
                    }
                    if (!burst && frame == 80) Check(demo.Push() == total, "Partial push.");
                    yield return null;
                    long now = Stopwatch.GetTimestamp();
                    samples[n++] = new Timing
                    {
                        frame = (now - previous) * Milliseconds,
                        launch = launch,
                        bake = hit ? effect.LastSkinBakeMilliseconds : 0,
                        lag = gpu == 0 || burst || world.ReadbackStep <= generation ? -1 : world.StepCount - world.ReadbackStep
                    };
                    previous = now;
                }
                Check(demo.IsBroken && (gpu == 0 || burst || world.ReadbackStep > generation), "Missing active bodies or GPU poses.");
                Return();
                Check(demo.SamplePose(phase), demo.LastError);
            }
            int steps = world.StepCount - stepStart;
            Check(n == samples.Length && rendered - cameraStart >= n && (gpu == 0 || steps == n),
                $"Expected {samples.Length} samples, got {n}, rendered={rendered - cameraStart}, steps={steps}.");
            for (int i = 0; i < n; ++i)
            {
                var s = samples[i];
                log.WriteLine(string.Format(Format, "{0},{1:F2},{2},{3},{4:F6},{5:F6},{6:F6},{7},{8}",
                    mode, phase, i / Frames, i % Frames, s.frame, s.launch, s.bake, s.lag, first));
            }
            log.Flush();
            Debug.Log($"[SkinBench] {mode} phase={phase} frames={n} steps={steps} rendered={rendered - cameraStart} active={world.ActiveCount}");
        }

        private static double Elapsed(long start) => (Stopwatch.GetTimestamp() - start) * Milliseconds;

        private static void Check(bool valid, string message)
        {
            if (!valid) throw new InvalidOperationException(message);
        }
    }
}
#endif
