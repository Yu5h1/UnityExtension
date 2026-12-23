using System;
using UnityEngine;

namespace Yu5h1Lib
{
    /// <summary>
    ///   Finds the moments one foot is set down from the height of its sole alone: it has risen past the lift
    ///   height, come back near the ground and stopped falling. It needs no animation events, and a foot that only
    ///   shifts below the lift height stays quiet.
    /// </summary>
    [Serializable]
    public class FootfallDetector
    {
        [SerializeField, Min(0f), Tooltip("Height of the sole above the ground at or under which it counts as set down.")]
        private float _contactHeight = 0.02f;
        [SerializeField, Min(0f), Tooltip("Height the sole has to reach before it can be set down again.")]
        private float _liftHeight = 0.05f;
        [SerializeField, Min(0f), Tooltip("Downward speed under which the fall counts as stopped.")]
        private float _stoppedSpeed = 0.1f;

        private bool _sampled;
        private bool _lifted;
        private float _height;
        private float _fallSpeed;

        /// <summary>Takes the next height. True once per step, with the fastest the foot fell on its way down.</summary>
        public bool Sample(float height, float deltaTime, out float speed)
        {
            speed = 0f;
            if (deltaTime <= 0f) return false;
            float velocity = _sampled ? (height - _height) / deltaTime : 0f;
            _sampled = true;
            _height = height;
            if (height >= _liftHeight) _lifted = true;
            if (!_lifted) return false;
            _fallSpeed = Mathf.Max(_fallSpeed, -velocity);
            if (height > _contactHeight || velocity < -_stoppedSpeed) return false;
            speed = _fallSpeed;
            _lifted = false;
            _fallSpeed = 0f;
            return true;
        }

        /// <summary>Forgets what it has seen, for a body that was moved rather than walked.</summary>
        public void Clear()
        {
            _sampled = false;
            _lifted = false;
            _fallSpeed = 0f;
        }
    }
}
