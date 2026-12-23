using System;
using UnityEngine;

namespace Yu5h1Lib
{
    /// <summary>
    ///   Finds landings from a grounded flag and a vertical velocity. A body off the ground for less than the minimum
    ///   air time does not land, so a flag that flickers under a correction stays quiet.
    /// </summary>
    [Serializable]
    public class LandingDetector
    {
        [SerializeField, Min(0f)] private float _minimumAirTime = 0.15f;

        private float _airTime;
        private float _fallSpeed;

        /// <summary>Takes the next state. True on the landing, with the fastest the body fell while airborne.</summary>
        public bool Sample(bool grounded, float verticalVelocity, float deltaTime, out float speed)
        {
            speed = 0f;
            if (!grounded)
            {
                _airTime += deltaTime;
                _fallSpeed = Mathf.Max(_fallSpeed, -verticalVelocity);
                return false;
            }

            bool landed = _airTime > 0f && _airTime >= _minimumAirTime;
            speed = landed ? _fallSpeed : 0f;
            Clear();
            return landed;
        }

        public void Clear()
        {
            _airTime = 0f;
            _fallSpeed = 0f;
        }
    }
}
