// Edit-mode contract for binding, reversible group edits, recipe validation and isolated preview.
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Yu5h1Lib.EditorExtension;
using Outcome = Yu5h1Lib.EditorExtension.FragmentBindingUtility.Outcome;

namespace Yu5h1Lib.Tests
{
    public sealed class FragmentAuthoringTests
    {
        private sealed class AdditionalSource : MonoBehaviour, IFragmentOps
        {
            public Component Raw => this;
            public bool Validate(out string error)
            {
                error = null;
                return true;
            }
        }

        private sealed class GridSource : MonoBehaviour, IFragmentSurface
        {
            public Component Raw => this;
            public bool NeedsElementName => true;
            public System.Func<int, IFragmentLayer> CreateLayer => throw new System.InvalidOperationException();
            public bool Validate(out string error) { error = null; return true; }
            public bool Resolve(string name, out string error) => throw new System.InvalidOperationException();
        }

        [Test]
        public void BakeGridSavesNormalizedLayoutWithoutAccessingALivePanel()
        {
            string id = AssetDatabase.CreateFolder("Assets", "Grid_" + System.Guid.NewGuid().ToString("N"));
            _folder = AssetDatabase.GUIDToAssetPath(id);
            var host = Target(false);
            var source = host.AddComponent<GridSource>();
            string path = _folder + "/Grid.asset";
            var size = new Vector2Int(4, 2);
            var data = FragmentEffectEditor.BakeGrid(source, size, path, null);
            int version = data.Version;
            Assert.IsTrue(data.IsSurface && data.Supports(FragmentMotion.Procedural));
            Assert.IsFalse(data.Supports(FragmentMotion.Physics3D));
            Assert.AreEqual(new Rect(0.75f, 0.5f, 0.25f, 0.5f), data.GetCell(7));
            Assert.AreEqual(version, FragmentEffectEditor.BakeGrid(source, size, path, data).Version);
            Assert.Throws<System.InvalidOperationException>(() => FragmentEffectEditor.BakeGrid(source, size, path, null));
            Assert.Throws<System.ArgumentOutOfRangeException>(() => data.ConfigureSurface(source, 0, 2));
            Assert.AreEqual(version, data.Version);
            FragmentEffectEditor.BakeGrid(source, Vector2Int.one, path, data);
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
            var effect = host.GetComponent<FragmentEffect>();
            effect.Configure(source, AssetDatabase.LoadAssetAtPath<FragmentData>(path), FragmentMotion.Procedural);
            Assert.AreEqual(1, effect.Data.PieceCount);
            Assert.AreEqual(version + 1, effect.Data.Version);
            Assert.IsNotEmpty(FragmentRecipeCheck.Check(effect));
            effect.ElementName = "badge";
            Assert.IsNull(FragmentRecipeCheck.Check(effect));
            Assert.IsNull(FragmentEffectEditor.ValidatePreview(effect));
        }

        private readonly List<GameObject> _objects = new();
        private string _folder;

        private GameObject Target(bool mesh = true)
        {
            var go = mesh ? GameObject.CreatePrimitive(PrimitiveType.Cube) : new GameObject();
            go.name = "Same name";
            _objects.Add(go);
            go.AddComponent<FragmentEffect>();
            return go;
        }

        [TearDown]
        public void TearDown()
        {
            foreach (var go in _objects)
                Object.DestroyImmediate(go);
            _objects.Clear();
            if (!_folder.IsEmpty()) AssetDatabase.DeleteAsset(_folder);
            _folder = null;
        }

        private static GameObject Pieces(GameObject owner, string name)
        {
            var root = new GameObject(name);
            root.transform.SetParent(owner.transform, false);
            root.SetActive(false);
            var piece = GameObject.CreatePrimitive(PrimitiveType.Cube);
            piece.transform.SetParent(root.transform, false);
            piece.GetComponent<BoxCollider>().size = new Vector3(1, 0.2f, 1);
            piece.AddComponent<Rigidbody>();
            return root;
        }

        [Test]
        public void AddingAndRemovingGroupsIsReversibleAndDoesNotDuplicateThePreviousRecipe()
        {
            var effect = Target().GetComponent<FragmentEffect>();
            effect.Source = effect.GetComponent<MeshRenderer>();
            effect.Motion = FragmentMotion.Physics3D;
            effect.Seed = 79;
            using var serialized = new SerializedObject(effect);
            var groups = serialized.FindProperty("_additionalGroups");
            Assert.That(groups.arraySize, Is.Zero);
            Undo.IncrementCurrentGroup();
            var first = FragmentEffectEditor.AddGroup(groups);
            first.FindPropertyRelative("Name").stringValue = "Chips";
            first.FindPropertyRelative("PiecesRoot").objectReferenceValue = effect.gameObject;
            first.FindPropertyRelative("Optional").boolValue = true;
            first.FindPropertyRelative("OverrideLaunch").boolValue = true;
            first.FindPropertyRelative("Capacity").intValue = 11;
            serialized.ApplyModifiedProperties();
            Undo.FlushUndoRecordObjects();
            Undo.PerformUndo();
            Assert.That(effect.AdditionalGroups, Is.Empty);
            Undo.PerformRedo();
            Assert.That(effect.AdditionalGroups.Single().Capacity, Is.EqualTo(11));

            serialized.Update();
            groups = serialized.FindProperty("_additionalGroups");
            FragmentEffectEditor.AddGroup(groups);
            serialized.ApplyModifiedProperties();
            var extra = effect.AdditionalGroups[1];
            Assert.That(extra.Enabled, Is.True);
            Assert.That(extra.PiecesRoot, Is.Null);
            Assert.That(extra.Optional || extra.OverrideLaunch || extra.OverrideLifetime, Is.False);
            Assert.That(extra.Capacity, Is.EqualTo(new FragmentGroupSettings().Capacity));
            Assert.That(extra.FadeCurve.length, Is.EqualTo(2));

            Undo.IncrementCurrentGroup();
            groups.DeleteArrayElementAtIndex(0);
            serialized.ApplyModifiedProperties();
            Assert.That(effect.AdditionalGroups.Single().Optional, Is.False);
            Undo.FlushUndoRecordObjects();
            Undo.PerformUndo();
            Assert.That(effect.AdditionalGroups[0].Name, Is.EqualTo("Chips"));
            Assert.That(effect.AdditionalGroups[0].PiecesRoot, Is.SameAs(effect.gameObject));
            Assert.That(effect.Motion, Is.EqualTo(FragmentMotion.Physics3D));
            Assert.That(effect.Seed, Is.EqualTo(79));
            Assert.That(effect.Source, Is.SameAs(effect.GetComponent<MeshRenderer>()));
        }

        [Test]
        public void BakedGroupKeepsItsOwnDataWorldPoolAndOverridesAcrossPrefabImport()
        {
            string id = AssetDatabase.CreateFolder("Assets", "FragmentGroups_" + System.Guid.NewGuid().ToString("N"));
            _folder = AssetDatabase.GUIDToAssetPath(id);
            Assert.That(_folder, Is.Not.Empty);
            var go = Target();
            var effect = go.GetComponent<FragmentEffect>();
            var source = go.GetComponent<MeshRenderer>();
            var primary = Pieces(go, "Primary");
            var chips = Pieces(go, "Chips");
            effect.PiecesRoot = primary;
            var original = FragmentBaker.Bake(source, primary, _folder + "/Primary.asset");
            effect.Configure(source, original, FragmentMotion.Physics3D);
            effect.AdditionalGroups = new[]
            {
                new FragmentGroupSettings
                {
                    Name = "Splinters", Optional = true, PiecesRoot = chips, Motion = FragmentMotion.PhysicsParticles,
                    ParticleWorld = go.AddComponent<FragmentParticleWorld>(), Prewarm = 2, Retained = 4, Capacity = 6,
                    OverrideLaunch = true, Seed = 23, Speed = 4f, Direction = Vector3.left, Spin = 20f,
                    OverrideLifetime = true, Duration = 1f, Fade = 0.2f,
                    FadeCurve = AnimationCurve.Linear(0f, 0f, 1f, 0.75f)
                }
            };
            using (var serialized = new SerializedObject(effect))
            {
                var entry = serialized.FindProperty("_additionalGroups").GetArrayElementAtIndex(0);
                FragmentEffectEditor.BakeInto(entry.FindPropertyRelative("Data"), source, chips, _folder + "/Chips.asset");
            }
            var data = effect.AdditionalGroups[0].Data;
            Assert.That(data, Is.Not.Null);
            Assert.That(data, Is.Not.SameAs(original));
            Assert.That(effect.Data, Is.SameAs(original));
            Assert.That(FragmentEffect.CheckRecipe(effect), Is.Null);
            Assert.That(FragmentEffectEditor.ValidatePreview(effect), Is.Null);

            string path = _folder + "/Effect.prefab";
            Assert.IsTrue(PrefabUtility.SaveAsPrefabAsset(go, path));
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
            var saved = AssetDatabase.LoadAssetAtPath<GameObject>(path).GetComponent<FragmentEffect>();
            var group = saved.AdditionalGroups.Single();
            Assert.That(saved.Data, Is.SameAs(original));
            Assert.That(saved.Source, Is.SameAs(saved.GetComponent<MeshRenderer>()));
            Assert.IsTrue(saved.transform.TryFind("Primary", out var savedPrimary));
            Assert.IsTrue(saved.transform.TryFind("Chips", out var savedChips));
            Assert.That(saved.PiecesRoot, Is.SameAs(savedPrimary.gameObject));
            Assert.That(group.Data, Is.SameAs(data));
            Assert.That(group.PiecesRoot, Is.SameAs(savedChips.gameObject));
            Assert.That(group.ParticleWorld, Is.SameAs(saved.GetComponent<FragmentParticleWorld>()));
            Assert.That(group.Motion, Is.EqualTo(FragmentMotion.PhysicsParticles));
            Assert.That(group.Enabled && group.Optional && group.OverrideLaunch && group.OverrideLifetime, Is.True);
            Assert.That((group.Prewarm, group.Retained, group.Capacity), Is.EqualTo((2, 4, 6)));
            Assert.That((group.Seed, group.Speed, group.Spin), Is.EqualTo((23, 4f, 20f)));
            Assert.That(group.Direction, Is.EqualTo(Vector3.left));
            Assert.That((group.Duration, group.Fade), Is.EqualTo((1f, 0.2f)));
            Assert.That(group.FadeCurve.Evaluate(1f), Is.EqualTo(0.75f).Within(0.0001f));
            Assert.That(FragmentEffect.CheckRecipe(saved), Is.Null);

            chips.transform.GetChild(0).localPosition += Vector3.right;
            Assert.That(FragmentEffect.CheckRecipe(effect), Does.Contain("Splinters"));
            effect.AdditionalGroups[0].Enabled = false;
            Assert.That(FragmentEffect.CheckRecipe(effect), Is.Null);
            Assert.That(FragmentEffectEditor.OpenReferences(data).Any(item => item.Contains("Splinters")), Is.True);
            FragmentBaker.Clear(data);
            Assert.That(original.Template, Is.Not.Null);
            effect.AdditionalGroups[0].Enabled = true;
            Assert.That(FragmentEffect.CheckRecipe(effect), Does.Contain("Splinters"));
        }

        [Test]
        public void PreviewSharesTheHitAndHonorsLaunchLifetimeAndDisabledGroupsWithoutBorrowing()
        {
            var go = Target();
            var effect = go.GetComponent<FragmentEffect>();
            var data = ScriptableObject.CreateInstance<FragmentData>();
            try
            {
                var source = go.GetComponent<MeshRenderer>();
                data.Configure(source, Pieces(go, "Template"));
                effect.Configure(source, data, FragmentMotion.Physics3D);
                effect.Hold = true;
                effect.Seed = 98;
                effect.AdditionalGroups = new[]
                {
                    new FragmentGroupSettings { Data = data, Motion = FragmentMotion.Procedural, Speed = 0f },
                    new FragmentGroupSettings
                    {
                        Data = data, Motion = FragmentMotion.Procedural,
                        OverrideLaunch = true, Speed = 0f, OverrideLifetime = true, Duration = 0.25f
                    },
                    new FragmentGroupSettings { Name = "Missing", Enabled = false }
                };
                Assert.That(FragmentEffectEditor.ValidatePreview(effect), Is.Null);
                Transform copy;
                using (var preview = new FragmentPreview(effect, effect.Seed))
                {
                    copy = preview.Root;
                    Assert.That(copy.childCount, Is.EqualTo(3));
                    Assert.That(copy.GetComponentsInChildren<Collider>(), Is.Empty);
                    Assert.That(copy.GetComponentsInChildren<Rigidbody>(), Is.Empty);
                    var first = copy.GetChild(0);
                    var inherited = copy.GetChild(1);
                    var stationary = copy.GetChild(2);
                    var origin = stationary.position;
                    preview.Play();
                    preview.Sample(0.1f);
                    Assert.That(Vector3.Distance(first.position, inherited.position), Is.LessThan(0.0001f));
                    Assert.That(Vector3.Distance(first.position, stationary.position), Is.GreaterThan(0.01f));
                    Assert.That(Vector3.Distance(stationary.position, origin + Physics.gravity * 0.005f), Is.LessThan(0.0001f));
                    preview.Sample(0.3f);
                    Assert.That(inherited.GetComponent<Renderer>().enabled, Is.True);
                    Assert.That(stationary.GetComponent<Renderer>().enabled, Is.False);
                    preview.Sample(0f);
                    Assert.That(stationary.GetComponent<Renderer>().enabled, Is.True);
                    Assert.That(stationary.position, Is.EqualTo(origin));
                }
                Assert.IsFalse(copy);
                Assert.That(effect.ActiveCount + effect.AvailableCount, Is.Zero);
                Assert.IsTrue(source.enabled);
                effect.AdditionalGroups[2].Enabled = true;
                Assert.That(FragmentEffectEditor.ValidatePreview(effect), Does.Contain("Missing"));
            }
            finally { Object.DestroyImmediate(data); }
        }

#if FRAGMENT_TEST_SPRITES
        [Test]
        public void SpriteAssignmentSurvivesPrefabImport()
        {
            var go = Target(false);
            var sprite = go.AddComponent<SpriteRenderer>();
            sprite.sprite = AssetDatabase.GetBuiltinExtraResource<Sprite>("UI/Skin/UISprite.psd");
            Assert.IsTrue(sprite.sprite);
            var effect = go.GetComponent<FragmentEffect>();
            using var serialized = new SerializedObject(effect);
            var field = serialized.FindProperty("_source");
            var filter = TypeRestrictionDrawer.Filter.Find(typeof(FragmentSourceResolver));
            Assert.AreSame(sprite, filter.Validate(sprite, field));
            Assert.AreSame(sprite, filter.Validate(go, field));
            var results = FragmentBindingUtility.Apply(FragmentBindingUtility.Preview(new[] { go }));
            Assert.AreEqual(Outcome.Bound, results.Single().Status);
            Assert.AreSame(sprite, effect.Source);
            string path = AssetDatabase.GenerateUniqueAssetPath("Assets/Fragment Sprite Binding.prefab");
            var prefab = PrefabUtility.SaveAsPrefabAsset(go, path);
            Assert.IsTrue(prefab);
            try
            {
                AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
                var saved = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                Assert.AreSame(saved.GetComponent<SpriteRenderer>(), saved.GetComponent<FragmentEffect>().Source);
            }
            finally { AssetDatabase.DeleteAsset(path); }
        }
#endif

        [Test]
        public void FilterKeepsAnExplicitComponentAndRejectsInvalidOrAmbiguousDrops()
        {
            var go = Target();
            var effect = go.GetComponent<FragmentEffect>();
            var mesh = go.GetComponent<MeshRenderer>();
            effect.Source = mesh;
            using var serialized = new SerializedObject(effect);
            var field = serialized.FindProperty("_source");
            var filter = TypeRestrictionDrawer.Filter.Find(typeof(FragmentSourceResolver));
            Assert.That(filter, Is.TypeOf<FragmentSourceFilter>());
            Assert.That(filter.Validate(go, field), Is.SameAs(mesh));
            Assert.That(filter.Validate(go.transform, field), Is.Null);
            Assert.That(filter.Validate(Target(false), field), Is.Null);
            var second = go.AddComponent<AdditionalSource>();
            Assert.That(filter.Validate(go, field), Is.Null);
            Assert.That(filter.Validate(second, field), Is.SameAs(second));
            Assert.That(filter.Validate(mesh, field), Is.SameAs(mesh));
            Assert.That(field.objectReferenceValue, Is.SameAs(mesh));
            Assert.That(effect.Current.IsActive, Is.False);
            Assert.That(effect.AvailableCount, Is.Zero);
        }

        [Test]
        public void PreviewThenApplyTwicePreservesManualAssignmentsAndUndoesTogether()
        {
            var first = Target();
            var second = Target();
            var manual = Target();
            var ambiguous = Target();
            ambiguous.AddComponent<AdditionalSource>();
            var unsupported = Target(false);
            var missing = Target();
            Object.DestroyImmediate(missing.GetComponent<FragmentEffect>());
            var preserved = manual.GetComponent<FragmentEffect>();
            preserved.Source = first.GetComponent<MeshRenderer>();
            var selected = new[] { first, second, manual, ambiguous, unsupported, missing, first };
            var preview = FragmentBindingUtility.Preview(selected);
            Assert.That(preview.Select(row => row.Status), Is.EqualTo(new[]
            {
                Outcome.Ready, Outcome.Ready, Outcome.Unchanged, Outcome.Choose, Outcome.Unsupported, Outcome.Missing
            }));
            Assert.That(first.GetComponent<FragmentEffect>().Source, Is.Null);
            Assert.That(second.GetComponent<FragmentEffect>().Source, Is.Null);
            var applied = FragmentBindingUtility.Apply(preview);
            Assert.That(applied.Count(row => row.Status == Outcome.Bound), Is.EqualTo(2));
            Assert.That(first.GetComponent<FragmentEffect>().Source, Is.SameAs(first.GetComponent<MeshRenderer>()));
            Assert.That(second.GetComponent<FragmentEffect>().Source, Is.SameAs(second.GetComponent<MeshRenderer>()));
            var repeated = FragmentBindingUtility.Apply(FragmentBindingUtility.Preview(selected));
            Assert.That(repeated.Any(row => row.Status == Outcome.Bound), Is.False);
            Undo.FlushUndoRecordObjects();
            Undo.PerformUndo();
            Assert.That(first.GetComponent<FragmentEffect>().Source, Is.Null);
            Assert.That(second.GetComponent<FragmentEffect>().Source, Is.Null);
            Assert.That(preserved.Source, Is.SameAs(first.GetComponent<MeshRenderer>()));
        }

        [Test]
        public void CandidateChangesBetweenPreviewAndApplyAreSkipped()
        {
            var go = Target();
            var preview = FragmentBindingUtility.Preview(new[] { go });
            go.AddComponent<AdditionalSource>();
            Assert.That(FragmentBindingUtility.Apply(preview)[0].Status, Is.EqualTo(Outcome.Choose));
            Assert.That(go.GetComponent<FragmentEffect>().Source, Is.Null);
        }
    }
}
