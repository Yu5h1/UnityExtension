// Verify the Inspector's shared cut on a static two-material solid, including asset lifetime and reserved UVs.
using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using Yu5h1Lib.EditorExtension;
using Object = UnityEngine.Object;

namespace Yu5h1Lib.Tests
{
    public sealed class FragmentStaticCutTests
    {
        private Scene previous, sandbox;
        private bool wasDirty, blank, preview;
        private string folder;
        private MeshRenderer source;
        private Mesh mesh;
        private Material inside;
        private FragmentEffect effect;
        private FragmentEffectEditor inspector;

        [SetUp]
        public void SetUp()
        {
            previous = SceneManager.GetActiveScene();
            wasDirty = previous.isDirty;
            blank = SceneManager.sceneCount == 1 && previous.path.IsEmpty() && previous.rootCount == 0 && !wasDirty;
            preview = false;
            for (int i = 0; !blank && i < SceneManager.sceneCount; i++)
                if (SceneManager.GetSceneAt(i).path.IsEmpty()) preview = true;
            sandbox = preview ? EditorSceneManager.NewPreviewScene() :
                EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, blank ? NewSceneMode.Single : NewSceneMode.Additive);
            if (!preview && SceneManager.GetActiveScene() != sandbox) Assert.IsTrue(SceneManager.SetActiveScene(sandbox));
            string id = AssetDatabase.CreateFolder("Assets", "StaticCut_" + Guid.NewGuid().ToString("N"));
            folder = AssetDatabase.GUIDToAssetPath(id);
            Assert.IsNotEmpty(folder);
            source = GameObjectUtility.Create<MeshRenderer>();
            if (preview) SceneManager.MoveGameObjectToScene(source.gameObject, sandbox);
            Assert.AreEqual(sandbox, source.gameObject.scene);
            mesh = Box();
            AssetDatabase.CreateAsset(mesh, folder + "/Box.asset");
            source.gameObject.AddComponent<MeshFilter>().sharedMesh = mesh;
            source.sharedMaterials = new[]
            {
                FragmentSkinStage.Lit(folder, "Front", Color.blue, null),
                FragmentSkinStage.Lit(folder, "Sides", Color.green, null)
            };
            inside = FragmentSkinStage.Lit(folder, "Inner", Color.yellow, null);
            effect = source.gameObject.AddComponent<FragmentEffect>();
            effect.Source = source;
            effect.SetPool(1, 1, 1, 1);
            inspector = (FragmentEffectEditor)UnityEditor.Editor.CreateEditor(effect);
        }

        [TearDown]
        public void TearDown()
        {
            if (inspector) Object.DestroyImmediate(inspector);
            if (effect) Undo.ClearUndo(effect);
            if (preview) EditorSceneManager.ClosePreviewScene(sandbox);
            else if (blank)
                EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            else
            {
                SceneManager.SetActiveScene(previous);
                EditorSceneManager.CloseScene(sandbox, true);
            }
            if (!folder.IsEmpty()) Assert.IsTrue(AssetDatabase.DeleteAsset(folder));
            folder = null;
            var restored = SceneManager.GetActiveScene();
            if (blank) Assert.IsTrue(restored.path.IsEmpty() && restored.rootCount == 0);
            else Assert.AreEqual(previous, restored);
            Assert.AreEqual(wasDirty, restored.isDirty);
        }

        [Test]
        public void ReopenedGroupsKeepBothExteriorsCapsAndStaticUvThroughPreview()
        {
            Assert.IsTrue(FragmentCutAuthoring.CanCut(source));
            inspector.CutAndAssign(source, inside, 2, folder);
            string path = folder + "/Static.prefab";
            PrefabUtility.SaveAsPrefabAsset(source.gameObject, path, out bool saved);
            Assert.IsTrue(saved);
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
            var loaded = AssetDatabase.LoadAssetAtPath<GameObject>(path).GetComponent<FragmentEffect>();
            var original = loaded.GetComponent<MeshRenderer>();
            Assert.AreEqual(original, loaded.Source);
            Assert.AreEqual(2, new SerializedObject(loaded).FindProperty("_bodyBudget").intValue);
            Assert.IsNull(FragmentEffectEditor.ValidatePreview(loaded));
            Assert.IsNull(FragmentEffect.CheckRecipe(loaded));
            var expected = original.sharedMaterials.Concat(new[] { inside }).ToArray();
            Assert.AreEqual(3, expected.Length);
            var data = new[] { loaded.Data, loaded.AdditionalGroups.Single().Data };
            Assert.AreNotSame(data[0], data[1]);
            var areas = new float[3];
            using var preview = new FragmentPreview(loaded, 7);
            Assert.AreEqual(2, preview.Root.childCount);
            for (int i = 0; i < 2; i++)
            {
                Assert.AreEqual(mesh, data[i].SourceAsset);
                Assert.IsNull(data[i].SkinMap);
                Assert.AreEqual(1, data[i].PieceCount);
                Assert.IsTrue(data[i].Supports(FragmentMotion.Physics3D));
                Assert.IsTrue(data[i].Supports(FragmentMotion.PhysicsParticles));
                var piece = data[i].Template.transform.GetChild(0);
                Assert.AreEqual(CollisionDetectionMode.ContinuousSpeculative,
                    piece.GetComponent<Rigidbody>().collisionDetectionMode);
                var output = piece.GetComponent<MeshFilter>().sharedMesh;
                Assert.AreEqual(3, output.subMeshCount);
                CollectionAssert.AreEqual(expected, piece.GetComponent<MeshRenderer>().sharedMaterials);
                var visual = preview.Root.GetChild(i);
                Assert.AreSame(output, visual.GetComponent<MeshFilter>().sharedMesh);
                CollectionAssert.AreEqual(expected, visual.GetComponent<MeshRenderer>().sharedMaterials);
                Assert.AreEqual(piece.localPosition, visual.localPosition);
                CheckSection(output, piece.localPosition, areas);
            }
            Assert.AreEqual(16f, areas[0], .0001f);
            Assert.AreEqual(24f, areas[1], .0001f);
            Assert.AreEqual(8f, areas[2], .0001f);
        }

        [Test]
        public void ImpactBakeKeepsDefaultGroupsAndRestoresExistingSetOnFailure()
        {
            inspector.CutAndAssign(source, inside, 2, folder);
            var main = effect.Data;
            var detail = effect.AdditionalGroups.Single();
            var density = FragmentDensity.Radial(Vector3.zero, .8f);
            var centers = new[] { Vector3.left * 2f, Vector3.right * 2f };
            effect.SetCutCenters(centers, density, 8);
            inspector.BakeImpactSet(source, inside, folder, 37);
            var set = effect.Variants;
            Assert.AreEqual(2, set.Length);
            Assert.AreNotSame(set[0].Main, set[1].Main);
            var selected = density;
            selected.Center = centers[1];
            using (var cut = new FragmentPreview(source, inside, 8, FragmentCutMethod.Voronoi, 37, selected))
            {
                cut.ArrangeCut(0, 0);
                var proposed = cut.Root.GetComponentsInChildren<MeshFilter>();
                var saved = new[] { set[1].Main, set[1].Detail }
                    .SelectMany(data => data.Template.GetComponentsInChildren<MeshFilter>()).ToList();
                Assert.AreEqual(saved.Count, proposed.Length);
                foreach (var piece in proposed)
                {
                    var baked = saved.Single(x => x.transform.localPosition == piece.transform.localPosition);
                    CollectionAssert.AreEqual(piece.sharedMesh.vertices, baked.sharedMesh.vertices);
                    CollectionAssert.AreEqual(piece.sharedMesh.triangles, baked.sharedMesh.triangles);
                }
            }
            Assert.AreSame(main, effect.Data);
            Assert.AreSame(detail.Data, effect.AdditionalGroups.Single().Data);
            Assert.IsNull(FragmentRecipeCheck.Check(effect));
            var original = set[1].MainPiecesRoot;
            set[1].MainPiecesRoot = null;
            Assert.IsNotNull(FragmentRecipeCheck.Check(effect));
            set[1].MainPiecesRoot = original;
            string path = folder + "/Impact.prefab";
            PrefabUtility.SaveAsPrefabAsset(source.gameObject, path);
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
            var loaded = AssetDatabase.LoadAssetAtPath<GameObject>(path).GetComponent<FragmentEffect>();
            Assert.AreEqual(set[1].Detail, loaded.Variants[1].Detail);
            Assert.AreEqual(centers[1], loaded.CutCenters[1]);
            Assert.AreEqual(8, loaded.VariantPieces);
            Assert.AreEqual(8, new SerializedObject(loaded).FindProperty("_bodyBudget").intValue);
            Assert.AreEqual(FragmentDistribution.Radial, loaded.CutDensity.Distribution);
            Assert.IsNull(FragmentRecipeCheck.Check(loaded));
            var folders = AssetDatabase.GetSubFolders(folder);
            Assert.Throws<ArgumentException>(() => inspector.BakeImpactSet(source, null, folder, 37));
            centers[1] = centers[0];
            effect.SetCutCenters(centers, density, 8);
            Assert.Throws<ArgumentException>(() => inspector.BakeImpactSet(source, inside, folder, 37));
            CollectionAssert.AreEquivalent(folders, AssetDatabase.GetSubFolders(folder));
            Assert.AreSame(set, effect.Variants);
            Assert.AreSame(main, effect.Data);
        }

        [Test]
        public void VoronoiCutPreviewAndReopenKeepSeedIndependentOfPlayback()
        {
            var recipe = new SerializedObject(effect);
            Assert.AreEqual((int)FragmentCutMethod.Parallel, recipe.FindProperty("_cutMethod").intValue);
            int motionSeed = recipe.FindProperty("_seed").intValue;
            const int count = 8, seed = 1234;
            var transient = new List<Mesh>();
            using (var proposed = new FragmentPreview(source, inside, count, FragmentCutMethod.Voronoi, seed))
            {
                proposed.ArrangeCut(0f, 90f);
                Assert.AreEqual(count, proposed.Root.childCount);
                foreach (Transform item in proposed.Root)
                {
                    var part = item.GetComponent<MeshFilter>().sharedMesh;
                    Assert.IsFalse(EditorUtility.IsPersistent(part));
                    Assert.AreEqual(inside, item.GetComponent<MeshRenderer>().sharedMaterials.Last());
                    transient.Add(part);
                }
            }
            Assert.IsTrue(transient.All(x => !x));
            Assert.IsFalse(effect.Data);
            Assert.AreEqual(0, AssetDatabase.GetSubFolders(folder).Length);
            inspector.CutAndAssign(source, inside, count, folder, FragmentCutMethod.Voronoi, seed);
            var main = effect.Data;
            var detail = effect.AdditionalGroups.Single().Data;
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                inspector.CutAndAssign(source, inside, count, folder, (FragmentCutMethod)999, 42));
            Assert.AreSame(main, effect.Data);
            Assert.AreSame(detail, effect.AdditionalGroups.Single().Data);
            Assert.AreEqual(1, AssetDatabase.GetSubFolders(folder).Length);
            string path = folder + "/Voronoi.prefab";
            var prefab = PrefabUtility.SaveAsPrefabAsset(source.gameObject, path);
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
            var loaded = AssetDatabase.LoadAssetAtPath<GameObject>(path).GetComponent<FragmentEffect>();
            Assert.IsTrue(prefab);
            var saved = new SerializedObject(loaded);
            Assert.AreEqual((int)FragmentCutMethod.Voronoi, saved.FindProperty("_cutMethod").intValue);
            Assert.AreEqual(count, saved.FindProperty("_cutPieces").intValue);
            Assert.AreEqual(seed, saved.FindProperty("_cutSeed").intValue);
            Assert.AreEqual(inside, saved.FindProperty("_cutInterior").objectReferenceValue);
            Assert.AreEqual(motionSeed, saved.FindProperty("_seed").intValue);
            Assert.IsNull(FragmentEffectEditor.ValidatePreview(loaded));
            var areas = new float[3];
            using var preview = new FragmentPreview(loaded, motionSeed);
            Assert.AreEqual(count, preview.Root.childCount);
            foreach (Transform part in preview.Root)
                CheckSection(part.GetComponent<MeshFilter>().sharedMesh, part.localPosition, areas, false);
            Assert.AreEqual(16f, areas[0], .0001f);
            Assert.AreEqual(24f, areas[1], .0001f);
            Assert.Greater(areas[2], 0f);
        }

        [Test]
        public void FailedSecondBakeRollsBackNewAssetsAndKeepsBothExistingGroups()
        {
            inspector.CutAndAssign(source, inside, 2, folder);
            var primary = effect.Data;
            var detail = effect.AdditionalGroups.Single();
            var root = effect.PiecesRoot;
            var outputs = AssetDatabase.GetSubFolders(folder);
            Assert.AreEqual(1, outputs.Length);
            var temporary = Object.Instantiate(mesh);
            var filter = source.GetComponent<MeshFilter>();
            try
            {
                filter.sharedMesh = temporary;
                var error = Assert.Throws<ArgumentException>(() => inspector.CutAndAssign(source, inside, 3, folder));
                StringAssert.Contains("asset", error.Message);
            }
            finally
            {
                filter.sharedMesh = mesh;
                Object.DestroyImmediate(temporary);
            }
            CollectionAssert.AreEqual(outputs, AssetDatabase.GetSubFolders(folder));
            Assert.AreSame(source, effect.Source);
            Assert.AreSame(primary, effect.Data);
            Assert.AreSame(root, effect.PiecesRoot);
            Assert.AreSame(detail.Data, effect.AdditionalGroups.Single().Data);
            Assert.AreSame(detail.PiecesRoot, effect.AdditionalGroups.Single().PiecesRoot);
            Assert.IsNull(FragmentEffect.CheckRecipe(effect));
            Assert.IsNull(FragmentEffectEditor.ValidatePreview(effect));
            inspector.CutAndAssign(source, inside, 3, folder);
            Assert.AreEqual(2, AssetDatabase.GetSubFolders(folder).Length);
            Assert.AreNotSame(primary, effect.Data);
            Assert.IsTrue(primary.Template && detail.Data.Template);
            Assert.IsNull(FragmentEffectEditor.ValidatePreview(effect));
        }

        [Test]
        public void CutRejectsMissingFilterAndOtherRendererKinds()
        {
            var empty = GameObjectUtility.Create<MeshRenderer>(source.transform);
            var sprite = GameObjectUtility.Create<SpriteRenderer>(source.transform);
            Assert.IsFalse(FragmentCutAuthoring.CanCut(sprite));
            var error = Assert.Throws<ArgumentException>(() => FragmentCutAuthoring.Bake(empty, inside, 2, folder));
            StringAssert.Contains("MeshFilter", error.Message);
            Assert.Throws<ArgumentException>(() => FragmentCutAuthoring.Bake(sprite, inside, 2, folder));
            Assert.IsEmpty(AssetDatabase.GetSubFolders(folder));
        }

        [Test]
        public void BothSkinEntryPointsRejectStaticUvPayloads()
        {
            var skin = GameObjectUtility.Create<SkinnedMeshRenderer>(source.transform);
            mesh.AddBlendShapeFrame("Bend", 100, new Vector3[mesh.vertexCount], null, null);
            skin.sharedMesh = mesh;
            skin.sharedMaterials = source.sharedMaterials;
            Assert.IsTrue(FragmentCutAuthoring.CanCut(skin));
            var legacy = Assert.Throws<ArgumentException>(() =>
                FragmentCutAuthoring.Bake(skin: skin, inside: inside, targetPieces: 2, parent: folder));
            var common = Assert.Throws<ArgumentException>(() =>
                FragmentCutAuthoring.Bake((Renderer)skin, inside, 2, folder));
            StringAssert.Contains("reserved", legacy.Message);
            Assert.AreEqual(legacy.Message, common.Message);
            Assert.IsEmpty(AssetDatabase.GetSubFolders(folder));
        }

        private static Vector4 Payload(Vector3 p) => new Vector4(p.z, p.y - 3f, p.x, p.x + 2f * p.z);

        private static Mesh Box()
        {
            var points = new[]
            {
                new Vector3(-2,-1,-1), new Vector3(2,-1,-1), new Vector3(2,1,-1), new Vector3(-2,1,-1),
                new Vector3(-2,-1,1), new Vector3(2,-1,1), new Vector3(2,1,1), new Vector3(-2,1,1)
            };
            var box = new Mesh { vertices = points, subMeshCount = 2 };
            box.SetTriangles(new[] { 0,2,1, 0,3,2, 4,5,6, 4,6,7 }, 0);
            box.SetTriangles(new[] { 0,1,5, 0,5,4, 3,7,6, 3,6,2, 0,4,7, 0,7,3, 1,2,6, 1,6,5 }, 1);
            box.SetUVs(6, new List<Vector3>(points));
            box.SetUVs(7, points.Select(Payload).ToList());
            return box;
        }

        private static void CheckSection(Mesh output, Vector3 center, float[] areas, bool parallel = true)
        {
            var points = output.vertices;
            Assert.AreEqual(3, output.GetVertexAttributeDimension(VertexAttribute.TexCoord6));
            Assert.AreEqual(4, output.GetVertexAttributeDimension(VertexAttribute.TexCoord7));
            var uv6 = new List<Vector3>();
            var uv7 = new List<Vector4>();
            output.GetUVs(6, uv6);
            output.GetUVs(7, uv7);
            // Pure interior points have no exterior UV payload.
            var vertices = parallel ? Enumerable.Range(0, points.Length) :
                output.GetTriangles(0).Concat(output.GetTriangles(1)).Distinct();
            foreach (int v in vertices)
            {
                var p = points[v] + center;
                Assert.Less((p - uv6[v]).magnitude, .00001f);
                Assert.Less((Payload(p) - uv7[v]).magnitude, .00001f);
            }
            for (int slot = 0; slot < areas.Length; slot++)
            {
                var ids = output.GetTriangles(slot);
                if (parallel || slot == 2) Assert.IsNotEmpty(ids);
                for (int i = 0; i < ids.Length; i += 3)
                {
                    var p = points[ids[i]];
                    var cross = Vector3.Cross(points[ids[i + 1]] - p, points[ids[i + 2]] - p);
                    areas[slot] += cross.magnitude * .5f;
                    if (parallel && slot == 2)
                    {
                        Assert.AreEqual(0f, p.x + center.x, .00001f);
                        Assert.Less(cross.x * center.x, 0);
                    }
                }
            }
        }
    }
}
