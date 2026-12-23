using NUnit.Framework;
using UnityEngine;

namespace Yu5h1Lib.Tests
{
    public class SlideDetectorTests
    {
        private static readonly int[] Rates = { 30, 60, 100, 110, 120, 144, 165, 240, 500, 1000, 0 };
        private static readonly int[] Varying = { 30, 45, 60, 90, 144, 240, 600, 1000 };

        private struct Heard
        {
            public int Starts;
            public int Jumps;
            public float FirstStart;
            public float LastEnd;
            public bool Sliding;
        }

        /// <summary>
        ///   Reads a thing at a frame rate for some seconds. It is placed at each read, or only every
        ///   <paramref name="placedEvery"/> seconds, as physics steps and snapshots do.
        /// </summary>
        private static Heard Run(int rate, float seconds, System.Func<float, float> along,
            System.Func<float, bool> touching = null, float placedEvery = 0f)
        {
            var detector = new SlideDetector();
            var random = new System.Random(rate + 1);
            var heard = new Heard { FirstStart = -1f, LastEnd = -1f };
            float time = 0f;
            while (time < seconds)
            {
                float deltaTime = 1f / (rate > 0 ? rate : Varying[random.Next(Varying.Length)]);
                time += deltaTime;
                float placed = placedEvery > 0f ? Mathf.Floor(time / placedEvery) * placedEvery : time;
                bool was = detector.IsSliding;
                if (detector.Sample(new Vector3(along(placed), 0f, 0f), touching == null || touching(time), Vector3.up,
                        deltaTime, out _)) heard.Jumps++;
                if (detector.IsSliding && !was)
                {
                    heard.Starts++;
                    if (heard.FirstStart < 0f) heard.FirstStart = time;
                }
                if (was && !detector.IsSliding) heard.LastEnd = time;
            }
            heard.Sliding = detector.IsSliding;
            return heard;
        }

        [Test]
        public void ASteadySlideIsOneSound([ValueSource(nameof(Rates))] int rate, [Values(0f, 0.02f, 0.05f)] float placedEvery)
        {
            Heard heard = Run(rate, 3f, time => time, placedEvery: placedEvery);
            Assert.AreEqual(1, heard.Starts);
            Assert.Less(heard.FirstStart, 0.2f);
            Assert.IsTrue(heard.Sliding);
        }

        [Test]
        public void ItEndsSoonAfterTheThingStops([ValueSource(nameof(Rates))] int rate)
        {
            Heard heard = Run(rate, 3f, time => Mathf.Min(time, 1f), placedEvery: 0.02f);
            Assert.AreEqual(1, heard.Starts);
            Assert.IsFalse(heard.Sliding);
            Assert.That(heard.LastEnd, Is.InRange(1f, 1.4f));
        }

        [Test]
        public void TurningBackDoesNotBreakIt([ValueSource(nameof(Rates))] int rate)
        {
            Heard heard = Run(rate, 4f, time => 2f * Mathf.PingPong(time, 0.6f), placedEvery: 0.02f);
            Assert.AreEqual(1, heard.Starts);
            Assert.IsTrue(heard.Sliding);
        }

        [Test]
        public void SpeedWaveringAroundTheStartDoesNotChatter([ValueSource(nameof(Rates))] int rate)
        {
            // Speed goes between 0.25 and 0.75 metres a second about five times a second.
            Heard heard = Run(rate, 4f, time => 0.5f * time - 0.25f / 30f * Mathf.Cos(30f * time), placedEvery: 0.02f);
            Assert.AreEqual(1, heard.Starts);
            Assert.IsTrue(heard.Sliding);
        }

        [Test]
        public void ContactLostForAFewPhysicsStepsIsBridged([ValueSource(nameof(Rates))] int rate)
        {
            Heard heard = Run(rate, 3f, time => time, time => time % 0.5f > 0.06f, 0.02f);
            Assert.AreEqual(1, heard.Starts);
        }

        [Test]
        public void NothingInTheAirSlides([ValueSource(nameof(Rates))] int rate)
        {
            Assert.AreEqual(0, Run(rate, 2f, time => 3f * time, _ => false).Starts);
        }

        [Test]
        public void ResettlingAFewCentimetresIsQuiet([ValueSource(nameof(Rates))] int rate)
        {
            Assert.AreEqual(0, Run(rate, 2f, time => time < 1f ? 0f : 0.04f).Starts);
        }

        [Test]
        public void BeingMovedIsNotASlide([ValueSource(nameof(Rates))] int rate)
        {
            Heard heard = Run(rate, 2f, time => time < 1f ? time : time + 5f);
            Assert.AreEqual(1, heard.Jumps);
            Assert.AreEqual(2, heard.Starts);
        }
    }
}
