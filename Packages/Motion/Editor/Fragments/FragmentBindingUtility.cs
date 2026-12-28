// Dragging and batch editing share the same resolution rule and always store a concrete component.
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Yu5h1Lib.EditorExtension
{
    /// <summary>Restricts the source field to a component understood by the installed adapters.</summary>
    public sealed class FragmentSourceFilter : TypeRestrictionDrawer.Filter
    {
        public override System.Type key => typeof(FragmentSourceResolver);

        public override Object Validate(Object obj, SerializedProperty property)
            => FragmentBindingUtility.ResolveBindableComponent(obj, out _);

        public override string RejectMessage(Object obj)
        {
            FragmentBindingUtility.ResolveBindableComponent(obj, out string reason);
            return reason;
        }
    }

    /// <summary>Resolves a single input or previews and applies a selection of unambiguous assignments.</summary>
    public static class FragmentBindingUtility
    {
        internal const string SourceField = "_source";

        public enum Outcome { Ready, Bound, Unchanged, Choose, Missing, Unsupported, Changed }

        /// <summary>One result per object, identified by reference even when names match.</summary>
        public readonly struct Result
        {
            public readonly GameObject Target;
            public readonly FragmentEffect Effect;
            public readonly Component Source;
            public readonly Outcome Status;
            public readonly string Message;

            internal Result(GameObject target, FragmentEffect effect, Component source, Outcome status, string message)
            {
                Target = target;
                Effect = effect;
                Source = source;
                Status = status;
                Message = message;
            }
        }

        /// <summary>Never substitutes a sibling for an explicitly supplied component.</summary>
        public static Component ResolveBindableComponent(Object candidate, out string reason)
        {
            reason = null;
            if (candidate is Component direct && direct)
            {
                var ops = FragmentSourceResolver.Resolve(direct);
                if (ops != null && ops.Raw)
                    return ops.Validate(out reason) ? direct : null;
            }
            else if (candidate is GameObject go && go)
            {
                var available = FragmentSourceResolver.Candidates(go);
                if (available.Count == 1)
                    return available[0];
                if (available.Count > 1)
                {
                    reason = $"Choose a component on {go.name} ({available.Count} sources).";
                    return null;
                }
            }

            reason = candidate
                ? $"No supported fragment source on {candidate.name}. Check its geometry and adapter package."
                : "Choose a source component.";
            return null;
        }

        /// <summary>Inspects only the selected objects without writing, preparing or playing an effect.</summary>
        public static Result[] Preview(IEnumerable<GameObject> selection)
            => selection.Distinct().Select(Inspect).ToArray();

        private static Result Inspect(GameObject go)
        {
            if (!go || !go.TryGetComponent(out FragmentEffect effect))
                return new Result(go, null, null, Outcome.Missing, "Missing Fragment Effect.");
            if (effect.Source)
                return new Result(go, effect, effect.Source, Outcome.Unchanged, "Keep existing reference.");

            using var serialized = new SerializedObject(effect);
            var field = serialized.FindProperty(SourceField);
#if UNITY_6000_6_OR_NEWER
            if (!field.objectReferenceEntityIdValue.Equals(default(EntityId)))
#else
            if (field.objectReferenceInstanceIDValue != 0)
#endif
                return new Result(go, effect, null, Outcome.Missing, "Repair the missing reference first.");

            var candidates = FragmentSourceResolver.Candidates(go);
            if (candidates.Count == 0)
                return new Result(go, effect, null, Outcome.Unsupported, "No supported source.");
            if (candidates.Count > 1)
                return new Result(go, effect, null, Outcome.Choose, "Choose in the Inspector.");
            var source = candidates[0];
            return new Result(go, effect, source, Outcome.Ready, $"Assign {source.GetType().Name}.");
        }

        /// <summary>Rechecks each proposed reference and groups all successful assignments in one Undo step.</summary>
        public static Result[] Apply(IEnumerable<Result> preview)
        {
            var results = new List<Result>();
            int group = -1;
            foreach (var row in preview)
            {
                if (row.Status != Outcome.Ready)
                {
                    results.Add(row);
                    continue;
                }
                var current = Inspect(row.Target);
                if (current.Status != Outcome.Ready || current.Effect != row.Effect || current.Source != row.Source)
                {
                    results.Add(current.Status == Outcome.Ready
                        ? new Result(row.Target, row.Effect, row.Source, Outcome.Changed, "Source changed. Preview again.")
                        : current);
                    continue;
                }

                if (group < 0)
                {
                    Undo.IncrementCurrentGroup();
                    group = Undo.GetCurrentGroup();
                    Undo.SetCurrentGroupName("Bind fragment sources");
                }

                using var serialized = new SerializedObject(row.Effect);
                serialized.FindProperty(SourceField).objectReferenceValue = row.Source;
                serialized.ApplyModifiedProperties();
                results.Add(new Result(row.Target, row.Effect, row.Source, Outcome.Bound, $"Bound {row.Source.GetType().Name}."));
            }

            if (group >= 0)
                Undo.CollapseUndoOperations(group);
            return results.ToArray();
        }

        [MenuItem("Tools/Yu5h1Lib/Fragments/Bind Selected Sources")]
        private static void BindSelected()
        {
            var objects = Selection.gameObjects;
            var results = Preview(objects);
            int ready = results.Count(row => row.Status == Outcome.Ready);
            string report = string.Join("\n", results.Select(Describe));
            if (ready == 0)
            {
                EditorUtility.DisplayDialog("Fragment sources", objects.Length == 0
                    ? "Select objects with a Fragment Effect in the Hierarchy." : report, "Close");
                return;
            }
            if (!EditorUtility.DisplayDialog("Preview fragment sources", report, $"Bind {ready}", "Cancel"))
                return;
            foreach (var row in Apply(results))
                Debug.Log(Describe(row), row.Target);
        }

        private static string Describe(Result row)
        {
            if (!row.Target)
                return row.Message;
            var t = row.Target.transform;
            return $"{t.GetHierarchyPath()} [{t.GetSiblingIndex()}]   {row.Message}";
        }
    }
}
