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
            Application.logMessageReceived += OnLog;
            RenderPipelineManager.beginCameraRendering += OnRendering;
            Camera.onPreRender += CountCamera;
            Application.runInBackground = true;
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = -1;
            Time.fixedDeltaTime = Step;
            Time.captureDeltaTime = Time.fixedDeltaTime;
            log = new StreamWriter(new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read));
            log.WriteLine("mode,chips,run,frame,wall_ms,launch_ms,main_ms,gpu_frame_ms,gc_bytes,batches,pose_lag_steps,physx_ns");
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
                var mode = (FragmentCrateMode)((m + (index - 1) / 3) % 3);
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
            long start = Stopwatch.GetTimestamp();
            Check(demo.Select(mode, chips), demo.LastError);
            Check(demo.PrepareComparison(), demo.LastError);
            double prepare = Elapsed(start);
            Check(world.ReservedCount == gpu && world.ActiveCount == 0, "Invalid standby reservation.");
            start = Stopwatch.GetTimestamp();
            Check(demo.Strike(), demo.LastError);
            double first = Elapsed(start);
            var boards = demo.Playback.Root;
            var debris = demo.Playback.GetGroup(1).Root;
            Check(demo.Playback.PieceCount == total && demo.Playback.GetGroup(0).PieceCount == 14 &&
                demo.Playback.GetGroup(1).PieceCount == chips, "Unexpected playback composition.");
            yield return null;
            double firstFrame = Elapsed(start);
            float minBoard = float.PositiveInfinity, minChip = chips > 0 ? float.PositiveInfinity : 0;
            var heights = new float[total];
            for (int j = 0; j < 100; j++)
            {
                yield return null;
                minBoard = Mathf.Min(minBoard, Lowest(boards, heights, 0));
                if (chips > 0) minChip = Mathf.Min(minChip, Lowest(debris, heights, 14));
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
            Check(raised > 0 && (chips == 0 || raisedChips > 0), "Missing push response.");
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
                    "{0},{1},{2},{3},{4:F6},{5:F6},{6:F6},{7:F6},{8},{9},{10},{11}",
                    mode, chips, i / Frames, i % Frames, s.frame, s.hit, s.cpu, s.gpu, s.allocated, s.batches, s.lag, s.physics));
            }
            log.Flush();
            Debug.Log($"[CrateBench] {mode} chips={chips} warm={prepare:F3} launch={first:F3} firstFrame={firstFrame:F3} " +
                $"minBoard={minBoard:F4} minChip={minChip:F4} steps={steps} reserved={gpu} active={world.ActiveCount} " +
                $"raisedBoards={raised} raisedChips={raisedChips} memory={memory} rendered={rendered - cameras}");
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
                var size = box.size * 0.5f;
                var extent = Mathf.Abs(child.right.y) * size.x + Mathf.Abs(child.up.y) * size.y +
                    Mathf.Abs(child.forward.y) * size.z;
                Check(float.IsFinite(child.position.sqrMagnitude + extent), "Invalid pose.");
                heights[offset++] = child.position.y;
                min = Mathf.Min(min, child.position.y - extent);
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
