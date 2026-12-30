using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using MinMax = Yu5h1Lib.Runtime.MinMax;
using Yu5h1Lib.CameraControl;

namespace Yu5h1Lib.Tests
{
    public class CameraControllerTests
    {
        private GameObject _rig;
        private GameObject _targetObject;
        private CameraController _controller;
        private Camera _camera;

        [SetUp]
        public void SetUp()
        {
            _rig = new GameObject("rig");
            _camera = _rig.AddComponent<Camera>();
            _controller = _rig.AddComponent<CameraController>();
            _targetObject = new GameObject("target");
        }

        [TearDown]
        public void TearDown()
        {
            Object.DestroyImmediate(_rig);
            Object.DestroyImmediate(_targetObject);
        }

        private static void AssertVector(Vector3 expected, Vector3 actual, float tolerance = 1e-4f)
            => Assert.That((expected - actual).magnitude, Is.LessThan(tolerance), $"expected {expected} but was {actual}");

        [Test]
        public void LockedDirectionKeepsItsPlaneWhileFollowing()
        {
            _controller.look.Set(0f, 0f);
            _controller.look.locked = true;
            _controller.distance = 10f;
            _controller.SetTarget(_targetObject.transform);

            _targetObject.transform.position = new Vector3(3f, 2f, 0f);
            _controller.Orbit(new Vector2(40f, 20f));
            _controller.Evaluate(0.016f);

            AssertVector(new Vector3(3f, 2f, -10f), _rig.transform.position);
            Assert.That(Quaternion.Angle(Quaternion.identity, _rig.transform.rotation), Is.LessThan(1e-3f));
        }

        [Test]
        public void FollowContinuesWithoutAnyInput()
        {
            _controller.look.Set(0f, 0f);
            _controller.distance = 5f;
            _controller.SetTarget(_targetObject.transform);
            _controller.Evaluate(0.016f);

            _targetObject.transform.position = new Vector3(0f, 0f, 20f);
            _controller.Evaluate(0.016f);

            AssertVector(new Vector3(0f, 0f, 15f), _rig.transform.position);
        }

        [Test]
        public void SmoothingIsFrameRateIndependent()
        {
            _controller.look.Set(0f, 0f);
            _controller.distance = 5f;
            _controller.follow.smoothing = 5f;
            _controller.SetTarget(_targetObject.transform);
            _controller.Evaluate(0.016f);
            _targetObject.transform.position = new Vector3(10f, 0f, 0f);

            _controller.Evaluate(0.1f);
            var oneStep = _controller.pivot.x;

            _controller.Snap();
            _targetObject.transform.position = Vector3.zero;
            _controller.Evaluate(0.016f);
            _targetObject.transform.position = new Vector3(10f, 0f, 0f);
            for (var i = 0; i < 10; i++)
                _controller.Evaluate(0.01f);

            Assert.That(oneStep, Is.EqualTo(10f * (1f - Mathf.Exp(-0.5f))).Within(1e-3f));
            Assert.That(_controller.pivot.x, Is.EqualTo(oneStep).Within(1e-3f));
        }

        [Test]
        public void OrbitTurnsTheViewAndClampsPitch()
        {
            _controller.look.Set(0f, 0f);
            _controller.Orbit(new Vector2(30f, 500f));

            Assert.That(_controller.look.yaw, Is.EqualTo(30f).Within(1e-4f));
            Assert.That(_controller.look.pitch, Is.EqualTo(-89f).Within(1e-4f));
        }

        [Test]
        public void PanMovesTheFocusPointAlongTheViewAxes()
        {
            _controller.look.Set(90f, 0f);
            _controller.Pan(new Vector2(2f, 3f));

            AssertVector(new Vector3(0f, 3f, -2f), _controller.focusPoint);
        }

        [Test]
        public void PanWhileFollowingEditsTheOffsetInTargetSpace()
        {
            _targetObject.transform.rotation = Quaternion.Euler(0f, 90f, 0f);
            _controller.look.Set(0f, 0f);
            _controller.follow.space = CameraFollow.OffsetSpace.Target;
            _controller.SetTarget(_targetObject.transform);
            _controller.Pan(new Vector2(1f, 0f));

            AssertVector(Vector3.forward, _controller.follow.offset);
            AssertVector(Vector3.right, _controller.follow.goal);

            _targetObject.transform.rotation = Quaternion.identity;
            AssertVector(Vector3.forward, _controller.follow.goal);
        }

        [Test]
        public void ZoomControlsAreSeparateAndClamped()
        {
            _controller.distance = 10f;
            _camera.orthographicSize = 5f;
            _camera.fieldOfView = 60f;

            _controller.Dolly(1000f);
            _controller.ZoomOrthographic(-1000f);
            _controller.AddFieldOfView(1000f);

            Assert.That(_controller.distance, Is.EqualTo(100f));
            Assert.That(_controller.orthographicSize, Is.EqualTo(1f));
            Assert.That(_controller.fieldOfView, Is.EqualTo(120f));
        }

        [Test]
        public void FrameFitsBoundsIntoAnOrthographicView()
        {
            _camera.orthographic = true;
            _camera.aspect = 2f;
            _controller.look.Set(0f, 0f);
            _controller.orthographicSizeRange = new MinMax(0.1f, 100f);

            _controller.Frame(new Bounds(new Vector3(4f, 1f, 0f), new Vector3(20f, 4f, 2f)));

            AssertVector(new Vector3(4f, 1f, 0f), _controller.focusPoint);
            Assert.That(_controller.orthographicSize, Is.EqualTo(5f).Within(1e-4f));
        }

        [Test]
        public void TargetSwitchEasesAndRemovalKeepsThePivot()
        {
            _controller.look.Set(0f, 0f);
            _controller.SetTarget(_targetObject.transform);
            _targetObject.transform.position = new Vector3(6f, 0f, 0f);
            _controller.Evaluate(0.016f);

            _controller.SetTarget(null);
            _controller.Evaluate(0.016f);

            AssertVector(new Vector3(6f, 0f, 0f), _controller.focusPoint);
            AssertVector(new Vector3(6f, 0f, 0f), _controller.pivot);
        }

        [Test]
        public void ResetViewRestoresTheStateFromFirstUse()
        {
            _controller.look.Set(10f, 5f);
            _controller.distance = 8f;
            _controller.focusPoint = new Vector3(1f, 2f, 3f);
            _controller.SetHome();

            _controller.Orbit(new Vector2(50f, 10f));
            _controller.Pan(new Vector2(4f, 4f));
            _controller.Dolly(20f);
            _controller.ResetView();

            Assert.That(_controller.look.yaw, Is.EqualTo(10f).Within(1e-4f));
            Assert.That(_controller.look.pitch, Is.EqualTo(5f).Within(1e-4f));
            Assert.That(_controller.distance, Is.EqualTo(8f));
            AssertVector(new Vector3(1f, 2f, 3f), _controller.focusPoint);
        }

        private static readonly CameraPose OtherPose = new CameraPose
        {
            position = new Vector3(7f, 8f, 9f),
            rotation = Quaternion.Euler(20f, 135f, 0f),
            fieldOfView = 33f,
            orthographicSize = 12f,
            nearClipPlane = 0.05f,
        };

        private void SetLens()
        {
            _camera.fieldOfView = 60f;
            _camera.orthographicSize = 5f;
            _camera.nearClipPlane = 0.3f;
        }

        private void AssertLens(float fieldOfView, float orthographicSize, float nearClipPlane)
        {
            Assert.That(_camera.fieldOfView, Is.EqualTo(fieldOfView).Within(1e-4f));
            Assert.That(_camera.orthographicSize, Is.EqualTo(orthographicSize).Within(1e-4f));
            Assert.That(_camera.nearClipPlane, Is.EqualTo(nearClipPlane).Within(1e-4f));
        }

        private static void AssertPose(CameraPose expected, CameraPose actual)
        {
            AssertVector(expected.position, actual.position);
            Assert.That(Quaternion.Angle(expected.rotation, actual.rotation), Is.LessThan(0.05f));
            Assert.That(actual.fieldOfView, Is.EqualTo(expected.fieldOfView).Within(1e-4f));
            Assert.That(actual.orthographicSize, Is.EqualTo(expected.orthographicSize).Within(1e-4f));
            Assert.That(actual.nearClipPlane, Is.EqualTo(expected.nearClipPlane).Within(1e-4f));
        }

        [Test]
        public void PoseOverride_DrawsTheReturnedPose_AndKeepsTheOwnState()
        {
            foreach (var orthographic in new[] { false, true })
            {
                _controller.poseOverride = null;
                _camera.orthographic = orthographic;
                SetLens();
                _controller.look.Set(10f, 5f);
                _controller.distance = 6f;
                var received = default(CameraPose);
                var receivedTime = 0f;
                _controller.poseOverride = (own, elapsed) =>
                {
                    received = own;
                    receivedTime = elapsed;
                    return OtherPose;
                };

                _controller.Evaluate(0.25f);

                Assert.That(receivedTime, Is.EqualTo(0.25f));
                AssertVector(-(Quaternion.Euler(5f, 10f, 0f) * Vector3.forward) * 6f, received.position);
                Assert.That(received.fieldOfView, Is.EqualTo(60f));
                Assert.That(received.orthographicSize, Is.EqualTo(5f));
                AssertVector(OtherPose.position, _rig.transform.position);
                Assert.That(Quaternion.Angle(OtherPose.rotation, _rig.transform.rotation), Is.LessThan(0.05f));
                AssertLens(33f, 12f, 0.05f);
                AssertPose(OtherPose, _controller.drawnPose);
                Assert.That(_camera.orthographic, Is.EqualTo(orthographic));
                Assert.That(_controller.look.yaw, Is.EqualTo(10f).Within(1e-4f));
                Assert.That(_controller.look.pitch, Is.EqualTo(5f).Within(1e-4f));
                Assert.That(_controller.distance, Is.EqualTo(6f));
                Assert.That(_controller.fieldOfView, Is.EqualTo(60f));
                Assert.That(_controller.orthographicSize, Is.EqualTo(5f));
            }
        }

        [Test]
        public void ClearingThePoseOverride_RestoresTheLens()
        {
            SetLens();
            _controller.Evaluate(0.016f);
            AssertLens(60f, 5f, 0.3f);

            _controller.poseOverride = (own, elapsed) => OtherPose;
            _controller.Evaluate(0.016f);
            _controller.poseOverride = (own, elapsed) => OtherPose;
            _controller.Evaluate(0.016f);
            _controller.poseOverride = null;
            AssertLens(60f, 5f, 0.3f);

            _controller.poseOverride = (own, elapsed) => OtherPose;
            _controller.Evaluate(0.016f);
            _controller.fieldOfView = 45f;
            _controller.SetHome();
            _controller.AddFieldOfView(10f);
            _controller.ZoomOrthographic(2f);
            _controller.ResetView();
            Assert.That(_controller.fieldOfView, Is.EqualTo(45f));
            Assert.That(_controller.orthographicSize, Is.EqualTo(5f));
            AssertLens(33f, 12f, 0.05f);
            _controller.poseOverride = null;
            AssertLens(45f, 5f, 0.3f);

            _camera.fieldOfView = 71f;
            _camera.orthographicSize = 3f;
            _camera.nearClipPlane = 0.2f;
            _controller.Evaluate(0.016f);
            AssertLens(71f, 3f, 0.2f);
        }

        [Test]
        public void DollyPastLimit_IsNotReportedByTheStepThatReachesTheLimit()
        {
            var reported = new List<float>();
            _controller.dollyPastLimit += reported.Add;
            _controller.distanceRange = new MinMax(1f, 5f);
            _controller.distance = 2f;

            _controller.Dolly(-1f);
            Assert.That(reported, Is.Empty);
            _controller.Dolly(-0.5f);
            Assert.That(reported, Is.EqualTo(new[] { -0.5f }));
            Assert.That(_controller.distance, Is.EqualTo(1f));

            reported.Clear();
            _controller.Dolly(10f);
            Assert.That(reported, Is.Empty);
            _controller.Dolly(0.5f);
            Assert.That(reported, Is.EqualTo(new[] { 0.5f }));
            Assert.That(_controller.distance, Is.EqualTo(5f));
        }

        [Test]
        public void DollyPastLimit_ReportsBothDirections_WhenTheRangeIsOnePoint()
        {
            var reported = new List<float>();
            _controller.dollyPastLimit += reported.Add;
            _controller.distanceRange = new MinMax(3f, 3f);

            _controller.Dolly(-0.5f);
            _controller.Dolly(0.5f);
            _controller.Dolly(0f);

            Assert.That(reported, Is.EqualTo(new[] { -0.5f, 0.5f }));
            Assert.That(_controller.distance, Is.EqualTo(3f));
        }

        [Test]
        public void DistanceSmoothing_EasesTheDrawnDistance()
        {
            float Drawn() => -_rig.transform.position.z;
            void DrawAt(float distance)
            {
                _controller.distance = distance;
                _controller.Snap();
                _controller.Evaluate(0.016f);
            }

            _controller.look.Set(0f, 0f);
            _controller.distance = 4f;
            _controller.SetHome();
            _controller.distanceSmoothing = 5f;
            _controller.Evaluate(0.016f);
            Assert.That(Drawn(), Is.EqualTo(4f).Within(1e-4f), "first evaluation");

            _controller.distance = 8f;
            _controller.Evaluate(0.1f);
            Assert.That(Drawn(), Is.EqualTo(4f + 4f * (1f - Mathf.Exp(-0.5f))).Within(1e-3f));
            _controller.Snap();
            _controller.Evaluate(0.001f);
            Assert.That(Drawn(), Is.EqualTo(8f).Within(1e-4f), "Snap");

            _controller.ResetView();
            _controller.Evaluate(0.001f);
            Assert.That(Drawn(), Is.EqualTo(4f).Within(1e-4f), "ResetView");

            DrawAt(8f);
            _rig.transform.position = new Vector3(0f, 0f, -6f);
            _controller.AlignToCamera(Vector3.zero);
            _controller.Evaluate(0.001f);
            Assert.That(Drawn(), Is.EqualTo(6f).Within(1e-4f), "AlignToCamera");

            _controller.poseOverride = (own, elapsed) => own;
            DrawAt(8f);
            _controller.distance = 2f;
            _controller.Evaluate(0.01f);
            Assert.That(Drawn(), Is.GreaterThan(7f));
            _controller.poseOverride = null;
            _controller.Evaluate(0.001f);
            Assert.That(Drawn(), Is.EqualTo(2f).Within(1e-4f), "clearing the pose override");

            _controller.distanceSmoothing = 0f;
            _controller.distance = 9f;
            _controller.Evaluate(0.001f);
            Assert.That(Drawn(), Is.EqualTo(9f).Within(1e-4f), "no smoothing");
        }

        [Test]
        public void EvaluateZero_Repeats_WithoutAdvancing()
        {
            var calls = 0;
            _controller.poseOverride = (own, elapsed) =>
            {
                var pose = OtherPose;
                pose.position = new Vector3(++calls, 0f, 0f);
                return pose;
            };
            _controller.Evaluate(0f);
            _controller.Evaluate(0f);
            Assert.That(calls, Is.EqualTo(2));
            AssertVector(new Vector3(2f, 0f, 0f), _rig.transform.position);
            AssertVector(new Vector3(2f, 0f, 0f), _controller.drawnPose.position);

            var blend = new CameraPoseBlend();
            var ownPosition = Vector3.zero;
            calls = 0;
            _controller.poseOverride = (own, elapsed) =>
            {
                calls++;
                ownPosition = own.position;
                return blend.Apply(OtherPose, elapsed);
            };
            _controller.look.Set(0f, 0f);
            _controller.distance = 4f;
            _controller.follow.smoothing = 5f;
            _controller.distanceSmoothing = 5f;
            _controller.SetTarget(_targetObject.transform, true);
            _controller.Evaluate(0.016f);
            var from = OtherPose;
            from.position = Vector3.zero;
            blend.Begin(from, OtherPose, 1f);
            _targetObject.transform.position = new Vector3(10f, 0f, 0f);
            _controller.distance = 8f;
            _controller.Evaluate(0.1f);
            var pivot = _controller.pivot;
            var steppedOwnPosition = ownPosition;
            var drawn = _controller.drawnPose;

            _controller.Evaluate(0f);
            _controller.Evaluate(0f);

            Assert.That(calls, Is.EqualTo(4));
            AssertVector(pivot, _controller.pivot);
            AssertVector(steppedOwnPosition, ownPosition);
            AssertPose(drawn, _controller.drawnPose);
            AssertVector(drawn.position, _rig.transform.position);

            _controller.Evaluate(0.1f);
            Assert.That((ownPosition - steppedOwnPosition).magnitude, Is.GreaterThan(0.1f), "time does advance it");
            Assert.That((_controller.drawnPose.position - drawn.position).magnitude, Is.GreaterThan(0.1f));

            _controller.follow.smoothing = 0f;
            _targetObject.transform.position = new Vector3(20f, 0f, 0f);
            _controller.Evaluate(0f);
            AssertVector(new Vector3(20f, 0f, 0f), _controller.pivot);
        }
    }
}
