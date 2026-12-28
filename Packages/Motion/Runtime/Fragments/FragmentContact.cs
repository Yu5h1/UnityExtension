// Per-collider overrides are restored while the entire group is inactive.
using UnityEngine;

namespace Yu5h1Lib
{
    /// <summary>Preserves the collision filters of each individual shape in a compound piece.</summary>
    internal readonly struct FragmentContact
    {
        internal readonly Component Collider;
        private readonly bool enabled, trigger;
        private readonly LayerMask include, exclude;
        private readonly int priority;
        private readonly Object material;

        internal static FragmentContact[] Capture(Transform piece)
        {
            var spatial = piece.GetComponents<Collider>();
            var planar = piece.GetComponents<Collider2D>();
            var result = new FragmentContact[spatial.Length + planar.Length];
            int index = 0;
            foreach (var shape in spatial)
                result[index++] = new FragmentContact(shape, shape.enabled, shape.isTrigger, shape.includeLayers,
                    shape.excludeLayers, shape.layerOverridePriority, shape.sharedMaterial);
            foreach (var shape in planar)
                result[index++] = new FragmentContact(shape, shape.enabled, shape.isTrigger, shape.includeLayers,
                    shape.excludeLayers, shape.layerOverridePriority, shape.sharedMaterial);
            return result;
        }

        private FragmentContact(Component shape, bool enabled, bool trigger, LayerMask include, LayerMask exclude,
            int priority, Object material)
        {
            Collider = shape;
            this.enabled = enabled;
            this.trigger = trigger;
            this.include = include;
            this.exclude = exclude;
            this.priority = priority;
            this.material = material;
        }

        internal void Restore(bool physical)
        {
            if (Collider is Collider spatial)
            {
                spatial.enabled = enabled && physical;
                spatial.isTrigger = trigger;
                spatial.includeLayers = include;
                spatial.excludeLayers = exclude;
                spatial.layerOverridePriority = priority;
                spatial.sharedMaterial = material as PhysicsMaterial;
            }
            else if (Collider is Collider2D planar)
            {
                planar.enabled = enabled && physical;
                planar.isTrigger = trigger;
                planar.includeLayers = include;
                planar.excludeLayers = exclude;
                planar.layerOverridePriority = priority;
                planar.sharedMaterial = material as PhysicsMaterial2D;
            }
        }
    }
}
