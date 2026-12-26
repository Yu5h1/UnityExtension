using UnityEngine;
using UnityEngine.Events;

namespace Yu5h1Lib
{
    /// <summary>
    /// Sends an event when a 2D collision begins with an object that passes the filter.
    /// </summary>
    public class CollisionEvent2D : PhysicsEventBase
    {
        [SerializeField]
        private UnityEvent<Collision2D> _CollisionEnter;

        protected override void OnInitializing() { }

        private void OnCollisionEnter2D(Collision2D collision)
        {
            if (!Pass(collision.gameObject.transform))
                return;
            IncrementCounter();
            _CollisionEnter?.Invoke(collision);
        }

        public void log(Collider2D collider) => collider.name.print();
    }
}
