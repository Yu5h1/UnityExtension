// Reload both labs and check the alternate partitions before any Play mode code can repair their wiring.
using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Yu5h1Lib.EditorExtension;

namespace Yu5h1Lib.Tests
{
    public sealed class FragmentVoronoiSampleTests
    {
        [TestCase(false, TestName = "KilnSavesTwoPartitionsForEachModel")]
        [TestCase(true, TestName = "VectorSavesTwoPartitionsForTheSameRig")]
        public void ReopenBakedCuts(bool animated)
        {
            var previous = SceneManager.GetActiveScene();
            if (Application.isBatchMode && SceneManager.sceneCount == 1 && previous.path.IsEmpty() &&
                !previous.isDirty)
                EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            string folder = $"Assets/FragmentVoronoiTest_{Guid.NewGuid():N}";
            Assert.IsFalse(AssetDatabase.IsValidFolder(folder));
            Scene scene = default;
            try
            {
                string path = animated ? FragmentSkinSample.CreateWeighted(folder) : FragmentStaticSample.Create(folder);
                scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Additive);
                var effect = scene.GetRootGameObjects()
                    .SelectMany(root => root.GetComponentsInChildren<FragmentEffect>(true)).Single();
                var source = (Renderer)effect.Source;
                var detail = effect.AdditionalGroups.Single();
                var interior = AssetDatabase.LoadAssetAtPath<Material>(
                    folder + (animated ? "/Coral core.mat" : "/Fired clay.mat"));
                Assert.IsTrue(interior && effect.ParticleWorld);
                if (interior.HasProperty("_EmissionColor"))
                {
                    Assert.IsTrue(interior.IsKeywordEnabled("_EMISSION"));
                    Assert.AreEqual(0, (int)(interior.globalIlluminationFlags & MaterialGlobalIlluminationFlags.EmissiveIsBlack));
                }
                using var recipe = new SerializedObject(effect);
                Assert.AreEqual((int)FragmentCutMethod.Parallel, recipe.FindProperty("_cutMethod").intValue);
                Assert.AreEqual(animated ? 24 : 16, recipe.FindProperty("_cutPieces").intValue);
                Assert.AreEqual(1234, recipe.FindProperty("_cutSeed").intValue);
                Assert.AreSame(interior, recipe.FindProperty("_cutInterior").objectReferenceValue);
                Component demo = animated ? effect.GetComponent<FragmentSkinDemo>() : effect.GetComponent<FragmentStaticDemo>();
                using var wiring = new SerializedObject(demo);
                Assert.AreSame(effect.Data, wiring.FindProperty("generatedMain").objectReferenceValue);
                Assert.AreSame(detail.Data, wiring.FindProperty("generatedDetail").objectReferenceValue);
                var all = new HashSet<FragmentData> { effect.Data, detail.Data };
                var impactGroups = new HashSet<FragmentData>();
                Assert.AreEqual(animated ? 44 : 16, effect.VariantPieces);
                Assert.AreEqual(FragmentDistribution.Radial, effect.CutDensity.Distribution);
                Assert.Greater(effect.CutDensity.Radius, 0f);
                CollectionAssert.AreEqual(effect.CutCenters, effect.Variants.Select(item => item.Center));
                int largest = CheckImpacts(recipe.FindProperty("_variants"));
                Assert.GreaterOrEqual(recipe.FindProperty("_bodyBudget").intValue, largest);
                CheckPartition(animated ? "voronoi" : "vesselVoronoi", interior);
                if (!animated)
                {
                    source.GetComponent<MeshFilter>().sharedMesh = AssetDatabase.LoadAssetAtPath<Mesh>(folder + "/Basalt.asset");
                    var exterior = wiring.FindProperty("basaltExterior");
                    source.sharedMaterials = Enumerable.Range(0, exterior.arraySize)
                        .Select(i => (Material)exterior.GetArrayElementAtIndex(i).objectReferenceValue).ToArray();
                    foreach (var name in new[] { "basaltMain", "basaltDetail" })
                        all.Add((FragmentData)wiring.FindProperty(name).FindPropertyRelative("Data").objectReferenceValue);
                    CheckPartition("basaltVoronoi", AssetDatabase.LoadAssetAtPath<Material>(folder + "/Mineral core.mat"));
                    largest = Mathf.Max(largest, CheckImpacts(wiring.FindProperty("basaltImpacts")));
                }
                Assert.AreEqual(animated ? 4 : 8, all.Count);
                Assert.AreEqual(animated ? 10 : 20, impactGroups.Count);
                Assert.IsFalse(impactGroups.Overlaps(all));
                Assert.GreaterOrEqual(effect.ParticleWorld.Capacity, all.Sum(data => data.PieceCount) + largest);

                int CheckImpacts(SerializedProperty variants)
                {
                    var mesh = source is SkinnedMeshRenderer rig ? rig.sharedMesh : source.GetComponent<MeshFilter>().sharedMesh;
                    var centers = new HashSet<Vector3>();
                    int maximum = 0;
                    Assert.AreEqual(5, variants.arraySize);
                    for (int i = 0; i < variants.arraySize; i++)
                    {
                        var variant = variants.GetArrayElementAtIndex(i);
                        var center = variant.FindPropertyRelative("Center").vector3Value;
                        Assert.IsTrue(centers.Add(center));
                        Assert.Less(Vector3.Distance(center, FragmentEffect.ProjectCutCenter(mesh, center)), .0001f);
                        Assert.IsNotEmpty(variant.FindPropertyRelative("Label").stringValue);
                        int count = 0;
                        foreach (var field in new[] { "Main", "Detail" })
                        {
                            var data = (FragmentData)variant.FindPropertyRelative(field).objectReferenceValue;
                            var input = (GameObject)variant.FindPropertyRelative(field + "PiecesRoot").objectReferenceValue;
                            Assert.IsTrue(data && input && impactGroups.Add(data));
                            Assert.AreSame(mesh, data.SourceAsset);
                            Assert.IsFalse(FragmentBaker.IsStale(data, source, input, out string issue), issue);
                            Assert.IsTrue(data.Supports(FragmentMotion.Physics3D));
                            Assert.IsTrue(data.Supports(FragmentMotion.PhysicsParticles));
                            Assert.AreEqual(animated, data.SkinMap != null);
                            count += data.PieceCount;
                        }
                        Assert.GreaterOrEqual(count, effect.VariantPieces);
                        maximum = Mathf.Max(maximum, count);
                    }
                    return maximum;
                }

                void CheckPartition(string field, Material core)
                {
                    Assert.IsTrue(core);
                    var pair = wiring.FindProperty(field);
                    var main = pair.FindPropertyRelative("Main");
                    var small = pair.FindPropertyRelative("Detail");
                    Assert.AreSame(effect.ParticleWorld, small.FindPropertyRelative("ParticleWorld").objectReferenceValue);
                    var colors = source.sharedMaterials.Concat(new[] { core }).ToArray();
                    var faces = new List<int>();
                    var weights = new List<Vector3>();
                    int caps = 0, interiorCopies = 0;
                    foreach (var group in new[] { main, small })
                    {
                        var data = (FragmentData)group.FindPropertyRelative("Data").objectReferenceValue;
                        var root = (GameObject)group.FindPropertyRelative("PiecesRoot").objectReferenceValue;
                        Assert.IsTrue(all.Add(data), "A partition reused another group's geometry.");
                        Assert.IsTrue(group.FindPropertyRelative("Enabled").boolValue);
                        Assert.IsFalse(group.FindPropertyRelative("Optional").boolValue);
                        Assert.IsFalse(FragmentBaker.IsStale(data, source, root, out string reason), reason);
                        Assert.IsTrue(data.Supports(FragmentMotion.Physics3D));
                        Assert.IsTrue(data.Supports(FragmentMotion.PhysicsParticles));
                        Assert.AreEqual(animated, data.SkinMap != null);
                        var filters = data.Template.GetComponentsInChildren<MeshFilter>(true);
                        Assert.Greater(filters.Length, 0);
                        Assert.AreEqual(data.PieceCount, filters.Length);
                        foreach (var filter in filters)
                        {
                            var mesh = filter.sharedMesh;
                            CollectionAssert.AreEqual(colors, filter.GetComponent<MeshRenderer>().sharedMaterials);
                            Assert.AreEqual(colors.Length, mesh.subMeshCount);
                            caps += (int)mesh.GetIndexCount(colors.Length - 1);
                            if (!animated) continue;
                            Assert.IsTrue(FragmentSkinMap.TryReadSourceMap(mesh, faces, weights, out _, out bool fit));
                            Assert.IsTrue(fit);
                            Assert.AreEqual(mesh.vertexCount, faces.Count);
                            int index = filter.transform.GetSiblingIndex();
                            for (int v = 0; v < faces.Count; ++v)
                            {
                                if (faces[v] >= 0) continue;
                                Assert.IsTrue(data.SkinMap.TryGetInteriorBinding(index, v,
                                    out _, out _, out _, out _, out var binding));
                                Assert.AreEqual(1f, binding.x + binding.y + binding.z + binding.w, .00001f);
                                ++interiorCopies;
                            }
                        }
                    }
                    Assert.Greater(caps, 0);
                    if (animated) Assert.Greater(interiorCopies, 0, "Exercise four-source binding on the real rig.");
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
