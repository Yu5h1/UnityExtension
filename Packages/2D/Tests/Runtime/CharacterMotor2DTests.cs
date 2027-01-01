using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace Yu5h1Lib.Tests
{
    /// <summary>
    /// A character that jumps, falls and lands at different speeds of its clock and of the world. Two runs are compared by
    /// physics steps, not by time: a character that makes up for a slow world covers the same way in every step.
    /// </summary>
    public class CharacterMotor2DTests
    {
        private const float GravityScale = 2.5f;
        private readonly List<GameObject> _objects = new List<GameObject>();
        private CharacterMotor2D _motor;
        private LocalClock _clock;

        [SetUp]
        public void SetUp()
        {
            WorldTime.ReleaseAll();
            _motor = NewCharacter(new Vector2(0, 0), out _clock);
        }

        [TearDown]
        public void TearDown()
        {
            foreach (GameObject made in _objects)
                Object.DestroyImmediate(made);
            _objects.Clear();
            WorldTime.ReleaseAll();
        }

        private CharacterMotor2D NewCharacter(Vector2 position, out LocalClock clock)
        {
            var made = new GameObject("character");
            _objects.Add(made);
            made.transform.position = position;
            var capsule = made.AddComponent<CapsuleCollider2D>();
            capsule.size = new Vector2(1, 2);
            capsule.offset = new Vector2(0, 1);
            var body = made.AddComponent<Rigidbody2D>();
            body.constraints = RigidbodyConstraints2D.FreezeRotation;
            body.gravityScale = GravityScale;
            clock = made.AddComponent<LocalClock>();
            return made.AddComponent<CharacterMotor2D>();
        }

        private void NewGround(float top, float angle = 0)
        {
            var ground = new GameObject("ground");
            _objects.Add(ground);
            ground.AddComponent<BoxCollider2D>().size = new Vector2(100, 1);
            ground.transform.rotation = Quaternion.Euler(0, 0, angle);
            ground.transform.position = (Vector2)(ground.transform.rotation * new Vector2(0, -0.5f)) + new Vector2(0, top);
            Physics2D.SyncTransforms();
        }

        private static IEnumerator Steps(int count)
        {
            for (int i = 0; i < count; i++)
                yield return new WaitForFixedUpdate();
        }

        /// <summary>The world at a speed, and the character making up for it.</summary>
        private void Live(float world)
        {
            WorldTime.ReleaseAll();
            if (world < 1f)
                WorldTime.Slow(world);
            _clock.Scale = 1f / world;
        }

        /// <summary>Records one jump, with the world at a tenth from one step until another.</summary>
        private IEnumerator Fly(List<Vector2> path, int slowFrom, int slowUntil)
        {
            Live(1f);
            yield return Steps(1);
            _motor.rigidbody.position = Vector2.zero;
            _motor.SetVelocity(new Vector2(6, 10));
            for (int i = 0; i < 60; i++)
            {
                if (i == slowFrom)
                    Live(0.1f);
                if (i == slowUntil)
                    Live(1f);
                yield return Steps(1);
                path.Add(_motor.rigidbody.position);
            }
        }

        private static void AssertSamePath(List<Vector2> expected, List<Vector2> actual)
        {
            for (int i = 0; i < expected.Count; i++)
                Assert.Less(Vector2.Distance(expected[i], actual[i]), 0.005f, "step " + i + ": " + expected[i] + " and " + actual[i]);
        }

        [UnityTest]
        public IEnumerator GravityMatchesTheGravityOfUnity()
        {
            yield return Steps(1);
            var made = new GameObject("plain body");
            _objects.Add(made);
            var body = made.AddComponent<Rigidbody2D>();
            made.transform.position = new Vector3(50, 0);
            body.position = new Vector2(50, 0);
            body.gravityScale = GravityScale;
            body.linearVelocity = new Vector2(0, 10);
            _motor.rigidbody.position = Vector2.zero;
            _motor.SetVelocity(new Vector2(0, 10));
            for (int i = 0; i < 60; i++)
            {
                yield return Steps(1);
                Assert.AreEqual(body.linearVelocity.y, _motor.velocity.y, 1e-3f, "velocity after step " + i);
                Assert.AreEqual(body.position.y, _motor.rigidbody.position.y, 1e-3f, "height after step " + i);
            }
        }

        [UnityTest]
        public IEnumerator ACharacterThatMakesUpForASlowWorldFliesTheUsualPath()
        {
            var usual = new List<Vector2>();
            var slow = new List<Vector2>();
            yield return Fly(usual, -1, -1);
            yield return Fly(slow, 0, -1);
            AssertSamePath(usual, slow);
        }

        [UnityTest]
        public IEnumerator ChangingTheClockInTheAirKeepsThePath()
        {
            var usual = new List<Vector2>();
            var changed = new List<Vector2>();
            yield return Fly(usual, -1, -1);
            yield return Fly(changed, 10, 35);
            AssertSamePath(usual, changed);
        }

        [UnityTest]
        public IEnumerator SomebodyWithoutAChangedClockSlowsDownWithTheWorld()
        {
            CharacterMotor2D other = NewCharacter(new Vector2(20, 0), out _);
            float step = Time.fixedDeltaTime;
            Live(0.1f);
            yield return Steps(1);
            _motor.rigidbody.position = Vector2.zero;
            other.rigidbody.position = new Vector2(20, 0);
            _motor.SetVelocity(new Vector2(5, 0));
            other.SetVelocity(new Vector2(5, 0));
            yield return Steps(20);
            Assert.AreEqual(100 * step, _motor.rigidbody.position.x, 1e-3f);
            Assert.AreEqual(20 + 10 * step, other.rigidbody.position.x, 1e-3f);
        }

        [Test]
        public void VelocityKeepsItsNumberWhenTheClockChanges()
        {
            _motor.SetVelocity(new Vector2(3, -4));
            _clock.Scale = 10f;
            Assert.Less(Vector2.Distance(new Vector2(3, -4), _motor.velocity), 1e-4f);
            Assert.Less(Vector2.Distance(new Vector2(30, -40), _motor.rigidbody.linearVelocity), 1e-3f);
            _clock.Scale = 0f;
            Assert.Less(Vector2.Distance(new Vector2(3, -4), _motor.velocity), 1e-4f, "a stopped character keeps its velocity");
            Assert.AreEqual(Vector2.zero, _motor.rigidbody.linearVelocity);
            _clock.Scale = 1f;
            Assert.Less(Vector2.Distance(new Vector2(3, -4), _motor.velocity), 1e-4f);
            Assert.Less(Vector2.Distance(new Vector2(3, -4), _motor.rigidbody.linearVelocity), 1e-4f);
        }

        [UnityTest]
        public IEnumerator AStoppedCharacterHangsInTheAirAndFallsOnAfterwards()
        {
            yield return Steps(1);
            _motor.rigidbody.position = Vector2.zero;
            _motor.SetVelocity(new Vector2(0, -2));
            _clock.Scale = 0f;
            yield return Steps(20);
            Assert.AreEqual(0f, _motor.rigidbody.position.y, 1e-5f);
            _clock.Scale = 1f;
            yield return Steps(1);
            Assert.Less(_motor.rigidbody.position.y, -0.04f);
        }

        [UnityTest]
        public IEnumerator ABodyTakenOutOfTheSimulationGathersNoSpeed()
        {
            _motor.SetVelocity(Vector2.zero);
            _motor.rigidbody.simulated = false;
            yield return Steps(20);
            _motor.rigidbody.simulated = true;
            Assert.AreEqual(Vector2.zero, _motor.velocity);
        }

        [Test]
        public void TheGravityScaleIsBorrowedFromTheBody()
        {
            Assert.AreEqual(GravityScale, _motor.gravityScale);
            Assert.AreEqual(0f, _motor.rigidbody.gravityScale);
            _motor.enabled = false;
            Assert.AreEqual(GravityScale, _motor.rigidbody.gravityScale);
            _motor.enabled = true;
            Assert.AreEqual(GravityScale, _motor.gravityScale);
            Assert.AreEqual(0f, _motor.rigidbody.gravityScale);
        }

        [UnityTest]
        public IEnumerator LandsOnLevelGroundAtAnySpeedOfTheWorld([Values(1f, 0.1f)] float world)
        {
            NewGround(-1);
            Assert.IsFalse(_motor.DetectGround(), "in the air");
            Live(world);
            yield return Steps(60);
            Assert.IsTrue(_motor.DetectGround(), "on the ground at " + _motor.rigidbody.position);
            Assert.AreEqual(-1f, _motor.rigidbody.position.y, 0.05f);
            Assert.AreEqual(0f, _motor.velocity.y, 0.01f);
        }

        [Test]
        public void ASteepSlopeIsFoundButNotStoodOn()
        {
            NewGround(0, 70);
            _motor.distance = 2f;
            _motor.footHeight = 2f;
            Assert.IsFalse(_motor.DetectGround());
            Assert.IsTrue(_motor.ground, "the slope itself is found");
        }

        [Test]
        public void LayersOutsideTheFilterAreNoGround()
        {
            NewGround(0);
            Assert.IsTrue(_motor.DetectGround());
            _motor.filter.useLayerMask = true;
            _motor.layerMask = 1 << 4;
            Assert.IsFalse(_motor.DetectGround());
        }
    }
}
