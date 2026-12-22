using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Yu5h1Lib.EditorExtension
{
    /// <summary>
    ///   Lists the solid colliders of the open scenes that carry no surface of their own and would therefore answer
    ///   with the presenter's default surface. Colliders added at run time only show while playing.
    /// </summary>
    public static class UnmarkedSurfaceList
    {
        [MenuItem("Tools/Yu5h1Lib/List Unmarked Surfaces")]
        private static void Log()
        {
            Collider[] colliders = Find();
            foreach (Collider collider in colliders)
            {
                Debug.Log($"[Surface] {AnimationUtility.CalculateTransformPath(collider.transform, null)} " +
                          $"({collider.GetType().Name}) has no surface.", collider);
            }
            Debug.Log($"[Surface] {colliders.Length} collider(s) would use the default surface.");
        }

        /// <summary>Triggers are left out: they never report a contact.</summary>
        public static Collider[] Find()
        {
            return ObjectUtility.FindObjects<Collider>(false)
                .Where(collider => !collider.isTrigger && IsUnmarked(collider))
                .ToArray();
        }

        private static bool IsUnmarked(Collider collider)
        {
            Surface surface = Surface.Find(collider);
            return surface == null || surface.Profile == null;
        }
    }
}
