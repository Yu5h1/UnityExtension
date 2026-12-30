// The saved demo must round-trip both recipes through the same renderer and single effect.
using System;
using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Yu5h1Lib.EditorExtension;

namespace Yu5h1Lib.Tests
{
    public sealed class FragmentStaticSampleTests
    {
        [Test]
        public void ReopenedScenePreservesBothStaticModelsAndTheirMaterials()
        {
            var previous = SceneManager.GetActiveScene();
            if (Application.isBatchMode && SceneManager.sceneCount == 1 && previous.path.IsEmpty() &&
                !previous.isDirty)
                EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            string folder = "Assets/StaticCutTest_" + Guid.NewGuid().ToString("N");
            Assert.IsFalse(AssetDatabase.IsValidFolder(folder));
            Scene scene = default;
            try
            {
                string path = FragmentStaticSample.Create(folder);
                scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Additive);
                var effect = scene.GetRootGameObjects()
                    .SelectMany(root => root.GetComponentsInChildren<FragmentEffect>(true)).Single();
                var source = effect.GetComponent<MeshRenderer>();
                var demo = effect.GetComponent<FragmentStaticDemo>();
                Assert.IsTrue(source && demo && effect.ParticleWorld);
                Assert.AreSame(source, effect.Source);
                Assert.AreEqual(FragmentMotion.Physics3D, effect.Motion);
                Assert.AreEqual(FragmentMotion.PhysicsParticles, effect.AdditionalGroups.Single().Motion);
                var detail = effect.AdditionalGroups[0];
                Assert.AreSame(effect.ParticleWorld, detail.ParticleWorld);
                Assert.IsFalse(FragmentBaker.IsStale(effect.Data, source, effect.PiecesRoot, out string reason), reason);
                Assert.IsFalse(FragmentBaker.IsStale(detail.Data, source, detail.PiecesRoot, out reason), reason);
                Assert.AreSame(effect.Data.SourceAsset, source.GetComponent<MeshFilter>().sharedMesh);
                using var serialized = new SerializedObject(demo);
                var stone = serialized.FindProperty("basaltMain");
                var stoneDetail = serialized.FindProperty("basaltDetail");
                Assert.AreSame(effect.ParticleWorld, stoneDetail.FindPropertyRelative("ParticleWorld").objectReferenceValue);
                var slots = serialized.FindProperty("basaltExterior");
                var exterior = Enumerable.Range(0, slots.arraySize)
                    .Select(i => (Material)slots.GetArrayElementAtIndex(i).objectReferenceValue).ToArray();
                CheckModel("Vessel", "Fired clay", source.sharedMaterials, effect.Data, detail.Data);
                CheckModel("Basalt", "Mineral core", exterior,
                    (FragmentData)stone.FindPropertyRelative("Data").objectReferenceValue,
                    (FragmentData)stoneDetail.FindPropertyRelative("Data").objectReferenceValue);

                void CheckModel(string name, string core, Material[] materials, FragmentData main, FragmentData secondary)
                {
                    var mesh = AssetDatabase.LoadAssetAtPath<Mesh>($"{folder}/{name}.asset");
                    var interior = AssetDatabase.LoadAssetAtPath<Material>($"{folder}/{core}.mat");
                    Assert.IsTrue(mesh && interior && main && secondary);
                    Assert.AreNotSame(main, secondary);
                    Assert.AreEqual(2, materials.Length);
                    Assert.IsTrue(materials.All(m => m && m != interior));
                    foreach (var data in new[] { main, secondary })
                    {
                        Assert.AreSame(mesh, data.SourceAsset);
                        Assert.IsNull(data.SkinMap);
                        Assert.AreEqual(8, data.PieceCount);
                        Assert.IsTrue(data.Supports(FragmentMotion.Physics3D));
                        Assert.IsTrue(data.Supports(FragmentMotion.PhysicsParticles));
                        var filters = data.Template.GetComponentsInChildren<MeshFilter>(true);
                        Assert.AreEqual(data.PieceCount, filters.Length);
                        foreach (var filter in filters)
                        {
                            Assert.AreEqual(3, filter.sharedMesh.subMeshCount);
                            Assert.Greater(filter.sharedMesh.GetIndexCount(2), 0u);
                            CollectionAssert.AreEqual(materials.Concat(new[] { interior }),
                                filter.GetComponent<MeshRenderer>().sharedMaterials);
                        }
                    }
                }
            }
            finally
            {
                if (scene.IsValid()) EditorSceneManager.CloseScene(scene, true);
                if (AssetDatabase.IsValidFolder(folder)) AssetDatabase.DeleteAsset(folder);
            }
        }
    }
}
