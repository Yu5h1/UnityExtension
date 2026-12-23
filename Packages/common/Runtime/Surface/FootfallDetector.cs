using System;
using UnityEngine;

namespace Yu5h1Lib
{
    /// <summary>
    ///   Finds the moments one foot is set down, from the height of its sole and how far ahead of the body it is: it
    ///   has risen past the lift height while moving ahead, and has then come down near the ground while no longer
    ///   moving ahead. A foot that brushes the ground on its way forward, one that rises and settles while the body
    ///   passes over it and one that only shifts below the lift height stay quiet. It needs no animation events.
    /// </summary>
    [Serializable]
    public class FootfallDetector
    {
        [SerializeField, Min(0f), Tooltip("Height of the sole above the ground at or under which it counts as set down.")]
        private float _contactHeight = 0.02f;
        [SerializeField, Min(0f), Tooltip("Height the sole has to reach on its way ahead before it can be set down again.")]
        private float _liftHeight = 0.05f;

        private bool _sampled;
        private bool _lifted;
        private float _height;
        private float _ahead;
        private float _fallSpeed;

        /// <summary>
        ///   Takes the next height of the sole and how far the foot is ahead of the body, measured the way the body is
        ///   going. True once per step, with the fastest the foot fell on its way down.
        /// </summary>
        public bool Sample(float height, float ahead, float deltaTime, out float speed)
        {
            speed = 0f;
            if (deltaTime <= 0f) return false;
            bool advancing = _sampled && ahead > _ahead;
            float velocity = _sampled ? (height - _height) / deltaTime : 0f;
            _sampled = true;
            _height = height;
            _ahead = ahead;
            if (advancing && height >= _liftHeight) _lifted = true;
            if (!_lifted) return false;
            _fallSpeed = Mathf.Max(_fallSpeed, -velocity);
            if (advancing || height > _contactHeight) return false;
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
