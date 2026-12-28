// Diagnostic lanes for the mixed fragment contact report. No player assets or solver settings are changed.
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.Profiling;
using UnityEngine.Rendering;
using UnityEngine.TestTools;
using Stopwatch = System.Diagnostics.Stopwatch;

namespace Yu5h1Lib.Tests
{
    public sealed partial class ParticleMixedFragmentTests
    {
        const string SnapshotAsset = "Packages/com.yu5h1.motion/Tests/Editor/Particles/ParticleSubstepSnapshot.compute";
        static readonly int[] ProbeSteps = { 8, 16, 32 };

        /// <summary>One plate and either the original 32 lanes or three isolated, jitter-free controls.</summary>
        sealed class SweepProbe
        {
            public readonly ParticleWorld world;
            public readonly ParticleBoxCollider plate;
            public readonly ParticleEntity[] pool;
            public readonly string[] labels;
            public readonly Vector3[] starts;

            public SweepProbe(ParticleBodyTestKit kit, int steps, bool mixed, bool match)
            {
                world = World(kit, 512);
                world.Settings.substeps = steps;
                plate = Plate(kit, world, 9f);
                pool = new ParticleEntity[mixed ? 32 : 3];
                labels = new string[pool.Length];
                starts = new Vector3[pool.Length];
                var random = new System.Random(Seed);
                int slot = 0;
                for (int i = 0; i < pool.Length; i++)
                {
                    bool sphere = !mixed && i == 0;
                    int shape = mixed ? i % 4 : i == 1 ? 2 : 0;
                    var template = new Template(shape, 0);
                    if (sphere || !match)
                        template.request.rigidGroups.Clear();
                    if (sphere)
                    {
                        template.request.particles.Clear();
                        template.request.particles.Add(new ParticleSpawn { invMass = 1f, radius = Unit });
                    }
                    labels[i] = sphere ? "Sphere" : Shapes[shape];
                    starts[i] = new Vector3(mixed ? random.Next(-3, 4) * Unit : 0f,
                        Thickness * 0.5f + Unit, (i - (pool.Length - 1) * 0.5f) * 0.25f);
                    pool[i] = template.Spawn(world, starts[i]);
                    Assert.AreEqual(slot, pool[i].Particles.start);
                    slot += pool[i].Particles.length;
                }
                Assert.Zero(world.UsedConstraints);
                Assert.AreEqual(match ? (mixed ? 32 : 2) : 0, world.UsedRigidGroups);
            }

            public void Prepare(int motion)
            {
                float arm = motion == 0 ? 1.5f : motion == 1 ? 0.75f : 1.953125f;
                plate.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
                plate.MarkTeleported();
                for (int i = 0; i < pool.Length; i++)
                    pool[i].Reset(new Pose(starts[i] + Vector3.right * arm, Quaternion.identity));
                world.Step(Dt);
                plate.transform.SetPositionAndRotation(motion == 0 ? Vector3.zero : Vector3.up * Thickness,
                    Quaternion.AngleAxis(12f, Vector3.forward));
            }

            /// <summary>Compare to the original fixed-step definition, separate from trajectory analysis.</summary>
            public int Flipped(Vector4[] points)
            {
                int count = 0;
                Quaternion inverse = Quaternion.Inverse(plate.transform.rotation);
                foreach (ParticleEntity entity in pool)
                    for (int i = entity.Particles.start; i < entity.Particles.end; i++)
                    {
                        Vector3 local = inverse * ((Vector3)points[i] - plate.transform.position);
                        if (local.y < 0f && Mathf.Abs(local.x) <= 2f && Mathf.Abs(local.z) <= 4.5f)
                        {
                            count++;
                            break;
                        }
                    }
                return count;
            }
        }

        /// <summary>Compare each traced step with a reset replay that never attaches an observer.</summary>
        [Test]
        public void TraceContactStages([Values(8, 16, 32)] int steps, [Values] bool mixed,
            [Values] bool match, [Values] bool stabilize) => TraceSweep(steps, mixed, match, stabilize, false);

        [Test]
        public void SweptContactStages([Values(8, 16, 32)] int steps, [Values] bool mixed,
            [Values] bool match) => TraceSweep(steps, mixed, match, true, true);

        static void TraceSweep(int steps, bool mixed, bool match, bool stabilize, bool sweep)
        {
            using var kit = new ParticleBodyTestKit();
            var scene = new SweepProbe(kit, steps, mixed, match);
            Assert.IsFalse(scene.world.Settings.stabilizeRigidContacts);
            Assert.IsFalse(scene.world.Settings.sweepPlateContacts);
            scene.world.Settings.sweepPlateContacts = sweep;
            scene.world.Settings.stabilizeRigidContacts = stabilize;
            int phases = stabilize ? 5 : 4;
            var backend = (GpuParticleBackend)scene.world.Backend;
            Assert.IsNull(backend.SampleSubstep);
            int count = scene.world.UsedParticles;
            int stride = 3 * count;
            using var samples = new ComputeBuffer((1 + phases * steps) * stride, 16);
            var copy = UnityEngine.Object.Instantiate(AssetDatabase.LoadAssetAtPath<ComputeShader>(SnapshotAsset));
            int kernel = copy.FindKernel("Snapshot");
            int frames = 0;
            void Capture(int substep, GpuParticleBackend.SampleStage stage)
            {
                int index = stage == GpuParticleBackend.SampleStage.Velocity ? phases - 1 : (int)stage;
                Assert.AreEqual(frames, substep < 0 ? 0 : 1 + substep * phases + index);
                copy.SetInt("_SampleOffset", frames++ * stride);
                copy.Dispatch(kernel, (count + 63) / 64, 1, 1);
            }

            try
            {
                for (int motion = 0; motion < 3; motion++)
                {
                    scene.Prepare(motion);
                    scene.world.Step(Dt);
                    Vector4[] reference = Positions(scene.world);
                    Assert.AreEqual(count, reference.Length);
                    scene.Prepare(motion);
                    Assert.AreEqual(count, scene.world.ActiveParticleCount);
                    Assert.IsTrue(scene.world.TryBind(copy, kernel));
                    copy.SetBuffer(kernel, "_Samples", samples);
                    frames = 0;
                    Capture(-1, default);
                    backend.SampleSubstep = Capture;
                    scene.world.Step(Dt);
                    backend.SampleSubstep = null;
                    Assert.AreEqual(1 + phases * steps, frames);
                    var read = AsyncGPUReadback.Request(samples);
                    read.WaitForCompletion();
                    Assert.IsFalse(read.hasError);
                    Vector4[] trace = read.GetData<Vector4>().ToArray();
                    Assert.AreEqual(frames * stride, trace.Length);
                    for (int i = 0; i < trace.Length; i++)
                        if (!ParticleSolverSettings.IsFinite((Vector3)trace[i]))
                            Assert.Fail($"Non-finite value at sample {i}.");
                    for (int i = 0; i < count; i++)
                        if (!trace[(frames - 1) * stride + 3 * i].Equals(reference[i]))
                            Assert.Fail($"Tracing changed the end position of slot {i}.");
                    int flips = scene.Flipped(reference);
                    string label = sweep ? "P3Trace" : stabilize ? "P2Trace" : "ContactTrace";
                    Debug.Log($"{label} motion={motion} steps={steps} mixed={mixed} match={match} flipped={flips}/{scene.pool.Length}");
                    ExportTrace(scene, motion, steps, mixed, match, trace);
                    if (sweep && match && motion == 2)
                    {
                        Assert.Zero(flips);
                        VerifySweptEdge(scene, backend, trace, stride, steps);
                    }
                    if (stabilize && match && mixed && motion != 2)
                        VerifySupportedSweep(scene, backend, trace, stride, steps);
                }
            }
            finally
            {
                backend.SampleSubstep = null;
                UnityEngine.Object.DestroyImmediate(copy);
            }
        }

        /// <summary>Original mixed lanes with matching. Exclude the reset step and capture buffers.</summary>
        [UnityTest]
        public IEnumerator MixedPlateTiming([ValueSource(nameof(ProbeSteps))] int steps) => MeasureSweep(steps, false);

        [UnityTest]
        public IEnumerator StabilizedPlateTiming([ValueSource(nameof(ProbeSteps))] int steps) => MeasureSweep(steps, true);

        [UnityTest]
        public IEnumerator SweptPlateTiming([ValueSource(nameof(ProbeSteps))] int steps) => MeasureSweep(steps, true, true);

        static IEnumerator MeasureSweep(int steps, bool stabilize, bool sweep = false)
        {
            using var kit = new ParticleBodyTestKit();
            var scene = new SweepProbe(kit, steps, true, true);
            scene.world.Settings.stabilizeRigidContacts = stabilize;
            scene.world.Settings.sweepPlateContacts = sweep;
            string label = sweep ? "P3Cost" : stabilize ? "P2Cost" : "ContactCost";
            Assert.IsNull(((GpuParticleBackend)scene.world.Backend).SampleSubstep);
            bool gpuArea = Profiler.GetAreaEnabled(ProfilerArea.GPU);
            bool profile = Profiler.enabled;
            bool collect = Application.isBatchMode && SystemInfo.supportsGpuRecorder;
            try
            {
                if (collect)
                {
                    Profiler.SetAreaEnabled(ProfilerArea.GPU, true);
                    Profiler.enabled = true;
                }
                for (int motion = 0; motion < 3; motion++)
                {
                    var marker = CustomSampler.Create($"Motion.MixedPlate.{label}.{steps}.{motion}", true);
                    Recorder recorder = marker.GetRecorder();
                    bool enabled = recorder.enabled;
                    var gpu = new List<double>(Samples);
                    var submit = new List<double>(Samples);
                    long bytes = 0;
                    try
                    {
                        recorder.enabled = true;
                        for (int frame = -8; frame < Samples * 16; frame++)
                        {
                            int beforeFrame = Time.frameCount;
                            scene.Prepare(motion);
                            marker.Begin();
                            try
                            {
                                long before = GC.GetAllocatedBytesForCurrentThread();
                                long start = Stopwatch.GetTimestamp();
                                scene.world.Step(Dt);
                                long end = Stopwatch.GetTimestamp();
                                long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
                                if (frame >= 0 && frame < Samples)
                                {
                                    submit.Add((end - start) * 1000.0 / Stopwatch.Frequency);
                                    bytes += allocated;
                                }
                            }
                            finally
                            {
                                marker.End();
                            }
                            EditorApplication.QueuePlayerLoopUpdate();
                            yield return null;
                            if (frame >= 0 && Time.frameCount == beforeFrame + 1 &&
                                recorder.gpuSampleBlockCount == 1 && recorder.gpuElapsedNanoseconds > 0)
                                gpu.Add(recorder.gpuElapsedNanoseconds / 1e6);
                            if (frame >= Samples - 1 && (!collect || gpu.Count == Samples))
                                break;
                        }
                    }
                    finally
                    {
                        recorder.enabled = enabled;
                    }
                    int flips = scene.Flipped(Positions(scene.world));
                    Debug.Log(FormattableString.Invariant($"{label} steps={steps} motion={motion} flipped={flips} gpuSamples={gpu.Count} gpuP95ms={Percentile95(gpu)} submitP95ms={Percentile95(submit)} bytesPerStep={bytes / (double)Samples}"));
                }
            }
            finally
            {
                if (collect)
                {
                    Profiler.enabled = profile;
                    Profiler.SetAreaEnabled(ProfilerArea.GPU, gpuArea);
                }
            }
        }

        /// <summary>Check sustained support, tangential motion, release and a parked block borrowed after falling.</summary>
        [Test]
        public void SupportReleaseAndReborrow([Values(8, 16, 32)] int steps, [Values] bool sweep)
        {
            using var kit = new ParticleBodyTestKit();
            var world = World(kit, 32);
            world.Settings.substeps = steps;
            world.Settings.gravity = Vector3.down * 9.81f;
            world.Settings.stabilizeRigidContacts = true;
            world.Settings.sweepPlateContacts = sweep;
            var plate = Plate(kit, world, 9f);
            var block = new Template(0, 0);
            Vector3 start = Vector3.up * (Thickness * 0.5f + Unit);
            var entity = block.Spawn(world, start);
            kit.Frame(world);
            var initial = ParticleBodyTestKit.Read(world, entity);
            var velocity = new Vector3[initial.Positions.Length];
            for (int i = 0; i < velocity.Length; i++)
                velocity[i] = Vector3.right * 0.25f;
            kit.Place(world, entity, initial.Positions, velocity);
            float drift = 0f, vertical = 0f;
            for (int frame = 1; frame <= 60; frame++)
            {
                kit.Frame(world);
                var state = ParticleBodyTestKit.Read(world, entity);
                for (int i = 0; i < velocity.Length; i++)
                {
                    Vector3 expected = start + block.request.particles[i].position + velocity[i] * (Dt * frame);
                    drift = Mathf.Max(drift, Vector3.Distance(state.Positions[i], expected));
                    vertical = Mathf.Max(vertical, Mathf.Abs(state.Velocities[i].y));
                }
            }
            Debug.Log($"Support sweep={sweep} steps={steps} drift={drift} vertical={vertical}");
            Assert.Less(drift, 1e-3f);
            Assert.Less(vertical, 1e-3f);
            plate.DisableCollider();
            kit.Frame(world);
            var falling = ParticleBodyTestKit.Read(world, entity);
            foreach (Vector3 v in falling.Velocities)
                Assert.AreEqual(-9.81f * Dt, v.y, 1e-3f);
            entity.SetParked(true);
            kit.Frame(world);
            plate.EnableCollider();
            entity.Reset(new Pose(start, Quaternion.identity));
            entity.SetParked(false);
            kit.Frame(world);
            var reused = ParticleBodyTestKit.Read(world, entity);
            for (int i = 0; i < velocity.Length; i++)
            {
                Assert.Less(Vector3.Distance(initial.Positions[i], reused.Positions[i]), 1e-5f);
                Assert.Less(reused.Velocities[i].magnitude, 1e-3f);
            }
        }

        /// <summary>Isolate one relative chord. The two diagonal cases respectively enter and miss a rounded rim.</summary>
        [TestCase(2.030f, .080f, 1.960f, -.080f, true)]
        [TestCase(2.014f, .055625f, 2.114f, -.080f, false)]
        [TestCase(2.014f, .080f, 2.014f, -.080f, true)]
        [TestCase(2.016f, .080f, 2.016f, -.080f, false)]
        [TestCase(1.96f, -.080f, 1.96f, .080f, true)]
        [TestCase(1.96f, -.080f, 1.96f, -.120f, false)]
        [TestCase(2.030f, -.080f, 2.030f, .080f, false)]
        public void SinglePlateChord(float x0, float y0, float x1, float y1, bool hit)
        {
            using var kit = new ParticleBodyTestKit();
            var world = World(kit, 32);
            world.Settings.substeps = 1;
            world.Settings.stabilizeRigidContacts = true;
            world.Settings.sweepPlateContacts = true;
            Plate(kit, world, 9f);
            Vector3 from = new Vector3(x0, y0, 0f);
            Vector3 to = new Vector3(x1, y1, 0f);
            var ball = new ParticleEntityRequest();
            ball.particles.Add(new ParticleSpawn { position = from, invMass = 1f, radius = Unit, velocity = (to - from) / Dt });
            Assert.IsTrue(world.TryAllocate(ball, out ParticleEntity entity, out string error), error);
            kit.Frame(world);
            var result = ParticleBodyTestKit.Read(world, entity);
            Vector3 p = result.Positions[0];
            Vector3 v = result.Velocities[0];
            Debug.Log(FormattableString.Invariant($"Chord x0={x0} y0={y0} x1={x1} y1={y1} hit={hit} x={p.x} y={p.y} vx={v.x} vy={v.y}"));
            Assert.AreEqual(x1, p.x, 1e-5f);
            Assert.AreEqual((x1 - x0) / Dt, v.x, 1e-4f);
            if (hit)
            {
                float over = Mathf.Max(0f, Mathf.Abs(x1) - 2f);
                float height = Thickness * 0.5f + Mathf.Sqrt(Unit * Unit - over * over);
                Assert.AreEqual(height * Mathf.Sign(y0), p.y, 1e-5f);
                Assert.AreEqual(0f, v.y, 1e-4f);
            }
            else
            {
                Assert.AreEqual(y1, p.y, 1e-5f);
                Assert.AreEqual((y1 - y0) / Dt, v.y, 1e-4f);
            }
        }

        /// <summary>These specific lanes all have at least one supported point. Allow free members around the rim.</summary>
        static void VerifySweptEdge(SweepProbe scene, GpuParticleBackend backend, Vector4[] trace, int stride, int steps)
        {
            float worst = 0f, fastest = 0f, strain = 0f;
            for (int s = 0; s < steps; s++)
            {
                var box = backend.UploadedBox(s);
                int end = (s + 1) * 5 * stride;
                foreach (ParticleEntity entity in scene.pool)
                    for (int i = 3 * entity.Particles.start; i < 3 * entity.Particles.end; i += 3)
                    {
                        for (int sample = end - 3 * stride; sample <= end; sample += stride)
                        {
                            Vector3 d = (Vector3)trace[sample + i] - box.center;
                            float x = Mathf.Abs(Vector3.Dot(d, box.right)) - 2f;
                            float y = Vector3.Dot(d, box.up);
                            if (x < -1e-5f && y < 0f)
                                Assert.Fail($"Slot {i / 3} crossed the face after prediction at substep {s + 1}.");
                            if (sample == end)
                                worst = Mathf.Max(worst, Unit - new Vector2(Mathf.Max(x, 0f),
                                    Mathf.Max(Mathf.Abs(y) - Thickness * 0.5f, 0f)).magnitude);
                        }
                        fastest = Mathf.Max(fastest, ((Vector3)trace[end + i + 2]).magnitude);
                        for (int j = 3 * entity.Particles.start; j < i; j += 3)
                        {
                            float rest = Vector3.Distance(trace[i], trace[j]);
                            strain = Mathf.Max(strain, Mathf.Abs(Vector3.Distance(trace[end + i], trace[end + j]) / rest - 1f));
                        }
                    }
            }
            Assert.Less(worst, 1e-5f);
            Assert.Less(fastest, 0.05f);
            Assert.Less(strain, 1e-4f);
        }

        /// <summary>Cross outside the finite X extent, then move behind it without changing sides again.</summary>
        [TestCase(true)]
        [TestCase(false)]
        public void ClearRimAndReturnBehind(bool rigid)
        {
            using var kit = new ParticleBodyTestKit();
            var world = World(kit, 32);
            world.Settings.substeps = 1;
            world.Settings.stabilizeRigidContacts = world.Settings.sweepPlateContacts = true;
            var plate = Plate(kit, world, 9f);
            var block = new Template(0, 0);
            if (!rigid)
            {
                block.request.rigidGroups.Clear();
                block.request.particles.Clear();
                block.request.particles.Add(new ParticleSpawn { invMass = 1f, radius = Unit });
            }
            var entity = block.Spawn(world, new Vector3(2.06f, .075f, 0f));
            kit.Frame(world);
            var rest = ParticleBodyTestKit.Read(world, entity);
            plate.transform.position = Vector3.up * .25f;
            kit.Frame(world);
            var clear = ParticleBodyTestKit.Read(world, entity);
            var velocities = new Vector3[rest.Positions.Length];
            for (int i = 0; i < velocities.Length; i++)
            {
                Assert.Greater(rest.Positions[i].x, 2f + Unit);
                Assert.Less(Vector3.Distance(clear.Positions[i], rest.Positions[i]), 1e-5f);
                Assert.Less(clear.Positions[i].y, .25f - Thickness * .5f - Unit);
                velocities[i] = Vector3.left * 10f;
            }
            kit.Place(world, entity, clear.Positions, velocities);
            kit.Frame(world);
            var behind = ParticleBodyTestKit.Read(world, entity);
            for (int i = 0; i < velocities.Length; i++)
            {
                Assert.Less(behind.Positions[i].x, 2f);
                Assert.Less(Vector3.Distance(behind.Positions[i], rest.Positions[i] + Dt * velocities[i]), 1e-5f);
                Assert.Less(Vector3.Distance(behind.Velocities[i], velocities[i]), 1e-3f);
            }
        }

        /// <summary>Check the initial pose row, category mask and explicit discontinuity for both sides.</summary>
        [TestCase(1, false, false)]
        [TestCase(-1, false, false)]
        [TestCase(1, true, false)]
        [TestCase(1, false, true)]
        public void PlateCrossesBlock(int side, bool reset, bool masked)
        {
            using var kit = new ParticleBodyTestKit();
            var world = World(kit, 32);
            world.Settings.substeps = 1;
            world.Settings.stabilizeRigidContacts = world.Settings.sweepPlateContacts = true;
            var plate = Plate(kit, world, 9f);
            if (masked)
                plate.CollidesWith = 0;
            var block = new Template(0, 0);
            float y = side > 0 ? .08f : -.1425f;
            var entity = block.Spawn(world, Vector3.up * y);
            kit.Frame(world);
            plate.transform.position = Vector3.up * (.25f * side);
            if (reset)
                plate.MarkTeleported();
            kit.Frame(world);
            var result = ParticleBodyTestKit.Read(world, entity);
            float shift = masked || reset ? 0f : side * (.25f + Thickness * .5f + Unit - .08f);
            for (int i = 0; i < result.Positions.Length; i++)
            {
                Vector3 expected = block.request.particles[i].position + Vector3.up * (y + shift);
                Assert.Less(Vector3.Distance(expected, result.Positions[i]), 1e-5f);
                Assert.Less(result.Velocities[i].magnitude, 1e-3f);
            }
        }

        /// <summary>Interior sweeps start on the top face, with no gravity, friction or initial momentum.</summary>
        static void VerifySupportedSweep(SweepProbe scene, GpuParticleBackend backend, Vector4[] trace, int stride, int steps)
        {
            float minHeight = float.PositiveInfinity, gapError = 0f, speed = 0f, normalSpeed = 0f, strain = 0f;
            for (int s = 0; s < steps; s++)
            {
                var box = backend.UploadedBox(s);
                int start = (1 + s * 5) * stride;
                int end = start + 4 * stride;
                foreach (ParticleEntity entity in scene.pool)
                {
                    float gap = float.PositiveInfinity;
                    for (int i = entity.Particles.start * 3; i < entity.Particles.end * 3; i += 3)
                    {
                        for (int pos = start + i; pos <= end + i; pos += stride)
                            minHeight = Mathf.Min(minHeight, Vector3.Dot((Vector3)trace[pos] - box.center, box.up));
                        float height = Vector3.Dot((Vector3)trace[end + i] - box.center, box.up);
                        gap = Mathf.Min(gap, height - Thickness * 0.5f - Unit);
                        Vector3 v = trace[end + i + 2];
                        normalSpeed = Mathf.Max(normalSpeed, Mathf.Abs(Vector3.Dot(v, box.up)));
                        speed = Mathf.Max(speed, v.magnitude);
                        for (int j = entity.Particles.start * 3; j < i; j += 3)
                        {
                            float rest = Vector3.Distance(trace[i], trace[j]);
                            float length = Vector3.Distance(trace[end + i], trace[end + j]);
                            strain = Mathf.Max(strain, Mathf.Abs(length / rest - 1f));
                        }
                    }
                    gapError = Mathf.Max(gapError, Mathf.Abs(gap));
                }
            }
            Assert.Greater(minHeight, 0f, "A sampled phase crossed the midplane.");
            Assert.Less(gapError, 1e-5f, "Lost support or residual penetration.");
            Assert.Less(normalSpeed, 1e-3f);
            Assert.Less(speed, 0.05f);
            Assert.Less(strain, 1e-4f);
        }

        /// <summary>Optional little-endian data for the report script. Poses start at rest, then follow SampleStage order.</summary>
        static void ExportTrace(SweepProbe scene, int motion, int steps, bool mixed, bool match, Vector4[] samples)
        {
            string folder = Environment.GetEnvironmentVariable("MOTION_FRAGMENT_TRACE_DIRECTORY");
            if (string.IsNullOrEmpty(folder))
                return;
            if (scene.world.Settings.stabilizeRigidContacts)
                folder = Directory.CreateDirectory(Path.Combine(folder, scene.world.Settings.sweepPlateContacts ? "p3" : "p2")).FullName;
            string path = Path.Combine(folder, $"sweep-{motion}-{steps}-{mixed}-{match}.bin");
            using var file = new BinaryWriter(File.Open(path, FileMode.CreateNew, FileAccess.Write));
            file.Write(scene.world.Settings.stabilizeRigidContacts ? 0x35435032 : 0x35435030);
            var backend = (GpuParticleBackend)scene.world.Backend;
            Assert.AreEqual(1, scene.world.ColliderStates.Count);
            for (int i = 0; i < steps; i++)
            {
                var box = backend.UploadedBox(i);
                file.Write(box.center.y);
                file.Write(box.right.x);
                file.Write(box.right.y);
                file.Write(box.up.x);
                file.Write(box.up.y);
            }
            file.Write(scene.pool.Length);
            for (int i = 0; i < scene.pool.Length; i++)
            {
                file.Write(scene.labels[i]);
                file.Write(scene.pool[i].Particles.length);
            }
            foreach (Vector4 v in samples)
            {
                file.Write(v.x);
                file.Write(v.y);
                file.Write(v.z);
            }
        }
    }
}
