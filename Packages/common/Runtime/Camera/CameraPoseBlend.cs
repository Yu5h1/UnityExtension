using System;
using UnityEngine;

namespace Yu5h1Lib.CameraControl
{
    /// <summary>
    /// A transition between two <see cref="CameraPose"/>s that keeps up with a moving destination. <see cref="Begin"/>
    /// records how far the start is from the destination; <see cref="Apply"/> shrinks that difference to zero and adds
    /// what is left to the destination as it is now. Starting again from the pose on screen therefore continues without
    /// a jump.
    /// </summary>
    /// <remarks>
    /// It reads no time, input or camera: whoever decides the picture passes the time in and writes the result. While it
    /// runs the near clip plane is the smaller of the start's and the destination's. The rotation difference is kept as
    /// Euler angles, so two level poses stay level all the way even when the destination turns or tilts meanwhile.
    /// </remarks>
    public sealed class CameraPoseBlend
    {
        private Vector3 _position;
        private Vector3 _euler;
        private float _fieldOfView;
        private float _orthographicSize;
        private float _nearClipPlane;
        private float _seconds;
        private float _time;
        private Func<float, float> _ease;

        public bool isActive { get; private set; }

        /// <summary>
        /// Starts a transition from <paramref name="from"/> to <paramref name="target"/>. 0 seconds cuts.
        /// <paramref name="ease"/> maps progress from 0 to 1; without it the progress is eased by 3t² − 2t³.
        /// </summary>
        public void Begin(CameraPose from, CameraPose target, float seconds, Func<float, float> ease = null)
        {
            var fromEuler = from.rotation.eulerAngles;
            var targetEuler = target.rotation.eulerAngles;
            _position = from.position - target.position;
            _euler = new Vector3(
                Mathf.DeltaAngle(targetEuler.x, fromEuler.x),
                Mathf.DeltaAngle(targetEuler.y, fromEuler.y),
                Mathf.DeltaAngle(targetEuler.z, fromEuler.z));
            _fieldOfView = from.fieldOfView - target.fieldOfView;
            _orthographicSize = from.orthographicSize - target.orthographicSize;
            _nearClipPlane = from.nearClipPlane;
            _seconds = seconds;
            _time = 0f;
            _ease = ease;
            isActive = seconds > 0f;
        }

        /// <summary>
        /// Advances by <paramref name="elapsed"/>, the time since the last call rather than since the start, and returns
        /// the pose between the start and <paramref name="target"/>. 0 returns the same point again. Once the time is up,
        /// or when nothing was begun, it returns <paramref name="target"/> unchanged.
        /// </summary>
        public CameraPose Apply(CameraPose target, float elapsed)
        {
            if (!isActive)
                return target;
            _time += Mathf.Max(0f, elapsed);
            var progress = Mathf.Clamp01(_time / _seconds);
            if (progress >= 1f)
            {
                isActive = false;
                return target;
            }
            var remaining = 1f - (_ease != null ? _ease(progress) : progress * progress * (3f - 2f * progress));
            target.position += _position * remaining;
            target.rotation = Quaternion.Euler(target.rotation.eulerAngles + _euler * remaining);
            target.fieldOfView += _fieldOfView * remaining;
            target.orthographicSize += _orthographicSize * remaining;
            target.nearClipPlane = Mathf.Min(_nearClipPlane, target.nearClipPlane);
            return target;
        }

        /// <summary>Drops the transition; the next <see cref="Apply"/> returns its target unchanged.</summary>
        public void Cancel() => isActive = false;
    }
}
