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
