using NUnit.Framework;
using UnityEngine;
using Yu5h1Lib.CameraControl;

namespace Yu5h1Lib.Tests
{
    public class CameraPoseBlendTests
    {
        private static CameraPose Pose(Vector3 position, Quaternion rotation, float fieldOfView = 60f,
            float orthographicSize = 5f, float nearClipPlane = 0.3f)
            => new CameraPose
            {
                position = position,
                rotation = rotation,
                fieldOfView = fieldOfView,
                orthographicSize = orthographicSize,
                nearClipPlane = nearClipPlane,
            };

        private static void AssertPose(CameraPose expected, CameraPose actual)
        {
            Assert.That((expected.position - actual.position).magnitude, Is.LessThan(1e-4f),
                $"expected {expected.position} but was {actual.position}");
            Assert.That(Quaternion.Angle(expected.rotation, actual.rotation), Is.LessThan(0.05f));
            Assert.That(actual.fieldOfView, Is.EqualTo(expected.fieldOfView).Within(1e-3f));
            Assert.That(actual.orthographicSize, Is.EqualTo(expected.orthographicSize).Within(1e-4f));
            Assert.That(actual.nearClipPlane, Is.EqualTo(expected.nearClipPlane).Within(1e-4f));
        }

        [Test]
        public void EndsExactlyOnTheTarget()
        {
            var rotation = Quaternion.Euler(10f, 20f, 0f);
            var from = Pose(Vector3.zero, rotation);
            var target = Pose(new Vector3(10f, 0f, 0f), rotation, 40f, 9f, 0.05f);
            var blend = new CameraPoseBlend();

            blend.Begin(from, target, 1f);
            AssertPose(Pose(Vector3.zero, rotation, 60f, 5f, 0.05f), blend.Apply(target, 0f));
            var quarter = blend.Apply(target, 0.25f);
            Assert.That(quarter.position.x, Is.EqualTo(1.5625f).Within(1e-4f));
            Assert.That(quarter.orthographicSize, Is.EqualTo(5.625f).Within(1e-4f));
            Assert.That(Quaternion.Angle(rotation, quarter.rotation), Is.LessThan(0.05f));

            target.position = new Vector3(20f, 0f, 0f);
            var half = blend.Apply(target, 0.25f);
            Assert.That(half.position.x, Is.EqualTo(15f).Within(1e-4f));
            Assert.That(half.orthographicSize, Is.EqualTo(7f).Within(1e-4f));
            Assert.That(Quaternion.Angle(rotation, half.rotation), Is.LessThan(0.05f));
            Assert.That(blend.isActive, Is.True);

            AssertPose(target, blend.Apply(target, 0.6f));
            Assert.That(blend.isActive, Is.False);

            blend.Begin(from, target, 1f, t => t);
            Assert.That(blend.Apply(target, 0.25f).position.x, Is.EqualTo(5f).Within(1e-4f));
        }

        [Test]
        public void InterruptedBlend_ContinuesFromTheDrawnPose()
        {
            var first = Pose(Vector3.zero, Quaternion.identity);
            var second = Pose(new Vector3(10f, 0f, 0f), Quaternion.Euler(30f, 170f, 0f), 40f, 9f);
            var third = Pose(new Vector3(-5f, 3f, 0f), Quaternion.Euler(-20f, -150f, 0f), 75f, 2f);
            var blend = new CameraPoseBlend();
            blend.Begin(first, second, 1f);
            var drawn = blend.Apply(second, 0.3f);

            blend.Begin(drawn, third, 0.5f);

            AssertPose(drawn, blend.Apply(third, 0f));
            var between = blend.Apply(third, 0.25f);
            Assert.That(Vector3.Dot(between.rotation * Vector3.right, Vector3.up), Is.EqualTo(0f).Within(1e-4f), "stays level");
            AssertPose(third, blend.Apply(third, 0.25f));
        }

        [Test]
        public void ZeroSeconds_Cuts()
        {
            var from = Pose(Vector3.zero, Quaternion.identity);
            var target = Pose(new Vector3(10f, 0f, 0f), Quaternion.Euler(0f, 90f, 0f), 40f, 9f, 0.6f);
            var blend = new CameraPoseBlend();

            blend.Begin(from, target, 0f);

            Assert.That(blend.isActive, Is.False);
            AssertPose(target, blend.Apply(target, 0f));
        }
    }
}
