using UnityEngine;

namespace Yu5h1Lib
{
    /// <summary>
    ///   Says what surface the colliders on this object and its children are made of. A collider answers to the
    ///   nearest marker on itself or above it.
    /// </summary>
    [DisallowMultipleComponent]
    public class Surface : MonoBehaviour
    {
        [SerializeField, Inline] private SurfaceProfile _profile;

        public SurfaceProfile Profile { get => _profile; set => _profile = value; }

        public static Surface Find(Collider collider)
        {
            return collider.GetComponentInParent<Surface>();
        }
    }
}
