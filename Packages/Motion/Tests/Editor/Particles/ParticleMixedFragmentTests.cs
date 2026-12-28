// Measures sampled fragment contacts, repeated borrowing and solver cost independently of rendering.
using System;
using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Profiling;
using UnityEngine.Rendering;
using UnityEngine.TestTools;
using Stopwatch = System.Diagnostics.Stopwatch;

namespace Yu5h1Lib.Tests
{
    /// <summary>Exercises rigid samples only. None of these templates declares a solid link.</summary>
    public sealed partial class ParticleMixedFragmentTests
    {
        const float Dt = ParticleBodyTestKit.Dt;
        const int Substeps = 8;
        const float Thickness = 0.08f;
        const float Unit = 1f / 64f;
        const int Seed = 513;
        const int Cycles = 100;
        const int Samples = 40;
        const int Variants = 5;
        const string Prefix = "MixedFragments";
        static readonly string[] Shapes = { "Block", "Strip", "Flake", "Irregular" };
        static readonly int[] Counts = { 32, 128, 512 };

        /// <summary>Offsets are relative to the bottom sample plane. Extra points bisect each half-row.</summary>
        sealed class Template
        {
            public readonly ParticleEntityRequest request = new ParticleEntityRequest { groupMode = ParticleGroupMode.NewGroup };
            public readonly float radius;
            public readonly float mass;
            public readonly string label;

            public Template(int shape, int variant)
            {
                float scale = variant == 1 ? 1.5f : 1f;
                mass = (shape == 0 ? 4f : shape == 2 ? 0.5f : 1f) * (variant == 2 ? 4f : 1f);
                radius = variant == 4 ? Unit / 2f : Unit;
                int width = shape == 1 ? 6 : 2;
                int depth = shape == 1 ? 1 : 2;
                var points = new List<Vector3>();
                void Row(Vector3 a, Vector3 b)
                {
                    points.Add(a);
                    points.Add(b);
                    if (variant == 3)
                    {
                        points.Add((3f * a + b) * 0.25f);
                        points.Add((a + 3f * b) * 0.25f);
                    }
                }
                for (int z = -depth; z <= depth; z += 2 * depth)
                {
                    Row(new Vector3(-width, 0, z), new Vector3(width, 0, z));
                    if (shape == 0)
                        Row(new Vector3(-width, 4, z), new Vector3(width, 4, z));
                    if (shape == 3)
                        Row(new Vector3(-1, z < 0 ? 2 : 4, z), new Vector3(2, z < 0 ? 5 : 3, z / 2));
                }
                int[] members = new int[points.Count];
                for (int i = 0; i < members.Length; i++)
                {
                    members[i] = i;
                    request.particles.Add(new ParticleSpawn
                    {
                        position = points[i] * (Unit * scale),
                        invMass = points.Count / mass,
                        radius = radius
                    });
                }
                request.rigidGroups.Add(members);
                label = $"shape={Shapes[shape]} scale={scale} mass={mass} members={points.Count} r={radius}";
            }

            public ParticleEntity Spawn(ParticleWorld world, Vector3 position)
            {
                request.pose = new Pose(position, Quaternion.identity);
                Assert.IsTrue(world.TryAllocate(request, out ParticleEntity entity, out string error), error);
                return entity;
            }
        }

        static Template[] Templates()
        {
            var all = new Template[Shapes.Length * Variants];
            for (int i = 0; i < all.Length; i++)
                all[i] = new Template(i / Variants, i % Variants);
            return all;
        }

        [SetUp]
        public void RequireReadback()
        {
            if (!SystemInfo.supportsComputeShaders || !SystemInfo.supportsAsyncGPUReadback)
                Assert.Ignore("The mixed fragment checks need compute shaders and async readback.");
        }

        static ParticleWorld World(ParticleBodyTestKit kit, int particles)
        {
            ParticleWorld world = kit.World(Substeps, particles);
            world.Settings.frictionStatic = world.Settings.frictionKinetic = 0f;
            world.Settings.interpolateColliders = true;
            return world;
        }

        static ParticleBoxCollider Plate(ParticleBodyTestKit kit, ParticleWorld world, float length)
        {
            var plate = kit.scope.Collider<ParticleBoxCollider>("Plate", world);
            plate.transform.localScale = new Vector3(4f, Thickness, length);
            plate.EnableCollider();
            return plate;
        }

        static Vector4[] Positions(ParticleWorld world)
        {
            Vector4[] points = null;
            world.RequestPositions(new RangeInt(0, world.UsedParticles), (data, step) => points = data);
            AsyncGPUReadback.WaitAllRequests();
            return points;
        }

        static ParticleReadback[] Read(ParticleWorld world, ParticleEntity[] entities)
        {
            var results = new ParticleReadback[entities.Length];
            for (int i = 0; i < entities.Length; i++)
            {
                int slot = i;
                world.RequestReadback(entities[i], data => results[slot] = data);
            }
            AsyncGPUReadback.WaitAllRequests();
            for (int i = 0; i < results.Length; i++)
            {
                ParticleReadback data = results[i];
                if (data == null || !data.Succeeded || data.Step != world.StepCount ||
                    data.Positions.Length != entities[i].Particles.length || data.Velocities.Length != data.Positions.Length ||
                    data.RigidRotations.Length != 1 || data.BrokenConstraints.Length != 0)
                    Assert.Fail($"Invalid readback at slot {i} step={world.StepCount} error={data?.Error}");
                Quaternion rotation = data.RigidRotations[0];
                if (!(Mathf.Abs(Quaternion.Dot(rotation, rotation) - 1f) < 1e-4f))
                    Assert.Fail($"Invalid unit rotation at slot {i} step={world.StepCount} rotation={rotation}");
                for (int m = 0; m < data.Positions.Length; m++)
                    if (!ParticleSolverSettings.IsFinite(data.Positions[m]) || !ParticleSolverSettings.IsFinite(data.Velocities[m]))
                        Assert.Fail($"Non-finite state at slot {i} member={m} step={world.StepCount}");
            }
            return results;
        }

        sealed class Contact
        {
            int count, flipped, crossed, outside, frontGroups;
            float penetration, gap, speed, strain, frontGap, backDepth;

            /// <summary>Uses sphere to oriented box distance. Crossing the face plane outside the finite plate is separate.</summary>
            public void Add(Template template, ParticleReadback state, Transform plate)
            {
                Vector3 half = plate.localScale * 0.5f;
                Quaternion inverse = Quaternion.Inverse(plate.rotation);
                bool wrongSide = false;
                float nearest = float.PositiveInfinity;
                float nearestFront = float.PositiveInfinity;
                var rest = template.request.particles;
                for (int i = 0; i < state.Positions.Length; i++)
                {
                    Vector3 p = inverse * (state.Positions[i] - plate.position);
                    Vector3 d = new Vector3(Mathf.Abs(p.x), Mathf.Abs(p.y), Mathf.Abs(p.z)) - half;
                    if (d.x <= 0f && d.z <= 0f)
                    {
                        if (p.y < 0f)
                        {
                            wrongSide = true;
                            crossed++;
                            backDepth = Mathf.Max(backDepth, -p.y);
                        }
                        else
                            nearestFront = Mathf.Min(nearestFront, p.y - half.y - template.radius);
                    }
                    else if (p.y < 0f)
                        outside++;
                    float distance = Vector3.Max(d, Vector3.zero).magnitude + Mathf.Min(0f, Mathf.Max(d.x, Mathf.Max(d.y, d.z)));
                    nearest = Mathf.Min(nearest, distance - template.radius);
                    speed = Mathf.Max(speed, state.Velocities[i].magnitude);
                    for (int j = 0; j < i; j++)
                    {
                        float length = Vector3.Distance(rest[i].position, rest[j].position);
                        float actual = Vector3.Distance(state.Positions[i], state.Positions[j]);
                        strain = Mathf.Max(strain, Mathf.Abs(actual / length - 1f));
                    }
                }
                if (wrongSide)
                    flipped++;
                else if (!float.IsPositiveInfinity(nearestFront))
                {
                    frontGroups++;
                    frontGap = Mathf.Max(frontGap, nearestFront);
                }
                count++;
                penetration = Mathf.Max(penetration, -nearest);
                gap = Mathf.Max(gap, nearest);
            }

            public override string ToString() =>
                $"flipped={flipped}/{count} crossedCenters={crossed} outsideBehind={outside} " +
                $"backDepthM={backDepth:G6} penetrationM={penetration:G6} gapM={gap:G6} frontGroups={frontGroups} " +
                $"frontGapM={(frontGroups > 0 ? frontGap.ToString("G6") : "unavailable")} speedMps={speed:G6} strain={strain:G6}";
        }

        /// <summary>Each input starts from the same resting face. Crossing and gap are measurements, not pass criteria.</summary>
        [TestCase(0)]
        [TestCase(1)]
        [TestCase(2)]
        [TestCase(3)]
        [TestCase(-1)]
        public void PlateSweep(int shape)
        {
            var all = Templates();
            if (shape < 0)
            {
                Sweep(new[] { all[0], all[Variants], all[2 * Variants], all[3 * Variants] });
                return;
            }
            for (int variant = 0; variant < Variants; variant++)
                Sweep(new[] { all[shape * Variants + variant] });
        }

        static void Sweep(Template[] templates)
        {
            const int Count = 32;
            using var kit = new ParticleBodyTestKit();
            var world = World(kit, Count * 16);
            var plate = Plate(kit, world, 9f);
            var pool = new ParticleEntity[Count];
            var offsets = new Vector3[Count];
            var random = new System.Random(Seed);
            for (int i = 0; i < pool.Length; i++)
            {
                Template template = templates[i % templates.Length];
                offsets[i] = new Vector3(random.Next(-3, 4) * Unit, Thickness * 0.5f + template.radius, (i - 15.5f) * 0.25f);
                pool[i] = template.Spawn(world, offsets[i]);
            }
            int slots = 0;
            foreach (Template template in templates)
                slots += template.request.particles.Count * (Count / templates.Length);
            Capacity(world, slots, Count, slots);
            foreach (bool interpolate in new[] { false, true })
            {
                world.Settings.interpolateColliders = interpolate;
                Measure(0.5f, 0f, 0.75f);
                Measure(1f, 0f, 0.75f);
                Measure(2f, 0f, 0.75f);
                Measure(0f, 12f, 0.25f);
                Measure(0f, 12f, 0.75f);
                Measure(0f, 12f, 1.5f);
                Measure(1f, 12f, 0.75f);
                Measure(1f, 12f, 1.953125f);
            }

            void Measure(float travel, float degrees, float arm)
            {
                plate.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
                plate.MarkTeleported();
                for (int i = 0; i < pool.Length; i++)
                    pool[i].Reset(new Pose(offsets[i] + Vector3.right * arm, Quaternion.identity));
                world.Step(Dt);
                Vector4[] rest = Positions(world);
                Assert.IsNotNull(rest);
                for (int i = 0; i < pool.Length; i++)
                {
                    float mass = 0f;
                    RangeInt range = pool[i].Particles;
                    for (int m = 0; m < range.length; m++)
                    {
                        Vector4 p = rest[range.start + m];
                        Vector3 expected = offsets[i] + Vector3.right * arm + templates[i % templates.Length].request.particles[m].position;
                        if (!(Vector3.Distance(expected, p) < 1e-4f))
                            Assert.Fail($"Invalid starting position fragment={i} member={m} position={p}");
                        mass += 1f / p.w;
                    }
                    Assert.AreEqual(templates[i % templates.Length].mass, mass, 1e-5f);
                }
                plate.transform.SetPositionAndRotation(Vector3.up * (Thickness * travel),
                    Quaternion.AngleAxis(degrees, Vector3.forward));
                world.Step(Dt);
                ParticleReadback[] data = Read(world, pool);
                for (int t = 0; t < templates.Length; t++)
                {
                    var contact = new Contact();
                    for (int i = t; i < pool.Length; i += templates.Length)
                        contact.Add(templates[t], data[i], plate.transform);
                    Debug.Log($"{Prefix} plate mixed={templates.Length > 1} {templates[t].label} seed={Seed} " +
                        $"dt={Dt} substeps={Substeps} thicknessM={Thickness} jitterM={3 * Unit} " +
                        $"B={world.Settings.interpolateColliders} segments=0 travel={travel} rotation={degrees} armM={arm} {contact}");
                }
            }
        }

        /// <summary>Compare a falling block with a noncolliding lane and check that the receiving flake actually moves.</summary>
        [Test]
        public void BlockStrikesFlake()
        {
            using var kit = new ParticleBodyTestKit();
            var world = World(kit, 256);
            var entities = new ParticleEntity[2 * (Variants + 1)];
            var flake = new Template(2, 0);
            var blocks = new Template[Variants + 1];
            int masked = world.AllocateGroup();
            for (int i = 0; i < blocks.Length; i++)
            {
                var block = blocks[i] = new Template(0, i % Variants);
                bool control = i == Variants;
                block.request.sharedGroup = flake.request.sharedGroup = control ? masked : 0;
                Vector3 center = Vector3.forward * ((i - 2) * 0.25f);
                entities[2 * i] = flake.Spawn(world, center);
                Vector3 from = center + Vector3.up * (block.radius + flake.radius + Unit);
                entities[2 * i + 1] = block.Spawn(world, from);
            }
            kit.Frame(world);
            for (int i = 1; i < entities.Length; i += 2)
                entities[i].Teleport(entities[i].Pose, Vector3.down);
            var drop = new float[blocks.Length];
            var depth = new float[blocks.Length];
            var speed = new float[blocks.Length];
            for (int step = 0; step < 3; step++)
            {
                world.Step(Dt);
                var data = Read(world, entities);
                for (int i = 0; i < blocks.Length; i++)
                {
                    ParticleReadback target = data[2 * i];
                    ParticleReadback striker = data[2 * i + 1];
                    float y = 0f;
                    for (int m = 0; m < target.Positions.Length; m++)
                    {
                        y += target.Positions[m].y;
                        speed[i] = Mathf.Max(speed[i], target.Velocities[m].magnitude);
                        foreach (Vector3 point in striker.Positions)
                            depth[i] = Mathf.Max(depth[i], blocks[i].radius + flake.radius - Vector3.Distance(target.Positions[m], point));
                    }
                    drop[i] = -y / target.Positions.Length;
                }
            }
            for (int i = 0; i < blocks.Length; i++)
                Debug.Log($"{Prefix} impact {blocks[i].label} flakeMass={flake.mass} control={i == Variants} " +
                    $"targetDropM={drop[i]:G6} targetSpeedMps={speed[i]:G6} overlapM={depth[i]:G6}");
            for (int i = 0; i < Variants; i++)
            {
                Assert.Greater(drop[i], 0f, blocks[i].label);
                Assert.Greater(speed[i], 0f, blocks[i].label);
            }
            Assert.AreEqual(0f, speed[Variants], 1e-4f, "The masked lane must not transfer momentum.");
        }

        static void Capacity(ParticleWorld world, int slots, int groups, int active)
        {
            Assert.AreEqual(slots, world.UsedParticles);
            Assert.AreEqual(active, world.ActiveParticleCount);
            Assert.AreEqual(groups, world.UsedRigidGroups);
            Assert.AreEqual(0, world.UsedConstraints);
        }

        static Vector3 Lane(int i, float height) => new Vector3(0f, height, (i - 10) * 0.25f);

        static void CheckRest(ParticleWorld world, ParticleEntity[] entities, Template[] expectedTemplates,
            float height, ref float drift, ref float speed)
        {
            ParticleReadback[] result = Read(world, entities);
            for (int i = 0; i < entities.Length; i++)
            {
                var rest = expectedTemplates[i].request.particles;
                Vector3 center = Lane(i, height);
                if (result[i].Positions.Length != rest.Count ||
                    !(Quaternion.Angle(Quaternion.identity, result[i].RigidRotations[0]) < 0.1f))
                    Assert.Fail($"Wrong layout or rotation at step={world.StepCount} slot={i} {expectedTemplates[i].label}");
                for (int m = 0; m < rest.Count; m++)
                {
                    ParticleSpawn spawn = entities[i].RestParticles[m];
                    if (spawn.radius != rest[m].radius || spawn.invMass != rest[m].invMass)
                        Assert.Fail($"Wrong radius or mass at step={world.StepCount} slot={i} member={m}");
                    Vector3 expected = center + rest[m].position;
                    float distance = Vector3.Distance(result[i].Positions[m], expected);
                    float velocity = result[i].Velocities[m].magnitude;
                    drift = Mathf.Max(drift, distance);
                    speed = Mathf.Max(speed, velocity);
                    if (distance > 1e-4f || velocity > 1e-4f)
                        Assert.Fail($"step={world.StepCount} slot={i} member={m} drift={distance} velocity={velocity}");
                }
            }
        }

        /// <summary>All twenty configurations are stationary controls between the two plate locations.</summary>
        [TestCase(false)]
        [TestCase(true)]
        public void ResetPlate(bool reRegister)
        {
            using var kit = new ParticleBodyTestKit();
            var templates = Templates();
            var world = World(kit, 512);
            var plate = Plate(kit, world, 6f);
            plate.transform.position = Vector3.down * 0.25f;
            var controls = new ParticleEntity[templates.Length];
            for (int i = 0; i < controls.Length; i++)
                controls[i] = templates[i].Spawn(world, Lane(i, 0f));
            int slots = world.UsedParticles;
            kit.Frame(world);
            float drift = 0f, speed = 0f;
            for (int cycle = 0; cycle < Cycles; cycle++)
            {
                if (reRegister)
                    plate.DisableCollider();
                plate.transform.position = Vector3.up * (cycle % 2 == 0 ? 0.25f : -0.25f);
                if (reRegister)
                    plate.EnableCollider();
                else
                    plate.MarkTeleported();
                world.Step(Dt);
                Capacity(world, slots, controls.Length, slots);
                CheckRest(world, controls, templates, 0f, ref drift, ref speed);
            }
            Debug.Log($"{Prefix} resetPlate reRegister={reRegister} templates={templates.Length} cycles={Cycles} " +
                $"driftM={drift:G6} speedMps={speed:G6} slots={slots}");
        }

        /// <summary>Reuse all configurations per cycle. Rotate the allocation order to put different templates into old slots.</summary>
        [TestCase(false)]
        [TestCase(true)]
        public void BorrowAgain(bool park)
        {
            using var kit = new ParticleBodyTestKit();
            var templates = Templates();
            var world = World(kit, 512);
            var controls = new ParticleEntity[templates.Length];
            var pool = new ParticleEntity[templates.Length];
            var assigned = (Template[])templates.Clone();
            for (int i = 0; i < controls.Length; i++)
                controls[i] = templates[i].Spawn(world, Lane(i, 0f));
            int slots = world.UsedParticles;
            for (int i = 0; i < pool.Length; i++)
                pool[i] = assigned[i].Spawn(world, Lane(i, -0.25f));
            kit.Frame(world);
            float drift = 0f, speed = 0f;
            Quaternion kick = Quaternion.AngleAxis(20f, Vector3.up);
            for (int cycle = 0; cycle < Cycles; cycle++)
            {
                foreach (ParticleEntity entity in pool)
                    entity.Teleport(new Pose(entity.Pose.position, kick), Vector3.up);
                world.Step(Dt);
                var moving = Read(world, pool);
                for (int i = 0; i < moving.Length; i++)
                    if (moving[i].Velocities[0].y <= 0.9f || Quaternion.Angle(kick, moving[i].RigidRotations[0]) >= 0.1f)
                        Assert.Fail($"Expected a rotated moving fragment before return at cycle={cycle} slot={i}");
                foreach (ParticleEntity entity in pool)
                    if (park)
                        entity.SetParked(true);
                    else
                        entity.Release();
                int reserved = park ? 2 : 1;
                Capacity(world, slots * reserved, pool.Length * reserved, slots);
                kit.Frame(world);
                CheckRest(world, controls, templates, 0f, ref drift, ref speed);
                float height = cycle % 2 == 0 ? 0.25f : -0.25f;
                for (int i = 0; i < pool.Length; i++)
                {
                    ParticleEntity old = pool[i];
                    Vector3 center = Lane(i, height);
                    if (park)
                    {
                        Assert.IsTrue(old.IsParked);
                        old.Reset(new Pose(center, Quaternion.identity));
                        old.SetParked(false);
                    }
                    else
                    {
                        assigned[i] = templates[(i + cycle + 1) % pool.Length];
                        pool[i] = assigned[i].Spawn(world, center);
                        Assert.IsFalse(old.IsValid);
                        old.Release();
                    }
                }
                world.Step(Dt);
                Capacity(world, 2 * slots, 2 * pool.Length, 2 * slots);
                CheckRest(world, pool, assigned, height, ref drift, ref speed);
                CheckRest(world, controls, templates, 0f, ref drift, ref speed);
            }
            foreach (ParticleEntity entity in pool)
                entity.Release();
            foreach (ParticleEntity entity in controls)
                entity.Release();
            kit.Frame(world);
            Capacity(world, 0, 0, 0);
            Debug.Log($"{Prefix} borrow park={park} templates={templates.Length} cycles={Cycles} controls={controls.Length} " +
                $"driftM={drift:G6} speedMps={speed:G6} reservedDuringReturn={(park ? slots : 0)} finalSlots={world.UsedParticles}");
        }

        static ParticleWorld CostWorld(ParticleBodyTestKit kit, int count, out ParticleBoxCollider plate)
        {
            var templates = new Template[Shapes.Length];
            int slots = 0;
            for (int i = 0; i < templates.Length; i++)
            {
                templates[i] = new Template(i, 0);
                slots += templates[i].request.particles.Count * (count / templates.Length);
            }
            var world = World(kit, slots);
            plate = Plate(kit, world, 2f + count / 32f);
            for (int i = 0; i < count; i++)
            {
                Template template = templates[i % templates.Length];
                var center = new Vector3((i % 8 - 3.5f) * 0.375f, Thickness * 0.5f + template.radius,
                    (i / 8 - (count / 8 - 1) * 0.5f) * 0.25f);
                template.Spawn(world, center);
            }
            kit.Frame(world);
            Capacity(world, slots, count, slots);
            return world;
        }

        /// <summary>Time Step and Step through a full position readback. Profiling and validation are outside this interval.</summary>
        [Test]
        public void Cost([ValueSource(nameof(Counts))] int count)
        {
            using var kit = new ParticleBodyTestKit();
            var world = CostWorld(kit, count, out ParticleBoxCollider plate);
            var submit = new double[Samples];
            var synced = new double[Samples];
            long bytes = 0;
            for (int frame = -4; frame < Samples; frame++)
            {
                plate.transform.position += Vector3.up * 0.01f;
                long before = GC.GetAllocatedBytesForCurrentThread();
                long start = Stopwatch.GetTimestamp();
                world.Step(Dt);
                long sent = Stopwatch.GetTimestamp();
                long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
                Vector4[] points = Positions(world);
                long end = Stopwatch.GetTimestamp();
                Assert.IsNotNull(points);
                Assert.AreEqual(world.UsedParticles, points.Length);
                foreach (Vector4 p in points)
                    if (!ParticleSolverSettings.IsFinite(p))
                        Assert.Fail($"Non-finite state while measuring frame {frame}");
                if (frame < 0)
                    continue;
                submit[frame] = (sent - start) * 1000.0 / Stopwatch.Frequency;
                synced[frame] = (end - start) * 1000.0 / Stopwatch.Frequency;
                bytes += allocated;
            }
            Array.Sort(submit);
            Array.Sort(synced);
            const int P95 = Samples * 95 / 100 - 1;
            Debug.Log($"{Prefix} cost count={count} particles={world.UsedParticles} segments=0 B=true dt={Dt} " +
                $"substeps={Substeps} draw=false warmup=4 samples={Samples} submitP95ms={submit[P95]:F4} " +
                $"withReadbackP95ms={synced[P95]:F4} stepBytes={bytes / (double)Samples:F1} playerFrameP95ms=unavailable " +
                $"unity={Application.unityVersion} api={SystemInfo.graphicsDeviceType} gpu={SystemInfo.graphicsDeviceName} cpu={SystemInfo.processorType}");
        }

        static string Percentile95(List<double> times)
        {
            times.Sort();
            return times.Count > 0 ? times[Mathf.CeilToInt(times.Count * 0.95f) - 1].ToString("F4") : "unavailable";
        }

        /// <summary>Time Editor test yields, separating those that advanced exactly one frame. No Player scene is drawn.</summary>
        [UnityTest]
        public IEnumerator GpuCost([ValueSource(nameof(Counts))] int count)
        {
            using var kit = new ParticleBodyTestKit();
            var world = CostWorld(kit, count, out ParticleBoxCollider plate);
            var marker = CustomSampler.Create("Motion.MixedFragmentStep" + count, true);
            Recorder recorder = marker.GetRecorder();
            bool enabled = recorder.enabled;
            bool gpuArea = Profiler.GetAreaEnabled(ProfilerArea.GPU);
            bool profile = Profiler.enabled;
            bool collect = Application.isBatchMode && SystemInfo.supportsGpuRecorder;
            var times = new List<double>(Samples);
            var loops = new List<double>(Samples);
            var frames = new List<double>(Samples);
            try
            {
                if (collect)
                {
                    Profiler.SetAreaEnabled(ProfilerArea.GPU, true);
                    Profiler.enabled = true;
                }
                recorder.enabled = true;
                int previousFrame = Time.frameCount;
                long previousTime = Stopwatch.GetTimestamp();
                for (int frame = -8; frame < Samples; frame++)
                {
                    plate.transform.position += Vector3.up * 0.01f;
                    marker.Begin();
                    try
                    {
                        world.Step(Dt);
                    }
                    finally
                    {
                        marker.End();
                    }
                    UnityEditor.EditorApplication.QueuePlayerLoopUpdate();
                    yield return null;
                    long now = Stopwatch.GetTimestamp();
                    int currentFrame = Time.frameCount;
                    if (frame >= 0)
                    {
                        double elapsed = (now - previousTime) * 1000.0 / Stopwatch.Frequency;
                        loops.Add(elapsed);
                        if (currentFrame == previousFrame + 1)
                            frames.Add(elapsed);
                        if (recorder.gpuSampleBlockCount == 1 && recorder.gpuElapsedNanoseconds > 0)
                            times.Add(recorder.gpuElapsedNanoseconds / 1e6);
                    }
                    previousTime = now;
                    previousFrame = currentFrame;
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
            Debug.Log($"{Prefix} gpu count={count} supported={SystemInfo.supportsGpuRecorder} samples={times.Count} " +
                $"gpuP95ms={Percentile95(times)} editorLoops={loops.Count} editorLoopP95ms={Percentile95(loops)} " +
                $"editorFrames={frames.Count} editorFrameP95ms={Percentile95(frames)} draw=false");
            Assert.IsNotNull(Positions(world));
        }
    }
}
