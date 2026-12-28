// Optional Player-only measurement harness. The generated crate scene must be first in Build Profiles.
#if UNITY_STANDALONE && !UNITY_EDITOR
using System;
using System.Collections;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.Profiling;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using Debug = UnityEngine.Debug;

namespace Yu5h1Lib
{
    /// <summary>Runs only when a standalone benchmark build receives -fragmentBenchmark and a new CSV path.</summary>
    public sealed class FragmentCrateBenchmark : MonoBehaviour
    {
        private const int Runs = 3, Frames = 200, Replays = 100;
        private const float Step = 0.02f;
        private static readonly double Milliseconds = 1000d / Stopwatch.Frequency;

        private struct Sample
        {
            public double frame, hit, cpu, gpu;
            public long allocated, batches, physics;
            public int lag;
        }

        private readonly FrameTiming[] timing = new FrameTiming[1];
        private readonly Sample[] samples = new Sample[Runs * Frames + Replays];
        private string path;
        private string contacts;
        private int firstMode;
        private bool observeRest;
        private StreamWriter log;
        private int rendered, errors;
        private ulong lastTimestamp;
        private ProfilerRecorder gc, batches, physics;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Begin()
        {
            var args = Environment.GetCommandLineArgs();
            int flag = Array.IndexOf(args, "-fragmentBenchmark");
            if (flag < 0) return;
            if (flag + 1 == args.Length || File.Exists(args[flag + 1]))
            {
                Debug.LogError("Specify an unused benchmark CSV path.");
                Application.Quit(2);
                return;
            }
            var runner = GameObjectUtility.Create<FragmentCrateBenchmark>();
            DontDestroyOnLoad(runner.gameObject);
            runner.path = args[flag + 1];
        }

        private void CountCamera(Camera camera)
        {
            if (camera.cameraType == CameraType.Game) ++rendered;
        }

        private void OnRendering(ScriptableRenderContext context, Camera camera) => CountCamera(camera);

        private void OnLog(string message, string stack, LogType type)
        {
            if (type == LogType.Error || type == LogType.Exception || type == LogType.Assert) ++errors;
        }

        private IEnumerator Start()
        {
            var run = Run();
            while (true)
            {
                try
                {
                    if (!run.MoveNext()) break;
                }
                catch (Exception e)
                {
                    ++errors;
                    Debug.LogException(e);
                    break;
                }
                yield return run.Current;
            }
            Application.logMessageReceived -= OnLog;
            RenderPipelineManager.beginCameraRendering -= OnRendering;
            Camera.onPreRender -= CountCamera;
            gc.Dispose();
            batches.Dispose();
            physics.Dispose();
            log?.Dispose();
            Debug.Log($"[CrateBench] Done errors={errors} rendered={rendered}");
            Application.Quit(errors == 0 ? 0 : 1);
        }

        private IEnumerator Run()
        {
            var args = Environment.GetCommandLineArgs();
            observeRest = Array.IndexOf(args, "-fragmentSettle") >= 0;
            int profile = Array.IndexOf(args, "-fragmentContacts");
            contacts = profile < 0 ? "P3" : profile + 1 < args.Length ? args[profile + 1] : "";
            Check(contacts == "Legacy" || contacts == "P2" || contacts == "P3" ||
                (observeRest && (contacts == "Raw" || contacts == "Settle")),
                "Use -fragmentContacts Legacy, P2 or P3. Raw and Settle are rest-only controls.");
            int order = Array.IndexOf(args, "-fragmentFirst");
            Check(order < 0 || order + 1 < args.Length && int.TryParse(args[order + 1], out firstMode) &&
                firstMode >= 0 && firstMode < 3, "Use -fragmentFirst 0, 1 or 2.");
            Application.logMessageReceived += OnLog;
            RenderPipelineManager.beginCameraRendering += OnRendering;
            Camera.onPreRender += CountCamera;
            Application.runInBackground = true;
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = -1;
            Time.fixedDeltaTime = Step;
            Time.captureDeltaTime = Time.fixedDeltaTime;
            log = new StreamWriter(new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read));
            log.WriteLine(observeRest ? "contacts,mode,chips,kind,piece,travel_mm,turn_degrees,end_y_m,end_x_m,end_z_m," +
                "radius_m,first_exit_step,first_exit_x_m,first_exit_z_m,first_return_step,first_down_step," +
                "first_down_x_m,first_down_z_m,first_down_region,first_below_inside_step" :
                "mode,chips,run,frame,wall_ms,launch_ms,main_ms,gpu_frame_ms,gc_bytes,batches,pose_lag_steps,physx_ns,contacts,first_mode");
            gc = ProfilerRecorder.StartNew(ProfilerCategory.Memory, "GC Allocated In Frame");
            batches = ProfilerRecorder.StartNew(ProfilerCategory.Render, "Batches Count");
            physics = ProfilerRecorder.StartNew(ProfilerCategory.Physics, "Physics.Simulate");
            Debug.Log($"[CrateBench] {Application.unityVersion} {SystemInfo.processorType} {SystemInfo.graphicsDeviceName} " +
                $"{SystemInfo.graphicsDeviceType} {Screen.width}x{Screen.height} fixed={Step} vsync={QualitySettings.vSyncCount}");
            int index = 0;
            foreach (int chips in FragmentCrateDemo.DebrisCounts)
            for (int m = 0; m < 3; ++m)
            {
                if (index++ != 0) yield return SceneManager.LoadSceneAsync(0);
                var mode = (FragmentCrateMode)((firstMode + m + (index - 1) / 3) % 3);
                var routine = Measure(mode, chips);
                while (routine.MoveNext()) yield return routine.Current;
                Check(errors == 0, "Player logged an error.");
            }
        }

        private IEnumerator Measure(FragmentCrateMode mode, int chips)
        {
            FragmentCrateDemo demo = null;
            foreach (var root in SceneManager.GetActiveScene().GetRootGameObjects())
                if (root.TryGetComponent<FragmentCrateDemo>(out var crate)) demo = crate;
            Check(demo, "Build the generated crate as scene 0.");
            demo.ShowControls = false;
            var world = demo.Effect.ParticleWorld;
            int total = 14 + chips;
            int gpu = mode == FragmentCrateMode.PhysicsParticles ? total : mode == FragmentCrateMode.Hybrid ? chips : 0;
            for (int i = 0; i < 20; ++i) yield return null;
            Check(!world.Ready, "Unexpected GPU initialization before the comparison.");
            Check(world.InterpolateColliders && world.StabilizeRigidContacts && world.SweepPlateContacts &&
                world.SettleOnStaticPlates && world.Damping == 0.35f, "Regenerate the crate with plate settling enabled.");
            // Keep the generated sample intact for P3. Override only the isolated control scenes.
            if (contacts != "P3")
            {
                bool enhanced = contacts != "Legacy";
                Check(world.Configure(world.Capacity, world.Floor, enhanced, enhanced, enhanced && contacts != "P2",
                    contacts == "P2" ? world.Damping : 0f, contacts == "P2" || contacts == "Settle"), world.LastError);
            }
            long start = Stopwatch.GetTimestamp();
            Check(demo.Select(mode, chips), demo.LastError);
            Check(demo.PrepareComparison(), demo.LastError);
            double prepare = Elapsed(start);
            Check(world.Ready == (gpu != 0) && world.ReservedCount == gpu && world.ActiveCount == 0,
                "Unexpected solver activation or invalid standby reservation.");
            start = Stopwatch.GetTimestamp();
            Check(demo.Strike(), demo.LastError);
            double first = Elapsed(start);
            var boards = demo.Playback.Root;
            var debris = demo.Playback.GetGroup(1).Root;
            Check(demo.Playback.PieceCount == total && demo.Playback.GetGroup(0).PieceCount == 14 &&
                demo.Playback.GetGroup(1).PieceCount == chips, "Unexpected playback composition.");
            if (observeRest)
            {
                var rest = ObserveRest(mode, chips, demo, gpu);
                while (rest.MoveNext()) yield return rest.Current;
                yield break;
            }
            yield return null;
            double firstFrame = Elapsed(start);
            float minBoard = float.PositiveInfinity, minChip = chips > 0 ? float.PositiveInfinity : 0;
            float lastBoard = 0, lastChip = 0;
            var heights = new float[total];
            for (int j = 0; j < 100; j++)
            {
                yield return null;
                lastBoard = Lowest(boards, heights, 0);
                minBoard = Mathf.Min(minBoard, lastBoard);
                if (chips > 0)
                {
                    lastChip = Lowest(debris, heights, 14);
                    minChip = Mathf.Min(minChip, lastChip);
                }
                if (chips == 128 && (j == 11 || j == 96))
                {
                    string capture = $"{path}.{mode}.{j}.png";
                    if (!File.Exists(capture)) ScreenCapture.CaptureScreenshot(capture);
                }
            }
            Check(gpu == 0 || world.ReadbackStep > 0, "No particle pose received.");
            Check(demo.Push() == total, "Push incomplete.");
            for (int j = 0; j < 16; ++j) yield return null;
            int raised = Raised(boards, heights, 0);
            int raisedChips = chips > 0 ? Raised(debris, heights, 14) : 0;
            Check(raised == 14 && raisedChips == chips, "Some fragments did not respond to the second push.");
            demo.ResetCrate();
            for (int j = 0; j < 24; ++j) yield return null;
            int cameras = rendered;
            int previousStep = world.StepCount;
            long lastFrame = Stopwatch.GetTimestamp();
            for (int run = 0; run <= Runs; ++run)
            {
                bool burst = run == Runs;
                int generationStart = world.StepCount;
                for (int frame = 0; frame < (burst ? Replays : Frames); ++frame)
                {
                    FrameTimingManager.CaptureFrameTimings();
                    bool hit = burst || frame == 0;
                    start = Stopwatch.GetTimestamp();
                    if (hit)
                    {
                        if (burst) demo.ResetCrate();
                        Check(demo.Strike(), demo.LastError);
                        Check(demo.Playback.Root == boards && demo.Playback.GetGroup(1).Root == debris &&
                            demo.ActivePieces == total && world.ActiveCount == gpu, "Pool reuse failed.");
                    }
                    double launch = hit ? Elapsed(start) : 0;
                    if (!burst && frame == 80) Check(demo.Push() == total, "Lost push.");
                    yield return null;
                    long now = Stopwatch.GetTimestamp();
                    double wall = (now - lastFrame) * Milliseconds;
                    lastFrame = now;
                    bool timed = FrameTimingManager.GetLatestTimings(1, timing) != 0 &&
                        timing[0].frameStartTimestamp > lastTimestamp;
                    if (timed) lastTimestamp = timing[0].frameStartTimestamp;
                    samples[run * Frames + frame] = new Sample
                    {
                        frame = wall, hit = launch,
                        cpu = timed && timing[0].cpuMainThreadFrameTime > 0 ? timing[0].cpuMainThreadFrameTime : -1,
                        gpu = timed && timing[0].gpuFrameTime > 0 ? timing[0].gpuFrameTime : -1,
                        allocated = gc.Valid && gc.Count != 0 ? gc.LastValue : -1,
                        batches = batches.Valid && batches.Count != 0 ? batches.LastValue : -1,
                        physics = physics.Valid && physics.Count != 0 ? physics.LastValue : -1,
                        lag = gpu == 0 || burst || world.ReadbackStep <= generationStart ? -1 : world.StepCount - world.ReadbackStep
                    };
                }
                Check(demo.ActivePieces == total && world.ReservedCount == gpu, "Pool drift.");
                demo.ResetCrate();
                Check(demo.ActivePieces + demo.Effect.GetActiveCount(0) + demo.Effect.GetActiveCount(1) +
                    world.ActiveCount == 0, "A group remained active.");
            }
            Check(rendered - cameras >= samples.Length, "Missing rendered frames.");
            int steps = world.StepCount - previousStep;
            Check(gpu == 0 || Math.Abs(steps - samples.Length) <= 1, "Unexpected fixed-step count.");
            long memory = Profiler.GetTotalAllocatedMemoryLong();
            for (int i = 0; i < samples.Length; ++i)
            {
                var s = samples[i];
                log.WriteLine(string.Format(CultureInfo.InvariantCulture,
                    "{0},{1},{2},{3},{4:F6},{5:F6},{6:F6},{7:F6},{8},{9},{10},{11},{12},{13}",
                    mode, chips, i / Frames, i % Frames, s.frame, s.hit, s.cpu, s.gpu, s.allocated, s.batches, s.lag, s.physics,
                    contacts, firstMode));
            }
            log.Flush();
            Debug.Log($"[CrateBench] {mode} chips={chips} warm={prepare:F3} launch={first:F3} firstFrame={firstFrame:F3} " +
                $"minBoard={minBoard:F4} minChip={minChip:F4} steps={steps} reserved={gpu} active={world.ActiveCount} " +
                $"raisedBoards={raised} raisedChips={raisedChips} memory={memory} rendered={rendered - cameras} " +
                $"contacts={contacts} first={firstMode} lastBoard={lastBoard:F5} lastChip={lastChip:F5}");
        }

        // Sample settled poses separately. Readback waits must never enter the frame timing runs.
        private IEnumerator ObserveRest(FragmentCrateMode mode, int chips, FragmentCrateDemo demo, int gpu)
        {
            var world = demo.Effect.ParticleWorld;
            int start = world.StepCount;
            var floor = world.Floor;
            Check(floor && floor.enabled && floor.transform.rotation == Quaternion.identity,
                "The rest sample requires the generated axis-aligned floor.");
            Bounds bounds = floor.bounds;
            Vector3 low = bounds.min, high = bounds.max;
            bool Inside(Vector3 p) => p.x >= low.x && p.x <= high.x && p.z >= low.z && p.z <= high.z;
            float ExitTime(float a, float b, float min, float max) =>
                b < min ? (min - a) / (b - a) : b > max ? (max - a) / (b - a) : 1f;
            string Classify(Vector3 point, float radius)
            {
                float x = Mathf.Max(low.x - point.x, point.x - high.x);
                float z = Mathf.Max(low.z - point.z, point.z - high.z);
                if (Mathf.Max(x, z) < -radius) return "inside";
                x = Mathf.Max(0f, x);
                z = Mathf.Max(0f, z);
                return x * x + z * z > radius * radius ? "outside" : "edge";
            }
            var pieces = new Transform[14 + chips];
            var bodies = new Rigidbody[pieces.Length];
            var previous = new Pose[pieces.Length];
            var travel = new float[pieces.Length];
            var rotation = new float[pieces.Length];
            var radii = new float[pieces.Length];
            var exit = new (int step, float x, float z)[pieces.Length];
            var down = new (int step, float x, float z, string region)[pieces.Length];
            var returned = new int[pieces.Length];
            var belowInside = new int[pieces.Length];
            for (int i = 0; i < pieces.Length; ++i)
            {
                var piece = pieces[i] = i < 14 ? demo.Playback.Root.transform.GetChild(i) :
                    demo.Playback.GetGroup(1).Root.transform.GetChild(i - 14);
                var box = piece.GetComponent<BoxCollider>();
                var body = bodies[i] = piece.GetComponent<Rigidbody>();
                Check(body && box && box.center == Vector3.zero, "Expected a centered fragment box.");
                radii[i] = Vector3.Scale(box.size, piece.lossyScale).magnitude * 0.5f;
                previous[i] = body.isKinematic ? new Pose(piece.position, piece.rotation) : new Pose(body.position, body.rotation);
                Check(Inside(previous[i].position) && previous[i].position.y > bounds.center.y &&
                    float.IsFinite(radii[i]) && radii[i] > 0f, "Invalid launch over the floor.");
                exit[i] = (-1, float.NaN, float.NaN);
                down[i] = (-1, float.NaN, float.NaN, "none");
                returned[i] = belowInside[i] = -1;
            }
            var wait = new WaitForFixedUpdate();
            for (int step = 1; step <= 300; ++step)
            {
                yield return wait;
                if (gpu != 0)
                {
                    AsyncGPUReadback.WaitAllRequests();
                    Check(world.Ready && world.StepCount == start + step && world.ReadbackStep == world.StepCount,
                        "Late pose during the rest sample.");
                }
                for (int i = 0; i < pieces.Length; ++i)
                {
                    Transform piece = pieces[i];
                    var body = bodies[i];
                    var pose = body.isKinematic ? new Pose(piece.position, piece.rotation) : new Pose(body.position, body.rotation);
                    Vector3 a = previous[i].position, b = pose.position;
                    Check(float.IsFinite(b.sqrMagnitude) && Mathf.Abs(Quaternion.Dot(pose.rotation, pose.rotation) - 1f) < 0.0001f,
                        "Invalid pose during the rest sample.");
                    bool inside = Inside(b);
                    if (exit[i].step < 0 && !inside)
                    {
                        float t = Mathf.Min(ExitTime(a.x, b.x, low.x, high.x), ExitTime(a.z, b.z, low.z, high.z));
                        Vector3 point = Vector3.Lerp(a, b, t);
                        exit[i] = (step, point.x, point.z);
                    }
                    if (inside && exit[i].step >= 0 && returned[i] < 0) returned[i] = step;
                    if (down[i].step < 0 && a.y >= bounds.center.y && b.y < bounds.center.y)
                    {
                        Vector3 point = Vector3.Lerp(a, b, (a.y - bounds.center.y) / (a.y - b.y));
                        down[i] = (step, point.x, point.z, Classify(point, radii[i]));
                    }
                    if (inside && b.y < bounds.center.y && belowInside[i] < 0) belowInside[i] = step;
                    if (step > 250)
                    {
                        travel[i] += Vector3.Distance(pose.position, previous[i].position);
                        rotation[i] += Quaternion.Angle(pose.rotation, previous[i].rotation);
                    }
                    previous[i] = pose;
                    if (step != 300) continue;
                    Check(float.IsFinite(travel[i] + rotation[i]), "Invalid settled pose.");
                    log.WriteLine(string.Format(CultureInfo.InvariantCulture,
                        "{0},{1},{2},{3},{4},{5:F6},{6:F6},{7:F6},{8:F6},{9:F6},{10:F6},{11},{12:F6},{13:F6},{14}," +
                        "{15},{16:F6},{17:F6},{18},{19}",
                        contacts, mode, chips, i < 14 ? "board" : "chip", i < 14 ? i : i - 14,
                        1000f * travel[i], rotation[i], b.y, b.x, b.z, radii[i],
                        exit[i].step, exit[i].x, exit[i].z, returned[i],
                        down[i].step, down[i].x, down[i].z, down[i].region, belowInside[i]));
                }
            }
            demo.ResetCrate();
            Check(world.ActiveCount == 0 && !demo.IsBroken, "Failed to recycle the settled crate.");
        }

        private static double Elapsed(long start) => (Stopwatch.GetTimestamp() - start) * Milliseconds;

        private static int Raised(GameObject root, float[] heights, int offset)
        {
            int raised = 0;
            foreach (Transform child in root.transform)
                if (child.position.y - heights[offset++] > 0.1f) ++raised;
            return raised;
        }

        private static float Lowest(GameObject root, float[] heights, int offset)
        {
            float min = float.PositiveInfinity;
            foreach (Transform child in root.transform)
            {
                var box = child.GetComponent<BoxCollider>();
                var scale = child.lossyScale;
                var size = Vector3.Scale(box.size, new Vector3(Mathf.Abs(scale.x), Mathf.Abs(scale.y), Mathf.Abs(scale.z))) * 0.5f;
                var extent = Mathf.Abs(child.right.y) * size.x + Mathf.Abs(child.up.y) * size.y +
                    Mathf.Abs(child.forward.y) * size.z;
                Check(float.IsFinite(child.position.sqrMagnitude + extent), "Invalid pose.");
                heights[offset++] = child.position.y;
                min = Mathf.Min(min, child.TransformPoint(box.center).y - extent);
            }
            return min;
        }

        private static void Check(bool valid, string error)
        {
            if (!valid) throw new InvalidOperationException(error);
        }
    }
}
#endif
