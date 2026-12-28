// Compare discrete and interpolated box poses using an isolated sphere and an 8 cm plate.
using NUnit.Framework;
using UnityEngine;

namespace Yu5h1Lib.Tests
{
    /// <summary>
    ///   A sphere resting above a moving plate must stay on its original side when the sampled
    ///   travel is shorter than its clearance. Discontinuous poses use the destination alone.
    /// </summary>
    public sealed class ParticleInterpolatedColliderTests
    {
        const float Radius = 0.05f;
        const float Clearance = 0.04f + Radius;
        const float Lift = 0.0966f;
        ParticleBodyTestKit _kit;

        [SetUp]
        public void SetUp()
        {
            if (!SystemInfo.supportsComputeShaders || !SystemInfo.supportsAsyncGPUReadback)
                Assert.Ignore("The GPU checks need compute shaders and async readback.");
            _kit = new ParticleBodyTestKit();
        }

        [TearDown]
        public void TearDown() => _kit?.Dispose();

        /// <summary>Zero gravity and friction isolate normal push-out over one 20 ms step.</summary>
        ParticleWorld World(bool interpolate, int substeps = 30)
        {
            ParticleWorld world = _kit.World(substeps);
            Assert.IsFalse(world.Settings.interpolateColliders, "Existing worlds must retain discrete contacts.");
            world.Settings.interpolateColliders = interpolate;
            world.Settings.frictionStatic = world.Settings.frictionKinetic = 0f;
            return world;
        }

        ParticleBoxCollider Plate(ParticleWorld world, Vector3 center)
        {
            var plate = _kit.scope.Collider<ParticleBoxCollider>("Plate", world);
            plate.transform.position = center;
            plate.transform.localScale = new Vector3(2f, 0.08f, 2f);
            plate.EnableCollider();
            return plate;
        }

        /// <summary>Capture the initial pose with a sphere already touching the upper face.</summary>
        ParticleEntity RestingSphere(ParticleWorld world, ParticleBoxCollider plate, float x = 0f)
        {
            var request = ParticleTestScope.Request(1);
            Vector3 start = plate.transform.position + new Vector3(x, Clearance, 0f);
            request.particles[0] = new ParticleSpawn { position = start, invMass = 1f, radius = Radius };
            Assert.IsTrue(world.TryAllocate(request, out ParticleEntity sphere, out string error), error);
            _kit.Frame(world);
            return sphere;
        }

        /// <summary>Check the signed distance against the actual final face, including rotation.</summary>
        void CheckSide(ParticleWorld world, ParticleBoxCollider plate, ParticleEntity sphere, int side)
        {
            _kit.Frame(world);
            Vector3 p = ParticleBodyTestKit.Read(world, sphere).Positions[0];
            float distance = Vector3.Dot(p - plate.transform.position, plate.transform.up);
            Assert.That(distance, Is.EqualTo(side * Clearance).Within(0.0001f));
        }

        /// <summary>One substep still samples the destination even with interpolation enabled.</summary>
        [TestCase(false, 30, -1)]
        [TestCase(true, 1, -1)]
        [TestCase(true, 30, 1)]
        public void LiftPastRestingCenterSelectsTheSampledFace(bool interpolate, int substeps, int side)
        {
            ParticleWorld world = World(interpolate, substeps);
            ParticleBoxCollider plate = Plate(world, Vector3.zero);
            ParticleEntity sphere = RestingSphere(world, plate);
            plate.transform.position += Vector3.up * Lift;
            CheckSide(world, plate, sphere, side);
        }

        /// <summary>At 0.5 m from the pivot a 14 degree turn places the initial centre below the midplane.</summary>
        [TestCase(false, 14f, -1)]
        [TestCase(true, 14f, 1)]
        [TestCase(true, -346f, 1)]
        public void TurningPlateFollowsTheShortArc(bool interpolate, float angle, int side)
        {
            ParticleWorld world = World(interpolate);
            ParticleBoxCollider plate = Plate(world, Vector3.zero);
            ParticleEntity sphere = RestingSphere(world, plate, 0.5f);
            plate.transform.rotation = Quaternion.AngleAxis(angle, Vector3.forward);
            CheckSide(world, plate, sphere, side);
        }

        /// <summary>Neither a teleport nor a new registration carries a sphere along the skipped path.</summary>
        [TestCase(false)]
        [TestCase(true)]
        public void DiscontinuousMotionUsesOnlyTheDestination(bool registerAgain)
        {
            ParticleWorld world = World(true);
            ParticleBoxCollider plate = Plate(world, Vector3.zero);
            ParticleEntity sphere = RestingSphere(world, plate);
            if (registerAgain)
                plate.DisableCollider();
            plate.transform.position += Vector3.up * Lift;
            if (registerAgain)
                plate.EnableCollider();
            else
                plate.MarkTeleported();
            CheckSide(world, plate, sphere, -1);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void ResumeNeverSweepsThroughThePausedInterval(bool initiallyEnabled)
        {
            ParticleWorld world = World(initiallyEnabled);
            ParticleBoxCollider plate = Plate(world, Vector3.zero);
            ParticleEntity sphere = RestingSphere(world, plate);
            world.DisableWorld();
            plate.transform.position += Vector3.up * Lift;
            world.EnableWorld();
            world.Settings.interpolateColliders = true;
            CheckSide(world, plate, sphere, -1);
            ParticleBodyTestKit.AreClose(Vector3.zero, world.ColliderStates[0].linearVelocity, 1e-6f, "no stale velocity");
        }

        /// <summary>Both ends of the interpolation use the new simulation frame after a rebase.</summary>
        [Test]
        public void RebaseDuringLiftPreservesPhysicalTravel()
        {
            ParticleWorld world = World(true);
            Vector3 origin = new Vector3(850f, 0f, -600f);
            world.SimulationOrigin = origin;
            ParticleBoxCollider plate = Plate(world, origin);
            ParticleEntity sphere = RestingSphere(world, plate);
            world.SimulationOrigin = origin + Vector3.up;
            plate.transform.position += Vector3.up * Lift;
            CheckSide(world, plate, sphere, 1);
            Assert.AreEqual(origin + Vector3.up, world.SimulationOrigin);
        }

        /// <summary>Only intermediate poses touch a sleeper when the entire plate travels past it.</summary>
        [TestCase(false, 0.15f, false)]
        [TestCase(true, 0.15f, true)]
        [TestCase(true, -0.07f, true)]
        public void SleepingWorldChecksTheSameSampledPath(bool interpolate, float endY, bool wakes)
        {
            ParticleWorld world = World(interpolate);
            ParticleBoxCollider plate = Plate(world, Vector3.down * 0.15f);
            ParticleEmitter emitter = _kit.Emitter(world, _kit.Layout(ParticleBodyTopology.Single),
                _kit.Interaction(radius: Radius), _kit.Behaviour(sleepSpeed: 0.04f));
            ParticleEntity sleeper = _kit.Spawn(emitter, ParticleBodyTestKit.At(Vector3.zero))[0];
            for (int i = 0; i < 40 && !sleeper.IsSleeping; i++)
                _kit.Frame(world, emitter);
            Assert.IsTrue(sleeper.IsSleeping);
            Assert.Zero(world.ActiveParticleCount);
            plate.transform.position = Vector3.up * endY;
            _kit.Frame(world, emitter, 4);
            Assert.AreEqual(wakes, !sleeper.IsSleeping);
        }
    }
}
