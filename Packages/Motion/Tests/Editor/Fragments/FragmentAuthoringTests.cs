// Edit-mode contract for drag validation and a reversible, reference-based batch edit.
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

        private readonly List<GameObject> _objects = new();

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
