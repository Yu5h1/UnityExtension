using System;
using System.Collections.Generic;
using UnityEngine;

namespace Yu5h1Lib
{
    /// <summary>
    /// Owns the speed of the whole world. Whoever wants to slow or pause it asks for a <see cref="Request"/> and releases
    /// that request when done; nobody writes <see cref="Time.timeScale"/> directly.
    /// <para>The slowest active request decides, so a pause (speed 0) always wins, and releasing it returns to whatever the
    /// other requests still ask for. Without requests the world runs at speed 1.</para>
    /// <para><see cref="Time.fixedDeltaTime"/> is multiplied by the same speed, which keeps the number of physics steps per
    /// second of real time. The step in use when the first request is made counts as the normal one and is put back after
    /// the last release. A stopped world keeps the step it had, because a step of 0 is not valid.</para>
    /// <para>Time is written only when a request is made, changed or released. Resets automatically on entering Play Mode.
    /// Main thread only.</para>
    /// </summary>
    public static class WorldTime
    {
        private static readonly List<Request> _requests = new List<Request>();
        private static float _normalStep;
        private static float _stoppedSince;
        private static float _stoppedTotal;

        /// <summary>Speed the active requests add up to, 1 without any.</summary>
        public static float Scale { get; private set; } = 1f;

        /// <summary>True while the world stands still.</summary>
        public static bool IsPaused => Scale == 0f;

        /// <summary>
        /// Real time in seconds that stands still while the world is paused and ignores slow motion. Use it for durations
        /// a player experiences, such as how long slow motion lasts. Menus and loading screens, which have to go on during
        /// a pause, use <see cref="Time.unscaledTime"/> instead.
        /// </summary>
        public static float UnpausedTime => (IsPaused ? _stoppedSince : Time.unscaledTime) - _stoppedTotal;

        /// <summary>Asks for a speed between 0 and 1. Set <see cref="Request.Scale"/> on the result to change it gradually.</summary>
        public static Request Slow(float scale)
        {
            if (_requests.Count == 0) _normalStep = Time.fixedDeltaTime;
            var request = new Request(scale);
            _requests.Add(request);
            Apply();
            return request;
        }

        /// <summary>Stops the world until the result is released.</summary>
        public static Request Pause() => Slow(0f);

        /// <summary>
        /// Releases every request, for moments that end everything at once such as changing the scene. Requests held
        /// elsewhere become inactive; releasing or changing them afterwards does nothing.
        /// </summary>
        public static void ReleaseAll()
        {
            if (_requests.Count == 0) return;
            _requests.Clear();
            Apply();
        }

        private static void Apply()
        {
            float scale = 1f;
            foreach (Request request in _requests) scale = Mathf.Min(scale, request.Scale);

            if (scale == 0f && !IsPaused) _stoppedSince = Time.unscaledTime;
            if (scale != 0f && IsPaused) _stoppedTotal += Time.unscaledTime - _stoppedSince;

            Scale = scale;
            Time.timeScale = scale;
            if (scale > 0f) Time.fixedDeltaTime = _normalStep * scale;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetState()
        {
            _requests.Clear();
            Scale = 1f;
            _stoppedSince = 0f;
            _stoppedTotal = 0f;
        }

        /// <summary>One caller's wish for the speed of the world. It counts until it is released.</summary>
        public sealed class Request : IDisposable
        {
            private float _scale;

            internal Request(float scale) => _scale = Mathf.Clamp01(scale);

            /// <summary>False once released, by its owner or by <see cref="ReleaseAll"/>.</summary>
            public bool IsActive => _requests.Contains(this);

            /// <summary>The speed asked for, kept between 0 and 1. No effect on the world once released.</summary>
            public float Scale
            {
                get => _scale;
                set
                {
                    _scale = Mathf.Clamp01(value);
                    if (IsActive) Apply();
                }
            }

            /// <summary>Takes this request back. Releasing twice does nothing.</summary>
            public void Release()
            {
                if (_requests.Remove(this)) Apply();
            }

            void IDisposable.Dispose() => Release();
        }
    }
}
