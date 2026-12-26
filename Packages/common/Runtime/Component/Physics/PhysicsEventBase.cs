using System;
using UnityEngine;

namespace Yu5h1Lib
{
    /// <summary>
    /// Shared base of physics event components: a <see cref="TagLayerMask"/> decides what may pass and a
    /// <see cref="Repeater"/> decides how many times.
    /// <para>Enabling the component resets the count, and using up a finite count disables it.
    /// A newly added component, or saved data without these fields, passes every layer an unlimited number of times.</para>
    /// </summary>
    public abstract class PhysicsEventBase : BaseMonoBehaviour
    {
        [SerializeField] protected TagLayerMask _filter = new TagLayerMask(~0);

        [SerializeField, Tooltip("Count: -1 = unlimited, 0 = never.")]
        private Repeater _repeater = new Repeater();

        public TagLayerMask filter => _filter;
        public Repeater repeater => _repeater;

        /// <summary>
        /// Asked before an exit event is sent; <c>true</c> holds the event back. Null sends every exit.
        /// <para>A project sets it once, at <see cref="RuntimeInitializeLoadType.BeforeSceneLoad"/> or later, to silence
        /// the exits Unity reports while a scene is being replaced. It is cleared on every Play Mode start.</para>
        /// </summary>
        public static Func<bool> ExitSuppressor { get; set; }

        protected static bool IsExitSuppressed => ExitSuppressor?.Invoke() == true;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetExitSuppressor() => ExitSuppressor = null;

        protected virtual void OnEnable()
        {
            _repeater.Reset();
        }

        protected bool Pass(Component other)
        {
            if (!isActiveAndEnabled) return false;
            if (!_filter.Validate(other)) return false;
            if (_repeater.IsResolved) return false;
            return true;
        }

        protected void IncrementCounter()
        {
            _repeater.Resolve();
            if (_repeater.IsResolved)
                enabled = false;
        }
    }
}
