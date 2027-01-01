using System.Collections;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace Yu5h1Lib.Tests
{
    /// <summary>Who decides the speed of the world, what comes back afterwards, and the clock that stops with a pause.</summary>
    public class WorldTimeTests
    {
        private const float Tolerance = 1e-6f;
        private float _step;

        [SetUp]
        public void SetUp()
        {
            WorldTime.ReleaseAll();
            Time.timeScale = 1f;
            _step = Time.fixedDeltaTime;
        }

        [TearDown]
        public void TearDown()
        {
            WorldTime.ReleaseAll();
            Time.timeScale = 1f;
            Time.fixedDeltaTime = _step;
        }

        private static void AssertWorld(float scale, float step)
        {
            Assert.AreEqual(scale, WorldTime.Scale, Tolerance);
            Assert.AreEqual(scale, Time.timeScale, Tolerance);
            Assert.AreEqual(step, Time.fixedDeltaTime, Tolerance);
        }

        [Test]
        public void SlowMotionScalesThePhysicsStepAndGivesBothBack()
        {
            WorldTime.Request slow = WorldTime.Slow(0.1f);
            AssertWorld(0.1f, _step * 0.1f);
            slow.Release();
            AssertWorld(1f, _step);
        }

        [Test]
        public void TheSlowestRequestDecidesInAnyOrder()
        {
            WorldTime.Request half = WorldTime.Slow(0.5f);
            WorldTime.Request fifth = WorldTime.Slow(0.2f);
            AssertWorld(0.2f, _step * 0.2f);
            half.Release();
            AssertWorld(0.2f, _step * 0.2f);
            half = WorldTime.Slow(0.5f);
            fifth.Release();
            AssertWorld(0.5f, _step * 0.5f);
            half.Release();
            AssertWorld(1f, _step);
        }

        [Test]
        public void ClosingAPauseReturnsToTheSlowMotion()
        {
            WorldTime.Slow(0.1f);
            WorldTime.Request pause = WorldTime.Pause();
            Assert.IsTrue(WorldTime.IsPaused);
            AssertWorld(0f, _step * 0.1f);
            pause.Release();
            Assert.IsFalse(WorldTime.IsPaused);
            AssertWorld(0.1f, _step * 0.1f);
        }

        [Test]
        public void ARampDuringAPauseDoesNotEndIt()
        {
            WorldTime.Request slow = WorldTime.Slow(1f);
            WorldTime.Request pause = WorldTime.Pause();
            slow.Scale = 0.5f;
            AssertWorld(0f, _step);
            pause.Release();
            AssertWorld(0.5f, _step * 0.5f);
            slow.Scale = 0.1f;
            AssertWorld(0.1f, _step * 0.1f);
        }

        [Test]
        public void SlowMotionThatEndsDuringAPauseLeavesTheNormalSpeed()
        {
            WorldTime.Request slow = WorldTime.Slow(0.1f);
            WorldTime.Request pause = WorldTime.Pause();
            slow.Release();
            Assert.IsTrue(WorldTime.IsPaused);
            pause.Release();
            AssertWorld(1f, _step);
        }

        [Test]
        public void TwoPausesNeedTwoReleases()
        {
            WorldTime.Request menu = WorldTime.Pause();
            WorldTime.Request dialog = WorldTime.Pause();
            menu.Release();
            menu.Release();
            Assert.IsTrue(WorldTime.IsPaused);
            dialog.Release();
            AssertWorld(1f, _step);
        }

        [Test]
        public void ReleaseAllMakesEveryRequestInactive()
        {
            WorldTime.Request slow = WorldTime.Slow(0.1f);
            WorldTime.Request pause = WorldTime.Pause();
            WorldTime.ReleaseAll();
            Assert.IsFalse(slow.IsActive || pause.IsActive);
            AssertWorld(1f, _step);
            slow.Scale = 0.3f;
            pause.Release();
            AssertWorld(1f, _step);
        }

        [Test]
        public void TheNormalStepIsTheOneBeforeTheFirstRequest()
        {
            Time.fixedDeltaTime = 0.01f;
            using (WorldTime.Slow(0.5f)) AssertWorld(0.5f, 0.005f);
            AssertWorld(1f, 0.01f);
        }

        [Test]
        public void TheStepDoesNotDriftOverManyRequests()
        {
            for (int i = 0; i < 1000; i++)
            {
                WorldTime.Request slow = WorldTime.Slow(0.1f);
                slow.Scale = 0.37f;
                slow.Release();
            }
            AssertWorld(1f, _step);
        }

        [Test]
        public void SpeedsStayBetweenZeroAndOne()
        {
            WorldTime.Request request = WorldTime.Slow(5f);
            AssertWorld(1f, _step);
            request.Scale = -1f;
            Assert.IsTrue(WorldTime.IsPaused);
        }

        [UnityTest]
        public IEnumerator UnpausedTimeRunsInSlowMotionAndStopsInAPause()
        {
            WorldTime.Request slow = WorldTime.Slow(0.1f);
            float real = Time.unscaledTime;
            float start = WorldTime.UnpausedTime;
            yield return new WaitForSecondsRealtime(0.3f);
            Assert.AreEqual(Time.unscaledTime - real, WorldTime.UnpausedTime - start, 0.001f);

            WorldTime.Request pause = WorldTime.Pause();
            float held = WorldTime.UnpausedTime;
            yield return new WaitForSecondsRealtime(0.3f);
            Assert.AreEqual(held, WorldTime.UnpausedTime, 0.001f);

            pause.Release();
            Assert.AreEqual(held, WorldTime.UnpausedTime, 0.001f);
            real = Time.unscaledTime;
            yield return new WaitForSecondsRealtime(0.3f);
            Assert.AreEqual(Time.unscaledTime - real, WorldTime.UnpausedTime - held, 0.001f);
            slow.Release();
        }

        [UnityTest]
        public IEnumerator PhysicsKeepsItsStepsPerRealSecondInSlowMotion()
        {
            WorldTime.Slow(0.1f);
            yield return new WaitForFixedUpdate();
            float world = Time.fixedTime;
            float real = Time.realtimeSinceStartup;
            int steps = 0;
            while (Time.realtimeSinceStartup - real < 0.5f)
            {
                yield return new WaitForFixedUpdate();
                steps++;
            }
            float seconds = Time.realtimeSinceStartup - real;
            Assert.AreEqual(_step * 0.1f, (Time.fixedTime - world) / steps, 1e-4f);
            Assert.AreEqual(1f / _step, steps / seconds, 1f / _step * 0.25f);
        }
    }
}
