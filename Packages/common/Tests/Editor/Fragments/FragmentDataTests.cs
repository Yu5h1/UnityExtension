// Contract checks for source resolution, per-piece native motion and persistent pre-cut data.
using System;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Yu5h1Lib.EditorExtension;
using Object = UnityEngine.Object;

namespace Yu5h1Lib.Tests
{
    public class FragmentDataTests
    {
        private GameObject source;
        private GameObject pieces;
        private MeshRenderer renderer;
        private Mesh mesh;
        private Material material;
        private string folder;

        [SetUp]
        public void SetUp()
        {
            source = GameObject.CreatePrimitive(PrimitiveType.Cube);
            renderer = source.GetComponent<MeshRenderer>();
            pieces = new GameObject("Pieces");
            mesh = Object.Instantiate(source.GetComponent<MeshFilter>().sharedMesh);
            material = Object.Instantiate(renderer.sharedMaterial);
        }

        [TearDown]
        public void TearDown()
        {
            Object.DestroyImmediate(source);
            Object.DestroyImmediate(pieces);
            Object.DestroyImmediate(mesh);
            Object.DestroyImmediate(material);
            if (!folder.IsEmpty()) AssetDatabase.DeleteAsset(folder);
            folder = null;
        }

        private GameObject Piece(bool planar)
        {
            var filter = GameObjectUtility.Create<MeshFilter>(pieces.transform);
            var item = filter.gameObject;
            item.name = "Piece " + pieces.transform.childCount;
            item.transform.localPosition = Vector3.right * pieces.transform.childCount;
            item.transform.localRotation = Quaternion.Euler(0, 0, 23);
            item.layer = 2;
            filter.sharedMesh = mesh;
            item.AddComponent<MeshRenderer>().sharedMaterial = material;
            if (planar)
            {
                item.AddComponent<BoxCollider2D>();
                item.AddComponent<Rigidbody2D>();
            }
            else
            {
                item.AddComponent<BoxCollider>();
                item.AddComponent<Rigidbody>().collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
            }
            return item;
        }

        private class Direct : ScriptableObject, IFragmentOps, IAdapterShell
        {
            public Component Raw { get; set; }
            public IAdapter adapter => throw new InvalidOperationException("Direct capability must win.");
            public bool Validate(out string error) { error = null; return true; }
        }

        private class Shell : ScriptableObject, IAdapterShell
        {
            public IAdapter adapter { get; set; }
        }

        [Test]
        public void ResolverPrefersTheSourceThenShellAndChecksOnlyLocalValidComponents()
        {
            var direct = ScriptableObject.CreateInstance<Direct>();
            var shell = ScriptableObject.CreateInstance<Shell>();
            try
            {
                direct.Raw = renderer;
                shell.adapter = direct;
                Assert.AreSame(direct, FragmentSourceResolver.Resolve(direct));
                Assert.AreSame(direct, FragmentSourceResolver.Resolve(shell));
                Assert.AreSame(renderer, FragmentSourceResolver.Resolve(renderer).Raw);
                var invalid = GameObjectUtility.Create<MeshRenderer>(source.transform);
                Assert.IsFalse(FragmentSourceResolver.Resolve(invalid).Validate(out _));
                Assert.IsEmpty(FragmentSourceResolver.Candidates(invalid.gameObject));
                invalid.gameObject.AddComponent<MeshFilter>().sharedMesh = mesh;
                CollectionAssert.AreEqual(new[] { renderer }, FragmentSourceResolver.Candidates(source));
                source.GetComponent<MeshFilter>().sharedMesh = null;
                Assert.IsEmpty(FragmentSourceResolver.Candidates(source));
            }
            finally
            {
                Object.DestroyImmediate(direct);
                Object.DestroyImmediate(shell);
            }
        }

        [TestCase(true)]
        [TestCase(false)]
        public void NativeMotionClearsVelocityAndRestartsWithWorldUnits(bool planar)
        {
            var item = Piece(planar);
            var motion = FragmentData.CreateMotion(planar ? FragmentMotion.Physics2D : FragmentMotion.Physics3D, item);
            var two = item.GetComponent<Rigidbody2D>();
            var three = item.GetComponent<Rigidbody>();
            for (int i = 1; i <= 2; i++)
            {
                motion.Begin(Vector3.one * i, Vector3.forward * Mathf.PI);
                if (planar)
                {
                    Assert.IsTrue(two.simulated);
                    Assert.AreEqual(Vector2.one * i, two.linearVelocity);
                    Assert.That(two.angularVelocity, Is.EqualTo(180f).Within(0.01f));
                }
                else
                {
                    Assert.IsFalse(three.isKinematic);
                    Assert.IsTrue(three.detectCollisions);
                    Assert.AreEqual(CollisionDetectionMode.ContinuousDynamic, three.collisionDetectionMode);
                    Assert.AreEqual(Vector3.one * i, three.linearVelocity);
                    Assert.That(three.angularVelocity.z, Is.EqualTo(Mathf.PI).Within(0.001f));
                }
                motion.Stop();
                motion.Stop();
                if (planar)
                {
                    Assert.IsFalse(two.simulated);
                    Assert.AreEqual(Vector2.zero, two.linearVelocity);
                    Assert.AreEqual(0f, two.angularVelocity);
                }
                else
                {
                    Assert.IsTrue(three.isKinematic);
                    Assert.IsFalse(three.detectCollisions);
                    Assert.AreEqual(Vector3.zero, three.linearVelocity);
                    Assert.AreEqual(Vector3.zero, three.angularVelocity);
                }
            }
        }

        [TestCase(true)]
        [TestCase(false)]
        public void NativeMotionRestoresAuthoredSettingsAfterBorrowAndBeforeReuse(bool planar)
        {
            var item = Piece(planar);
            var two = item.GetComponent<Rigidbody2D>();
            var three = item.GetComponent<Rigidbody>();

            void SetSettings(bool authored)
            {
                float mass = authored ? 3f : 7f;
                float damping = authored ? 0.125f : 0.75f;
                if (planar)
                {
                    two.mass = mass;
                    two.linearDamping = damping;
                    two.angularDamping = damping * 2;
                    two.gravityScale = authored ? 0.625f : 0;
                    two.includeLayers = authored ? 4 : 0;
                    two.excludeLayers = authored ? 8 : 0;
                    two.constraints = authored ? RigidbodyConstraints2D.FreezePositionX : RigidbodyConstraints2D.FreezeAll;
                    two.interpolation = authored ? RigidbodyInterpolation2D.Interpolate : RigidbodyInterpolation2D.None;
                    if (!authored) two.bodyType = RigidbodyType2D.Kinematic;
                }
                else
                {
                    three.mass = mass;
                    three.linearDamping = damping;
                    three.angularDamping = damping * 2;
                    three.useGravity = authored;
                    three.includeLayers = authored ? 4 : 0;
                    three.excludeLayers = authored ? 8 : 0;
                    three.constraints = authored ? RigidbodyConstraints.FreezePositionX : RigidbodyConstraints.FreezeAll;
                    three.interpolation = authored ? RigidbodyInterpolation.Interpolate : RigidbodyInterpolation.None;
                    three.maxAngularVelocity = authored ? 4 : 12;
                }
            }

            void AssertSettings()
            {
                if (planar)
                {
                    Assert.AreEqual(RigidbodyType2D.Dynamic, two.bodyType);
                    Assert.AreEqual(3f, two.mass);
                    Assert.AreEqual(0.125f, two.linearDamping);
                    Assert.AreEqual(0.25f, two.angularDamping);
                    Assert.AreEqual(0.625f, two.gravityScale);
                    Assert.AreEqual(4, two.includeLayers.value);
                    Assert.AreEqual(8, two.excludeLayers.value);
                    Assert.AreEqual(RigidbodyConstraints2D.FreezePositionX, two.constraints);
                    Assert.AreEqual(RigidbodyInterpolation2D.Interpolate, two.interpolation);
                }
                else
                {
                    Assert.AreEqual(3f, three.mass);
                    Assert.AreEqual(0.125f, three.linearDamping);
                    Assert.AreEqual(0.25f, three.angularDamping);
                    Assert.IsTrue(three.useGravity);
                    Assert.AreEqual(4, three.includeLayers.value);
                    Assert.AreEqual(8, three.excludeLayers.value);
                    Assert.AreEqual(RigidbodyConstraints.FreezePositionX, three.constraints);
                    Assert.AreEqual(RigidbodyInterpolation.Interpolate, three.interpolation);
                    Assert.AreEqual(4f, three.maxAngularVelocity);
                }
            }

            SetSettings(true);
            var motion = FragmentData.CreateMotion(planar ? FragmentMotion.Physics2D : FragmentMotion.Physics3D, item);
            motion.Begin(Vector3.zero, Vector3.zero);
            SetSettings(false);
            motion.Stop();
            AssertSettings();
            SetSettings(false);
            motion.Begin(Vector3.zero, Vector3.zero);
            AssertSettings();
        }

        [Test]
        public void ReorderingOrRemovingPiecesPreservesExternalMeshAndMaterialReferences()
        {
            string id = AssetDatabase.CreateFolder("Assets", "FragmentTests_" + Guid.NewGuid().ToString("N"));
            folder = AssetDatabase.GUIDToAssetPath(id);
            string path = folder + "/Data.asset";
            var first = Piece(false);
            var second = Piece(false);
            var otherMesh = Object.Instantiate(mesh);
            var otherMaterial = Object.Instantiate(material);
            try
            {
                otherMesh.name = mesh.name;
                otherMesh.bounds = new Bounds(Vector3.zero, Vector3.one * 2f);
                otherMaterial.name = material.name;
                otherMaterial.renderQueue = 3100;
                second.GetComponent<MeshFilter>().sharedMesh = otherMesh;
                second.GetComponent<MeshRenderer>().sharedMaterial = otherMaterial;
                var data = FragmentBaker.Bake(renderer, pieces, path);
                var original = data.Template.transform.GetChild(0);
                var external = GameObjectUtility.Create<MeshFilter>(source.transform);
                external.sharedMesh = original.GetComponent<MeshFilter>().sharedMesh;
                var externalRenderer = external.gameObject.AddComponent<MeshRenderer>();
                externalRenderer.sharedMaterial = original.GetComponent<MeshRenderer>().sharedMaterial;
                var secondMesh = data.Template.transform.GetChild(1).GetComponent<MeshFilter>().sharedMesh;
                Assert.AreNotEqual(secondMesh, external.sharedMesh);

                second.transform.SetAsFirstSibling();
                FragmentBaker.Bake(renderer, pieces, path);
                var reordered = data.Template.transform.GetChild(1);
                Assert.AreEqual(external.sharedMesh, reordered.GetComponent<MeshFilter>().sharedMesh);
                Assert.AreEqual(externalRenderer.sharedMaterial, reordered.GetComponent<MeshRenderer>().sharedMaterial);
                Assert.AreEqual(secondMesh, data.Template.transform.GetChild(0).GetComponent<MeshFilter>().sharedMesh);
                Assert.AreEqual(mesh.bounds, external.sharedMesh.bounds);
                Assert.AreEqual(material.renderQueue, externalRenderer.sharedMaterial.renderQueue);

                Object.DestroyImmediate(first);
                FragmentBaker.Bake(renderer, pieces, path);
                Assert.AreEqual(1, data.PieceCount);
                Assert.AreEqual(secondMesh, data.Template.transform.GetChild(0).GetComponent<MeshFilter>().sharedMesh);
                Assert.IsTrue(AssetDatabase.Contains(external.sharedMesh));
                Assert.IsTrue(AssetDatabase.Contains(externalRenderer.sharedMaterial));
                Assert.IsFalse(FragmentBaker.IsStale(data, renderer, pieces, out var reason), reason);
            }
            finally
            {
                Object.DestroyImmediate(otherMesh);
                Object.DestroyImmediate(otherMaterial);
            }
        }

        [TestCase(true)]
        [TestCase(false)]
        public void BakeMaintainsReferencesAndLeavesTheLastWorkingTemplateOnInvalidInput(bool planar)
        {
            string id = AssetDatabase.CreateFolder("Assets", "FragmentTests_" + Guid.NewGuid().ToString("N"));
            folder = AssetDatabase.GUIDToAssetPath(id);
            string path = folder + "/Data.asset";
            var item = Piece(planar);
            Piece(planar);
            item.AddComponent<Animator>();
            pieces.SetActive(false);
            var data = FragmentBaker.Bake(renderer, pieces, path);
            var template = data.Template;
            string prefabPath = AssetDatabase.GetAssetPath(template);
            int version = data.Version;
            Assert.AreEqual(2, data.PieceCount);
            Assert.IsFalse(template.activeSelf);
            Assert.IsTrue(data.Supports(FragmentMotion.Procedural));
            Assert.AreEqual(planar, data.Supports(FragmentMotion.Physics2D));
            Assert.AreEqual(!planar, data.Supports(FragmentMotion.Physics3D));
            Assert.IsTrue(item.GetComponent<Animator>());
            Assert.IsFalse(template.GetComponentInChildren<Animator>(true));
            Assert.IsFalse(FragmentBaker.IsStale(data, renderer, pieces, out var reason), reason);

            var copy = template.transform.GetChild(0);
            Assert.AreEqual(item.transform.localPosition, copy.localPosition);
            Assert.Less(Quaternion.Angle(item.transform.localRotation, copy.localRotation), 0.01f);
            Assert.AreEqual(item.layer, copy.gameObject.layer);
            var bakedMesh = copy.GetComponent<MeshFilter>().sharedMesh;
            var bakedMaterial = copy.GetComponent<MeshRenderer>().sharedMaterial;
            Assert.AreEqual(path, AssetDatabase.GetAssetPath(bakedMesh));
            Assert.AreEqual(path, AssetDatabase.GetAssetPath(bakedMaterial));
            Assert.AreEqual(bakedMesh, template.transform.GetChild(1).GetComponent<MeshFilter>().sharedMesh);
            Assert.AreSame(data, FragmentBaker.Bake(renderer, pieces, path));
            Assert.AreEqual(version, data.Version);

            item.transform.localPosition = Vector3.up;
            Assert.IsTrue(FragmentBaker.IsStale(data, renderer, pieces, out _));
            Assert.AreSame(data, FragmentBaker.Bake(renderer, pieces, path));
            Assert.Greater(data.Version, version);
            Assert.AreEqual(prefabPath, AssetDatabase.GetAssetPath(data.Template));
            Assert.AreEqual(Vector3.up, data.Template.transform.GetChild(0).localPosition);
            Assert.AreEqual(bakedMesh, data.Template.transform.GetChild(0).GetComponent<MeshFilter>().sharedMesh);

            item.GetComponent<MeshFilter>().sharedMesh = bakedMesh;
            Assert.Throws<ArgumentException>(() => FragmentBaker.Bake(renderer, pieces, path));
            Assert.IsTrue(AssetDatabase.Contains(bakedMesh));
            item.GetComponent<MeshFilter>().sharedMesh = null;
            Assert.Throws<ArgumentException>(() => FragmentBaker.Bake(renderer, pieces, path));
            Assert.IsTrue(data.Supports(FragmentMotion.Procedural));
            source.GetComponent<MeshFilter>().sharedMesh = mesh;
            Assert.IsFalse(data.Validate(FragmentSourceResolver.Resolve(renderer), FragmentMotion.Procedural, out _));

            var manual = Object.Instantiate(mesh);
            AssetDatabase.AddObjectToAsset(manual, data);
            AssetDatabase.SaveAssetIfDirty(data);
            string duplicatePath = folder + "/Copy.asset";
            Assert.IsTrue(AssetDatabase.CopyAsset(path, duplicatePath));
            FragmentBaker.Clear(AssetDatabase.LoadAssetAtPath<FragmentData>(duplicatePath));
            Assert.IsTrue(data.Template);
            FragmentBaker.Clear(data);
            FragmentBaker.Clear(data);
            Assert.IsFalse(data.Template);
            Assert.IsFalse(AssetDatabase.LoadMainAssetAtPath(prefabPath));
            Assert.IsTrue(AssetDatabase.Contains(manual));
            Assert.IsTrue(mesh && material && source && pieces);
        }
    }
}
