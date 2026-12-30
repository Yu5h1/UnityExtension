// Verify generated static cuts independently of timing, then sample full rendered frames with normal GPU readback.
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
    /// <summary>Windows player probe for the static sample. Pass -fragmentStaticBenchmark new.csv -fragmentFirst 0|1|2.</summary>
    public sealed class FragmentStaticBenchmark : MonoBehaviour
    {
        private const int Runs = 3, Frames = 120, Replays = 100, Rest = 150, Lift = 15;
        private static readonly string[] Models = { "Vessel", "Basalt" };
        private readonly Sample[] times = new Sample[Runs * Frames + Replays];
        private readonly GameObject[] roots = new GameObject[2];
        private readonly Mesh[] sources = new Mesh[2];
        private readonly Material[] interiors = new Material[2];
        private FragmentStaticDemo demo;
        private FragmentEffect effect;
        private FragmentParticleWorld world;
        private Rigidbody[] bodies;
        private string path;
        private int first, errors, rendered, total, gpu, caps;
        private bool shots;
        private FragmentCutMethod method;
        private StreamWriter frames, proof;
        private double warm, firstHit;
        private float poseError;

        private struct Sample
        {
            internal double wall, launch;
            internal int lag;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Begin()
        {
            var args = Environment.GetCommandLineArgs();
            int flag = Array.IndexOf(args, "-fragmentStaticBenchmark");
            if (flag < 0) return;
            int order = Array.IndexOf(args, "-fragmentFirst");
            if (flag + 1 >= args.Length || !args[flag + 1].EndsWith(".csv", StringComparison.OrdinalIgnoreCase) ||
                File.Exists(args[flag + 1]) || File.Exists(args[flag + 1] + ".proof.csv") ||
                order < 0 || order + 1 >= args.Length || !int.TryParse(args[order + 1], out int start) ||
                start < 0 || start > 2)
            {
                Debug.LogError("Supply an unused .csv path and -fragmentFirst 0|1|2.");
                Application.Quit(2);
                return;
            }
            var runner = GameObjectUtility.Create<FragmentStaticBenchmark>();
            DontDestroyOnLoad(runner.gameObject);
            runner.path = args[flag + 1];
            runner.first = start;
            runner.shots = Array.IndexOf(args, "-fragmentStaticShots") >= 0;
            if (Array.IndexOf(args, "-fragmentVoronoi") >= 0) runner.method = FragmentCutMethod.Voronoi;
            runner.Open(SceneManager.GetActiveScene(), LoadSceneMode.Single);
            SceneManager.sceneLoaded += runner.Open;
        }

        /// <summary>Prevent Hybrid prewarming before the chosen configuration is installed.</summary>
        private void Open(Scene scene, LoadSceneMode _)
        {
            demo = null;
            foreach (var root in scene.GetRootGameObjects())
                if (root.TryGetComponent<FragmentStaticDemo>(out var actor))
                {
                    Check(!demo, "Multiple static samples.");
                    demo = actor;
                    actor.GetComponent<FragmentEffect>().enabled = false;
                }
        }

        private void Count(Camera camera)
        {
            if (camera.cameraType == CameraType.Game) ++rendered;
        }

        private void Count(ScriptableRenderContext context, Camera camera) => Count(camera);

        private void OnLog(string message, string stack, LogType type)
        {
            if (type == LogType.Exception || type == LogType.Error || type == LogType.Assert) ++errors;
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
            SceneManager.sceneLoaded -= Open;
            Camera.onPreRender -= Count;
            RenderPipelineManager.beginCameraRendering -= Count;
            Application.logMessageReceived -= OnLog;
            frames?.Dispose();
            proof?.Dispose();
            Debug.Log($"[StaticBench] Done errors={errors} rendered={rendered}");
            Application.Quit(errors == 0 ? 0 : 1);
        }

        private IEnumerator Run()
        {
            Application.runInBackground = true;
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = -1;
            Time.captureDeltaTime = Time.fixedDeltaTime = 0.02f;
            frames = new StreamWriter(File.Open(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read));
            proof = new StreamWriter(File.Open(path + ".proof.csv", FileMode.CreateNew, FileAccess.Write, FileShare.Read));
            frames.WriteLine("model,mode,run,frame,wall_ms,launch_ms,lag_steps,first");
            proof.WriteLine("model,mode,primary,secondary,gpu,cap_faces,pose_error_mm,warm_ms,first_hit_ms," +
                "moved,raised,min_center_mm,steps,readback_steps,active,reused,captures,refits,first");
            Debug.Log($"[StaticBench] {Application.unityVersion} {SystemInfo.processorType} {SystemInfo.graphicsDeviceName} " +
                $"{SystemInfo.graphicsDeviceType} {Screen.width}x{Screen.height} method={method} fixed=0.02 first={first} shots={shots}");
            for (int i = 0; i < 6; ++i)
            {
                if (i > 0) yield return SceneManager.LoadSceneAsync(0);
                Check(demo && demo.Effect && demo.Source && demo.Effect.Source == demo.Source, "Missing static demo.");
                demo.ShowControls = false;
                effect = demo.Effect;
                world = effect.ParticleWorld;
                for (int frame = 0; frame < 16; ++frame) yield return null;
                int model = i / 3;
                var mode = (FragmentCrateMode)((first + model + i) % 3);
                Check(demo.SelectCut(method) && demo.CutMethod == method &&
                    demo.SelectModel(Models[model]) && demo.Select(mode), demo.LastError);
                Configure(model, mode);
                long start = Stopwatch.GetTimestamp();
                effect.enabled = true;
                Check(demo.PrepareComparison(), demo.LastError);
                warm = Elapsed(start);
                Check(world.ActiveCount == 0 && world.ReservedCount == gpu &&
                    world.Ready == (gpu > 0), "Unexpected initial particle allocation.");
                var test = Verify(model);
                while (test.MoveNext()) yield return test.Current;
                Check(errors == 0, "Errors during validation.");
                var timing = Measure();
                while (timing.MoveNext()) yield return timing.Current;
                Check(errors == 0, "Errors during timing.");
            }
            var swap = SwitchWhileBroken();
            while (swap.MoveNext()) yield return swap.Current;
        }

        private void Configure(int model, FragmentCrateMode mode)
        {
            Check(demo.Effect == effect && demo.Source == effect.Source && demo.ModelName == Models[model] &&
                demo.Mode == mode && effect.ParticleWorld == world && world && world.Floor &&
                effect.AdditionalGroups.Length == 1, "Incorrect model, component or mode.");
            var detail = effect.AdditionalGroups[0];
            int major = effect.Data.PieceCount, minor = detail.Data.PieceCount;
            total = major + minor;
            gpu = mode == FragmentCrateMode.Rigidbody ? 0 : mode == FragmentCrateMode.Hybrid ? minor : total;
            Check(major > 0 && minor > 0 && detail.Enabled && !detail.Optional && total <= world.Capacity &&
                effect.Motion == (gpu == total ? FragmentMotion.PhysicsParticles : FragmentMotion.Physics3D) &&
                detail.Motion == (gpu > 0 ? FragmentMotion.PhysicsParticles : FragmentMotion.Physics3D),
                "Incorrect body routing.");
            var mesh = demo.Source.GetComponent<MeshFilter>().sharedMesh;
            Check(mesh && mesh.vertexCount > 0 && mesh == effect.Data.SourceAsset && mesh == detail.Data.SourceAsset &&
                (!sources[model] || mesh == sources[model]) && mesh != sources[1 - model] &&
                effect.Data.SkinMap == null && detail.Data.SkinMap == null, "Wrong static mesh or stale inputs.");
            sources[model] = mesh;
            bodies = new Rigidbody[total];
            roots[0] = roots[1] = null;
            poseError = 0;
        }

        private void Live()
        {
            var play = demo.Playback;
            Check(demo.IsBroken && !demo.Source.enabled && play.ActiveGroupCount == 2 && play.PieceCount == total &&
                play.Root == roots[0] && play.GetGroup(1).Root == roots[1] && effect.LastSkippedGroupCount == 0 &&
                effect.SkinCaptureCount == 0 && effect.LastSkinBakeMilliseconds == 0 && world.RefitCount == 0 &&
                world.ActiveCount == gpu && (gpu == 0 || world.Ready), "Invalid active groups or solver state.");
        }

        private void Return()
        {
            demo.ResetObject();
            Check(!demo.IsBroken && demo.Source.enabled && !roots[0].activeSelf && !roots[1].activeSelf &&
                effect.GetActiveCount(0) == 0 && effect.GetActiveCount(1) == 0 && world.ActiveCount == 0 &&
                effect.GetAvailableCount(0) > 0 && effect.GetAvailableCount(1) > 0, "Pooled fragments not restored.");
        }

        /// <summary>Check both groups against the authored templates before physics changes their poses.</summary>
        private void Inspect(int model, bool reuse)
        {
            var exterior = demo.Source.sharedMaterials;
            var local = demo.Source.transform.worldToLocalMatrix;
            int next = 0;
            caps = 0;
            for (int group = 0; group < 2; ++group)
            {
                var data = group == 0 ? effect.Data : effect.AdditionalGroups[0].Data;
                var root = demo.Playback.GetGroup(group).Root;
                Check(root && root.activeInHierarchy && (!reuse || roots[group] == root) &&
                    root.transform.childCount == data.PieceCount && data.Template.transform.childCount == data.PieceCount,
                    "Missing template pieces or replaced group.");
                roots[group] = root;
                bool particle = gpu == total || group == 1 && gpu > 0;
                for (int i = 0; i < data.PieceCount; ++i, ++next)
                {
                    var piece = root.transform.GetChild(i);
                    var expected = data.Template.transform.GetChild(i);
                    var body = piece.GetComponent<Rigidbody>();
                    var renderer = piece.GetComponent<MeshRenderer>();
                    var mesh = piece.GetComponent<MeshFilter>().sharedMesh;
                    Check(body && (!reuse || bodies[next] == body) && body.isKinematic == particle &&
                        renderer && renderer.enabled && piece.gameObject.activeInHierarchy && mesh && mesh.vertexCount > 0 &&
                        mesh == expected.GetComponent<MeshFilter>().sharedMesh, "Wrong piece, body or static mesh.");
                    bodies[next] = body;
                    if (!particle)
                    {
                        var detection = expected.GetComponent<Rigidbody>().collisionDetectionMode;
                        if (detection != CollisionDetectionMode.ContinuousSpeculative || body.collisionDetectionMode != detection)
                            throw new InvalidOperationException($"{BodyLabel(next)} reuse={reuse} " +
                                $"expected ContinuousSpeculative, template={detection}, live={body.collisionDetectionMode}.");
                    }
                    var slots = renderer.sharedMaterials;
                    var authored = expected.GetComponent<MeshRenderer>().sharedMaterials;
                    Check(slots.Length == exterior.Length + 1 && slots.Length == mesh.subMeshCount &&
                        authored.Length == slots.Length && slots[^1] && slots[^1] == authored[^1] &&
                        (!interiors[model] || slots[^1] == interiors[model]), "Wrong cap material.");
                    interiors[model] = slots[^1];
                    for (int slot = 0; slot < exterior.Length; ++slot)
                        Check(slots[slot] == exterior[slot] && slots[slot] == authored[slot] && slots[slot] != slots[^1],
                            "Lost exterior material or missing dedicated cap slot.");
                    caps += checked((int)mesh.GetIndexCount(mesh.subMeshCount - 1) / 3);
                    var actual = local * piece.localToWorldMatrix;
                    var target = Matrix4x4.TRS(expected.localPosition, expected.localRotation, expected.localScale);
                    foreach (var point in mesh.vertices)
                        poseError = Mathf.Max(poseError, Vector3.Distance(actual.MultiplyPoint3x4(point),
                            target.MultiplyPoint3x4(point)));
                }
            }
            Check(caps > 0 && caps % 2 == 0 && next == total && poseError <= .0001f,
                $"Invalid release pose: {next}/{total}, caps={caps}, error={poseError * 1000:F6}mm.");
            Live();
        }

        private string BodyLabel(int i)
        {
            var body = bodies[i];
            var backend = body.isKinematic ? "PhysicsParticles" : "Rigidbody";
            return $"{demo.ModelName} {demo.Mode} body={body.name} index={i} backend={backend}";
        }

        private IEnumerator Verify(int model)
        {
            demo.ShowControls = shots;
            Shot("whole");
            yield return null;
            long start = Stopwatch.GetTimestamp();
            Check(demo.Strike(), demo.LastError);
            firstHit = Elapsed(start);
            Inspect(model, false);
            var previous = demo.Playback;
            yield return null;
            Return();
            Check(demo.Strike(), demo.LastError);
            Inspect(model, true);
            Check(!previous.IsActive && !previous.Cancel(), "Recycled playback could cancel its replacement.");
            int from = world.StepCount, moved = 0, raised = 0;
            var floor = world.Floor.bounds;
            var origin = new Vector3[total];
            var rest = new float[total];
            var lift = new float[total];
            float minimum = float.PositiveInfinity;
            for (int i = 0; i < total; ++i) origin[i] = bodies[i].transform.position;
            for (int step = 1; step <= Rest + Lift; ++step)
            {
                yield return null;
                if (gpu > 0)
                {
                    AsyncGPUReadback.WaitAllRequests();
                    Check(world.StepCount == from + step && world.ReadbackStep == world.StepCount,
                        $"No fresh solver pose at step {step}, got {world.StepCount}/{world.ReadbackStep}.");
                }
                Live();
                for (int i = 0; i < total; ++i)
                {
                    var body = bodies[i];
                    var p = body.isKinematic ? body.transform.position : body.position;
                    float clearance = p.y - floor.max.y;
                    if (!(float.IsFinite(p.sqrMagnitude) && clearance >= -.001f &&
                        p.x >= floor.min.x && p.x <= floor.max.x && p.z >= floor.min.z && p.z <= floor.max.z))
                        throw new InvalidOperationException($"{BodyLabel(i)} step={step} center={p:F7} " +
                            $"clearance={clearance:F7}m floor.min={floor.min:F7} floor.max={floor.max:F7} origin={origin[i]:F7}");
                    minimum = Mathf.Min(minimum, clearance);
                    if (step == 15)
                    {
                        float distance = Vector3.Distance(origin[i], p);
                        if (distance > .01f) ++moved;
                        else Debug.Log($"[StaticBench] {BodyLabel(i)} step={step} moved={distance:F7}m <= 0.01m " +
                            $"origin={origin[i]:F7} center={p:F7}");
                    }
                    if (step == Rest) rest[i] = p.y;
                    if (step > Rest) lift[i] = Mathf.Max(lift[i], p.y - rest[i]);
                }
                if (step == 6) Shot("early");
                if (step == 12) Shot("spread");
                if (step == Rest)
                {
                    Shot("rest");
                    Check(demo.Push() == total, "Missing second impulse.");
                }
            }
            for (int i = 0; i < total; ++i)
                if (lift[i] > .02f) ++raised;
                else Debug.Log($"[StaticBench] {BodyLabel(i)} steps={Rest + 1}..{Rest + Lift} " +
                    $"rise={lift[i]:F7}m <= 0.02m restY={rest[i]:F7}m");
            Check(moved == total && raised == total,
                $"{demo.ModelName} {demo.Mode} expected {total} moving, got {moved} moved, {raised} lifted.");
            int steps = world.StepCount - from;
            int fresh = gpu == 0 ? 0 : world.ReadbackStep - from;
            Shot("push");
            yield return null;
            demo.ShowControls = false;
            Return();
            proof.WriteLine(string.Format(CultureInfo.InvariantCulture,
                "{0},{1},{2},{3},{4},{5},{6:F6},{7:F6},{8:F6},{9},{10},{11:F6},{12},{13},{14},{15},{16},{17},{18}",
                demo.ModelName, demo.Mode, effect.Data.PieceCount, effect.AdditionalGroups[0].Data.PieceCount,
                gpu, caps, poseError * 1000f, warm, firstHit, moved, raised, minimum * 1000f, steps, fresh,
                world.ActiveCount, bodies.Length, effect.SkinCaptureCount, world.RefitCount, first));
            proof.Flush();
            Debug.Log($"[StaticBench] {demo.ModelName} {demo.Mode} verified pieces={total} gpu={gpu} moved={moved} raised={raised}");
        }

        private void Shot(string suffix)
        {
            if (!shots) return;
            string file = $"{path}.{demo.ModelName}.{demo.Mode}.{suffix}.png";
            Check(!File.Exists(file), "Existing screenshot: " + file);
            ScreenCapture.CaptureScreenshot(file);
        }

        /// <summary>Keep validation readbacks, topology checks and file writes outside the sample windows.</summary>
        private IEnumerator Measure()
        {
            for (int i = 0; i < 24; ++i) yield return null;
            int cameraStart = rendered, stepStart = world.StepCount, n = 0;
            for (int run = 0; run <= Runs; ++run)
            {
                bool burst = run == Runs;
                int generation = world.StepCount;
                long previous = Stopwatch.GetTimestamp();
                for (int frame = 0; frame < (burst ? Replays : Frames); ++frame)
                {
                    double launch = 0;
                    if (burst || frame == 0)
                    {
                        long start = Stopwatch.GetTimestamp();
                        bool hit = burst ? demo.Replay() : demo.Strike();
                        launch = Elapsed(start);
                        Check(hit, demo.LastError);
                        Live();
                    }
                    if (!burst && frame == 80) Check(demo.Push() == total, "Partial push during timing.");
                    yield return null;
                    long now = Stopwatch.GetTimestamp();
                    times[n++] = new Sample
                    {
                        wall = (now - previous) * 1000d / Stopwatch.Frequency,
                        launch = launch,
                        lag = gpu == 0 || burst || world.ReadbackStep <= generation ? -1 :
                            world.StepCount - world.ReadbackStep
                    };
                    previous = now;
                }
                Check(demo.IsBroken && (burst || gpu == 0 || world.ReadbackStep > generation),
                    "No current GPU result in a playback window.");
                Return();
            }
            int steps = world.StepCount - stepStart;
            Check(n == times.Length && rendered - cameraStart >= n && (gpu == 0 || steps == n),
                $"Incomplete timing: {n} samples, {rendered - cameraStart} rendered, {steps} steps.");
            for (int i = 0; i < n; ++i)
            {
                var sample = times[i];
                frames.WriteLine(string.Format(CultureInfo.InvariantCulture, "{0},{1},{2},{3},{4:F6},{5:F6},{6},{7}",
                    demo.ModelName, demo.Mode, i / Frames, i % Frames, sample.wall, sample.launch, sample.lag, first));
            }
            frames.Flush();
            Check(demo.Strike(), demo.LastError);
            Inspect(Array.IndexOf(Models, demo.ModelName), true);
            Return();
        }

        /// <summary>Rapid cancellation must not leave the old source or bodies live across models or backends.</summary>
        private IEnumerator SwitchWhileBroken()
        {
            Check(sources[0] && sources[1] && sources[0] != sources[1], "Samples must use distinct source meshes.");
            Check(demo.Select(FragmentCrateMode.Hybrid), demo.LastError);
            foreach (int model in new[] { 0, 1, 0, 0, 0 })
            {
                var old = demo.Playback;
                var expected = demo.Mode;
                if (Models[model] != demo.ModelName) Check(demo.SelectModel(Models[model]), demo.LastError);
                else
                {
                    expected = demo.Mode == FragmentCrateMode.Hybrid ? FragmentCrateMode.Rigidbody : FragmentCrateMode.PhysicsParticles;
                    Check(demo.Select(expected), demo.LastError);
                }
                Check(!old.IsActive && !demo.IsBroken && demo.Source.enabled && world.ActiveCount == 0 &&
                    (!roots[0] || !roots[0].activeSelf) && (!roots[1] || !roots[1].activeSelf), "Switch leaked a group.");
                Configure(model, expected);
                Check(demo.Strike(), demo.LastError);
                Inspect(model, false);
                yield return null;
            }
            Return();
            if (demo.HasVoronoi)
            {
                foreach (var model in new[] { 0, 1 })
                {
                    Check(demo.SelectModel(Models[model]) && demo.Select(FragmentCrateMode.Hybrid), demo.LastError);
                    Configure(model, FragmentCrateMode.Hybrid);
                    Check(demo.Strike(), demo.LastError);
                    Inspect(model, false);
                    yield return null;
                    var original = effect.Data;
                    foreach (var next in new[] { method == FragmentCutMethod.Parallel
                        ? FragmentCutMethod.Voronoi : FragmentCutMethod.Parallel, method })
                    {
                        var old = demo.Playback;
                        var detail = effect.AdditionalGroups[0].Data;
                        Check(demo.SelectCut(next) && demo.CutMethod == next && !old.IsActive && !demo.IsBroken &&
                            demo.Source.enabled && world.ActiveCount == 0 && !roots[0].activeSelf && !roots[1].activeSelf &&
                            detail != effect.AdditionalGroups[0].Data && (original == effect.Data) == (next == method),
                            "Cut switch did not replace both groups cleanly.");
                        Configure(model, FragmentCrateMode.Hybrid);
                        Check(demo.Strike(), demo.LastError);
                        Inspect(model, false);
                        yield return null;
                    }
                    Return();
                }
                Debug.Log("[StaticBench] Cut round trips OK");
            }
            Debug.Log("[StaticBench] Switch Vessel/Basalt/Vessel OK");
        }

        private static double Elapsed(long start) => (Stopwatch.GetTimestamp() - start) * 1000d / Stopwatch.Frequency;

        private static void Check(bool valid, string message)
        {
            if (!valid) throw new InvalidOperationException(message);
        }
    }
}
#endif
