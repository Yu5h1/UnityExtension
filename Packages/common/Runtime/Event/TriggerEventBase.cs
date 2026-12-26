using UnityEngine;
using UnityEngine.Events;
using UnityEngine.Serialization;

namespace Yu5h1Lib
{
    /// <summary>
    /// Non-generic type of the trigger event components.
    /// </summary>
    public abstract class TriggerEvent : PhysicsEventBase { }

    /// <summary>
    /// Enter and exit events of trigger colliders. Both require the component to be enabled, the other collider to
    /// pass <see cref="PhysicsEventBase.filter"/> and <see cref="Validate"/>, and
    /// <see cref="PhysicsEventBase.repeater"/> to have a count left.
    /// <para>Only entries are counted. Using up a finite count disables the component, so no exit is sent afterwards.</para>
    /// </summary>
    public abstract class TriggerEvent<TEvent, TCollider> : TriggerEvent
                                                            where TEvent : UnityEventBase
                                                            where TCollider : Component
    {
        [SerializeField]
        private bool _ignoreTrigger = true;
        public bool ignoreTrigger => _ignoreTrigger;

        [SerializeField, FormerlySerializedAs("OnTriggerEnter2DEvent")] protected TEvent _entered;
        [SerializeField, FormerlySerializedAs("TriggerExit2D")] protected TEvent _exited;

        public bool NotAllowTriggerExit;

        public abstract bool GetIsTrigger(TCollider collider);
        public abstract bool SetIsTrigger(TCollider collider,bool flag);
        public abstract void InvokeTEvent(TCollider c, TEvent e);

        protected override void OnInitializing()
        {
            foreach (var c in GetComponents<TCollider>())
                SetIsTrigger(c,true);
        }
        public virtual bool Validate(TCollider other) => true;

        protected void OnEntered(TCollider other)
        {
            if (ignoreTrigger && GetIsTrigger(other))
                return;
            if (!Pass(other) || !Validate(other))
                return;

            IncrementCounter();
            if (other.TryGetComponent(out TriggerReceiver receiver))
                receiver.InvokeEnter(this);
            InvokeTEvent(other, _entered);
        }
        protected void OnExited(TCollider other)
        {
            if (NotAllowTriggerExit || IsExitSuppressed)
                return;
            if (!Pass(other) || !Validate(other))
                return;
            if (other.TryGetComponent(out TriggerReceiver receiver))
                receiver.InvokeExit(this);
            InvokeTEvent(other, _exited);
        }
        public void Log(Object obj) => obj.print();
    }
}