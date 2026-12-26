using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Events;

namespace Yu5h1Lib
{
    /// <summary>
    /// Reports the first collider that enters and the last one that leaves.
    /// <para>Entering requires the component to be enabled and the collider to pass the filter. Leaving does not:
    /// the last exit is sent even when this component is disabled, and any collider that leaves is considered.
    /// Only <see cref="PhysicsEventBase.ExitSuppressor"/> holds it back.</para>
    /// </summary>
    public class TriggerObserver2D : PhysicsEventBase
    {
        [SerializeField, ReadOnly]
        private HashSet<Collider2D> colliders = new HashSet<Collider2D>();

        [SerializeField]
        private UnityEvent _FirstColliderEnter;
        public event UnityAction FirstColliderEnter
        {
            add => _FirstColliderEnter.AddListener(value);
            remove => _FirstColliderEnter.RemoveListener(value);
        }
        [SerializeField]
        private UnityEvent _LastColliderExit;
        public event UnityAction LastColliderExit
        {
            add => _LastColliderExit.AddListener(value);
            remove => _LastColliderExit.RemoveListener(value);
        }

        protected override void OnInitializing() { }

        private void Start()
        {
            foreach (var c in GetComponents<Collider2D>())
                c.isTrigger = true;
        }

        private void OnTriggerEnter2D(Collider2D collider)
        {
            if (!Pass(collider))
                return;
            if (colliders.IsEmpty())
            {
                IncrementCounter();
                _FirstColliderEnter?.Invoke();
            }
            colliders.Add(collider);
        }

        private void OnTriggerExit2D(Collider2D collider)
        {
            if (IsExitSuppressed)
                return;
            colliders.Remove(collider);
            if (colliders.IsEmpty())
                _LastColliderExit?.Invoke();
        }
    }
}
