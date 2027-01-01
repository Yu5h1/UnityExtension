// Owns one persistent DOTween timeline per scalar handle and advances only this runner's handles.
using System;
using System.Collections.Generic;
using DG.Tweening;

namespace Yu5h1Lib.Motion
{
    /// <summary>Runs single-cycle float and double tweens on the Unity main thread. Call Tick from the host.</summary>
    public sealed class DOTweenRunner : Tween.IRunner
    {
        private readonly List<Handle> _handles = new List<Handle>();
        private readonly List<Handle> _frame = new List<Handle>();
        private bool _ticking;

        /// <inheritdoc />
        public Tween.IHandle<T> Create<T>(object target, Tween.ISettings settings, T from, T to,
            Action<T> apply, Func<T> read = null)
        {
            if (settings == null)
                throw new ArgumentNullException(nameof(settings));
            if (apply == null)
                throw new ArgumentNullException(nameof(apply));
            if (!Finite(settings.Duration) || settings.Duration <= 0)
                throw new ArgumentOutOfRangeException(nameof(settings.Duration));
            if (!Finite(settings.Delay) || settings.Delay < 0)
                throw new ArgumentOutOfRangeException(nameof(settings.Delay));
            if (settings.Cycles != 1)
                throw new ArgumentOutOfRangeException(nameof(settings.Cycles), "Only one cycle is supported.");

            Easing.Evaluate(settings.Ease, 0);
            if (typeof(T) == typeof(double))
                return (Tween.IHandle<T>)(object)new Scalar<double>(this, target, settings,
                    (double)(object)from, (double)(object)to, (Action<double>)(object)apply, x => x, x => x);
            if (typeof(T) == typeof(float))
                return (Tween.IHandle<T>)(object)new Scalar<float>(this, target, settings,
                    (float)(object)from, (float)(object)to, (Action<float>)(object)apply, x => x, x => (float)x);
            throw new NotSupportedException($"DOTweenRunner requires a float or double, received {typeof(T)}.");
        }

        private static bool Finite(double value) => !double.IsNaN(value) && !double.IsInfinity(value);

        /// <inheritdoc />
        public void PauseByTarget(object target)
        {
            if (target == null)
                return;
            foreach (var handle in _handles)
                if (ReferenceEquals(handle.Target, target))
                    handle.Pause();
        }

        /// <inheritdoc />
        public void StopByTarget(object target)
        {
            if (target == null)
                return;
            for (int i = _handles.Count - 1; i >= 0; i--)
                if (ReferenceEquals(_handles[i].Target, target))
                    _handles[i].Stop();
        }

        /// <summary>Advances both clocks by the same interval in seconds.</summary>
        public void Tick(double dt) => Tick(dt, dt);

        /// <summary>Advances the handles playing at frame start using the host's scaled and unscaled intervals.</summary>
        public void Tick(double scaled, double unscaled)
        {
            if (_ticking)
                throw new InvalidOperationException("Cannot tick recursively from a tween callback.");

            _ticking = true;
            try
            {
                foreach (var handle in _handles)
                    if (handle.IsPlaying)
                        _frame.Add(handle);
                foreach (var handle in _frame)
                    handle.Advance(handle.Unscaled ? unscaled : scaled);
            }
            finally
            {
                _frame.Clear();
                _ticking = false;
            }
        }

        private abstract class Handle : Tween.IHandle
        {
            private readonly DOTweenRunner _runner;
            private readonly double _duration;
            private readonly double _delay;
            private double _remaining;
            private DG.Tweening.Tweener _timeline;
            private float _amount;

            protected Handle(DOTweenRunner runner, object target, Tween.ISettings settings)
            {
                _runner = runner;
                Target = target;
                Unscaled = settings.UnscaledTime;
                _duration = settings.Duration;
                _remaining = _delay = settings.Delay;
            }

            public object Target { get; private set; }
            public bool Unscaled { get; }
            public bool IsValid => _timeline != null;
            public bool IsPlaying => IsValid && _timeline.IsPlaying();
            public bool IsBackwards { get; private set; }
            public double Position { get; private set; }
            public event Action Played;
            public event Action Rewound;
            public event Action Completed;
            public event Action StepCompleted { add { } remove { } }

            /// <summary>DOTween owns the normalized playhead and samples the Core curve. Endpoints can change without seeking.</summary>
            protected void Bind(string ease)
            {
                _timeline = DOTween.To(() => 0f, value => _amount = value, 1f, 1f)
                    .SetTarget(this).SetUpdate(UpdateType.Manual).SetAutoKill(false).SetRecyclable(true)
                    .SetEase((time, duration, amplitude, period) => (float)Easing.Evaluate(ease, time / duration))
                    .OnKill(Release).Pause();
                _runner._handles.Add(this);
            }

            public void Play() => Start(false);
            public void PlayBackwards() => Start(true);

            private void Start(bool backwards)
            {
                if (!IsValid || Position == (backwards ? 0 : 1))
                    return;
                bool playing = IsPlaying;
                IsBackwards = backwards;
                if (backwards)
                    _timeline.PlayBackwards();
                else
                    _timeline.PlayForward();
                if (!playing && IsPlaying)
                    Played?.Invoke();
            }

            public void Pause()
            {
                if (IsPlaying)
                    _timeline.Pause();
            }

            public void Stop()
            {
                if (!IsValid)
                    return;
                var timeline = _timeline;
                timeline.onKill -= Release;
                Release();
                timeline.Kill(false);
            }

            private void Release()
            {
                _timeline = null;
                _runner._handles.Remove(this);
                Target = null;
                Played = Rewound = Completed = null;
                ReleaseWriter();
            }

            public void Complete()
            {
                if (!IsValid)
                    return;
                Pause();
                _timeline.Complete();
                Publish(1);
            }

            public void Rewind()
            {
                if (!IsValid)
                    return;
                Pause();
                IsBackwards = false;
                _timeline.Rewind();
                Publish(0);
            }

            public void Advance(double dt)
            {
                if (!IsPlaying || !Finite(dt) || dt <= 0)
                    return;
                if (!IsBackwards && _remaining > 0)
                {
                    double consumed = Math.Min(_remaining, dt);
                    _remaining -= consumed;
                    dt -= consumed;
                    if (dt == 0)
                        return;
                }

                float step = (float)Math.Min(1, dt / _duration);
                _timeline.ManualUpdate(step, step);
                if (!IsValid)
                    return;
                double next = _timeline.ElapsedPercentage();
                if (next != Position)
                    Publish(next);
            }

            /// <summary>Commit state before invoking the writer, which may stop the handle or its entire group.</summary>
            private void Publish(double next)
            {
                bool moved = next != Position;
                Position = next;
                bool endpoint = next == 0 || next == 1;
                if (endpoint)
                {
                    Pause();
                    _remaining = next == 0 ? _delay : 0;
                }
                Write(endpoint ? next : _amount);
                if (moved && endpoint && IsValid)
                    (next == 0 ? Rewound : Completed)?.Invoke();
            }

            protected abstract void Write(double amount);
            protected abstract void ReleaseWriter();
        }

        private sealed class Scalar<T> : Handle, Tween.IHandle<T>
        {
            private readonly Func<T, double> _number;
            private readonly Func<double, T> _scalar;
            private Action<T> _apply;
            private T _from;
            private T _to;

            public Scalar(DOTweenRunner runner, object target, Tween.ISettings settings, T from, T to,
                Action<T> apply, Func<T, double> number, Func<double, T> scalar) : base(runner, target, settings)
            {
                _number = number;
                _scalar = scalar;
                _apply = apply;
                _from = Check(from, nameof(from));
                _to = Check(to, nameof(to));
                Bind(settings.Ease);
            }

            public T From
            {
                get => _from;
                set { if (IsValid) _from = Check(value, nameof(From)); }
            }

            public T To
            {
                get => _to;
                set { if (IsValid) _to = Check(value, nameof(To)); }
            }

            private T Check(T value, string name)
                => Finite(_number(value)) ? value : throw new ArgumentOutOfRangeException(name);

            protected override void Write(double amount)
            {
                double start = _number(_from);
                double end = _number(_to);
                double value = Math.Sign(start) == Math.Sign(end)
                    ? start + (end - start) * amount
                    : start * (1 - amount) + end * amount;
                _apply(amount == 0 ? _from : amount == 1 ? _to : _scalar(value));
            }

            protected override void ReleaseWriter() => _apply = null;
        }
    }
}
