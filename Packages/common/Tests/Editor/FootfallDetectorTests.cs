using NUnit.Framework;
using UnityEngine;

namespace Yu5h1Lib.Tests
{
    public class FootfallDetectorTests
    {
        private const float Frame = 1f / 60f;

        private static int Count(FootfallDetector detector, int steps, float lift, int framesPerStep)
        {
            int heard = 0;
            for (int i = 0; i <= steps * framesPerStep; i++)
            {
                float height = lift * Mathf.Max(0f, Mathf.Sin(2f * Mathf.PI * i / framesPerStep));
                if (detector.Sample(height, Frame, out _)) heard++;
            }
            return heard;
        }

        [TestCase(0.1f, 64)]
        [TestCase(0.2f, 32)]
        [TestCase(0.3f, 16)]
        public void EachStepIsHeardOnce(float lift, int framesPerStep)
        {
            Assert.AreEqual(20, Count(new FootfallDetector(), 20, lift, framesPerStep));
        }

        [Test]
        public void AFootThatOnlyShiftsStaysQuiet()
        {
            Assert.AreEqual(0, Count(new FootfallDetector(), 20, 0.03f, 32));
        }

        [Test]
        public void AClearedFootHasToRiseAgain()
        {
            var detector = new FootfallDetector();
            detector.Sample(0.2f, Frame, out _);
            detector.Clear();
            Assert.IsFalse(detector.Sample(0f, Frame, out _));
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
