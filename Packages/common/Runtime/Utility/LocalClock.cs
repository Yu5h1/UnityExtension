using UnityEngine;
using UnityEngine.Events;

namespace Yu5h1Lib
{
    /// <summary>
    /// The time of one object: the time of the world multiplied by <see cref="Scale"/>. An object at scale 10 in a world
    /// slowed to 0.1 keeps its usual pace, and a paused world stops it at any scale.
    /// <para>Everything that belongs to the object, such as movement, animation and after-images, reads this one clock. It
    /// is a <see cref="Timer.ISource"/>, so timers can count it as well. A clock whose scale was never changed gives the
    /// same values as <see cref="Timer.Scaled"/>.</para>
    /// </summary>
    [DisallowMultipleComponent]
    public class LocalClock : MonoBehaviour, Timer.ISource
    {
        private float _scale = 1f;
        private float _time;
        private float _since;

        /// <summary>Raised after <see cref="Scale"/> has changed, with the new value, for players that keep their own speed setting.</summary>
        public event UnityAction<float> ScaleChanged;

        /// <summary>How fast this object lives compared with the world. Never below 0; at 0 only this object stands still.</summary>
        public float Scale
        {
            get => _scale;
            set
            {
                value = Mathf.Max(0f, value);
                if (value == _scale) return;
                _time = time;
                _since = Time.time;
                _scale = value;
                ScaleChanged?.Invoke(value);
            }
        }

        /// <summary>Own time that passes in this frame, or in this physics step when read in FixedUpdate.</summary>
        public float deltaTime => Time.deltaTime * _scale;

        /// <summary>
        /// Own time in seconds. It never runs backwards, although the time of a physics step can lie before the frame in
        /// which the scale was changed.
        /// </summary>
        public float time => _time + Mathf.Max(0f, Time.time - _since) * _scale;
    }
}
