// Discrete box contacts and surface velocities with analytically known particle trajectories.
using NUnit.Framework;
using UnityEngine;

namespace Yu5h1Lib.Tests
{
    /// <summary>
    ///   Exercises SOLVER-12 and SOLVER-14 using a single box or two perpendicular faces.
    ///   The solver samples one pose per world step and applies contact to particle centres.
    /// </summary>
    public sealed class ParticlePlateContactTests
    {
        const float Radius = 0.05f;
        const float Clearance = 0.04f + Radius;
        const float Dt = ParticleBodyTestKit.Dt;
        ParticleBodyTestKit _kit;

        [SetUp]
        public void SetUp() => _kit = new ParticleBodyTestKit();

        [TearDown]
        public void TearDown() => _kit.Dispose();

        ParticleWorld World(int substeps = 1, Vector3 gravity = default)
        {
            if (!SystemInfo.supportsComputeShaders || !SystemInfo.supportsAsyncGPUReadback)
                Assert.Ignore("The GPU checks need compute shaders and async readback.");
            ParticleWorld world = _kit.World(substeps, particles: 8, gravity: gravity);
            world.Settings.frictionStatic = world.Settings.frictionKinetic = 0f;
            return world;
        }

        ParticleBoxCollider Plate(ParticleWorld world, Vector3 center = default, bool vertical = false)
        {
            var box = _kit.scope.Collider<ParticleBoxCollider>("Plate", world);
            box.transform.position = center;
            box.transform.localScale = vertical ? new Vector3(0.08f, 2f, 2f) : new Vector3(2f, 0.08f, 2f);
            box.EnableCollider();
            return box;
        }

        static ParticleEntity Allocate(ParticleWorld world, Vector3 point, Vector3? linked = null, float length = float.NaN)
        {
            ParticleEntityRequest request = ParticleTestScope.Request(linked.HasValue ? 2 : 1, linked.HasValue ? 1 : 0);
            if (linked.HasValue)
            {
                request.groupMode = ParticleGroupMode.NewGroup;
                request.constraints[0] = new DistanceConstraintSpec { a = 0, b = 1, restLength = length };
            }
            for (int i = 0; i < request.particles.Count; i++)
                request.particles[i] = new ParticleSpawn { position = i == 0 ? point : linked.Value, invMass = 1f, radius = Radius };
            Assert.IsTrue(world.TryAllocate(request, out ParticleEntity entity, out string error), error);
            return entity;
        }

        /// <summary>Small signed turns still move a surface even when the cosine rounds to one.</summary>
        [TestCase(0.01f, false, false)]
        [TestCase(-0.01f, false, false)]
        [TestCase(0.01f, true, false)]
        [TestCase(359.99f, false, false)]
        [TestCase(0.01f, true, true)]
        public void SmallTurnsKeepTheSignedSurfaceVelocity(float degrees, bool negate, bool tilted)
        {
            var box = _kit.scope.Collider<ParticleBoxCollider>("Box");
            if (tilted)
                box.transform.rotation = Quaternion.Euler(17f, 29f, -23f);
            Assert.AreEqual(Vector3.zero, box.Capture(Dt).angularVelocity);
            Quaternion q = Quaternion.AngleAxis(degrees, Vector3.forward) * box.transform.rotation;
            box.transform.rotation = negate ? new Quaternion(-q.x, -q.y, -q.z, -q.w) : q;
            ParticleColliderState state = box.Capture(Dt);
            float radians = (degrees > 180f ? degrees - 360f : degrees) * Mathf.Deg2Rad;
            ParticleBodyTestKit.AreClose(Vector3.forward * (radians / Dt), state.angularVelocity, 2e-5f, "angular velocity");
            ParticleBodyTestKit.AreClose(Vector3.up * (0.5f * radians / Dt),
                state.SurfaceVelocity(state.center + Vector3.right * 0.5f), 1e-5f, "surface velocity");
            box.transform.rotation = Quaternion.AngleAxis(30f, Vector3.right);
            box.MarkTeleported();
            Assert.AreEqual(Vector3.zero, box.Capture(Dt).angularVelocity);
        }

        /// <summary>At half a metre from the axis, static friction carries a particle by half the turn in radians.</summary>
        [TestCase(0.01f)]
        [TestCase(-0.01f)]
        public void RotatingPlateDrivesTangentialMotion(float degrees)
        {
            ParticleWorld world = World();
            world.Settings.frictionStatic = 0.4f;
            ParticleBoxCollider plate = Plate(world);
            _kit.Frame(world);
            ParticleEntity particle = Allocate(world, new Vector3(0.5f, Clearance - 0.001f, 0f));
            plate.transform.rotation = Quaternion.AngleAxis(degrees, Vector3.up);
            _kit.Frame(world);
            Vector3 position = ParticleBodyTestKit.Read(world, particle).Positions[0];
            ParticleBodyTestKit.AreClose(new Vector3(0.5f, Clearance, -0.5f * degrees * Mathf.Deg2Rad),
                position, 2e-6f, "surface drift");
        }

        /// <summary>
        ///   A displacement beyond the resting centre selects the opposite face, even at 30 substeps.
        ///   Two half-duration world steps sample the same total travel at the same speed.
        /// </summary>
        [TestCase(0.0483f, 1, 30, 1)]
        [TestCase(0.0966f, 1, 1, -1)]
        [TestCase(0.0966f, 1, 30, -1)]
        [TestCase(0.0966f, 2, 15, 1)]
        public void NearestFaceUsesEachWorldPose(float travel, int samples, int substeps, int side)
        {
            ParticleWorld world = World(substeps);
            ParticleBoxCollider plate = Plate(world);
            ParticleEntity particle = Allocate(world, Vector3.up * Clearance);
            _kit.Frame(world);
            for (int i = 1; i <= samples; i++)
            {
                plate.transform.position = Vector3.up * (travel * i / samples);
                world.Step(Dt / samples);
                Vector3 position = ParticleBodyTestKit.Read(world, particle).Positions[0];
                Assert.That(position.y - plate.transform.position.y, Is.EqualTo(side * Clearance).Within(1e-5f));
            }
        }

        /// <summary>A distance constraint has no contact shape between its two spheres.</summary>
        [Test]
        public void SeparatedEndpointsCanStraddleAPlate()
        {
            ParticleWorld world = World(3);
            Plate(world);
            Vector3 top = Vector3.up * 0.1f;
            ParticleEntity link = Allocate(world, top, -top);
            _kit.Frame(world, count: 5);
            ParticleReadback data = ParticleBodyTestKit.Read(world, link);
            ParticleBodyTestKit.AreClose(top, data.Positions[0], 1e-5f, "above");
            ParticleBodyTestKit.AreClose(-top, data.Positions[1], 1e-5f, "below");
        }

        /// <summary>Two endpoints pulled against opposite faces relax to their rest length after the wall moves clear.</summary>
        [Test]
        public void RetractingWallReleasesAStraddlingConstraint()
        {
            ParticleWorld world = World(gravity: Vector3.down * 3f);
            Plate(world, Vector3.down * 0.04f);
            ParticleBoxCollider wall = Plate(world, vertical: true);
            ParticleEntity link = Allocate(world, new Vector3(-Clearance, Radius, 0f),
                new Vector3(Clearance, Radius, 0f), 0.12f);
            _kit.Frame(world, count: 5);
            Check(Clearance, 0f);
            wall.transform.position += Vector3.up * 2f;
            _kit.Frame(world);
            Check(0.06f, 1.5f);
            _kit.Frame(world);
            Check(0.06f, 0f);

            void Check(float distance, float speed)
            {
                ParticleReadback data = ParticleBodyTestKit.Read(world, link);
                for (int i = 0; i < 2; i++)
                {
                    int sign = i == 0 ? -1 : 1;
                    ParticleBodyTestKit.AreClose(new Vector3(sign * distance, Radius, 0f), data.Positions[i], 5e-5f, "endpoint");
                    ParticleBodyTestKit.AreClose(Vector3.left * (sign * speed), data.Velocities[i], 0.003f, "release");
                }
            }
        }

        /// <summary>Removing each support independently restores free acceleration along its normal.</summary>
        [TestCase(true)]
        [TestCase(false)]
        public void RetractingPerpendicularFacesReleasesBothAxes(bool wallFirst)
        {
            ParticleWorld world = World(gravity: new Vector3(-2f, -3f, 0f));
            ParticleBoxCollider wall = wallFirst ? Plate(world, Vector3.left * 0.04f, true) : null;
            ParticleBoxCollider floor = Plate(world, Vector3.down * 0.04f);
            if (!wallFirst)
                wall = Plate(world, Vector3.left * 0.04f, true);
            Vector3 start = new Vector3(Radius, Radius, 0f);
            ParticleEntity ball = Allocate(world, start);
            Check(start, Vector3.zero);
            wall.transform.position += Vector3.left * 0.2f;
            Check(new Vector3(0.038f, Radius, 0f), new Vector3(-0.2f, 0f, 0f));
            floor.transform.position += Vector3.down * 0.2f;
            Check(new Vector3(0.006f, 0.032f, 0f), new Vector3(-0.4f, -0.3f, 0f));

            void Check(Vector3 position, Vector3 velocity)
            {
                _kit.Frame(world, count: 5);
                ParticleReadback data = ParticleBodyTestKit.Read(world, ball);
                ParticleBodyTestKit.AreClose(position, data.Positions[0], 1e-5f, "position");
                ParticleBodyTestKit.AreClose(velocity, data.Velocities[0], 1e-4f, "velocity");
            }
        }
    }
}
