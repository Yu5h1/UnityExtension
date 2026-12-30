using System;
using UnityEngine;

namespace Yu5h1Lib.CameraControl
{
    /// <summary>
    /// How a shot travels from where the picture was to where it is going. Both reach the same picture and differ only
    /// while the destination moves.
    /// </summary>
    public enum CameraShotStart
    {
        /// <summary>The difference to the destination shrinks to zero, so it keeps up from the first step.</summary>
        Offset,
        /// <summary>The start stays where it was, and the way from there to the destination as it is now is covered.</summary>
        Fixed,
    }

    /// <summary>
    /// How long one move of a shot takes. The default value cuts at once.
    /// </summary>
    public struct CameraShotTiming
    {
        /// <summary>Time to wait before moving, counted with the delay time of <see cref="CameraShotPlayer.Evaluate"/>.</summary>
        public float delay;
        /// <summary>Time the move takes, counted with the move time of <see cref="CameraShotPlayer.Evaluate"/>. 0 cuts.</summary>
        public float duration;
        public CameraShotStart start;
        /// <summary>Maps progress from 0 to 1; without it the move is linear.</summary>
        public Func<float, float> ease;
    }

    /// <summary>
    /// A consumer's own way of mixing a move. <paramref name="start"/> is the picture the move began at,
    /// <paramref name="drawn"/> the one drawn last and <paramref name="target"/> the destination as it is now.
    /// </summary>
    public delegate CameraPose CameraShotMix(CameraPose start, CameraPose drawn, CameraPose target, float progress);

    /// <summary>
    /// Moves to a picture, stays there, says when it has arrived and goes back. It draws nothing itself: a consumer asks
    /// it for the picture from <see cref="CameraController.poseOverride"/>. It reads no time, input or camera, and whether
    /// a shot may be skipped or who starts one is the consumer's decision.
    /// </summary>
    /// <remarks>
    /// The last call wins: <see cref="Play"/> and <see cref="Return"/> replace whatever is running, and what was replaced
    /// is never notified. A notification is raised from inside <see cref="Evaluate"/> after the state has changed, so
    /// starting the next shot there is safe.
    /// </remarks>
    public sealed class CameraShotPlayer
    {
        private enum State { Idle, Moving, Holding }

        private readonly CameraPoseBlend _blend = new CameraPoseBlend();
        private State _state;
        private Func<CameraPose> _target;
        private CameraShotTiming _timing;
        private CameraShotMix _mix;
        private Action _completed;
        private CameraPose _start;
        private CameraPose _pose;
        private float _waited;
        private float _time;
        private bool _started;

        /// <summary>Whether a shot decides the picture: moving to one, holding it or returning from it.</summary>
        public bool isActive => _state != State.Idle;

        /// <summary>Whether it is waiting or on its way, to a shot or back.</summary>
        public bool isTransitioning => _state == State.Moving;

        /// <summary>
        /// Moves from the picture drawn last to <paramref name="target"/>, which is asked again on every advancing step so
        /// that a moving one can be followed. Once there it keeps the picture it arrived at, without asking any more, until
        /// <see cref="Return"/>, <see cref="Cancel"/> or the next call of this method.
        /// </summary>
        public void Play(Func<CameraPose> target, CameraShotTiming timing, Action arrived = null, CameraShotMix mix = null)
        {
            if (target == null)
                throw new ArgumentNullException(nameof(target));
            Begin(target, timing, arrived, mix);
        }

        /// <summary>
        /// Moves from the picture drawn last back to the base pose passed to <see cref="Evaluate"/>, whether or not a shot
        /// is running. Afterwards <see cref="isActive"/> is false.
        /// </summary>
        public void Return(CameraShotTiming timing, Action returned = null, CameraShotMix mix = null)
            => Begin(null, timing, returned, mix);

        /// <summary>Gives the picture back to the base pose at once, without notifying anyone.</summary>
        public void Cancel()
        {
            _state = State.Idle;
            _target = null;
            _mix = null;
            _completed = null;
            _blend.Cancel();
        }

        /// <summary>
        /// The picture to draw. <paramref name="basePose"/> is the consumer's usual one, returned while no shot runs and
        /// used as the destination of a return. <paramref name="drawnPose"/> is what was drawn last, where a new move
        /// starts. <paramref name="delayDelta"/> advances a wait and <paramref name="moveDelta"/> a move, so that the two
        /// can run on different clocks; the step that ends a wait does not move yet. With neither, the same picture comes
        /// back and no target is asked.
        /// </summary>
        public CameraPose Evaluate(CameraPose basePose, CameraPose drawnPose, float delayDelta, float moveDelta)
        {
            if (_state == State.Idle)
                return basePose;
            if (_state == State.Holding)
                return _pose;
            if (!_started)
            {
                _waited += Mathf.Max(0f, delayDelta);
                if (_waited < _timing.delay)
                    return drawnPose;
                _started = true;
                _start = drawnPose;
                _pose = drawnPose;
                moveDelta = 0f;
            }
            else if (!(moveDelta > 0f))
                return _pose;
            else
                _time += moveDelta;

            var returning = _target == null;
            var target = returning ? basePose : _target();
            var progress = _timing.duration > 0f ? Mathf.Clamp01(_time / _timing.duration) : 1f;
            if (progress < 1f)
            {
                _pose = Mix(drawnPose, target, progress, moveDelta);
                return _pose;
            }

            _pose = target;
            var completed = _completed;
            Cancel();
            if (!returning)
                _state = State.Holding;
            completed?.Invoke();
            return target;
        }

        private void Begin(Func<CameraPose> target, CameraShotTiming timing, Action completed, CameraShotMix mix)
        {
            Cancel();
            _state = State.Moving;
            _target = target;
            _timing = timing;
            _completed = completed;
            _mix = mix;
            _waited = 0f;
            _time = 0f;
            _started = false;
        }

        private CameraPose Mix(CameraPose drawnPose, CameraPose target, float progress, float moveDelta)
        {
            var ease = _timing.ease;
            if (_mix != null)
                return _mix(_start, drawnPose, target, ease != null ? ease(progress) : progress);
            if (_timing.start == CameraShotStart.Offset)
            {
                if (!_blend.isActive)
                    _blend.Begin(_start, target, _timing.duration, ease ?? Linear);
                return _blend.Apply(target, moveDelta);
            }
            var eased = ease != null ? ease(progress) : progress;
            return new CameraPose
            {
                position = Vector3.LerpUnclamped(_start.position, target.position, eased),
                rotation = Quaternion.SlerpUnclamped(_start.rotation, target.rotation, eased),
                fieldOfView = Mathf.LerpUnclamped(_start.fieldOfView, target.fieldOfView, eased),
                orthographicSize = Mathf.LerpUnclamped(_start.orthographicSize, target.orthographicSize, eased),
                nearClipPlane = Mathf.Min(_start.nearClipPlane, target.nearClipPlane),
            };
        }

        private static float Linear(float progress) => progress;
    }
}
