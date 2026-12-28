using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.TestTools;

namespace Yu5h1Lib.Tests
{
    /// <summary>
    ///   Platform checks PEXT-CHECK-01 to 08 of ParticleExtensions 1.1.0 on the GPU backend.
    /// </summary>
    public sealed class ParticleExtensionTests
    {
        const float Dt = 0.02f;
        const string PlatePath = "Packages/com.yu5h1.motion/Tests/Editor/Particles/ParticleExtensionTestPlate.compute";
        const string RigidPath = "Packages/com.yu5h1.motion/Tests/Editor/Particles/ParticleExtensionTestRigid.compute";

        sealed class RecordingExtension : IParticleExtension
        {
            readonly string _name;
            readonly List<string> _log;

            public RecordingExtension(string name, ParticleExtensionStage stage, List<string> log,
                ParticleExtensionWrites writes = ParticleExtensionWrites.Positions)
            {
                _name = name;
                _log = log;
                Stage = stage;
                Writes = writes;
            }

            public ParticleExtensionStage Stage { get; }
            public ParticleExtensionWrites Writes { get; }
            public Action<ParticleExtensionContext> onExecute;

            public void Prepare(ParticleExtensionContext context) => _log.Add($"prepare {_name}");

            public void Execute(ParticleExtensionContext context)
            {
                _log.Add(Stage == ParticleExtensionStage.Substep ? $"{_name} {context.SubstepIndex}" : _name);
                onExecute?.Invoke(context);
            }
        }

        sealed class PlateExtension : IParticleExtension
        {
            readonly ComputeShader _shader;
            readonly int _kernel;
            public int prepared;

            public PlateExtension(ComputeShader shader)
            {
                _shader = shader;
                _kernel = shader.FindKernel("PushOutOfPlate");
            }

            public ParticleExtensionStage Stage => ParticleExtensionStage.Substep;
            public ParticleExtensionWrites Writes => ParticleExtensionWrites.Positions;

            public void Prepare(ParticleExtensionContext context)
            {
                prepared++;
                _shader.SetFloat("_PlateY", 0f);
                _shader.SetFloat("_PlateHalfThickness", 0.01f);
            }

            public void Execute(ParticleExtensionContext context)
            {
                context.Bind(_shader, _kernel);
                ParticleExtensionContext.Dispatch(_shader, _kernel, context.World.ActiveParticleCount);
            }
        }

        readonly List<GameObject> _cleanup = new List<GameObject>();
        ParticleTestScope _scope;

        [SetUp]
        public void SetUp()
        {
            if (!SystemInfo.supportsComputeShaders)
                Assert.Ignore("Compute shaders are not supported on this device.");
            _scope = new ParticleTestScope();
        }

        [TearDown]
        public void TearDown()
        {
            foreach (GameObject go in _cleanup)
            {
                if (go == null)
                    continue;
                foreach (ParticleHoldBehaviour hold in go.GetComponents<ParticleHoldBehaviour>())
                    hold.DestroyHold();
                UnityEngine.Object.DestroyImmediate(go);
            }
            _cleanup.Clear();
            _scope?.Dispose();
        }

        ParticleWorld World(int substeps = 3, Vector3? gravity = null)
        {
            ParticleWorld world = _scope.World("World");
            world.Settings.substeps = substeps;
            world.Settings.gravity = gravity ?? Vector3.zero;
            world.Settings.damping = 0f;
            world.Settings.groundY = -1000f;
            return world;
        }

        static ParticleReadback Read(ParticleWorld world, ParticleEntity entity)
        {
            ParticleReadback readback = null;
            world.RequestReadback(entity, result => readback = result);
            AsyncGPUReadback.WaitAllRequests();
            Assert.IsNotNull(readback, "The readback did not complete.");
            Assert.IsTrue(readback.Succeeded, readback.Error);
            return readback;
        }

        static void AreClose(Vector3 expected, Vector3 actual, float tolerance, string what) =>
            Assert.That(Vector3.Distance(expected, actual), Is.LessThanOrEqualTo(tolerance),
                $"{what}: expected {expected:F5}, got {actual:F5}");

        PhysicsParticle Net(ParticleWorld world, int columns, int rows, float spacing, Vector3 position)
        {
            var cloth = _scope.Asset<ClothInteraction>();
            cloth.ParticleRadius = 0.02f;
            PhysicsParticle driver = _scope.Driver("Net", _scope.Grid(columns, rows, spacing), cloth, 1);
            driver.World = world;
            driver.transform.position = position;
            driver.EnableDriver();
            return driver;
        }

        T Hold<T>(string name) where T : ParticleHoldBehaviour
        {
            var go = new GameObject(name);
            var hold = go.AddComponent<T>();
            hold.enabled = false;
            _cleanup.Add(go);
            return hold;
        }


        [Test]
        public void Check01_CallOrder_PrepareSubstepsThenPostStep_AndLateRegistrationWaits()
        {
            ParticleWorld world = World();
            Assert.IsTrue(world.TryAllocate(ParticleTestScope.Request(2), out _, out string error), error);
            var log = new List<string>();
            var substep = new RecordingExtension("S", ParticleExtensionStage.Substep, log);
            var postA = new RecordingExtension("A", ParticleExtensionStage.PostStep, log, ParticleExtensionWrites.Velocities);
            var postB = new RecordingExtension("B", ParticleExtensionStage.PostStep, log, ParticleExtensionWrites.Velocities);
            var late = new RecordingExtension("L", ParticleExtensionStage.PostStep, log);
            Assert.IsTrue(world.RegisterExtension(substep, out error), error);
            Assert.IsTrue(world.RegisterExtension(postA, out error), error);
            Assert.IsTrue(world.RegisterExtension(postB, out error), error);
            substep.onExecute = context =>
            {
                if (context.SubstepIndex == 1)
                    world.RegisterExtension(late, out _);
            };

            world.Step(Dt);
            CollectionAssert.AreEqual(
                new[] { "prepare S", "prepare A", "prepare B", "S 0", "S 1", "S 2", "A", "B" }, log);

            substep.onExecute = null;
            log.Clear();
            world.Step(Dt);
            CollectionAssert.AreEqual(
                new[] { "prepare S", "prepare A", "prepare B", "prepare L", "S 0", "S 1", "S 2", "A", "B", "L" }, log);
        }

        [Test]
        public void Check02_SubstepVelocityWritesAreRejected_AndReregisteringKeepsOrder()
        {
            ParticleWorld world = World();
            Assert.IsTrue(world.TryAllocate(ParticleTestScope.Request(2), out _, out string error), error);
            var log = new List<string>();
            var bad = new RecordingExtension("V", ParticleExtensionStage.Substep, log, ParticleExtensionWrites.Velocities);
            Assert.IsFalse(world.RegisterExtension(bad, out error));
            StringAssert.Contains("velocity", error);

            var a = new RecordingExtension("A", ParticleExtensionStage.PostStep, log);
            var b = new RecordingExtension("B", ParticleExtensionStage.PostStep, log);
            world.RegisterExtension(a, out _);
            world.RegisterExtension(b, out _);
            world.RegisterExtension(a, out _);
            world.Step(Dt);
            CollectionAssert.AreEqual(new IParticleExtension[] { a, b }, world.Extensions.ToArray());
            CollectionAssert.AreEqual(new[] { "prepare A", "prepare B", "A", "B" }, log);
        }

        [Test]
        public void Check03_SubstepPushOutHoldsAThinPlate_AndParkedWorldSkipsExtensions()
        {
            var shader = AssetDatabase.LoadAssetAtPath<ComputeShader>(PlatePath);
            Assert.IsNotNull(shader, PlatePath);
            ParticleWorld world = World(substeps: 4);
            var request = new ParticleEntityRequest();
            request.particles.Add(new ParticleSpawn { position = new Vector3(0f, 0.1f, 0f), velocity = new Vector3(0f, -3f, 0f), invMass = 1f, radius = 0.005f });
            Assert.IsTrue(world.TryAllocate(request, out ParticleEntity entity, out string error), error);
            var plate = new PlateExtension(shader);
            Assert.IsTrue(world.RegisterExtension(plate, out error), error);

            for (int step = 0; step < 10; step++)
                world.Step(Dt);
            ParticleReadback readback = Read(world, entity);
            Assert.That(readback.Positions[0].y, Is.GreaterThanOrEqualTo(0.015f - 1e-4f), "The particle passed through the plate.");

            int prepared = plate.prepared;
            entity.SetParked(true);
            world.Step(Dt);
            Assert.AreEqual(prepared, plate.prepared, "An extension ran while no particle was simulated.");
        }

        [Test]
        public void Check04_AnchorFollowsAMovingTransform_AndReleasesOnDisable()
        {
            ParticleWorld world = World(gravity: new Vector3(0f, -9.81f, 0f));
            PhysicsParticle net = Net(world, 5, 1, 0.1f, Vector3.zero);
            Assert.IsTrue(net.TryGetRestPosition(0, out Vector3 end));
            var holder = new GameObject("Holder").transform;
            _cleanup.Add(holder.gameObject);
            holder.position = end;
            var anchor = Hold<ParticleAnchor>("Anchor");
            anchor.Source = net;
            anchor.Bindings.Add(new ParticleAnchor.Binding { target = holder, points = { new ParticleAnchor.Point { index = 0 } } });
            anchor.EnableHold();

            for (int step = 1; step <= 3; step++)
            {
                holder.position = end + new Vector3(0.02f * step, 0f, 0f);
                world.Step(Dt);
            }
            ParticleReadback readback = Read(world, net.Entities[0]);
            AreClose(holder.position, readback.Positions[0], 1e-4f, "anchored end");
            AreClose(new Vector3(1f, 0f, 0f), readback.Velocities[0], 1e-2f, "anchored end velocity");

            anchor.DisableHold();
            float before = readback.Positions[0].y;
            for (int step = 0; step < 5; step++)
                world.Step(Dt);
            readback = Read(world, net.Entities[0]);
            Assert.That(readback.Positions[0].y, Is.LessThan(before - 1e-3f), "The released end did not start falling.");
        }

        [Test]
        public void Check05_GrabCarriesParticlesWithTheHand_AndReleasesAtHandVelocity()
        {
            ParticleWorld world = World();
            PhysicsParticle net = Net(world, 9, 9, 0.1f, Vector3.zero);
            ParticleEntity entity = net.Entities[0];
            world.Step(Dt);
            Vector3[] rest = Read(world, entity).Positions;

            var grabber = Hold<ParticleGrabber>("Hand");
            grabber.Target = net;
            grabber.Radius = 0.15f;
            Transform hand = grabber.transform;
            hand.position = new Vector3(0.03f, 0.02f, 0f);
            grabber.EnableHold();
            world.Step(Dt);
            Matrix4x4 grabPose = hand.worldToLocalMatrix;
            ParticleGrabResult? result = null;
            grabber.Grabbed += r => result = r;
            Assert.IsTrue(grabber.Grab());
            Assert.IsFalse(grabber.Grab(), "A second grab before release was accepted.");
            world.Step(Dt);
            AsyncGPUReadback.WaitAllRequests();

            int[] grabbed = Enumerable.Range(0, rest.Length)
                .Where(i => Vector3.Distance(rest[i], hand.position) <= grabber.Radius).ToArray();
            Assert.IsNotNull(result, "The grab count did not arrive.");
            Assert.AreEqual(grabbed.Length, result.Value.Count);
            Assert.AreEqual(world.StepCount, result.Value.Step);

            Vector3 start = hand.position;
            Quaternion startRotation = hand.rotation;
            for (int step = 1; step <= 10; step++)
            {
                hand.SetPositionAndRotation(
                    start + new Vector3(0.05f * step, 0f, 0f),
                    Quaternion.AngleAxis(9f * step, Vector3.up) * startRotation);
                world.Step(Dt);
            }
            Vector3[] carried = Read(world, entity).Positions;
            foreach (int i in grabbed)
                AreClose(hand.TransformPoint(grabPose.MultiplyPoint3x4(rest[i])), carried[i], 2e-4f, $"grabbed particle {i}");

            hand.position += new Vector3(0.02f, 0f, 0f);
            world.Step(Dt);
            ParticleReadback last = Read(world, entity);
            foreach (int i in grabbed)
                AreClose(new Vector3(1f, 0f, 0f), last.Velocities[i], 1e-2f, $"velocity of particle {i} at release");
            grabber.Release();
            Assert.IsFalse(grabber.IsGrabbing);
            hand.position += new Vector3(1f, 0f, 0f);
            world.Step(Dt);
            Vector3[] after = Read(world, entity).Positions;
            foreach (int i in grabbed)
                Assert.That(Vector3.Distance(hand.TransformPoint(grabPose.MultiplyPoint3x4(rest[i])), after[i]), Is.GreaterThan(0.5f),
                    $"Particle {i} still follows the hand after release.");
        }

        [Test]
        public void Check06_OneHolderKeepsThreePointsApart_SkipsParkedSource_AndRepinsAfterReset()
        {
            ParticleWorld world = World(gravity: new Vector3(0f, -9.81f, 0f));
            PhysicsParticle net = Net(world, 4, 4, 0.1f, Vector3.zero);
            PhysicsParticle other = Net(world, 2, 1, 0.1f, new Vector3(5f, 0f, 0f));
            var holder = new GameObject("Holder").transform;
            _cleanup.Add(holder.gameObject);
            holder.SetPositionAndRotation(new Vector3(0.3f, 0.2f, 0f), Quaternion.AngleAxis(30f, Vector3.forward));
            var anchor = Hold<ParticleAnchor>("Anchor");
            anchor.Source = net;
            var binding = new ParticleAnchor.Binding { target = holder };
            foreach (int index in new[] { 12, 13, 15 })
            {
                Assert.IsTrue(net.TryGetRestPosition(index, out Vector3 rest));
                binding.points.Add(new ParticleAnchor.Point { index = index, localOffset = holder.InverseTransformPoint(rest) });
            }
            anchor.Bindings.Add(binding);
            anchor.EnableHold();

            holder.position += new Vector3(0f, 0.5f, 0f);
            world.Step(Dt);
            world.Step(Dt);
            ParticleReadback readback = Read(world, net.Entities[0]);
            foreach (ParticleAnchor.Point point in binding.points)
                AreClose(holder.TransformPoint(point.localOffset), readback.Positions[point.index], 1e-4f, $"point {point.index}");

            net.DisableDriver();
            Vector3[] parked = Read(world, net.Entities[0]).Positions;
            holder.position += new Vector3(0f, 0.5f, 0f);
            world.Step(Dt);
            world.Step(Dt);
            Vector3[] stillParked = Read(world, net.Entities[0]).Positions;
            for (int i = 0; i < parked.Length; i++)
                AreClose(parked[i], stillParked[i], 0f, $"parked particle {i}");

            net.EnableDriver();
            world.Step(Dt);
            world.Step(Dt);
            readback = Read(world, net.Entities[0]);
            foreach (ParticleAnchor.Point point in binding.points)
                AreClose(holder.TransformPoint(point.localOffset), readback.Positions[point.index], 1e-4f, $"point {point.index} after reset");
            Assert.IsTrue(other.Entities[0].IsValid);
        }

        [Test]
        public void Check07_GrabCountArrivesAsynchronously_AndSkipsAnchoredParticles()
        {
            ParticleWorld world = World();
            PhysicsParticle net = Net(world, 5, 5, 0.1f, Vector3.zero);
            Assert.IsTrue(net.TryGetRestPosition(12, out Vector3 center));
            var anchor = Hold<ParticleAnchor>("Anchor");
            anchor.Source = net;
            anchor.Bindings.Add(new ParticleAnchor.Binding
            {
                target = anchor.transform,
                points = { new ParticleAnchor.Point { index = 12 } }
            });
            anchor.transform.position = center;
            anchor.EnableHold();
            world.Step(Dt);

            var grabber = Hold<ParticleGrabber>("Hand");
            grabber.Target = net;
            grabber.Radius = 0.11f;
            grabber.transform.position = center;
            grabber.EnableHold();
            var results = new List<ParticleGrabResult>();
            grabber.Grabbed += results.Add;
            world.Step(Dt);
            grabber.Grab();
            world.Step(Dt);
            int grabStep = world.StepCount;
            AsyncGPUReadback.WaitAllRequests();

            Assert.AreEqual(1, results.Count);
            Assert.AreEqual(4, results[0].Count, "Expected the four neighbours within 0.11 m, without the anchored centre.");
            Assert.AreEqual(grabStep, results[0].Step);
        }

        [Test]
        public void Check08_RigidPosesComposedOnTheGpuMatchTheSimulation()
        {
            var shader = AssetDatabase.LoadAssetAtPath<ComputeShader>(RigidPath);
            Assert.IsNotNull(shader, RigidPath);
            ParticleWorld world = World(substeps: 4);
            var request = new ParticleEntityRequest
            {
                groupMode = ParticleGroupMode.NewGroup,
                pose = new Pose(new Vector3(0.3f, 0.2f, -0.1f), Quaternion.Euler(20f, 35f, 10f))
            };
            Vector3[] corners =
            {
                new Vector3(0f, 0f, 0f), new Vector3(0.2f, 0f, 0f), new Vector3(0f, 0.1f, 0f), new Vector3(0f, 0f, 0.3f)
            };
            float[] invMasses = { 1f, 0.5f, 2f, 1f };
            Vector3 spin = new Vector3(0f, 3f, 1f);
            for (int i = 0; i < corners.Length; i++)
                request.particles.Add(new ParticleSpawn
                {
                    position = corners[i],
                    velocity = Vector3.Cross(spin, corners[i]) + new Vector3(0.5f, 0f, 0f),
                    invMass = invMasses[i],
                    radius = 0.01f
                });
            request.rigidGroups.Add(new[] { 0, 1, 2, 3 });
            Assert.IsTrue(world.TryAllocate(request, out ParticleEntity entity, out string error), error);
            for (int step = 0; step < 20; step++)
                world.Step(Dt);
            Vector3[] simulated = Read(world, entity).Positions;

            int count = corners.Length;
            Vector3 centre = entity.RigidGroupRestCentroid(0);
            var groups = new ComputeBuffer(count, sizeof(uint));
            var rest = new ComputeBuffer(count, 16);
            var centres = new ComputeBuffer(count, 16);
            var points = new ComputeBuffer(count, 16);
            var matrices = new ComputeBuffer(count, 16);
            try
            {
                groups.SetData(Enumerable.Repeat((uint)entity.RigidGroups.start, count).ToArray());
                rest.SetData(corners.Select(c => (Vector4)c).ToArray());
                centres.SetData(Enumerable.Repeat((Vector4)centre, count).ToArray());
                int kernel = shader.FindKernel("PoseMembers");
                Assert.IsTrue(world.TryBind(shader, kernel));
                shader.SetBuffer(kernel, "_TestGroup", groups);
                shader.SetBuffer(kernel, "_TestRest", rest);
                shader.SetBuffer(kernel, "_TestCentre", centres);
                shader.SetBuffer(kernel, "_TestPoint", points);
                shader.SetBuffer(kernel, "_TestMatrix", matrices);
                shader.SetInt("_TestCount", count);
                ParticleExtensionContext.Dispatch(shader, kernel, count);
                Vector4[] posed = null, transformed = null;
                AsyncGPUReadback.Request(points, r => posed = r.GetData<Vector4>().ToArray());
                AsyncGPUReadback.Request(matrices, r => transformed = r.GetData<Vector4>().ToArray());
                AsyncGPUReadback.WaitAllRequests();
                for (int i = 0; i < count; i++)
                {
                    AreClose(simulated[i], posed[i], 1e-5f, $"member {i} from RigidGroupPoint");
                    AreClose(simulated[i], transformed[i], 1e-5f, $"member {i} from RigidGroupMatrix");
                }
                Assert.That(Vector3.Distance(simulated[0], request.pose.position), Is.GreaterThan(0.1f), "The fragment did not move.");
                Assert.IsTrue(world.TryBind(new MaterialPropertyBlock()));
            }
            finally
            {
                groups.Release();
                rest.Release();
                centres.Release();
                points.Release();
                matrices.Release();
            }
        }

        [Test]
        public void Check19_FarFromWorldOriginWithMatchingSimulationOrigin_MatchesOriginBaseline()
        {
            Vector3 farOffset = new Vector3(850f, 20f, -600f);

            (Vector3[] positions, Vector3[] velocities) Simulate(Vector3 simulationOrigin, Vector3 worldOffset)
            {
                using (var localScope = new ParticleTestScope())
                {
                    ParticleWorld world = localScope.World("World");
                    world.Settings.substeps = 20;
                    world.Settings.gravity = new Vector3(0f, -9.81f, 0f);
                    world.Settings.damping = 0.2f;
                    world.Settings.groundY = worldOffset.y - 10f;
                    world.SetSimulationOrigin(simulationOrigin);

                    var cloth = localScope.Asset<ClothInteraction>();
                    cloth.ParticleRadius = 0.02f;
                    PhysicsParticle net = localScope.Driver("Net", localScope.Grid(4, 4, 0.12f), cloth, 1);
                    net.World = world;
                    net.transform.position = worldOffset + new Vector3(1.5f, 2f, -0.5f);
                    net.EnableDriver();

                    Assert.IsTrue(net.TryGetRestPosition(12, out Vector3 cornerA));
                    Assert.IsTrue(net.TryGetRestPosition(15, out Vector3 cornerB));
                    var holderA = new GameObject("HolderA");
                    var holderB = new GameObject("HolderB");
                    var anchorGo = new GameObject("Anchor");
                    try
                    {
                        holderA.transform.position = cornerA;
                        holderB.transform.position = cornerB;
                        var anchor = anchorGo.AddComponent<ParticleAnchor>();
                        anchor.enabled = false;
                        anchor.Source = net;
                        anchor.Bindings.Add(new ParticleAnchor.Binding
                        {
                            target = holderA.transform,
                            points = { new ParticleAnchor.Point { index = 12 } }
                        });
                        anchor.Bindings.Add(new ParticleAnchor.Binding
                        {
                            target = holderB.transform,
                            points = { new ParticleAnchor.Point { index = 15 } }
                        });
                        anchor.EnableHold();

                        ParticleBoxCollider pusher = localScope.Collider<ParticleBoxCollider>("Pusher", world);
                        pusher.transform.localScale = new Vector3(1.2f, 1.0f, 0.2f);
                        Vector3 pusherStart = worldOffset + new Vector3(1.5f, 1.9f, -0.75f);
                        pusher.transform.position = pusherStart;
                        pusher.EnableCollider();

                        for (int step = 1; step <= 30; step++)
                        {
                            holderA.transform.position = cornerA + new Vector3(0.005f * step, 0f, 0f);
                            pusher.transform.position = pusherStart + new Vector3(0f, 0f, 0.012f * step);
                            world.Step(Dt);
                        }

                        ParticleReadback readback = Read(world, net.Entities[0]);
                        anchor.DestroyHold();
                        return (readback.Positions, readback.Velocities);
                    }
                    finally
                    {
                        UnityEngine.Object.DestroyImmediate(anchorGo);
                        UnityEngine.Object.DestroyImmediate(holderA);
                        UnityEngine.Object.DestroyImmediate(holderB);
                    }
                }
            }

            (Vector3[] baselinePositions, Vector3[] baselineVelocities) = Simulate(Vector3.zero, Vector3.zero);
            (Vector3[] farPositions, Vector3[] farVelocities) = Simulate(farOffset, farOffset);
            (Vector3[] unshiftedPositions, _) = Simulate(Vector3.zero, farOffset);

            Assert.AreEqual(baselinePositions.Length, farPositions.Length);
            float maxWithOrigin = 0f;
            float maxWithoutOrigin = 0f;
            for (int i = 0; i < baselinePositions.Length; i++)
            {
                Vector3 farRelative = farPositions[i] - farOffset;
                Vector3 unshiftedRelative = unshiftedPositions[i] - farOffset;
                maxWithOrigin = Mathf.Max(maxWithOrigin, Vector3.Distance(baselinePositions[i], farRelative));
                maxWithoutOrigin = Mathf.Max(maxWithoutOrigin, Vector3.Distance(baselinePositions[i], unshiftedRelative));
                AreClose(baselinePositions[i], farRelative, 5e-4f, $"far particle {i} relative position");
                AreClose(baselineVelocities[i], farVelocities[i], 1e-2f, $"far particle {i} velocity");
            }
            Assert.That(maxWithoutOrigin, Is.GreaterThan(maxWithOrigin * 5f),
                "Without SimulationOrigin, float32 cancellation at 850 m degrades accuracy.");
        }

        /// <summary>Coordinate conversions must preserve offsets below Unity's approximate vector equality threshold.</summary>
        [Test]
        public void Check19_SmallOriginsStayConsistentAcrossBothReadbackPaths()
        {
            using (var kit = new ParticleBodyTestKit())
            {
                ParticleWorld world = kit.World(substeps: 1);
                var shift = Vector3.right * 0.000004f;
                var events = new List<Vector3>();
                world.OriginRebased += events.Add;
                world.SimulationOrigin = shift;
                Assert.IsTrue(world.TryAllocate(ParticleTestScope.Request(1), out ParticleEntity entity, out string error), error);
                kit.Frame(world);
                CheckPosition();
                world.SimulationOrigin = shift * 2f;
                kit.Frame(world);
                Assert.AreEqual(shift * 2f, world.SimulationOrigin);
                CheckPosition();
                entity.Teleport(new Pose(Vector3.zero, Quaternion.AngleAxis(90f, Vector3.up)));
                kit.Frame(world);
                CheckPosition();
                CollectionAssert.AreEqual(new[] { shift, shift }, events);

                void CheckPosition()
                {
                    Vector4[] positions = null;
                    world.RequestPositions(entity.Particles, (result, step) => positions = result);
                    ParticleReadback data = ParticleBodyTestKit.Read(world, entity);
                    Assert.IsNotNull(positions);
                    ParticleBodyTestKit.AreClose(Vector3.zero, data.Positions[0], 1e-8f, "entity position");
                    ParticleBodyTestKit.AreClose(Vector3.zero, positions[0], 1e-8f, "range position");
                }
            }
        }

        /// <summary>A paused world keeps its GPU state until the first step after resuming (WORLD-09, WORLD-17).</summary>
        [Test]
        public void Check19_PausedOriginChangesPreserveWorldPositionOnResume()
        {
            using (var kit = new ParticleBodyTestKit())
            {
                ParticleWorld world = kit.World(substeps: 1);
                var origin = new Vector3(850f, 0f, -600f);
                var delta = new Vector3(10f, 2f, -3f);
                world.SimulationOrigin = origin;
                var request = ParticleTestScope.Request(1);
                request.pose = new Pose(origin + Vector3.up, Quaternion.identity);
                Assert.IsTrue(world.TryAllocate(request, out ParticleEntity entity, out string error), error);
                kit.Frame(world);
                var events = new List<Vector3>();
                world.OriginRebased += events.Add;
                world.DisableWorld();
                world.SimulationOrigin = origin + delta * 2f;
                world.SimulationOrigin = origin + delta;
                world.EnableWorld();
                Vector3 beforeStep = world.SimulationOrigin;
                Assert.IsEmpty(events);
                kit.Frame(world, count: 2);
                ParticleReadback after = ParticleBodyTestKit.Read(world, entity);
                ParticleBodyTestKit.AreClose(request.pose.position, after.Positions[0], 1e-4f, "world position");
                ParticleBodyTestKit.AreClose(Vector3.zero, after.Velocities[0], 1e-5f, "world velocity");
                Assert.AreEqual(origin, beforeStep);
                Assert.AreEqual(origin + delta, world.SimulationOrigin);
                CollectionAssert.AreEqual(new[] { delta }, events);
            }
        }

        [Test]
        public void Check19_MidSimulationRebase_PreservesWorldStateRigidPoseHoldsGroundMediaAndSleep()
        {
            var rigidShader = AssetDatabase.LoadAssetAtPath<ComputeShader>(RigidPath);
            Assert.IsNotNull(rigidShader, RigidPath);

            using (var kit = new ParticleBodyTestKit())
            {
                Vector3 initialOrigin = new Vector3(500f, 10f, -300f);
                ParticleWorld world = kit.World(substeps: 4, gravity: new Vector3(0f, -9.81f, 0f));
                world.Settings.groundY = 9.5f;
                world.SetSimulationOrigin(initialOrigin);

                var rebasedDeltas = new List<Vector3>();
                world.OriginRebased += rebasedDeltas.Add;

                PhysicsParticle net = Net(world, 3, 1, 0.15f, initialOrigin + new Vector3(1f, 2f, 0f));
                Assert.IsTrue(net.TryGetRestPosition(0, out Vector3 anchorStart));
                Assert.IsTrue(net.TryGetRestPosition(2, out Vector3 grabStart));

                var holder = new GameObject("Holder").transform;
                _cleanup.Add(holder.gameObject);
                holder.position = anchorStart;
                var anchor = Hold<ParticleAnchor>("Anchor");
                anchor.Source = net;
                anchor.Bindings.Add(new ParticleAnchor.Binding
                {
                    target = holder,
                    points = { new ParticleAnchor.Point { index = 0 } }
                });
                anchor.EnableHold();

                var grabber = Hold<ParticleGrabber>("Grabber");
                grabber.Target = net;
                grabber.Radius = 0.08f;
                grabber.transform.position = grabStart;
                grabber.EnableHold();

                const float GroundRadius = 0.05f;
                var groundRequest = new ParticleEntityRequest
                {
                    groupMode = ParticleGroupMode.NewGroup,
                    pose = new Pose(new Vector3(502f, 9.5f + GroundRadius, -300f), Quaternion.identity)
                };
                groundRequest.particles.Add(new ParticleSpawn { position = Vector3.zero, invMass = 1f, radius = GroundRadius });
                Assert.IsTrue(world.TryAllocate(groundRequest, out ParticleEntity onGround, out string error), error);

                Vector3 sleeperPos = new Vector3(504f, 12f, -298f);
                var sleeperRequest = new ParticleEntityRequest
                {
                    groupMode = ParticleGroupMode.NewGroup,
                    pose = new Pose(sleeperPos, Quaternion.identity)
                };
                sleeperRequest.particles.Add(new ParticleSpawn { position = Vector3.zero, invMass = 1f, radius = GroundRadius });
                Assert.IsTrue(world.TryAllocate(sleeperRequest, out ParticleEntity sleeper, out error), error);
                sleeper.SetSleeping(true);

                var rigidRequest = new ParticleEntityRequest
                {
                    groupMode = ParticleGroupMode.NewGroup,
                    pose = new Pose(new Vector3(506f, 13f, -301f), Quaternion.Euler(15f, 25f, 5f))
                };
                Vector3[] corners =
                {
                    Vector3.zero,
                    new Vector3(0.2f, 0f, 0f),
                    new Vector3(0f, 0.12f, 0f),
                    new Vector3(0f, 0f, 0.25f)
                };
                for (int i = 0; i < corners.Length; i++)
                    rigidRequest.particles.Add(new ParticleSpawn
                    {
                        position = corners[i],
                        velocity = Vector3.Cross(new Vector3(0f, 2.5f, 1f), corners[i]) + new Vector3(0.4f, 2f, 0f),
                        invMass = 1f,
                        radius = 0.01f
                    });
                rigidRequest.rigidGroups.Add(new[] { 0, 1, 2, 3 });
                Assert.IsTrue(world.TryAllocate(rigidRequest, out ParticleEntity rigidEntity, out error), error);

                var teleportRequest = new ParticleEntityRequest
                {
                    groupMode = ParticleGroupMode.NewGroup,
                    pose = new Pose(new Vector3(508f, 12f, -300f), Quaternion.identity)
                };
                teleportRequest.particles.Add(new ParticleSpawn { position = Vector3.zero, invMass = 0f, radius = 0.02f });
                teleportRequest.particles.Add(new ParticleSpawn { position = new Vector3(0.4f, 0f, 0f), invMass = 0f, radius = 0.02f });
                Assert.IsTrue(world.TryAllocate(teleportRequest, out ParticleEntity teleportEntity, out error), error);

                Vector3 roomPos = new Vector3(510f, 12f, -300f);
                kit.Volume("Room", roomPos, new Vector3(4f, 4f, 4f), null, world, true, kit.Bounds(ParticleBoundsMode.Contain, 0f, 0f));
                ParticleEmitter emitter = kit.Emitter(
                    world,
                    kit.Layout(ParticleBodyTopology.Single),
                    kit.Interaction(1f, 0.02f),
                    kit.Behaviour(),
                    0,
                    Vector3.one,
                    enable: false);
                emitter.transform.position = roomPos;
                emitter.EnableEmitter();
                ParticleEntity containedBody = kit.Spawn(emitter, ParticleBodyTestKit.At(roomPos + new Vector3(0.5f, 0f, 0f)))[0];

                Vector3 flowPos = new Vector3(515f, 12f, -300f);
                float flowVolume = 4f / 3f * Mathf.PI * GroundRadius * GroundRadius * GroundRadius;
                world.Media.Add(new ParticleMedium
                {
                    center = flowPos,
                    halfExtents = Vector3.one * 2f,
                    density = 1f / flowVolume,
                    flow = new Vector3(2f, 0f, 0f),
                    dragCoefficient = 4f
                });
                var flowRequest = new ParticleEntityRequest
                {
                    groupMode = ParticleGroupMode.NewGroup,
                    pose = new Pose(flowPos, Quaternion.identity)
                };
                flowRequest.particles.Add(new ParticleSpawn { position = Vector3.zero, invMass = 1f, radius = GroundRadius });
                Assert.IsTrue(world.TryAllocate(flowRequest, out ParticleEntity inFlow, out error), error);

                kit.Frame(world, emitter);
                Assert.IsTrue(grabber.Grab());
                Vector3 anchorStep = new Vector3(0.02f, 0f, 0f);
                Vector3 grabStep = new Vector3(0f, 0f, 0.03f);
                for (int step = 0; step < 5; step++)
                {
                    holder.position += anchorStep;
                    grabber.transform.position += grabStep;
                    kit.Frame(world, emitter);
                }

                Vector3 grabBeforeRebase = Read(world, net.Entities[0]).Positions[2];
                Vector3 newOrigin = new Vector3(525f, -5f, -260f);
                Vector3 expectedDelta = newOrigin - initialOrigin;
                var rotatedPose = new Pose(new Vector3(509f, 13f, -299f), Quaternion.Euler(0f, 90f, 0f));

                world.SetSimulationOrigin(newOrigin);
                teleportEntity.Teleport(rotatedPose);
                holder.position += anchorStep;
                grabber.transform.position += grabStep;
                kit.Frame(world, emitter);

                Assert.AreEqual(newOrigin, world.SimulationOrigin);
                CollectionAssert.AreEqual(new[] { expectedDelta }, rebasedDeltas);

                Assert.IsTrue(sleeper.IsSleeping);
                ParticleReadback sleeperRead = Read(world, sleeper);
                AreClose(sleeperPos, sleeperRead.Positions[0], 1e-5f, "sleeper world position after rebase");
                AreClose(Vector3.zero, sleeperRead.Velocities[0], 1e-5f, "sleeper velocity after rebase");

                ParticleReadback netRead = Read(world, net.Entities[0]);
                AreClose(holder.position, netRead.Positions[0], 2e-4f, "anchored particle world position after rebase");
                AreClose(anchorStep / Dt, netRead.Velocities[0], 2e-2f, "anchored particle velocity has no rebase spike");
                AreClose(grabBeforeRebase + grabStep, netRead.Positions[2], 2e-4f, "grabbed particle world position after rebase");
                AreClose(grabStep / Dt, netRead.Velocities[2], 2e-2f, "grabbed particle velocity has no rebase spike");

                ParticleReadback groundRead = Read(world, onGround);
                Assert.That(groundRead.Positions[0].y, Is.InRange(9.5f + GroundRadius - 2e-3f, 9.5f + GroundRadius + 2e-2f),
                    "Ground plane stayed at world Y = 9.5 after rebasing origin Y by -15.");

                ParticleReadback teleportRead = Read(world, teleportEntity);
                AreClose(rotatedPose.position, teleportRead.Positions[0], 1e-4f, "rotated teleport origin after rebase");
                AreClose(rotatedPose.position + rotatedPose.rotation * new Vector3(0.4f, 0f, 0f), teleportRead.Positions[1], 1e-4f,
                    "rotated teleport offset after rebase");

                Vector4 life = ParticleBodyTestKit.Read<Vector4>(emitter.Lifecycle, 1)[0];
                Assert.AreEqual(0f, life.x, "Contained body remained inside the world-space Contain bounds across rebase.");
                Assert.That(Read(world, containedBody).Positions[0].x, Is.EqualTo(roomPos.x + 0.5f).Within(1e-4f));
                Assert.That(Read(world, inFlow).Velocities[0].x, Is.GreaterThan(0.5f), "World-space medium region keeps pushing after rebase.");

                Vector3[] simulatedRigid = Read(world, rigidEntity).Positions;
                int count = corners.Length;
                Vector3 centre = rigidEntity.RigidGroupRestCentroid(0);
                var groups = new ComputeBuffer(count, sizeof(uint));
                var rest = new ComputeBuffer(count, 16);
                var centres = new ComputeBuffer(count, 16);
                var points = new ComputeBuffer(count, 16);
                var matrices = new ComputeBuffer(count, 16);
                try
                {
                    groups.SetData(Enumerable.Repeat((uint)rigidEntity.RigidGroups.start, count).ToArray());
                    rest.SetData(corners.Select(c => (Vector4)c).ToArray());
                    centres.SetData(Enumerable.Repeat((Vector4)centre, count).ToArray());
                    int kernel = rigidShader.FindKernel("PoseMembers");
                    Assert.IsTrue(world.TryBind(rigidShader, kernel));
                    rigidShader.SetBuffer(kernel, "_TestGroup", groups);
                    rigidShader.SetBuffer(kernel, "_TestRest", rest);
                    rigidShader.SetBuffer(kernel, "_TestCentre", centres);
                    rigidShader.SetBuffer(kernel, "_TestPoint", points);
                    rigidShader.SetBuffer(kernel, "_TestMatrix", matrices);
                    rigidShader.SetInt("_TestCount", count);
                    ParticleExtensionContext.Dispatch(rigidShader, kernel, count);
                    Vector4[] posed = null, transformed = null;
                    AsyncGPUReadback.Request(points, r => posed = r.GetData<Vector4>().ToArray());
                    AsyncGPUReadback.Request(matrices, r => transformed = r.GetData<Vector4>().ToArray());
                    AsyncGPUReadback.WaitAllRequests();
                    for (int i = 0; i < count; i++)
                    {
                        AreClose(simulatedRigid[i], posed[i], 1e-4f, $"rebased RigidGroupPoint {i}");
                        AreClose(simulatedRigid[i], transformed[i], 1e-4f, $"rebased RigidGroupMatrix {i}");
                    }
                }
                finally
                {
                    groups.Release();
                    rest.Release();
                    centres.Release();
                    points.Release();
                    matrices.Release();
                }
            }
        }
    }
}
