using NUnit.Framework;
using UnityEngine;
using Yu5h1Lib.EditorExtension;

namespace Yu5h1Lib.Tests
{
    public class UnmarkedSurfaceListTests
    {
        [Test]
        public void ListsSolidCollidersThatWouldUseTheDefaultSurface()
        {
            SurfaceProfile profile = ScriptableObject.CreateInstance<SurfaceProfile>();
            var marked = new GameObject("Marked");
            marked.AddComponent<Surface>().Profile = profile;
            var child = new GameObject("Child").AddComponent<BoxCollider>();
            child.transform.SetParent(marked.transform);
            var bare = new GameObject("Bare").AddComponent<BoxCollider>();
            var empty = new GameObject("Empty").AddComponent<BoxCollider>();
            empty.gameObject.AddComponent<Surface>();
            var trigger = new GameObject("Trigger").AddComponent<BoxCollider>();
            trigger.isTrigger = true;
            try
            {
                Collider[] found = UnmarkedSurfaceList.Find();

                CollectionAssert.Contains(found, bare);
                CollectionAssert.Contains(found, empty);
                CollectionAssert.DoesNotContain(found, child);
                CollectionAssert.DoesNotContain(found, trigger);
            }
            finally
            {
                foreach (Component item in new Component[] { child, bare, empty, trigger })
                {
                    Object.DestroyImmediate(item.gameObject);
                }
                Object.DestroyImmediate(marked);
                Object.DestroyImmediate(profile);
            }
        }
    }
}
