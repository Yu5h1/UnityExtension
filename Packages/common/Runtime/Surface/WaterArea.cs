using System.Collections.Generic;
using UnityEngine;

namespace Yu5h1Lib
{
    /// <summary>
    ///   A flat sheet of water. It lies at this object's height and reaches as far as its size, turned and scaled
    ///   with the object. It is only something to hear and see: it holds nothing up and slows nothing down. The
    ///   <see cref="Surface"/> beside it says how it sounds and what it throws up.
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(Surface))]
    public class WaterArea : MonoBehaviour
    {
        private static readonly List<WaterArea> s_Areas = new List<WaterArea>();

        [SerializeField] private Vector2 _size = Vector2.one;
        private Surface _surface;

        public Vector2 Size { get => _size; set => _size = value; }
        public float Height => transform.position.y;
        public SurfaceProfile Profile => (_surface != null ? _surface : _surface = GetComponent<Surface>()).Profile;

        private void OnEnable()
        {
            s_Areas.Add(this);
        }

        private void OnDisable()
        {
            s_Areas.Remove(this);
        }

        /// <summary>The highest area that the point is over or under.</summary>
        public static bool TryFind(Vector3 point, out WaterArea area)
        {
            area = null;
            for (int i = 0; i < s_Areas.Count; i++)
            {
                WaterArea candidate = s_Areas[i];
                Vector3 local = candidate.transform.InverseTransformPoint(point);
                if (Mathf.Abs(local.x) <= candidate._size.x * 0.5f && Mathf.Abs(local.z) <= candidate._size.y * 0.5f &&
                    (area == null || candidate.Height > area.Height))
                {
                    area = candidate;
                }
            }
            return area != null;
        }

        /// <summary>
        ///   Turns a contact with something under water into a contact with the water, at its surface: what lies
        ///   below is not heard. False, changing nothing, where no water covers the point.
        /// </summary>
        public static bool Cover(ref SurfaceContact contact)
        {
            if (!TryFind(contact.Point, out WaterArea area) || contact.Point.y >= area.Height) return false;
            contact.Second = area.transform;
            contact.SecondSurface = area.Profile;
            contact.SecondMass = 0f;
            contact.Point = new Vector3(contact.Point.x, area.Height, contact.Point.z);
            contact.Normal = Vector3.up;
            return true;
        }

        private void OnDrawGizmosSelected()
        {
            Gizmos.matrix = transform.localToWorldMatrix;
            Gizmos.DrawWireCube(Vector3.zero, new Vector3(_size.x, 0f, _size.y));
        }
    }
}
