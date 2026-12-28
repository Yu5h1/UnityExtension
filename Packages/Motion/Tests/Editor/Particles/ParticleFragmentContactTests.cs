// GPU contact, reuse and step costs for a pool of four-particle rigid fragments.
using System;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Profiling;
using UnityEngine.TestTools;
using Stopwatch = System.Diagnostics.Stopwatch;

namespace Yu5h1Lib.Tests
{
    /// <summary>Checks the struck face and all six rest distances of every fragment after a plate moves.</summary>
    public sealed class ParticleFragmentContactTests
    {
        const float Thickness = 0.08f;
        const float Radius = 0.0225f;
        const float Clearance = Thickness * 0.5f + Radius;
        const int Substeps = 8;
        const int Members = 4;
        const float Dt = ParticleBodyTestKit.Dt;
        ParticleBodyTestKit _kit;
        ParticleWorld _world;
        ParticleBoxCollider _plate;
        ParticleEntity[] _pool;

        [SetUp]
        public void SetUp()
        {
            if (!SystemInfo.supportsComputeShaders || !SystemInfo.supportsAsyncGPUReadback)
                Assert.Ignore("The fragment checks need compute shaders and async readback.");
            _kit = new ParticleBodyTestKit();
        }

        [TearDown]
        public void TearDown() => _kit?.Dispose();

        static Vector3 Corner(int member) =>
            new Vector3((member & 1) == 0 ? -1 : 1, 0, (member & 2) == 0 ? -1 : 1) / 32f;

        static Vector3 Center(int i) =>
            new Vector3(0.375f + (i % 4) * 0.125f, Clearance, (i / 4 - 3.5f) * 0.125f);

        static ParticleEntityRequest FragmentRequest()
        {
            var request = new ParticleEntityRequest { groupMode = ParticleGroupMode.NewGroup };
            for (int m = 0; m < Members; m++)
                request.particles.Add(new ParticleSpawn { position = Corner(m), radius = Radius, invMass = 1f });
            request.rigidGroups.Add(new[] { 0, 1, 2, 3 });
            return request;
        }

        void Build(int count, bool interpolate, bool? links = null)
        {
            int particles = count * (Members + (links.HasValue ? 2 : 0));
            _world = _kit.World(Substeps, particles: particles);
            _world.Settings.interpolateColliders = interpolate;
            _world.Settings.frictionStatic = _world.Settings.frictionKinetic = 0f;
            _plate = _kit.scope.Collider<ParticleBoxCollider>("Plate", _world);
            _plate.transform.localScale = new Vector3(2f, Thickness, 2f + count / 16f);
            _plate.EnableCollider();
            _pool = new ParticleEntity[count];
            var request = FragmentRequest();
            for (int i = 0; i < count; i++)
            {
                request.pose = new Pose(Center(i), Quaternion.identity);
                Assert.IsTrue(_world.TryAllocate(request, out _pool[i], out string error), error);
            }
            if (links.HasValue)
                AddIndependentLinks(count, links.Value);
            _kit.Frame(_world);
            Assert.AreEqual(count, _world.UsedRigidGroups);
            Assert.AreEqual(particles, _world.ActiveParticleCount);
        }

        /// <summary>Separate links straddle the plate width with both endpoints clear of the plate.</summary>
        void AddIndependentLinks(int count, bool solid)
        {
            _plate.transform.localScale = new Vector3(2f, Thickness, 2f + 3f * count / 16f);
            var pair = new ParticleEntityRequest { groupMode = ParticleGroupMode.NewGroup };
            foreach (float x in new[] { -1.125f, 1.125f })
                pair.particles.Add(new ParticleSpawn { position = Vector3.right * x, radius = Radius, invMass = 1f });
            pair.constraints.Add(new DistanceConstraintSpec { a = 0, b = 1, restLength = 2.25f, collideSegment = solid });
            for (int i = 0; i < count; i++)
            {
                pair.pose = new Pose(new Vector3(0f, Clearance, count / 32f + 0.125f + i / 16f), Quaternion.identity);
                Assert.IsTrue(_world.TryAllocate(pair, out ParticleEntity link, out string error), error);
                Assert.AreEqual(count * Members + 2 * i, link.Particles.start);
            }
            Assert.AreEqual(count, _world.UsedConstraints);
        }

        Vector4[] Positions()
        {
            Vector4[] points = null;
            _world.RequestPositions(new RangeInt(0, _world.UsedParticles), (data, step) => points = data);
            AsyncGPUReadback.WaitAllRequests();
            return points;
        }

        [TestCase(0.5f, 0f, false)]
        [TestCase(0.5f, 0f, true)]
        [TestCase(1f, 0f, false)]
        [TestCase(1f, 0f, true)]
        [TestCase(2f, 0f, false)]
        [TestCase(2f, 0f, true)]
        [TestCase(0f, 12f, false)]
        [TestCase(0f, 12f, true)]
        public void FragmentsOnRisingFace(float thicknesses, float degrees, bool interpolate)
        {
            Build(32, interpolate);
            _plate.transform.SetPositionAndRotation(Vector3.up * (Thickness * thicknesses),
                Quaternion.AngleAxis(degrees, Vector3.forward));
            _world.Step(Dt);
            Vector4[] points = Positions();
            Assert.IsNotNull(points);
            int crossed = 0;
            float maxShortfall = 0f, maxStrain = 0f;
            foreach (ParticleEntity fragment in _pool)
            {
                int start = fragment.Particles.start;
                bool wrongSide = false;
                for (int m = 0; m < Members; m++)
                {
                    Vector3 p = points[start + m];
                    Assert.IsTrue(ParticleSolverSettings.IsFinite(p));
                    float height = Vector3.Dot(p - _plate.transform.position, _plate.transform.up);
                    wrongSide |= height < 0f;
                    maxShortfall = Mathf.Max(maxShortfall, Clearance - height);
                    for (int n = 0; n < m; n++)
                    {
                        float rest = Vector3.Distance(Corner(m), Corner(n));
                        float actual = Vector3.Distance(p, points[start + n]);
                        maxStrain = Mathf.Max(maxStrain, Mathf.Abs(actual / rest - 1f));
                    }
                }
                if (wrongSide)
                    crossed++;
            }
            Debug.Log($"Fragments interpolate={interpolate} travel={thicknesses}x rotation={degrees}deg " +
                $"crossed={crossed}/{_pool.Length} maxFaceShortfall={maxShortfall:G6}m maxRelativeDistanceError={maxStrain:G6}");
            Assert.That(maxStrain, Is.LessThan(0.001f));
            if (interpolate || thicknesses == 0.5f)
            {
                Assert.AreEqual(0, crossed);
                Assert.That(maxShortfall, Is.LessThan(0.001f));
            }
            else
                Assert.Greater(crossed, 0, "The discrete control must exercise a missed contact.");
        }

        /// <summary>The plate jumps across the pool. Any interpolation of that discontinuity strikes the pool midway.</summary>
        [TestCase(true)]
        [TestCase(false)]
        public void ReuseDoesNotSweepTheOldPath(bool reRegister)
        {
            Build(32, true);
            _plate.transform.position = Vector3.up * (Clearance - 2f * Thickness);
            _plate.MarkTeleported();
            _kit.Frame(_world);
            float maxDrift = 0f;
            for (int cycle = 0; cycle < 100; cycle++)
            {
                if (reRegister)
                    _plate.DisableCollider();
                _plate.transform.position = Vector3.up * (Clearance + (cycle % 2 == 0 ? 2 : -2) * Thickness);
                if (reRegister)
                    _plate.EnableCollider();
                else
                    _plate.MarkTeleported();
                _world.Step(Dt);
                Vector4[] points = Positions();
                Assert.IsNotNull(points);
                for (int i = 0; i < _pool.Length; i++)
                    for (int m = 0; m < Members; m++)
                    {
                        float drift = Vector3.Distance(Center(i) + Corner(m), points[_pool[i].Particles.start + m]);
                        if (!(drift < 0.0001f))
                            Assert.Fail($"cycle={cycle} fragment={i} member={m} drift={drift}m");
                        maxDrift = Mathf.Max(maxDrift, drift);
                    }
            }
            Debug.Log($"Fragments reuse=100 reRegister={reRegister} maxDrift={maxDrift:G6}m");
        }

        [Test]
        public void RecycleFragmentSlots()
        {
            Build(32, true);
            var request = FragmentRequest();
            for (int cycle = 0; cycle < 100; cycle++)
            {
                int i = cycle % _pool.Length;
                ParticleEntity old = _pool[i];
                var pose = new Pose(Center(i), Quaternion.identity);
                old.Teleport(pose, Vector3.up);
                _kit.Frame(_world);
                Assert.Greater(ParticleBodyTestKit.Read(_world, old).Velocities[0].y, 0.9f);
                old.Release();
                Assert.AreEqual(31 * Members, _world.UsedParticles);
                Assert.AreEqual(31, _world.UsedRigidGroups);
                request.pose = pose;
                Assert.IsTrue(_world.TryAllocate(request, out _pool[i], out string error), error);
                _kit.Frame(_world);
                Assert.IsFalse(old.IsValid);
                Assert.AreEqual(32 * Members, _world.UsedParticles);
                Assert.AreEqual(32 * Members, _world.ActiveParticleCount);
                Assert.AreEqual(32, _world.UsedRigidGroups);
                Assert.AreEqual(0, _world.UsedConstraints);
                ParticleReadback data = ParticleBodyTestKit.Read(_world, _pool[i]);
                for (int m = 0; m < Members; m++)
                {
                    ParticleBodyTestKit.AreClose(Center(i) + Corner(m), data.Positions[m], 1e-4f, "position");
                    ParticleBodyTestKit.AreClose(Vector3.zero, data.Velocities[m], 1e-4f, "velocity");
                }
            }
        }

        /// <summary>Measures CPU submission and elapsed time through one synchronous batch readback separately.</summary>
        [TestCase(32)]
        [TestCase(128)]
        [TestCase(512)]
        public void MovingPlateCost(int count) => Measure(count, true, null);

        [Test]
        public void PairedCost([Values(32, 128, 512)] int count, [Values] bool interpolate, [Values] bool solid) =>
            Measure(count, interpolate, solid);

        static readonly int[] Modes = { 0, 1, 2, 3 };

        /// <summary>Collect delayed GPU timestamps only when the graphics backend reports a real sample.</summary>
        [UnityTest]
        public System.Collections.IEnumerator GpuStepTiming([ValueSource(nameof(Modes))] int mode)
        {
            Build(512, (mode & 1) != 0, (mode & 2) != 0);
            CustomSampler sample = CustomSampler.Create("Motion.ContactStep" + mode, true);
            Recorder recorder = sample.GetRecorder();
            bool enabled = recorder.enabled;
            bool gpuArea = Profiler.GetAreaEnabled(ProfilerArea.GPU);
            bool profile = Profiler.enabled;
            bool collect = Application.isBatchMode && SystemInfo.supportsGpuRecorder;
            var times = new System.Collections.Generic.List<double>();
            try
            {
                if (collect)
                {
                    Profiler.SetAreaEnabled(ProfilerArea.GPU, true);
                    Profiler.enabled = true;
                }
                recorder.enabled = true;
                for (int frame = 0; frame < 48; frame++)
                {
                    _plate.transform.position += Vector3.up * 0.01f;
                    sample.Begin();
                    try
                    {
                        _world.Step(Dt);
                    }
                    finally
                    {
                        sample.End();
                    }
                    UnityEditor.EditorApplication.QueuePlayerLoopUpdate();
                    yield return null;
                    if (frame >= 8 && recorder.gpuSampleBlockCount == 1 && recorder.gpuElapsedNanoseconds > 0)
                        times.Add(recorder.gpuElapsedNanoseconds / 1e6);
                }
            }
            finally
            {
                recorder.enabled = enabled;
                if (collect)
                {
                    Profiler.enabled = profile;
                    Profiler.SetAreaEnabled(ProfilerArea.GPU, gpuArea);
                }
            }
            times.Sort();
            string p95 = times.Count > 0 ? times[Mathf.CeilToInt(times.Count * 0.95f) - 1].ToString("F4") : "unavailable";
            Debug.Log($"Contact GPU mode={mode} supported={SystemInfo.supportsGpuRecorder} samples={times.Count} p95ms={p95}");
            Assert.IsNotNull(Positions());
        }

        void Measure(int count, bool interpolate, bool? solid)
        {
            Build(count, interpolate, solid);
            const int Samples = 40;
            var submit = new double[Samples];
            var synced = new double[Samples];
            long bytes = 0;
            const double Milliseconds = 1000.0;
            for (int frame = -4; frame < Samples; frame++)
            {
                _plate.transform.position += Vector3.up * 0.01f;
                long before = GC.GetAllocatedBytesForCurrentThread();
                long start = Stopwatch.GetTimestamp();
                _world.Step(Dt);
                long submitted = Stopwatch.GetTimestamp();
                long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
                Vector4[] points = Positions();
                long end = Stopwatch.GetTimestamp();
                Assert.IsNotNull(points);
                if (frame < 0)
                    continue;
                submit[frame] = (submitted - start) * Milliseconds / Stopwatch.Frequency;
                synced[frame] = (end - start) * Milliseconds / Stopwatch.Frequency;
                bytes += allocated;
                for (int i = 0; i < points.Length; i++)
                {
                    float y = Clearance + (i < count * Members || solid == true ? _plate.transform.position.y : 0f);
                    if (!(Mathf.Abs(points[i].y - y) < 0.001f))
                        Assert.Fail($"frame={frame} slot={i} expected={y} actual={points[i]}");
                }
            }
            Array.Sort(submit);
            Array.Sort(synced);
            const int P95 = Samples * 95 / 100 - 1;
            Debug.Log($"Fragments count={count} links={(solid.HasValue ? count : 0)} B={interpolate} C={solid == true} " +
                $"substeps={Substeps} samples={Samples} " +
                $"stepSubmitP95={submit[P95]:F4}ms stepWithReadbackP95={synced[P95]:F4}ms " +
                $"stepThreadAllocated={bytes / (double)Samples:F1}B/step");
        }
    }
}
