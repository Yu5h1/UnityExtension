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
