// One fingerprint check for the Inspector, Editor playback and the scenes processed for a player.
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Yu5h1Lib.EditorExtension
{
    /// <summary>Rejects outdated authored recipes without requiring a recipe for runtime-only data.</summary>
    public sealed class FragmentRecipeCheck : IProcessSceneWithReport
    {
        public int callbackOrder => 0;

        [InitializeOnLoadMethod]
        private static void Register() => FragmentEffect.CheckRecipe = Check;

        internal static string Label(int index, string name) =>
            name.IsEmpty() ? $"Group {index + 1}" : $"Group {index + 1} ({name})";

        internal static IEnumerable<(string Label, FragmentData Data, GameObject Root, FragmentMotion Motion,
            FragmentGroupSettings Settings)> Groups(FragmentEffect effect, bool includeDisabled = false)
        {
            yield return ("Primary group", effect.Data, effect.PiecesRoot, effect.Motion, null);
            var groups = effect.AdditionalGroups;
            for (int i = 0; i < groups.Length; i++)
            {
                var group = groups[i];
                if (group == null || !group.Enabled && !includeDisabled) continue;
                yield return (Label(i, group.Name), group.Data, group.PiecesRoot, group.Motion, group);
            }
        }

        internal static string Check(FragmentEffect effect)
        {
            if (!effect) return null;
            List<string> issues = null;
            var surface = FragmentSourceResolver.Resolve(effect.Source) as IFragmentSurface;
            if (surface?.NeedsElementName == true && string.IsNullOrWhiteSpace(effect.ElementName))
                return "Assign the name of one image element in this document.";
            foreach (var group in Groups(effect))
            {
                if (surface != null)
                {
                    if (!group.Data || !group.Data.IsSurface || !group.Data.Supports(group.Motion))
                        (issues ??= new()).Add($"{group.Label} — Choose a baked UI grid and procedural motion.");
                    continue;
                }
                if (!group.Root)
                {
                    if (group.Data && group.Data.SkinMap != null && FragmentBaker.GeneratedAssets(group.Data).Length > 0)
                        (issues ??= new()).Add($"{group.Label} — Reassign the original pre-cut skin group.");
                    continue;
                }
                if (FragmentBaker.IsStale(group.Data, effect.Source, group.Root, out string reason))
                    (issues ??= new()).Add($"{group.Label} — {reason}");
            }
            foreach (var variant in effect.Variants)
            {
                if (variant == null || !variant.Main || !variant.Detail ||
                    variant.Main == variant.Detail || !float.IsFinite(variant.Center.sqrMagnitude))
                {
                    (issues ??= new()).Add("Missing or invalid impact variant.");
                    continue;
                }
                if (!variant.MainPiecesRoot && !variant.DetailPiecesRoot &&
                    !EditorUtility.IsPersistent(variant.Main) && !EditorUtility.IsPersistent(variant.Detail)) continue;
                if (!variant.MainPiecesRoot || !variant.DetailPiecesRoot)
                {
                    (issues ??= new()).Add($"{variant.Label} — Reassign both original pre-cut groups.");
                    continue;
                }
                if (FragmentBaker.IsStale(variant.Main, effect.Source, variant.MainPiecesRoot, out string main))
                    (issues ??= new()).Add($"{variant.Label} (main) — {main}");
                if (FragmentBaker.IsStale(variant.Detail, effect.Source, variant.DetailPiecesRoot, out string detail))
                    (issues ??= new()).Add($"{variant.Label} (details) — {detail}");
            }
            return issues == null ? null : string.Join("\n", issues) + "\nCheck the inputs and bake the fragment data again.";
        }

        public void OnProcessScene(Scene scene, BuildReport report)
        {
            if (report == null || !BuildPipeline.isBuildingPlayer)
                return;
            ValidateScene(scene);
        }

        internal static void ValidateScene(Scene scene)
        {
            foreach (var root in scene.GetRootGameObjects())
            foreach (var effect in root.GetComponentsInChildren<FragmentEffect>(true))
            {
                string error = Check(effect);
                if (error != null)
                    throw new BuildFailedException($"{scene.path} / {effect.transform.GetHierarchyPath()} — {error}");
            }
        }
    }
}
