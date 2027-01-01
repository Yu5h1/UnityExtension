using System.Collections;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace Yu5h1Lib.Tests
{
    /// <summary>An object's own time next to the time of the world.</summary>
    public class LocalClockTests
    {
        private LocalClock _clock;

        [SetUp]
        public void SetUp()
        {
            WorldTime.ReleaseAll();
            _clock = new GameObject("clock").AddComponent<LocalClock>();
        }

        [TearDown]
        public void TearDown()
        {
            WorldTime.ReleaseAll();
            Object.DestroyImmediate(_clock.gameObject);
        }

        [UnityTest]
        public IEnumerator AnUntouchedClockIsTheTimeOfTheWorld()
        {
            yield return null;
            Assert.AreEqual(Timer.Scaled.deltaTime, _clock.deltaTime);
            Assert.AreEqual(Timer.Scaled.time, _clock.time);
        }

        [UnityTest]
        public IEnumerator AScaleOfTenMakesUpForAWorldAtATenth()
        {
            WorldTime.Slow(0.1f);
            _clock.Scale = 10f;
            yield return null;
            float own = _clock.time;
            float real = Time.unscaledTime;
            for (int i = 0; i < 30; i++)
            {
                yield return null;
                Assert.AreEqual(Time.deltaTime * 10f, _clock.deltaTime, 1e-6f);
            }
            Assert.AreEqual(Time.unscaledTime - real, _clock.time - own, 0.01f);
        }

        [Test]
        public void ChangingTheScaleDoesNotMakeOwnTimeJump()
        {
            float before = _clock.time;
            _clock.Scale = 10f;
            Assert.AreEqual(before, _clock.time, 1e-4f);
            _clock.Scale = 0.5f;
            Assert.AreEqual(before, _clock.time, 1e-4f);
        }

        [UnityTest]
        public IEnumerator APausedWorldStopsAFastClock()
        {
            _clock.Scale = 10f;
            WorldTime.Pause();
            yield return null;
            float stopped = _clock.time;
            yield return null;
            Assert.AreEqual(0f, _clock.deltaTime);
            Assert.AreEqual(stopped, _clock.time);
        }

        [UnityTest]
        public IEnumerator AScaleOfZeroStopsOnlyThisObject()
        {
            _clock.Scale = -1f;
            Assert.AreEqual(0f, _clock.Scale);
            float stopped = _clock.time;
            yield return null;
            Assert.AreEqual(0f, _clock.deltaTime);
            Assert.AreEqual(stopped, _clock.time);
            Assert.Greater(Time.deltaTime, 0f);
        }

        [Test]
        public void ListenersHearOnlyRealChanges()
        {
            int calls = 0;
            float heard = 0f;
            _clock.ScaleChanged += scale =>
            {
                calls++;
                heard = scale;
            };
            _clock.Scale = 1f;
            Assert.AreEqual(0, calls);
            _clock.Scale = 10f;
            _clock.Scale = 10f;
            Assert.AreEqual(1, calls);
            Assert.AreEqual(10f, heard);
        }

        [UnityTest]
        public IEnumerator ATimerCanCountOwnTime()
        {
            Timer.ISource source = _clock;
            _clock.Scale = 4f;
            yield return null;
            float counted = 0f;
            Timer.Cumulative(source, 0f, ref counted);
            Assert.AreEqual(Time.deltaTime * 4f, counted, 1e-6f);
        }
    }
}
