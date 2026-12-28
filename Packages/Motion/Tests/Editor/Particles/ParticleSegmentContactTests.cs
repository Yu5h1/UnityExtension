// Isolate the contact of a distance constraint's interior from contacts of its endpoint spheres.
using NUnit.Framework;
using UnityEngine;

namespace Yu5h1Lib.Tests
{
    /// <summary>
    ///   The endpoints span a 40 cm gap. A narrow support reaches the segment at its midpoint
    ///   while remaining clear of both endpoint spheres throughout the motion.
    /// </summary>
    public sealed class ParticleSegmentContactTests
    {
        const float Radius = 0.05f;
        const float Clearance = 0.04f + Radius;
        const float Tolerance = 0.0002f;
        ParticleBodyTestKit _kit;

        [SetUp]
        public void SetUp() => _kit = new ParticleBodyTestKit();

        [TearDown]
        public void TearDown() => _kit.Dispose();

        ParticleWorld World(int substeps = 1)
        {
            if (!SystemInfo.supportsComputeShaders || !SystemInfo.supportsAsyncGPUReadback)
                Assert.Ignore("The segment checks need compute shaders and async readback.");
            ParticleWorld world = _kit.World(substeps);
            world.Settings.frictionStatic = world.Settings.frictionKinetic = 0f;
            return world;
        }

        ParticleBoxCollider Plate(ParticleWorld world, float width = 0.1f)
        {
            var plate = _kit.scope.Collider<ParticleBoxCollider>("Support", world);
            plate.transform.localScale = new Vector3(width, 0.08f, 2f);
            plate.EnableCollider();
            return plate;
        }

        static ParticleEntity Link(ParticleWorld world, Vector3 a, Vector3 b, bool collide = true,
            float firstRadius = Radius, bool pin = false, bool breakOnFirstStep = false)
        {
            var request = new ParticleEntityRequest { groupMode = ParticleGroupMode.NewGroup };
            request.particles.Add(new ParticleSpawn { position = a, invMass = pin ? 0f : 1f, radius = firstRadius });
            request.particles.Add(new ParticleSpawn { position = b, invMass = 1f, radius = Radius });
            request.constraints.Add(new DistanceConstraintSpec
            {
                a = 0, b = 1, collideSegment = collide,
                restLength = breakOnFirstStep ? 0.2f : Vector3.Distance(a, b),
                breakForce = breakOnFirstStep ? 0.001f : 0f
            });
            Assert.IsTrue(world.TryAllocate(request, out ParticleEntity entity, out string error), error);
            return entity;
        }

        static Vector3 Left(float y) => new Vector3(-0.2f, y, 0f);
        static Vector3 Right(float y) => new Vector3(0.2f, y, 0f);

        static void CheckHeight(ParticleWorld world, ParticleEntity link, float y)
        {
            ParticleReadback data = ParticleBodyTestKit.Read(world, link);
            ParticleBodyTestKit.AreClose(Left(y), data.Positions[0], Tolerance, "left endpoint");
            ParticleBodyTestKit.AreClose(Right(y), data.Positions[1], Tolerance, "right endpoint");
        }

        /// <summary>GuideChain4 uses three physical joints and three auxiliary bend constraints.</summary>
        [TestCase(false)]
        [TestCase(true)]
        public void BodyProfileOnlyOptsInJoints(bool enabled)
        {
            Assert.IsFalse(default(DistanceConstraintSpec).collideSegment);
            ParticleBodyInteraction interaction = _kit.Interaction();
            Assert.IsFalse(interaction.CollideJointSegments);
            interaction.CollideJointSegments = enabled;
            ParticleBodyLayout layout = _kit.Layout(ParticleBodyTopology.GuideChain4);
            var request = interaction.BuildBody(layout, 0, ParticleBodyTestKit.At(Vector3.zero), 1u);
            Assert.AreEqual(6, request.constraints.Count);
            foreach (DistanceConstraintSpec constraint in request.constraints)
            {
                bool joint = constraint.a == 1 || constraint.b == 1;
                Assert.AreEqual(enabled && joint, constraint.collideSegment, $"pair {constraint.a}-{constraint.b}");
            }
        }

        /// <summary>The smaller endpoint radius sets the clearance above the 4 cm upper face.</summary>
        [TestCase(false, 0.05f, 0.08f)]
        [TestCase(true, 0.05f, 0.09f)]
        [TestCase(true, 0.07f, 0.09f)]
        [TestCase(true, 0.03f, 0.08f)]
        public void OnlyAnEnabledOverlappingSegmentMoves(bool enabled, float radius, float expected)
        {
            ParticleWorld world = World();
            Plate(world);
            ParticleEntity link = Link(world, Left(0.08f), Right(0.08f), enabled, radius);
            _kit.Frame(world);
            CheckHeight(world, link, expected);
        }

        /// <summary>The capsule axis runs along Z, perpendicular to the horizontal link.</summary>
        [TestCase(false)]
        [TestCase(true)]
        public void RoundSupportPushesTheInterior(bool capsule)
        {
            ParticleWorld world = World();
            ParticleCollider shape = capsule
                ? (ParticleCollider)_kit.scope.Collider<ParticleCapsuleCollider>("Capsule", world)
                : _kit.scope.Collider<ParticleSphereCollider>("Sphere", world);
            shape.transform.localScale = new Vector3(0.08f, capsule ? 0.3f : 0.08f, 0.08f);
            shape.transform.rotation = Quaternion.AngleAxis(90f, Vector3.right);
            shape.EnableCollider();
            ParticleEntity link = Link(world, Left(0.08f), Right(0.08f));
            _kit.Frame(world);
            CheckHeight(world, link, Clearance);
        }

        /// <summary>A broad plate already separating the spheres must release the entire link to one side.</summary>
        [Test]
        public void StraddlingEndpointsClearTheSameFace()
        {
            ParticleWorld world = World(30);
            Plate(world, 2f);
            ParticleEntity link = Link(world, Vector3.up * 0.1f, Vector3.down * 0.1f);
            _kit.Frame(world);
            ParticleReadback data = ParticleBodyTestKit.Read(world, link);
            float a = data.Positions[0].y, b = data.Positions[1].y;
            Assert.Greater(a * b, 0f);
            Assert.GreaterOrEqual(Mathf.Min(Mathf.Abs(a), Mathf.Abs(b)), Clearance - Tolerance);
            Assert.That(Mathf.Abs(a - b), Is.EqualTo(0.2f).Within(Tolerance));
        }

        /// <summary>Only the free endpoint can absorb the correction of a pinned link.</summary>
        [Test]
        public void PinRemainsFixedWhenTheInteriorIsLifted()
        {
            ParticleWorld world = World();
            Plate(world);
            ParticleEntity link = Link(world, Left(0.08f), Right(0.08f), pin: true);
            _kit.Frame(world);
            ParticleReadback data = ParticleBodyTestKit.Read(world, link);
            ParticleBodyTestKit.AreClose(Left(0.08f), data.Positions[0], 1e-6f, "pinned endpoint");
            float angle = Mathf.Asin(Radius / Mathf.Sqrt(0.15f * 0.15f + 0.04f * 0.04f))
                - Mathf.Atan2(0.04f, 0.15f);
            Vector3 tangent = new Vector3(Mathf.Cos(angle), Mathf.Sin(angle), 0f);
            ParticleBodyTestKit.AreClose(Left(0.08f) + 0.4f * tangent, data.Positions[1], 0.0001f, "tangent to corner");
        }

        [Test]
        public void TuningLinkSelectionAppliesOnTheNextStep()
        {
            ParticleWorld world = World();
            ParticleBoxCollider plate = Plate(world);
            ParticleEntity link = Link(world, Left(0.08f), Right(0.08f), collide: false);
            _kit.Frame(world);
            CheckHeight(world, link, 0.08f);
            var spec = new[] { new DistanceConstraintSpec { a = 0, b = 1, restLength = float.NaN, collideSegment = true } };
            Assert.IsTrue(link.SetConstraintParameters(spec, out string error), error);
            _kit.Frame(world);
            CheckHeight(world, link, Clearance);
            spec[0].collideSegment = false;
            Assert.IsTrue(link.SetConstraintParameters(spec, out error), error);
            plate.transform.position = Vector3.up * 0.01f;
            _kit.Frame(world);
            CheckHeight(world, link, Clearance);
        }

        /// <summary>The support carries the link through its interior and releases it when withdrawn.</summary>
        [Test]
        public void RaisingAndWithdrawingSupportRestoresFreeFall()
        {
            ParticleWorld world = World(30);
            world.Settings.interpolateColliders = true;
            ParticleBoxCollider plate = Plate(world);
            ParticleEntity link = Link(world, Left(Clearance), Right(Clearance));
            _kit.Frame(world);
            plate.transform.position = Vector3.up * 0.0966f;
            _kit.Frame(world);
            CheckHeight(world, link, Clearance + 0.0966f);
            plate.transform.position = Vector3.down;
            world.Settings.gravity = Vector3.down * 3f;
            _kit.Frame(world, count: 5);
            ParticleReadback data = ParticleBodyTestKit.Read(world, link);
            foreach (Vector3 p in data.Positions)
                Assert.Less(p.y, Clearance + 0.0966f - 0.01f);
        }

        /// <summary>A supported link must not store downward impulses in its velocity.</summary>
        [TestCase(1)]
        [TestCase(8)]
        public void SustainedSupportRemovesInwardVelocityUntilRelease(int substeps)
        {
            ParticleWorld world = World(substeps);
            world.Settings.gravity = Vector3.down * 9.81f;
            ParticleBoxCollider plate = Plate(world);
            ParticleEntity link = Link(world, Left(Clearance), Right(Clearance));
            _kit.Frame(world, count: 60);
            CheckHeight(world, link, Clearance);
            ParticleReadback held = ParticleBodyTestKit.Read(world, link);
            foreach (Vector3 v in held.Velocities)
                ParticleBodyTestKit.AreClose(Vector3.zero, v, 0.001f, "resting velocity");
            plate.DisableCollider();
            _kit.Frame(world);
            foreach (Vector3 v in ParticleBodyTestKit.Read(world, link).Velocities)
                ParticleBodyTestKit.AreClose(world.Settings.gravity * ParticleBodyTestKit.Dt, v, 0.001f, "first free step");
        }

        [Test]
        public void CategoryChangesApplyToTheInterior()
        {
            ParticleWorld world = World();
            Plate(world).CollidesWith = 2;
            ParticleEntity link = Link(world, Left(0.08f), Right(0.08f));
            _kit.Frame(world);
            CheckHeight(world, link, 0.08f);
            link.SetCategory(2u);
            _kit.Frame(world);
            CheckHeight(world, link, Clearance);
        }

        [Test]
        public void BrokenLinkStopsCollidingImmediately()
        {
            ParticleWorld world = World();
            Plate(world);
            ParticleEntity link = Link(world, Left(0.08f), Right(0.08f), breakOnFirstStep: true);
            _kit.Frame(world, count: 2);
            Assert.IsTrue(ParticleBodyTestKit.Read(world, link).BrokenConstraints[0]);
            CheckHeight(world, link, 0.08f);
        }

        [Test]
        public void ParkedLinkSkipsContactUntilReactivated()
        {
            ParticleWorld world = World();
            Plate(world);
            ParticleEntity link = Link(world, Left(0.08f), Right(0.08f));
            link.SetParked(true);
            Link(world, Left(2f), Right(2f));
            _kit.Frame(world);
            CheckHeight(world, link, 0.08f);
            link.SetParked(false);
            _kit.Frame(world);
            CheckHeight(world, link, Clearance);
        }
    }
}
