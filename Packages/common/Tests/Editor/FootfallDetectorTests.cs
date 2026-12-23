using NUnit.Framework;
using UnityEngine;

namespace Yu5h1Lib.Tests
{
    public class FootfallDetectorTests
    {
        private const float Frame = 1f / 60f;
        private const float Stride = 0.4f;

        /// <summary>
        ///   One step in every unit of time: the foot swings ahead through the first half, high, and is carried back
        ///   on the ground through the second.
        /// </summary>
        private static (float height, float ahead) Walking(float phase, float lift)
        {
            phase -= Mathf.Floor(phase);
            return phase < 0.5f
                ? (lift * Mathf.Sin(2f * Mathf.PI * phase), Stride * (4f * phase - 1f))
                : (0f, Stride * (3f - 4f * phase));
        }

        /// <summary>
        ///   The sprint the sample shipped with: the foot brushes the ground while still swinging ahead, rises again
        ///   before it comes down, and rises and settles once more while the body passes over it.
        /// </summary>
        private static (float height, float ahead) Sprinting(float phase, float lift)
        {
            phase -= Mathf.Floor(phase);
            float[] at = { 0f, 0.08f, 0.14f, 0.19f, 0.25f, 0.27f, 0.29f, 0.6f, 0.82f, 0.86f, 0.89f, 0.95f, 1f };
            float[] heights = { 0f, 0.015f, 0.072f, 0.072f, 0.015f, 0.016f, 0.14f, 0.85f, 0.2f, 0.016f, 0.017f, 0.1f, 0f };
            float[] aheads = { 0.24f, 0.08f, 0.02f, 0f, -0.07f, -0.3f, -0.5f, -0.44f, -0.2f, 0.19f, 0.34f, 0.53f, 0.24f };
            int next = 1;
            while (at[next] < phase) next++;
            float share = Mathf.InverseLerp(at[next - 1], at[next], phase);
            return (Mathf.Lerp(heights[next - 1], heights[next], share), Mathf.Lerp(aheads[next - 1], aheads[next], share));
        }

        private static int Count(FootfallDetector detector, System.Func<float, float, (float, float)> gait, float lift,
            float period, int rate)
        {
            var random = new System.Random(7);
            int[] varying = { 30, 45, 60, 90, 144, 240, 600, 1000 };
            int heard = 0;
            float time = 0f;
            // Counting starts and ends in the middle of a swing, so that no step falls on either end.
            float end = 21.6f * period;
            while (time < end)
            {
                float deltaTime = 1f / (rate > 0 ? rate : varying[random.Next(varying.Length)]);
                time += deltaTime;
                (float height, float ahead) = gait(time / period, lift);
                if (detector.Sample(height, ahead, deltaTime, out _) && time > 1.6f * period) heard++;
            }
            return heard;
        }

        [Test]
        public void EachStepIsHeardOnceAtAnyFrameRate(
            [Values(30, 60, 100, 110, 120, 144, 165, 240, 500, 1000, 0)] int rate, [Values(0.55f, 1.1f)] float period)
        {
            Assert.AreEqual(20, Count(new FootfallDetector(), Walking, 0.1f, period, rate));
        }

        [Test]
        public void AFootThatBrushesTheGroundOnItsWayAheadIsHeardOnce(
            [Values(30, 60, 100, 110, 120, 144, 165, 240, 500, 1000, 0)] int rate)
        {
            Assert.AreEqual(20, Count(new FootfallDetector(), Sprinting, 0f, 0.53f, rate));
        }

        [Test]
        public void AFootThatOnlyShiftsStaysQuiet()
        {
            Assert.AreEqual(0, Count(new FootfallDetector(), Walking, 0.03f, 0.55f, 60));
        }

        [Test]
        public void AClearedFootHasToRiseAgain()
        {
            var detector = new FootfallDetector();
            detector.Sample(0.1f, 0f, Frame, out _);
            detector.Sample(0.2f, 0.1f, Frame, out _);
            detector.Clear();
            Assert.IsFalse(detector.Sample(0f, 0.1f, Frame, out _));
        }

        [Test]
        public void ALandingCarriesItsFastestFallAndAFlickerIsNotOne()
        {
            var detector = new LandingDetector();
            detector.Sample(false, -3f, Frame, out _);
            Assert.IsFalse(detector.Sample(true, 0f, Frame, out _));

            for (int i = 0; i < 20; i++) detector.Sample(false, -i * 0.25f, Frame, out _);
            Assert.IsTrue(detector.Sample(true, -2f, Frame, out float speed));
            Assert.AreEqual(4.75f, speed, 0.001f);
            Assert.IsFalse(detector.Sample(true, 0f, Frame, out _));
        }
    }
}
