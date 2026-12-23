using NUnit.Framework;
using UnityEngine;

namespace Yu5h1Lib.Tests
{
    public class WaterCrossingTests
    {
        private const float Frame = 1f / 60f;

        private static int Run(WaterCrossingDetector detector, System.Func<int, float> height, int frames, out float fastest)
        {
            int heard = 0;
            fastest = 0f;
            for (int i = 0; i < frames; i++)
            {
                if (!detector.Sample(height(i), Frame, out float speed, out _)) continue;
                heard++;
                fastest = Mathf.Max(fastest, speed);
            }
            return heard;
        }

        /// <summary>Frames per second to read at, 0 for a different rate every frame.</summary>
        private static readonly int[] Rates = { 30, 60, 100, 110, 120, 144, 165, 240, 500, 1000, 0 };

        /// <summary>
        /// Reads a height over two seconds at a frame rate. A stepped height changes only fifty times a second, as
        /// that of a body moved by physics and drawn where the last step left it.
        /// </summary>
        private static int Watch(System.Func<float, float> height, int rate, bool stepped, out float fastest)
        {
            var detector = new WaterCrossingDetector();
            var random = new System.Random(7);
            int[] varying = { 30, 45, 60, 90, 144, 240, 600, 1000 };
            int heard = 0;
            fastest = 0f;
            for (float time = 0f; time < 2f;)
            {
                float deltaTime = 1f / (rate > 0 ? rate : varying[random.Next(varying.Length)]);
                time += deltaTime;
                float read = stepped ? Mathf.Floor(time * 50f) / 50f : time;
                if (!detector.Sample(height(read), deltaTime, out float speed, out _)) continue;
                heard++;
                fastest = Mathf.Max(fastest, speed);
            }
            return heard;
        }

        [Test]
        public void ADropIsHeardOnceAtAnyFrameRate(
            [ValueSource(nameof(Rates))] int rate, [Values] bool stepped)
        {
            System.Func<float, float> dropped = time => Mathf.Max(-0.1f, 1f - 4.9f * time * time);

            Assert.AreEqual(1, Watch(dropped, rate, stepped, out float speed));
            Assert.That(speed, Is.InRange(3f, 5.5f));
        }

        [Test]
        public void GoingOutAndBackInIsHeardTwiceAtAnyFrameRate(
            [ValueSource(nameof(Rates))] int rate, [Values] bool stepped)
        {
            System.Func<float, float> thrown = time =>
            {
                float flight = time - 0.2f;
                return flight < 0f ? -0.1f : Mathf.Max(-0.1f, -0.1f + 4f * flight - 4.9f * flight * flight);
            };

            Assert.AreEqual(2, Watch(thrown, rate, stepped, out _));
        }

        [Test]
        public void AMoveOrASlowSinkingStaysQuietAtAnyFrameRate(
            [ValueSource(nameof(Rates))] int rate, [Values] bool stepped)
        {
            Assert.AreEqual(0, Watch(time => time < 0.5f ? 2f : -0.1f, rate, stepped, out _), "moved");
            Assert.AreEqual(0, Watch(time => Mathf.Max(-0.1f, 0.1f - 0.3f * time), rate, stepped, out _), "sinking");
        }

        [Test]
        public void BobbingStaysQuietAtAnyFrameRate([ValueSource(nameof(Rates))] int rate, [Values] bool stepped)
        {
            Assert.AreEqual(0, Watch(time => 0.015f * Mathf.Sin(time * 12f), rate, stepped, out _));
        }

        [Test]
        public void AFallIsHeardOnceWithItsSpeed()
        {
            Assert.AreEqual(1, Run(new WaterCrossingDetector(), i => 0.5f - 3f * Frame * i, 30, out float speed));
            Assert.AreEqual(3f, speed, 0.01f);
        }

        [Test]
        public void BobbingAtTheSurfaceStaysQuiet()
        {
            Assert.AreEqual(0, Run(new WaterCrossingDetector(), i => 0.015f * Mathf.Sin(i), 600, out _));
        }

        [Test]
        public void RepeatsAreSpacedOut()
        {
            int heard = Run(new WaterCrossingDetector(), i => i % 2 == 0 ? 0.05f : -0.05f, 60, out _);
            Assert.LessOrEqual(heard, 4);
        }

        [Test]
        public void ASlowSinkingStaysQuiet()
        {
            Assert.AreEqual(0, Run(new WaterCrossingDetector(), i => 0.1f - 0.3f * Frame * i, 60, out _));
        }

        [Test]
        public void BeingMovedIsNotACrossing()
        {
            Assert.AreEqual(0, Run(new WaterCrossingDetector(), i => i < 5 ? 2f : -0.1f, 20, out _));
        }

        [Test]
        public void TheFirstHeightAfterClearingIsOnlyRemembered()
        {
            var detector = new WaterCrossingDetector();
            detector.Sample(0.5f, Frame, out _, out _);
            detector.Clear();
            Assert.IsFalse(detector.Sample(-0.1f, Frame, out _, out _));
        }

        [Test]
        public void APlacementEveryOtherFrameIsNotMeasuredDouble()
        {
            Assert.AreEqual(1, Run(new WaterCrossingDetector(), i => 0.5f - 3f * Frame * (i / 2 * 2), 30, out float speed));
            Assert.AreEqual(3f, speed, 0.01f);
        }

        [Test]
        public void OnlyWhatIsUnderWaterIsCovered()
        {
            var sheet = new GameObject("Water");
            try
            {
                sheet.transform.position = new Vector3(5f, 0.12f, 0f);
                var area = sheet.AddComponent<WaterArea>();
                area.Size = new Vector2(4f, 6f);

                var under = new SurfaceContact { Point = new Vector3(6f, 0f, 2f) };
                Assert.IsTrue(WaterArea.Cover(ref under));
                Assert.AreSame(sheet.transform, under.Second);
                Assert.AreEqual(0.12f, under.Point.y, 1e-4f);

                var above = new SurfaceContact { Point = new Vector3(6f, 0.5f, 2f) };
                var beside = new SurfaceContact { Point = new Vector3(8f, 0f, 2f) };
                Assert.IsFalse(WaterArea.Cover(ref above));
                Assert.IsFalse(WaterArea.Cover(ref beside));
            }
            finally
            {
                Object.DestroyImmediate(sheet);
            }
        }
    }
}
