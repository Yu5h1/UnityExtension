using System.Collections.Generic;
using UnityEngine;

namespace Yu5h1Lib
{
    /// <summary>
    /// <see cref="ParticleSystemEvent{TCollider}"/> for 2D colliders.
    /// <para>It prepares the particle system in Awake, so <see cref="ParticleSystemEvent{TCollider}.subParticleSystems"/>
    /// can be read before Start, and clears the trigger list when disabled, so a pooled effect does not keep old targets.</para>
    /// </summary>
    [DisallowMultipleComponent]
    public class ParticleSystemEvent2D : ParticleSystemEvent<Collider2D>
    {
        protected override void OnInitializing()
        {
            base.OnInitializing();
            PrepareParticleSystem();
        }

        protected override void Start() { }

        private void OnDisable() => ClearTriggerList();

        public void SetTriggerList2D(IEnumerable<Collider2D> targets) => SetTriggerList(targets);
    }
}
