using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Yu5h1Lib.Tests
{
    public class ImpactForce2DTests
    {
        private const int IncludedLayer = 4;
        private const int ExcludedLayer = 5;
        private static readonly Vector2 Origin = new Vector2(5000, 5000);

        private readonly List<GameObject> objects = new List<GameObject>();

        [TearDown]
        public void TearDown()
        {
            foreach (var item in objects)
                Object.DestroyImmediate(item);
            objects.Clear();
        }

        private GameObject Create(string name, int layer, Vector2 position)
        {
            var item = new GameObject(name) { layer = layer };
            item.transform.position = position;
            objects.Add(item);
            return item;
        }

        private T CreateTarget<T>(int layer) where T : Component
        {
            var item = Create(typeof(T).Name, layer, Origin + new Vector2(0, 0.5f));
            item.AddComponent<BoxCollider2D>().size = Vector2.one * 0.5f;
            return item.TryGetComponent(out T existing) ? existing : item.AddComponent<T>();
        }

        private ImpactForce2D CreatePusher()
        {
            var pusher = Create("Pusher", 0, Origin).AddComponent<ImpactForce2D>();
            var serialized = new SerializedObject(pusher);
            serialized.FindProperty("_validLayers").intValue = 1 << IncludedLayer;
            serialized.ApplyModifiedPropertiesWithoutUndo();
            return pusher;
        }

        private static void Start(ImpactForce2D pusher)
            => typeof(ImpactForce2D).GetMethod("Start", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(pusher, null);

        private static Rigidbody2D Still(Rigidbody2D body)
        {
            body.gravityScale = 0;
            return body;
        }

        [Test]
        public void Push_BeforeStart_PushesNothing()
        {
            var pusher = CreatePusher();
            var receiver = CreateTarget<ForceReceiver2DProbe>(IncludedLayer);
            Physics2D.SyncTransforms();

            pusher.Push(Vector3.up);

            Assert.AreEqual(0, receiver.count);
        }

        [Test]
        public void Push_ReachesOnlyTheChosenLayers_AndPrefersTheReceiver()
        {
            var pusher = CreatePusher();
            var receiver = CreateTarget<ForceReceiver2DProbe>(IncludedLayer);
            var receiverBody = Still(receiver.gameObject.AddComponent<Rigidbody2D>());
            var body = Still(CreateTarget<Rigidbody2D>(IncludedLayer));
            var excluded = CreateTarget<ForceReceiver2DProbe>(ExcludedLayer);
            Start(pusher);
            Physics2D.SyncTransforms();

            pusher.Push(new Vector3(0, 3));

            Assert.AreEqual(1, receiver.count);
            Assert.AreEqual(new Vector2(0, 3), receiver.received);
            Assert.AreEqual(Vector2.zero, receiverBody.totalForce);
            Assert.AreEqual(new Vector2(0, 3), body.totalForce);
            Assert.AreEqual(0, excluded.count);
        }
    }
}
