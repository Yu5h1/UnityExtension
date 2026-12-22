using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace Yu5h1Lib.EditorExtension
{
    /// <summary>
    ///   Writes the sounds described by an impact recipe file (<see cref="ImpactSoundRecipeSet"/> as JSON) as WAV
    ///   assets beside it, named <c>&lt;sound&gt;-light-1.wav</c> and <c>&lt;sound&gt;-heavy-1.wav</c> onward.
    ///   The clips are ordinary assets: a recording saved under the same name replaces a generated one.
    /// </summary>
    public static class ImpactSoundGenerator
    {
        private const string MenuPath = "Assets/Yu5h1Lib/Generate Impact Sounds";

        [MenuItem(MenuPath, true)]
        private static bool CanGenerate()
        {
            return Selection.activeObject is TextAsset && AssetDatabase.GetAssetPath(Selection.activeObject).EndsWith(".json");
        }

        [MenuItem(MenuPath)]
        private static void GenerateSelected()
        {
            string[] written = Generate(AssetDatabase.GetAssetPath(Selection.activeObject));
            Debug.Log($"[ImpactSoundGenerator] wrote {written.Length} clips.");
        }

        public static string[] Generate(string recipePath)
        {
            var set = JsonUtility.FromJson<ImpactSoundRecipeSet>(File.ReadAllText(recipePath));
            string folder = Path.GetDirectoryName(recipePath).Replace('\\', '/');
            var written = new List<string>();
            foreach (ImpactSoundRecipe recipe in set.sounds)
            {
                foreach (bool heavy in new[] { false, true })
                {
                    for (int variant = 0; variant < recipe.variants; variant++)
                    {
                        float[] samples = ImpactSoundSynth.Render(recipe, heavy, variant, set.sampleRate);
                        string path = $"{folder}/{recipe.name}-{(heavy ? "heavy" : "light")}-{variant + 1}.wav";
                        File.WriteAllBytes(path, ImpactSoundSynth.ToWav(samples, set.sampleRate));
                        written.Add(path);
                    }
                }
            }
            AssetDatabase.Refresh();
            return written.ToArray();
        }
    }
}
