// One fingerprint check for the Inspector, Editor playback and the scenes processed for a player.
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine.SceneManagement;

namespace Yu5h1Lib.EditorExtension
{
    /// <summary>Rejects outdated authored recipes without requiring a recipe for runtime-only data.</summary>
    public sealed class FragmentRecipeCheck : IProcessSceneWithReport
    {
        public int callbackOrder => 0;

        [InitializeOnLoadMethod]
        private static void Register() => FragmentEffect.CheckRecipe = Check;

        internal static string Check(FragmentEffect effect)
        {
            if (!effect || !effect.PiecesRoot || !effect.Data)
                return null;
            if (!FragmentBaker.IsStale(effect.Data, effect.Source, effect.PiecesRoot, out string reason))
                return null;
            return $"{reason} Check the inputs and bake the fragment data again.";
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
