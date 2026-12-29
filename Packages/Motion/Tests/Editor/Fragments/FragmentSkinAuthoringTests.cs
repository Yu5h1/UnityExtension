// Authoring evidence covers persistent correspondence, pose-independent fingerprints and failed rebakes.
using System;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Yu5h1Lib.EditorExtension;
using Object = UnityEngine.Object;

namespace Yu5h1Lib.Tests
{
    public sealed class FragmentSkinAuthoringTests
    {
        private string folder;
        private string Path => folder + "/Fragments.asset";
        private SkinnedMeshRenderer skin;
        private Transform bone;
        private GameObject root;
        private Mesh cut;

        [SetUp]
        public void SetUp()
        {
            string id = AssetDatabase.CreateFolder("Assets", "FragmentSkin_" + Guid.NewGuid().ToString("N"));
            folder = AssetDatabase.GUIDToAssetPath(id);
            Assert.IsNotEmpty(folder);
            skin = GameObjectUtility.Create<SkinnedMeshRenderer>();
            bone = new GameObject("Bone").transform;
            bone.SetParent(skin.transform, false);
            var weight = new BoneWeight { boneIndex0 = 0, weight0 = 1 };
            var source = new Mesh
            {
                vertices = new[] { Vector3.zero, Vector3.right, Vector3.up },
                triangles = new[] { 0, 1, 2 },
                bindposes = new[] { Matrix4x4.identity },
                boneWeights = new[] { weight, weight, weight }
            };
            source.RecalculateNormals();
            AssetDatabase.CreateAsset(source, folder + "/Skin.asset");
            skin.rootBone = skin.transform;
            skin.bones = new[] { bone };
            skin.sharedMesh = source;
            root = new GameObject("Pre-cut");
            root.SetActive(false);
            var piece = GameObject.CreatePrimitive(PrimitiveType.Cube);
            piece.transform.SetParent(root.transform, false);
            Object.DestroyImmediate(piece.GetComponent<BoxCollider>());
            skin.sharedMaterial = piece.GetComponent<MeshRenderer>().sharedMaterial;
            cut = new Mesh
            {
                vertices = new[] { Vector3.zero, Vector3.right * 0.5f, Vector3.up },
                triangles = new[] { 0, 1, 2 }
            };
            cut.RecalculateNormals();
            piece.GetComponent<MeshFilter>().sharedMesh = cut;
        }

        [TearDown]
        public void CleanUp()
        {
            if (skin) Object.DestroyImmediate(skin.gameObject);
            if (root) Object.DestroyImmediate(root);
            if (cut) Object.DestroyImmediate(cut);
            if (!folder.IsEmpty()) AssetDatabase.DeleteAsset(folder);
            folder = null;
        }

        [Test]
        public void BakePersistsVertexMapAndPreviewSamplesCurrentPoseWithoutChangingAssets()
        {
            CollectionAssert.AreEqual(new[] { skin }, FragmentSourceResolver.Candidates(skin.gameObject));
            var data = FragmentBaker.Bake(skin, root, Path);
            int version = data.Version;
            AssetDatabase.ImportAsset(Path, ImportAssetOptions.ForceSynchronousImport);
            data = AssetDatabase.LoadAssetAtPath<FragmentData>(Path);
            Assert.IsNotNull(data.SkinMap);
            Assert.IsTrue(data.Supports(FragmentMotion.Procedural));
            Assert.IsFalse(data.Supports(FragmentMotion.Physics3D));
            Assert.IsFalse(data.Supports(FragmentMotion.PhysicsParticles));
            Assert.IsFalse(data.Supports(FragmentMotion.Physics2D));
            var generated = data.Template.transform.GetChild(0).GetComponent<MeshFilter>().sharedMesh;
            Assert.AreNotSame(cut, generated);
            bone.localPosition = Vector3.forward;
            Assert.IsFalse(FragmentBaker.IsStale(data, skin, root, out string reason), reason);
            Assert.AreEqual(version, FragmentBaker.Bake(skin, root, Path).Version);
            var effect = skin.gameObject.AddComponent<FragmentEffect>();
            effect.Configure(skin, data, FragmentMotion.Procedural);
            effect.PiecesRoot = root;
            Assert.IsNull(FragmentEffect.CheckRecipe(effect));
            effect.PiecesRoot = null;
            Assert.IsNotEmpty(FragmentEffect.CheckRecipe(effect));
            effect.PiecesRoot = root;
            Mesh temporary;
            using (var preview = new FragmentPreview(effect, 5))
            {
                var piece = preview.Root.GetChild(0);
                temporary = piece.GetComponent<MeshFilter>().sharedMesh;
                Assert.AreNotSame(generated, temporary);
                var point = piece.TransformPoint(temporary.vertices[1]);
                Assert.Less(Vector3.Distance(Vector3.right * 0.5f + Vector3.forward, point), 0.00001f);
            }
            Assert.IsFalse(temporary);
            CollectionAssert.AreEqual(cut.vertices, generated.vertices);
            Assert.IsFalse(FragmentBaker.IsStale(data, skin, root, out reason), reason);
            skin.sharedMesh.uv = new[] { Vector2.zero, Vector2.right, Vector2.up };
            EditorUtility.SetDirty(skin.sharedMesh);
            AssetDatabase.SaveAssetIfDirty(skin.sharedMesh);
            AssetDatabase.ImportAsset(folder + "/Skin.asset", ImportAssetOptions.ForceSynchronousImport);
            Assert.IsTrue(FragmentBaker.IsStale(data, skin, root, out _));
            Assert.AreEqual(version + 1, FragmentBaker.Bake(skin, root, Path).Version);
            Assert.IsFalse(FragmentBaker.IsStale(data, skin, root, out reason), reason);
        }

        [Test]
        public void PhysicalBakePersistsFrameAndRejectsInvalidReplacementsBeforeWriting()
        {
            var piece = root.transform.GetChild(0);
            var center = cut.bounds.center;
            cut.vertices = Array.ConvertAll(cut.vertices, p => p - center);
            cut.RecalculateBounds();
            piece.localPosition = center;
            piece.gameObject.AddComponent<Rigidbody>();
            var proxy = piece.gameObject.AddComponent<BoxCollider>();
            proxy.center = Vector3.zero;
            proxy.size = new Vector3(0.5f, 1f, 0.1f);
            int version = FragmentBaker.Bake(skin, root, Path).Version;
            AssetDatabase.ImportAsset(Path, ImportAssetOptions.ForceSynchronousImport);
            var data = AssetDatabase.LoadAssetAtPath<FragmentData>(Path);
            Assert.IsTrue(data.Supports(FragmentMotion.Physics3D));
            Assert.IsTrue(data.Supports(FragmentMotion.PhysicsParticles));
            Assert.IsTrue(data.Supports(FragmentMotion.Procedural));
            Assert.IsFalse(data.Supports(FragmentMotion.Physics2D));
            var effect = skin.gameObject.AddComponent<FragmentEffect>();
            effect.Configure(skin, data, FragmentMotion.Physics3D);
            bone.SetLocalPositionAndRotation(Vector3.forward, Quaternion.Euler(17f, 31f, -28f));
            Assert.IsFalse(FragmentBaker.IsStale(data, skin, root, out var reason), reason);
            using (var preview = new FragmentPreview(effect, 5))
            {
                var copy = preview.Root.GetChild(0);
                Assert.Less(Vector3.Distance(copy.position, bone.TransformPoint(center)), 0.00002f);
                Assert.Less(Quaternion.Angle(copy.rotation, bone.rotation), 0.1f);
                Assert.IsNull(copy.GetComponent<Rigidbody>());
            }
            var template = data.Template;
            proxy.center = Vector3.right;
            var error = Assert.Throws<ArgumentException>(() => FragmentBaker.Bake(skin, root, Path));
            StringAssert.Contains("BoxCollider", error.Message);
            proxy.center = Vector3.zero;
            var extra = piece.gameObject.AddComponent<BoxCollider>();
            Assert.Throws<ArgumentException>(() => FragmentBaker.Bake(skin, root, Path));
            Object.DestroyImmediate(extra);
            cut.vertices = new[] { -center, Vector3.right * 0.5f - center, Vector3.right - center };
            error = Assert.Throws<ArgumentException>(() => FragmentBaker.Bake(skin, root, Path));
            StringAssert.Contains("non-collinear", error.Message);
            Assert.AreSame(template, data.Template);
            Assert.AreEqual(version, data.Version);
            Assert.IsTrue(data.Supports(FragmentMotion.PhysicsParticles));
        }

        [Test]
        public void InvalidRestGeometryOrRigidBodyIsRejectedBeforeWritingNewOrExistingOutput()
        {
            var piece = root.transform.GetChild(0);
            piece.localPosition = Vector3.forward;
            Assert.Throws<ArgumentException>(() => FragmentBaker.Bake(skin, root, Path));
            Assert.IsNull(AssetDatabase.LoadMainAssetAtPath(Path));
            piece.localPosition = Vector3.zero;
            var data = FragmentBaker.Bake(skin, root, Path);
            int version = data.Version;
            var prefab = data.Template;
            var generated = prefab.transform.GetChild(0).GetComponent<MeshFilter>().sharedMesh;
            var saved = generated.vertices;
            var points = cut.vertices;
            points[1] = Vector3.back;
            cut.vertices = points;
            Assert.IsTrue(FragmentBaker.IsStale(data, skin, root, out _));
            var issue = Assert.Throws<ArgumentException>(() => FragmentBaker.Bake(skin, root, Path));
            StringAssert.Contains("vertex 1", issue.Message);
            cut.vertices = saved;
            piece.gameObject.AddComponent<Rigidbody>();
            issue = Assert.Throws<ArgumentException>(() => FragmentBaker.Bake(skin, root, Path));
            StringAssert.Contains("Procedural", issue.Message);
            Assert.AreSame(prefab, data.Template);
            Assert.AreEqual(version, data.Version);
            Assert.AreSame(generated, prefab.transform.GetChild(0).GetComponent<MeshFilter>().sharedMesh);
            CollectionAssert.AreEqual(saved, generated.vertices);
            Assert.IsTrue(data.Supports(FragmentMotion.Procedural));
        }
    }
}
