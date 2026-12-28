// Windows Player comparison of a rising finite floor and a stationary floor struck by falling fragments.
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
using System;
using System.Collections;
using System.Globalization;
using System.IO;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace Yu5h1Lib
{
    /// <summary>Run scene zero with -fragmentStability and an unused CSV path. Add -fragmentDive for the stationary floor.</summary>
    public sealed class FragmentCrateStability : MonoBehaviour
    {
        private const float Step = 0.02f, DiveSpeed = 56f, Travel = DiveSpeed * Step, Epsilon = 0.00001f;
        private const int Boards = 14, Chips = 32, Runs = 3, ImpactStep = 3, LastStep = ImpactStep + 8;
        private static readonly Vector3 Half = new Vector3(2f, 0.04f, 2f);
        private static readonly Vector3 StartCenter = new Vector3(-1.65f, -0.04f, 0f);
        private static readonly WaitForFixedUpdate NextStep = new WaitForFixedUpdate();

        private string path;
        private bool dive;
        private StreamWriter output;
        private int errors, mismatches;
        private readonly Pose[,] launches = new Pose[3, Boards + Chips];
        private readonly Pose[,] beforeImpact = new Pose[5, Boards + Chips];
        private readonly int[,] targetMasks = new int[5, Boards + Chips];

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Begin()
        {
            string[] args = Environment.GetCommandLineArgs();
            int flag = Array.IndexOf(args, "-fragmentStability");
            if (flag < 0) return;
            if (flag + 1 == args.Length || !args[flag + 1].EndsWith(".csv", StringComparison.OrdinalIgnoreCase) ||
                File.Exists(args[flag + 1]) || Array.IndexOf(args, "-fragmentBenchmark") >= 0)
            {
                Debug.LogError("Specify an unused stability CSV path and run the performance benchmark separately.");
                Application.Quit(2);
                return;
            }
            var runner = GameObjectUtility.Create<FragmentCrateStability>();
            DontDestroyOnLoad(runner.gameObject);
            runner.path = args[flag + 1];
            runner.dive = Array.IndexOf(args, "-fragmentDive") >= 0;
        }

        private void OnLog(string message, string stack, LogType type)
        {
            if (type == LogType.Error || type == LogType.Exception || type == LogType.Assert) ++errors;
        }

        private IEnumerator Start()
        {
            Application.logMessageReceived += OnLog;
            SimulationMode previousMode = Physics.simulationMode;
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
            Physics.simulationMode = previousMode;
            output?.Dispose();
            Application.logMessageReceived -= OnLog;
            Debug.Log($"[CrateStability] Done errors={errors}");
            Application.Quit(errors == 0 ? 0 : 1);
        }

        private IEnumerator Run()
        {
            Application.runInBackground = true;
            Time.captureDeltaTime = Time.fixedDeltaTime = Step;
            Physics.simulationMode = SimulationMode.Script;
            output = new StreamWriter(new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read));
            output.WriteLine("mode,policy,run,step,kind,piece,backend,plate_y_m,solver_step,readback_step,lag_before_sync," +
                "target_probes,inside_cross,free_cross,uncertain_cross,back_inside,back_outside,penetration_mm," +
                "peak_penetration_mm,inside_back_depth_mm,peak_inside_back_depth_mm,probe_speed_mps,center_x,center_y,center_z," +
                "launch_delta_mm,launch_delta_deg,repeat_delta_mm,repeat_delta_deg,policy_delta_mm,policy_delta_deg," +
                "target_mask,repeat_mask,reference_mask");
            Debug.Log($"[CrateStability] dt={Step} impactStep={ImpactStep} dive={dive} rise={(dive ? 0f : Travel)} " +
                $"downwardDeltaMps={(dive ? DiveSpeed : 0f)} half={Half} center={StartCenter} " +
                $"chips={Chips} runs={Runs} gpu={SystemInfo.graphicsDeviceName} api={SystemInfo.graphicsDeviceType}");
            for (int scenario = 0; scenario < 5; scenario++)
            {
                if (scenario != 0) yield return SceneManager.LoadSceneAsync(0);
                var mode = scenario == 0 ? FragmentCrateMode.Rigidbody :
                    scenario % 2 == 1 ? FragmentCrateMode.PhysicsParticles : FragmentCrateMode.Hybrid;
                var trial = Measure(mode, scenario < 3);
                while (trial.MoveNext()) yield return trial.Current;
                Check(errors == 0, "Player logged an error.");
            }
            Check(mismatches == 0, $"Found {mismatches} mismatched launches or target sets. All trials retained.");
        }

        private static FragmentCrateDemo FindDemo()
        {
            FragmentCrateDemo found = null;
            foreach (var root in SceneManager.GetActiveScene().GetRootGameObjects())
                if (root.TryGetComponent<FragmentCrateDemo>(out var demo))
                {
                    Check(!found, "Expected one generated crate.");
                    found = demo;
                }
            Check(found && found.Effect && found.Effect.ParticleWorld, "Build the generated crate as scene zero.");
            return found;
        }

        /// <summary>Use the generated settings for the main runs. Only the two particle controls turn off finite plate sweeps.</summary>
        private IEnumerator Measure(FragmentCrateMode mode, bool sweep)
        {
            var demo = FindDemo();
            demo.ShowControls = false;
            var world = demo.Effect.ParticleWorld;
            var floor = world.Floor;
            Check(!world.Ready && floor && !floor.attachedRigidbody && floor.center == Vector3.zero &&
                floor.size == Vector3.one && !floor.transform.parent, "Expected the unprepared sample's unit floor box.");
            Check(world.InterpolateColliders && world.StabilizeRigidContacts && world.SweepPlateContacts &&
                world.Damping == 0.35f && world.SettleOnStaticPlates,
                "Regenerate the crate scene with contact handling, damping and static settling enabled.");
            floor.transform.localScale = Half * 2f;
            floor.transform.SetPositionAndRotation(StartCenter, Quaternion.identity);
            if (!dive)
            {
                var plate = floor.gameObject.AddComponent<Rigidbody>();
                plate.isKinematic = true;
                plate.useGravity = false;
                plate.interpolation = RigidbodyInterpolation.None;
            }
            if (!sweep) Check(world.Configure(world.Capacity, floor, true, true, false,
                world.Damping, world.SettleOnStaticPlates), world.LastError);
            Check(demo.Select(mode, Chips), demo.LastError);
            Check(demo.PrepareComparison(), demo.LastError);
            int gpu = mode == FragmentCrateMode.Rigidbody ? 0 : mode == FragmentCrateMode.Hybrid ? Chips : Boards + Chips;
            string policy = gpu == 0 ? "Native" : sweep ? "B_P2_P3" : "B_P2";
            Check(world.ReservedCount == gpu && world.ActiveCount == 0, "Unexpected initial reservation.");
            if (gpu > 0)
            {
                var solver = world.GetComponentInChildren<ParticleWorld>();
                Check(solver && solver.Settings.substeps == 8 && solver.Settings.interpolateColliders &&
                    solver.Settings.stabilizeRigidContacts && solver.Settings.sweepPlateContacts == sweep &&
                    solver.Settings.damping == world.Damping && solver.Settings.settleOnStaticPlates == world.SettleOnStaticPlates,
                    "The solver is not using the requested contact settings.");
            }
            var pieces = new Piece[Boards + Chips];
            int baseline = (int)mode;
            int scenario = sweep ? baseline : baseline + 2;
            var proxy = gpu > 0 ? floor.GetComponentInChildren<ParticleBoxCollider>() : null;
            Check(gpu == 0 || proxy, "Missing particle floor proxy.");
            for (int run = 0; run < Runs; run++)
            {
                if (!dive) floor.attachedRigidbody.position = StartCenter;
                float unsynced = Vector3.Distance(floor.transform.position, StartCenter);
                if (!dive) floor.transform.position = StartCenter;
                Physics.SyncTransforms();
                CheckFloor(floor, proxy, StartCenter);
                world.MarkFloorTeleported();
                yield return NextStep;
                CheckFloor(floor, proxy, StartCenter);
                Check(demo.Strike(), demo.LastError);
                Check(demo.ActivePieces == pieces.Length && world.ActiveCount == gpu, "Missing playback group.");
                Physics.SyncTransforms();
                Capture(pieces, demo.Playback.GetGroup(0).Root, 0, Boards, mode == FragmentCrateMode.PhysicsParticles);
                Capture(pieces, demo.Playback.GetGroup(1).Root, Boards, Chips, mode != FragmentCrateMode.Rigidbody);
                int mismatchStart = mismatches;
                for (int i = 0; i < pieces.Length; i++)
                {
                    if (run == 0 && sweep) launches[baseline, i] = pieces[i].pose;
                    var delta = Delta(launches[baseline, i], pieces[i].pose);
                    pieces[i].launchDelta = delta;
                    if (delta.x > 0.1f || delta.y > 0.1f) ++mismatches;
                }
                int start = world.StepCount;
                int targets = 0, missed = 0, free = 0, uncertain = 0;
                Vector3 previousPlate = StartCenter;
                for (int step = 1; step <= LastStep; step++)
                {
                    if (dive && step == ImpactStep)
                        Check(demo.Playback.Push(Vector3.down * DiveSpeed) == pieces.Length, "Incomplete downward impulse.");
                    Vector3 center = StartCenter + (!dive && step >= ImpactStep ? Vector3.up * Travel : Vector3.zero);
                    AdvanceNativePlate(floor, proxy, center);
                    yield return NextStep;
                    CheckFloor(floor, proxy, center);
                    int lag = -1;
                    if (gpu > 0)
                    {
                        lag = world.StepCount - world.ReadbackStep;
                        AsyncGPUReadback.WaitAllRequests();
                        Check(world.Ready && world.StepCount == start + step && world.ReadbackStep == world.StepCount,
                            $"Unaligned pose {mode} run={run} step={step} expected={start + step} actual={world.StepCount}/{world.ReadbackStep}");
                    }
                    for (int i = 0; i < pieces.Length; i++)
                    {
                        Piece piece = pieces[i];
                        if (step == ImpactStep)
                        {
                            if (run == 0) beforeImpact[scenario, i] = piece.pose;
                            piece.repeatDelta = Delta(beforeImpact[scenario, i], piece.pose);
                            piece.policyDelta = Delta(beforeImpact[baseline, i], piece.pose);
                        }
                        var sample = piece.Observe(previousPlate, center, step == ImpactStep);
                        if (step == ImpactStep)
                        {
                            if (run == 0) targetMasks[scenario, i] = sample.targetMask;
                            if (sample.targetMask != targetMasks[scenario, i] ||
                                sample.targetMask != targetMasks[baseline, i]) ++mismatches;
                            targets += sample.targets;
                            missed += sample.inside;
                            free += sample.free;
                            uncertain += sample.uncertain;
                        }
                        string kind = i < Boards ? "board" : "chip";
                        int slot = i < Boards ? i : i - Boards;
                        string backend = piece.particle ? "Motion" : "PhysX";
                        output.WriteLine(string.Format(CultureInfo.InvariantCulture,
                            "{0},{1},{2},{3},{4},{5},{6},{7:F6},{8},{9},{10},{11},{12},{13},{14},{15},{16}," +
                            "{17:F6},{18:F6},{19:F6},{20:F6},{21:F6},{22:F6},{23:F6},{24:F6}," +
                            "{25:F6},{26:F6},{27:F6},{28:F6},{29:F6},{30:F6},{31},{32},{33}",
                            mode, policy, run, step, kind, slot, backend, center.y,
                            gpu > 0 ? world.StepCount : -1, gpu > 0 ? world.ReadbackStep : -1, lag,
                            sample.targets, sample.inside, sample.free, sample.uncertain, sample.backInside, sample.backOutside,
                            sample.depth * 1000f, piece.peakDepth * 1000f, sample.back * 1000f, piece.peakBack * 1000f,
                            sample.speed, piece.pose.position.x, piece.pose.position.y, piece.pose.position.z,
                            piece.launchDelta.x, piece.launchDelta.y, piece.repeatDelta.x, piece.repeatDelta.y,
                            piece.policyDelta.x, piece.policyDelta.y, sample.targetMask,
                            step == ImpactStep ? targetMasks[scenario, i] : 0, step == ImpactStep ? targetMasks[baseline, i] : 0));
                    }
                    previousPlate = center;
                }
                if (targets == 0) ++mismatches;
                output.Flush();
                demo.ResetCrate();
                Check(demo.ActivePieces == 0 && world.ActiveCount == 0 && world.ReservedCount == gpu, "Pool drift.");
                Debug.Log($"[CrateStability] {mode} {policy} run={run} step={ImpactStep} targets={targets} " +
                    $"inside={missed} free={free} uncertain={uncertain} active={world.ActiveCount} " +
                    $"preSyncFloorDeltaM={unsynced:G6} mismatches={mismatches - mismatchStart}");
            }
        }

        /// <summary>Complete PhysX first so Motion's next normal FixedUpdate sees the same kinematic step endpoint.</summary>
        private static void AdvanceNativePlate(BoxCollider floor, ParticleBoxCollider proxy, Vector3 center)
        {
            Physics.SyncTransforms();
            if (floor.attachedRigidbody) floor.attachedRigidbody.MovePosition(center);
            Physics.Simulate(Step);
            CheckFloor(floor, proxy, center);
        }

        private static void CheckFloor(BoxCollider floor, ParticleBoxCollider proxy, Vector3 center)
        {
            Check((!floor.attachedRigidbody || Vector3.Distance(floor.attachedRigidbody.position, center) < Epsilon) &&
                Vector3.Distance(floor.transform.position, center) < Epsilon &&
                (!proxy || Vector3.Distance(proxy.transform.position, center) < Epsilon), "Floor and proxy are not aligned.");
        }

        private static Vector2 Delta(Pose reference, Pose actual) =>
            new Vector2(Vector3.Distance(reference.position, actual.position) * 1000f,
                Quaternion.Angle(reference.rotation, actual.rotation));

        private static void Capture(Piece[] pieces, GameObject root, int start, int count, bool particle)
        {
            Check(root && root.transform.childCount == count, "Unexpected crate piece count.");
            for (int i = 0; i < count; i++)
                pieces[start + i] = new Piece(root.transform.GetChild(i), particle);
        }

        private struct Sample
        {
            public int targets, targetMask, inside, free, uncertain, backInside, backOutside;
            public float depth, back, speed;
        }

        /// <summary>Reconstruct the same four inset spheres from both motion backends. Speeds are fixed-step differences.</summary>
        private sealed class Piece
        {
            public readonly bool particle;
            public Pose pose;
            public Vector2 launchDelta, repeatDelta, policyDelta;
            public float peakDepth, peakBack;
            private readonly Transform piece;
            private readonly Rigidbody body;
            private readonly Vector3[] corners = new Vector3[4];
            private readonly float radius;

            public Piece(Transform piece, bool particle)
            {
                this.piece = piece;
                this.particle = particle;
                var box = piece.GetComponent<BoxCollider>();
                body = piece.GetComponent<Rigidbody>();
                Check(box && body && body.isKinematic == particle && box.center == Vector3.zero &&
                    piece.lossyScale == Vector3.one, "Expected unit scale and a centered box with the selected backend.");
                Vector3 half = box.size * 0.5f;
                int axis = half.x < half.y ? 0 : 1;
                if (half.z < half[axis]) axis = 2;
                radius = half[axis];
                int u = (axis + 1) % 3, v = (axis + 2) % 3;
                Check(radius > 0f && half[u] > radius && half[v] > radius, "The box has no unique thin axis.");
                for (int i = 0; i < corners.Length; i++)
                {
                    corners[i][u] = (half[u] - radius) * ((i & 1) == 0 ? -1 : 1);
                    corners[i][v] = (half[v] - radius) * ((i & 2) == 0 ? -1 : 1);
                }
                pose = Current();
            }

            private Pose Current()
            {
                Pose p = particle ? new Pose(piece.position, piece.rotation) : new Pose(body.position, body.rotation);
                Check(float.IsFinite(p.position.sqrMagnitude) &&
                    Mathf.Abs(Quaternion.Dot(p.rotation, p.rotation) - 1f) < 0.0001f, "Non-finite or invalid pose.");
                return p;
            }

            /// <summary>
            ///   Accept a crossing only from the front to the back. The margin covers the sphere and the sagitta
            ///   of shortest-arc rotation around a linearly moving centre. Borderline routes remain uncertain.
            /// </summary>
            public Sample Observe(Vector3 oldPlate, Vector3 newPlate, bool impact)
            {
                var next = Current();
                var sample = new Sample();
                float angle = Quaternion.Angle(pose.rotation, next.rotation) * Mathf.Deg2Rad;
                for (int i = 0; i < corners.Length; i++)
                {
                    Vector3 corner = corners[i];
                    Vector3 a = pose.position + pose.rotation * corner - oldPlate;
                    Vector3 b = next.position + next.rotation * corner - newPlate;
                    float margin = radius + corner.magnitude * (1f - Mathf.Cos(0.5f * angle)) + Epsilon;
                    if (impact && Inside(a, radius) && a.y >= Half.y - Epsilon &&
                        a.y <= Travel + Half.y + radius)
                    {
                        sample.targets++;
                        sample.targetMask |= 1 << i;
                    }
                    if (a.y >= 0f && b.y < 0f)
                    {
                        if (a.y >= Half.y - Epsilon && Inside(a, margin) && Inside(b, margin))
                            sample.inside++;
                        else if (Beyond(a.x, b.x, Half.x + margin) || Beyond(a.z, b.z, Half.z + margin))
                            sample.free++;
                        else
                            sample.uncertain++;
                    }
                    if (b.y < 0f)
                    {
                        if (Inside(b, 0f))
                        {
                            sample.backInside++;
                            sample.back = Mathf.Max(sample.back, -b.y);
                        }
                        else
                            sample.backOutside++;
                    }
                    Vector3 d = new Vector3(Mathf.Abs(b.x), Mathf.Abs(b.y), Mathf.Abs(b.z)) - Half;
                    float distance = Vector3.Max(d, Vector3.zero).magnitude +
                        Mathf.Min(0f, Mathf.Max(d.x, Mathf.Max(d.y, d.z)));
                    sample.depth = Mathf.Max(sample.depth, radius - distance);
                    sample.speed = Mathf.Max(sample.speed, (b - a + (newPlate - oldPlate)).magnitude / Step);
                }
                peakDepth = Mathf.Max(peakDepth, sample.depth);
                peakBack = Mathf.Max(peakBack, sample.back);
                pose = next;
                return sample;
            }

            private static bool Inside(Vector3 p, float margin) =>
                Mathf.Abs(p.x) <= Half.x - margin && Mathf.Abs(p.z) <= Half.z - margin;

            private static bool Beyond(float a, float b, float extent) =>
                (a > extent && b > extent) || (a < -extent && b < -extent);
        }

        private static void Check(bool valid, string error)
        {
            if (!valid) throw new InvalidOperationException(error);
        }
    }
}
#endif
