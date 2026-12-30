// Opt-in Windows Player benchmark. Click the rendered surface through the demo's screen-space entry point.
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
using System;
using System.Collections;
using System.Globalization;
using System.IO;
using UnityEngine;
using UnityEngine.SceneManagement;
using Stopwatch = System.Diagnostics.Stopwatch;

namespace Yu5h1Lib
{
    public sealed class FragmentImpactBenchmark : MonoBehaviour
    {
        private const int Frames = 100, Replays = 40;
        private readonly double[] frameTimes = new double[Frames], replayTimes = new double[Replays];
        private readonly double[] calls = new double[Replays];
        private string path;
        private int first, errors;
        private bool shots;
        private FragmentStaticDemo kiln;
        private FragmentSkinDemo vector;
        private FragmentEffect effect;
        private FragmentParticleWorld world;
        private Renderer source;
        private StreamWriter samples;
        private Mesh temporary;

        private FragmentPlayback Play => kiln ? kiln.Playback : vector.Playback;
        private string Issue => (kiln ? kiln.LastError : vector.LastError) ?? effect.LastError ?? "Action failed";
        private bool Click(Vector2 screen) => kiln ? kiln.StrikeAtScreen(screen) : vector.StrikeAtScreen(screen);

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Begin()
        {
            var args = Environment.GetCommandLineArgs();
            int flag = Array.IndexOf(args, "-fragmentImpact");
            if (flag < 0) return;
            int order = Array.IndexOf(args, "-fragmentFirst");
            if (flag + 1 >= args.Length || !args[flag + 1].EndsWith(".csv", StringComparison.OrdinalIgnoreCase) ||
                File.Exists(args[flag + 1]) || order < 0 || order + 1 >= args.Length ||
                !int.TryParse(args[order + 1], out int index) || index < 0 || index > 2)
            {
                Debug.LogError("Supply an unused .csv path and -fragmentFirst 0|1|2.");
                Application.Quit(2);
                return;
            }
            var runner = GameObjectUtility.Create<FragmentImpactBenchmark>();
            runner.path = args[flag + 1];
            runner.first = index;
            runner.shots = Array.IndexOf(args, "-fragmentImpactShots") >= 0;
        }

        private void OnLog(string message, string stack, LogType type)
        {
            if (type == LogType.Error || type == LogType.Assert || type == LogType.Exception) ++errors;
        }

        private IEnumerator Start()
        {
            Application.logMessageReceived += OnLog;
            var run = Run();
            while (true)
            {
                try { if (!run.MoveNext()) break; }
                catch (Exception error)
                {
                    ++errors;
                    Debug.LogException(error);
                    break;
                }
                yield return run.Current;
            }
            Application.logMessageReceived -= OnLog;
            samples?.Dispose();
            if (temporary) Destroy(temporary);
            Debug.Log($"[Impact] Done errors={errors}");
            Application.Quit(errors == 0 ? 0 : 1);
        }

        private IEnumerator Run()
        {
            Application.runInBackground = true;
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = -1;
            Time.captureDeltaTime = Time.fixedDeltaTime = .02f;
            foreach (var root in SceneManager.GetActiveScene().GetRootGameObjects())
            {
                if (root.TryGetComponent<FragmentStaticDemo>(out var a)) kiln = a;
                if (root.TryGetComponent<FragmentSkinDemo>(out var b)) vector = b;
            }
            Check((kiln != null) != (vector != null), "One demo is required.");
            effect = kiln ? kiln.Effect : vector.Effect;
            world = effect.ParticleWorld;
            source = (Renderer)effect.Source;
            temporary = new Mesh();
            if (kiln) kiln.ShowControls = shots;
            else vector.ShowControls = shots;
            samples = new StreamWriter(File.Open(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read));
            samples.WriteLine("model,pose,mode,index,label,count,detail,gpu,baseline,reserved,near,middle,far,offset,pose_mm," +
                "cold_ms,frame95_ms,replay95_ms,call95_ms,private_before,private_live,private_after,managed_after," +
                "max_lag,frames,replays,active,first");
            Debug.Log($"[Impact] {Application.unityVersion} {SystemInfo.processorType} {SystemInfo.graphicsDeviceName} " +
                $"{SystemInfo.graphicsDeviceType} {Screen.width}x{Screen.height} first={first} shots={shots}");
            for (int frame = 0; frame < 30; frame++) yield return null;
            for (int model = 0; model < 2; model++)
            for (int round = 0; round < 3; round++)
            {
                string name = kiln ? (model == 0 ? "Vessel" : "Basalt") : "Vector";
                string clip = kiln ? "Rest" : model == 0 ? "Run" : "Strike";
                var mode = (FragmentCrateMode)((round + first + model) % 3);
                if (kiln) Check(kiln.SelectModel(name) && kiln.Select(mode) && kiln.PrepareComparison(), Issue);
                else Check(vector.SelectClip(clip) && vector.Select(mode) && vector.PrepareComparison(), Issue);
                Check(effect.Variants.Length == 5 && world.ActiveCount == 0, "Missing variants or uncleared world.");
                for (int j = 0; j < 8; j++) yield return null;
                int baseline = world.ReservedCount;
                Check(!Click(new Vector2(80f, Screen.height - 65f)) && !Click(new Vector2(Screen.width - 5f, Screen.height / 2)) &&
                    !Play.IsActive && source.enabled && world.ReservedCount == baseline, "UI or empty space triggered a hit.");
                for (int turn = 0; turn < 5; turn++)
                {
                    int index = (turn + first) % 5;
                    var test = Target(name, clip, mode, index, baseline);
                    while (test.MoveNext()) yield return test.Current;
                }
                if (vector)
                {
                    vector.Resume();
                    float phase = vector.Phase;
                    for (int i = 0; i < 23; i++) yield return null;
                    Check(!vector.Paused && vector.Phase != phase, "Animation did not resume.");
                    var proof = new FragmentImpactProof(source, (Mesh)effect.Data.SourceAsset, temporary);
                    var pixel = proof.Aim(effect.Variants, 0, out var expected);
                    int captures = effect.SkinCaptureCount;
                    Check(Click(pixel) && effect.LastVariantIndex == 0 && effect.SkinCaptureCount == captures + 1 &&
                        Vector3.Distance(effect.LastImpactLocal, expected) < .0002f, "Moving surface mismatch.");
                    float error = new FragmentSkinCutProof(vector, effect.Variants[0]).Verify(proof.Posed);
                    Debug.Log($"[Impact] Live {clip} {mode} error_mm={error * 1000f:F6}");
                    vector.ResetCharacter();
                }
                effect.Release();
                yield return null;
                Check(world.ReservedCount == baseline && world.ActiveCount == 0, "Impact pool survived Release.");
                Debug.Log($"[Impact] {name} {clip} {mode} five hits OK baseline={baseline}");
            }
        }

        private IEnumerator Target(string name, string clip, FragmentCrateMode mode, int index, int baseline)
        {
            if (vector) Check(vector.SamplePose(clip == "Run" ? .18f : .68f), Issue);
            for (int settle = 0; settle < 48; settle++) yield return null;
            var pair = effect.Variants[index];
            if (shots && mode == FragmentCrateMode.Hybrid)
            {
                ScreenCapture.CaptureScreenshot($"{path}.{name}.{clip}.{index}.aim.png");
                yield return null;
            }
            // Aim after the screenshot frame, since the camera eases towards its rest FOV.
            var proof = new FragmentImpactProof(source, (Mesh)effect.Data.SourceAsset, temporary);
            var pixel = proof.Aim(effect.Variants, index, out var point);
            if (shots && mode == FragmentCrateMode.Hybrid)
                Debug.Log($"[Impact] {name} {clip} {pair.Label} at {pixel:F2} bind={point:F5}");
            var skinProof = vector ? new FragmentSkinCutProof(vector, pair) : null;
            int total = pair.Main.PieceCount + pair.Detail.PieceCount;
            int gpu = mode == FragmentCrateMode.Rigidbody ? 0 : mode == FragmentCrateMode.Hybrid ? pair.Detail.PieceCount : total;
            int captures = effect.SkinCaptureCount;
            long before = FragmentImpactProof.PrivateBytes();
            long start = Stopwatch.GetTimestamp();
            bool ok = Click(pixel);
            double cold = Elapsed(start);
            Check(ok, $"{name} {clip} {mode} {index} {pixel}: {Issue}");
            var firstRoot = Play.Root;
            var secondRoot = Play.GetGroup(1).Root;
            Check(!source.enabled && Play.ActiveGroupCount == 2 && Play.PieceCount == total &&
                effect.GetPlaybackData(0) == pair.Main && effect.GetPlaybackData(1) == pair.Detail &&
                effect.LastVariantIndex == index && Vector3.Distance(effect.LastImpactLocal, point) < .0002f &&
                effect.SkinCaptureCount == captures + (vector ? 1 : 0),
                $"{clip} {pair.Label} expected {index} at {point:F6}, got {effect.LastVariantIndex} " +
                $"at {effect.LastImpactLocal:F6}, captures={effect.SkinCaptureCount - captures}, pieces={Play.PieceCount}/{total}.");
            Check(world.ActiveCount == gpu && world.ReservedCount == baseline + gpu,
                $"{name} {mode} {index} GPU {world.ActiveCount}/{world.ReservedCount}, expected {gpu}/{baseline + gpu}.");
            float error = skinProof?.Verify(proof.Posed) ?? 0f;
            var means = FragmentImpactProof.Volumes(pair, effect.LastImpactLocal);
            float offset = Vector3.Distance(pair.Center, point);
            VerifyBodies(pair, mode);
            var bodies = new Transform[total];
            var startPositions = new Vector3[total];
            int bodyIndex = 0;
            foreach (var root in new[] { firstRoot, secondRoot })
            foreach (Transform piece in root.transform)
            {
                bodies[bodyIndex] = piece;
                startPositions[bodyIndex++] = piece.position;
            }
            long live = FragmentImpactProof.PrivateBytes();
            int step = world.StepCount, maxLag = -1;
            for (int frame = 0; frame < Frames; ++frame)
            {
                start = Stopwatch.GetTimestamp();
                if (frame == 70) Check((kiln ? kiln.Push() : vector.Push()) == total, "Incomplete impulse.");
                if (shots && frame == 5 && mode == FragmentCrateMode.Hybrid)
                    ScreenCapture.CaptureScreenshot($"{path}.{name}.{clip}.{index}.png");
                yield return null;
                frameTimes[frame] = Elapsed(start);
                if (gpu > 0 && world.ReadbackStep > step)
                    maxLag = Math.Max(maxLag, world.StepCount - world.ReadbackStep);
            }
            Check(Play.IsActive && (gpu == 0 || world.StepCount == step + Frames && maxLag >= 0), "Missing physics step or readback.");
            for (int i = 0; i < bodies.Length; i++)
                Check((bodies[i].position - startPositions[i]).sqrMagnitude > 1e-8f, "Missing or invalid displacement.");
            captures = effect.SkinCaptureCount;
            for (int i = 0; i < Replays; i++)
            {
                start = Stopwatch.GetTimestamp();
                bool replay = kiln ? kiln.Replay() : vector.Replay();
                calls[i] = Elapsed(start);
                Check(replay && Play.Root == firstRoot && Play.GetGroup(1).Root == secondRoot &&
                    effect.LastVariantIndex == index && world.ActiveCount == gpu && world.ReservedCount == baseline + gpu,
                    "Changed pool, variant, physics mode or reservation on replay.");
                yield return null;
                replayTimes[i] = Elapsed(start);
            }
            Check(effect.SkinCaptureCount == captures + (vector ? Replays : 0), "Wrong pose capture count.");
            if (kiln) kiln.ResetObject();
            else vector.ResetCharacter();
            yield return null;
            Check(!Play.IsActive && source.enabled && !firstRoot.activeSelf && !secondRoot.activeSelf &&
                world.ActiveCount == 0 && effect.GetAvailableCount(0) == 1 && effect.GetAvailableCount(1) == 1,
                "Incomplete return.");
            samples.WriteLine(string.Format(CultureInfo.InvariantCulture,
                "{0},{1},{2},{3},{4},{5},{6},{7},{8},{9},{10:G8},{11:G8},{12:G8},{13:F6},{14:F6},{15:F6},{16:F6},{17:F6},{18:F6},{19},{20},{21},{22},{23},{24},{25},{26},{27}",
                name, clip, mode, index, pair.Label, total, pair.Detail.PieceCount, gpu, baseline, world.ReservedCount,
                means[0], means[1], means[2], offset, error * 1000f, cold, P95(frameTimes), P95(replayTimes), P95(calls),
                before, live, FragmentImpactProof.PrivateBytes(), GC.GetTotalMemory(false), maxLag, Frames, Replays, world.ActiveCount, first));
            samples.Flush();
        }

        private void VerifyBodies(FragmentVariant pair, FragmentCrateMode mode)
        {
            for (int g = 0; g < 2; g++)
            {
                var data = g == 0 ? pair.Main : pair.Detail;
                var root = Play.GetGroup(g).Root.transform;
                bool particles = mode == FragmentCrateMode.PhysicsParticles || g == 1 && mode == FragmentCrateMode.Hybrid;
                for (int i = 0; i < data.PieceCount; i++)
                {
                    var body = root.GetChild(i);
                    Check(body.GetComponent<Rigidbody>().isKinematic == particles, "Wrong body type.");
                    if (kiln)
                        Check(body.GetComponent<MeshFilter>().sharedMesh ==
                            data.Template.transform.GetChild(i).GetComponent<MeshFilter>().sharedMesh, "Wrong template.");
                }
            }
        }

        private static double P95(double[] values)
        {
            Array.Sort(values);
            return values[(int)Math.Ceiling(values.Length * .95) - 1];
        }

        private static double Elapsed(long start) => (Stopwatch.GetTimestamp() - start) * 1000d / Stopwatch.Frequency;

        private static void Check(bool condition, string reason)
        {
            if (!condition) throw new InvalidOperationException(reason);
        }
    }
}
#endif
