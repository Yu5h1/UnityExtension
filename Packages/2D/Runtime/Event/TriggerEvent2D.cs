using UnityEngine;
using UnityEngine.Events;

namespace Yu5h1Lib
{
    /// <summary>
    /// <see cref="TriggerEvent{TEvent, TCollider}"/> for 2D colliders.
    /// <para>The colliders of this GameObject become triggers in Start, so a component that has not been enabled yet
    /// leaves them as they are.</para>
    /// </summary>
    public class TriggerEvent2D : TriggerEvent<UnityEvent<Collider2D>, Collider2D>
    {
        protected override void OnInitializing() { }

        private void Start() => base.OnInitializing();

        private void OnTriggerEnter2D(Collider2D other) => OnEntered(other);
        private void OnTriggerExit2D(Collider2D other) => OnExited(other);

        public override bool GetIsTrigger(Collider2D collider) => collider.isTrigger;
        public override bool SetIsTrigger(Collider2D collider, bool flag) => collider.isTrigger = flag;
        public override void InvokeTEvent(Collider2D c, UnityEvent<Collider2D> e) => e?.Invoke(c);
    }
}
