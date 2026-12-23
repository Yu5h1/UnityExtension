using System;
using UnityEngine;

namespace Yu5h1Lib
{
    /// <summary>
    ///   Finds something going through a water surface from how high above it the thing is. Resting or bobbing at
    ///   the surface stays quiet: it has to get clear of the surface by the band on the other side, fast enough, and
    ///   not too soon after the last crossing. A change too great to have been travelled is a move, not a crossing.
    ///   Speed is measured over the last tenth of a second or so rather than from one read to the next, so neither
    ///   an uneven frame rate nor a thing placed less often than it is read is taken for much faster than it went.
    /// </summary>
    [Serializable]
    public class WaterCrossingDetector
    {
        /// <summary>The shortest time a speed is measured over.</summary>
        private const float Window = 0.05f;

        [SerializeField, Min(0f)] private float _band = 0.02f;
        [SerializeField, Min(0f)] private float _minimumSpeed = 1f;
        [SerializeField, Min(0f)] private float _minimumInterval = 0.3f;
        [SerializeField, Min(0f)] private float _maximumSpeed = 30f;

        private int _side;
        private float _height;
        private float _recent;
        private float _recentAge;
        private float _older;
        private float _olderAge;
        private float _quiet;

        /// <summary>Takes the next height. True on a crossing, with its speed and whether it went into the water.</summary>
        public bool Sample(float height, float deltaTime, out float speed, out bool entering)
        {
            speed = 0f;
            entering = false;
            if (deltaTime <= 0f) return false;
            float step = Mathf.Abs(height - _height) / Mathf.Max(deltaTime, Window);
            if (_side == 0 || step > _maximumSpeed)
            {
                Place(height);
                return false;
            }

            _height = height;
            _quiet -= deltaTime;
            _recentAge += deltaTime;
            _olderAge += deltaTime;
            float measured = Mathf.Max(step, Mathf.Abs(height - _older) / Mathf.Max(_olderAge, Window));
            if (_recentAge >= Window)
            {
                _older = _recent;
                _olderAge = _recentAge;
                _recent = height;
                _recentAge = 0f;
            }

            int side = height > _band ? 1 : height < -_band ? -1 : _side;
            if (side == _side) return false;
            _side = side;
            if (measured < _minimumSpeed || _quiet > 0f) return false;

            _quiet = _minimumInterval;
            speed = measured;
            entering = side < 0;
            return true;
        }

        public void Clear()
        {
            _side = 0;
            _quiet = 0f;
        }

        private void Place(float height)
        {
            _side = height > 0f ? 1 : -1;
            _height = _recent = _older = height;
            _recentAge = _olderAge = 0f;
        }
    }
}
