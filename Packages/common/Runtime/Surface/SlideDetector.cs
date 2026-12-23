using System;
using System.Collections.Generic;
using UnityEngine;

namespace Yu5h1Lib
{
    /// <summary>
    ///   Tells whether something is sliding or rolling over what it touches, from where it is at each read. Speed is
    ///   the distance covered along the surface over the last sixth of a second or so, so it holds steady whether the
    ///   thing is placed more or less often than it is read, and through a change of direction. Starting takes more
    ///   speed than going on does, and a short loss of contact or of speed is bridged.
    /// </summary>
    [Serializable]
    public class SlideDetector
    {
        [SerializeField, Min(0f)] private float _startSpeed = 0.4f;
        [SerializeField, Min(0f)] private float _stopSpeed = 0.15f;
        [SerializeField, Min(0.01f)] private float _windowSeconds = 0.15f;
        [SerializeField, Min(0f), Tooltip("How long a slide goes on without contact or speed before it is over.")]
        private float _holdSeconds = 0.1f;
        [SerializeField, Min(0f), Tooltip("Farther than this from one read to the next is a move, not a slide.")]
        private float _jumpDistance = 1f;

        private readonly Queue<(float time, float travelled)> _samples = new Queue<(float, float)>();
        private Vector3 _position;
        private float _time;
        private float _travelled;
        private float _lost;
        private float _speed;
        private bool _placed;

        public bool IsSliding { get; private set; }

        /// <summary>Takes the next read. True when it was too far from the last one to have been travelled.</summary>
        public bool Sample(Vector3 position, bool touching, Vector3 normal, float deltaTime, out float speed)
        {
            speed = _speed;
            if (deltaTime <= 0f) return false;
            Vector3 step = position - _position;
            bool moved = _placed && step.sqrMagnitude > _jumpDistance * _jumpDistance;
            if (!_placed || moved)
            {
                Clear();
                _position = position;
                _placed = true;
                speed = 0f;
                return moved;
            }

            _position = position;
            _time += deltaTime;
            if (touching) _travelled += Vector3.ProjectOnPlane(step, normal).magnitude;
            while (_samples.Count > 1 && _time - _samples.Peek().time > _windowSeconds) _samples.Dequeue();
            float since = _samples.Count > 0 ? _samples.Peek().travelled : _travelled;
            float measured = (_travelled - since) / _windowSeconds;
            _samples.Enqueue((_time, _travelled));

            if (touching && measured >= (IsSliding ? _stopSpeed : _startSpeed))
            {
                IsSliding = true;
                _speed = measured;
                _lost = 0f;
            }
            else if (IsSliding)
            {
                _lost += deltaTime;
                if (_lost > _holdSeconds)
                {
                    IsSliding = false;
                    _speed = 0f;
                }
            }
            speed = _speed;
            return false;
        }

        public void Clear()
        {
            _samples.Clear();
            _time = _travelled = _lost = _speed = 0f;
            _placed = false;
            IsSliding = false;
        }
    }
}
