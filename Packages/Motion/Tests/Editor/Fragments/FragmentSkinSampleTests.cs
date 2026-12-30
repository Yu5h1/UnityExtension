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
    public sealed class FragmentSkinSampleTests
    {
        [Test]
        public void SavedWeightedCharacterRetainsTheCutAndBothMaterialSets()
        {
            var previous = SceneManager.GetActiveScene();
            if (Application.isBatchMode && SceneManager.sceneCount == 1 && previous.path.IsEmpty() &&
                !previous.isDirty)
                EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            string folder = "Assets/FragmentCutTest_" + Guid.NewGuid().ToString("N");
            Assert.IsFalse(AssetDatabase.IsValidFolder(folder));
            Scene scene = default;
            try
            {
                string path = FragmentSkinSample.CreateWeighted(folder);
                scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Additive);
                var effect = scene.GetRootGameObjects()
                    .SelectMany(root => root.GetComponentsInChildren<FragmentEffect>(true)).Single();
                var skin = effect.GetComponent<SkinnedMeshRenderer>();
                Assert.AreEqual(skin, effect.Source);
                Assert.AreEqual(83, skin.bones.Length);
                Assert.AreEqual(1856, skin.sharedMesh.boneWeights.Count(v => v.weight1 > .0001f));
                Assert.AreEqual(5024 * 3, skin.sharedMesh.triangles.Length);
                var inside = AssetDatabase.LoadAssetAtPath<Material>(folder + "/Coral core.mat");
                Assert.IsTrue(inside);
                Assert.AreEqual(1, effect.AdditionalGroups.Length);
                var detail = effect.AdditionalGroups[0];
                Assert.AreEqual(FragmentMotion.Physics3D, effect.Motion);
                Assert.AreEqual(FragmentMotion.PhysicsParticles, detail.Motion);
                Assert.AreEqual(effect.ParticleWorld, detail.ParticleWorld);
                Assert.IsFalse(FragmentBaker.IsStale(effect.Data, skin, effect.PiecesRoot, out string reason), reason);
                Assert.IsFalse(FragmentBaker.IsStale(detail.Data, skin, detail.PiecesRoot, out reason), reason);
                int pieces = 0, caps = 0;
                var faces = new System.Collections.Generic.List<int>();
                var weights = new System.Collections.Generic.List<Vector3>();
                foreach (var data in new[] { effect.Data, detail.Data })
                {
                    Assert.IsTrue(data.Supports(FragmentMotion.Physics3D) && data.Supports(FragmentMotion.PhysicsParticles));
                    foreach (var filter in data.Template.GetComponentsInChildren<MeshFilter>(true))
                    {
                        var mesh = filter.sharedMesh;
                        Assert.AreEqual(3, mesh.subMeshCount);
                        CollectionAssert.AreEqual(skin.sharedMaterials.Concat(new[] { inside }),
                            filter.GetComponent<MeshRenderer>().sharedMaterials);
                        Assert.IsTrue(FragmentSkinMap.TryReadSourceMap(mesh, faces, weights, out int outside, out bool fit));
                        Assert.IsTrue(fit && outside > 0);
                        caps += (int)mesh.GetIndexCount(2);
                        pieces++;
                    }
                }
                Assert.AreEqual(24, pieces);
                Assert.Greater(caps, 0);
                var previousData = effect.Data;
                var inspector = (FragmentEffectEditor)UnityEditor.Editor.CreateEditor(effect);
                try
                {
                    Assert.Throws<ArgumentException>(() => inspector.CutAndAssign(skin, null, 24, folder));
                    Assert.AreSame(previousData, effect.Data);
                    Assert.AreEqual(1, AssetDatabase.GetSubFolders(folder).Length);
                    inspector.CutAndAssign(skin, inside, 16, folder);
                    Assert.AreEqual(2, AssetDatabase.GetSubFolders(folder).Length);
                    Assert.AreSame(skin, effect.Source);
                    Assert.AreNotSame(previousData, effect.Data);
                    Assert.IsTrue(previousData && previousData.Template);
                    Assert.AreEqual(FragmentMotion.Physics3D, effect.Motion);
                    Assert.AreEqual(FragmentMotion.Physics3D, effect.AdditionalGroups.Single().Motion);
                    Assert.AreEqual(effect.ParticleWorld, effect.AdditionalGroups[0].ParticleWorld);
                    Assert.IsFalse(FragmentBaker.IsStale(effect.Data, skin, effect.PiecesRoot, out reason), reason);
                }
                finally { UnityEngine.Object.DestroyImmediate(inspector); }
            }
            finally
            {
                if (scene.IsValid()) EditorSceneManager.CloseScene(scene, true);
                if (AssetDatabase.IsValidFolder(folder)) Assert.IsTrue(AssetDatabase.DeleteAsset(folder));
            }
        }

        [Test]
        public void SavedCharacterHasTwoPhysicalGroupsAndAnimatedSource()
        {
            var previous = SceneManager.GetActiveScene();
            if (Application.isBatchMode && SceneManager.sceneCount == 1 && previous.path.IsEmpty() &&
                !previous.isDirty)
                EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            string folder = "Assets/FragmentSkinTest_" + Guid.NewGuid().ToString("N");
            Assert.IsFalse(AssetDatabase.IsValidFolder(folder));
            Scene scene = default;
            try
            {
                string path = FragmentSkinSample.Create(folder);
                Assert.Throws<System.IO.IOException>(() => FragmentSkinSample.Create(folder));
                scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Additive);
                var effect = scene.GetRootGameObjects()
                    .SelectMany(root => root.GetComponentsInChildren<FragmentEffect>(true)).Single();
                var skin = effect.GetComponent<SkinnedMeshRenderer>();
                Assert.That(effect.Source, Is.EqualTo(skin));
                Assert.IsTrue(effect.GetComponent<FragmentSkinPanel>());
                Assert.IsTrue(effect.GetComponent<FragmentSkinDemo>());
                Assert.That(effect.AdditionalGroups, Has.Length.EqualTo(1));
                var secondary = effect.AdditionalGroups[0];
                Assert.That(effect.Motion, Is.EqualTo(FragmentMotion.Physics3D));
                Assert.That(secondary.Motion, Is.EqualTo(FragmentMotion.PhysicsParticles));
                Assert.That(secondary.ParticleWorld, Is.EqualTo(effect.ParticleWorld));
                Assert.IsTrue(effect.ParticleWorld.Floor);
                Assert.That(effect.Data.PieceCount, Is.EqualTo(15));
                Assert.That(secondary.Data.PieceCount, Is.EqualTo(32));
                foreach (var data in new[] { effect.Data, secondary.Data })
                {
                    Assert.IsTrue(data.Supports(FragmentMotion.Physics3D));
                    Assert.IsTrue(data.Supports(FragmentMotion.PhysicsParticles));
                }
                Assert.IsFalse(FragmentBaker.IsStale(effect.Data, skin, effect.PiecesRoot, out string primary), primary);
                Assert.IsFalse(FragmentBaker.IsStale(secondary.Data, skin, secondary.PiecesRoot, out string detail), detail);
                int indices = new[] { effect.PiecesRoot, secondary.PiecesRoot }
                    .SelectMany(root => root.GetComponentsInChildren<MeshFilter>(true))
                    .Sum(piece => (int)piece.sharedMesh.GetIndexCount(0));
                Assert.AreEqual(skin.sharedMesh.triangles.Length, indices);

                var animation = skin.GetComponent<UnityEngine.Animation>();
                foreach (string name in new[] { "Run", "Strike" })
                {
                    var clip = animation.GetClip(name);
                    Assert.IsTrue(clip && clip.length > 0f);
                    clip.SampleAnimation(skin.gameObject, .18f * clip.length);
                    var before = skin.bones.Select(bone => bone.position).ToArray();
                    clip.SampleAnimation(skin.gameObject, .68f * clip.length);
                    Assert.That(skin.bones.Select((bone, i) => Vector3.Distance(before[i], bone.position)).Max(),
                        Is.GreaterThan(.05f), name);
                }
            }
            finally
            {
                if (scene.IsValid()) EditorSceneManager.CloseScene(scene, true);
                if (AssetDatabase.IsValidFolder(folder)) Assert.IsTrue(AssetDatabase.DeleteAsset(folder));
            }
        }
    }
}
