using UnityEngine;

namespace Yu5h1Lib
{
    /// <summary>Where a thing is drawn, which holds for one moved by physics and one placed by hand alike.</summary>
    internal static class RendererBounds
    {
        public static bool TryGet(Renderer[] renderers, out Bounds bounds)
        {
            bounds = default;
            bool found = false;
            foreach (Renderer part in renderers)
            {
                if (part == null || !part.enabled || part is ParticleSystemRenderer) continue;
                if (found) bounds.Encapsulate(part.bounds);
                else bounds = part.bounds;
                found = true;
            }
            return found;
        }
    }
}
