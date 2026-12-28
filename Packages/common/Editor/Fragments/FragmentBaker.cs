// The data asset owns its generated prefab by GUID and embedded geometry by direct sub-asset reference.
using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Yu5h1Lib.EditorExtension
{
    /// <summary>Imports existing pieces without copying scripts, touching the source or changing its activation.</summary>
    public static class FragmentBaker
    {
        /// <summary>Creates or updates the same data and prefab assets. Identical input performs no writes.</summary>
        public static FragmentData Bake(Component source, GameObject piecesRoot, string assetPath)
        {
            ValidatePath(assetPath);
            var existing = AssetDatabase.LoadMainAssetAtPath(assetPath);
            var data = existing as FragmentData;
            if (!data && (existing || File.Exists(assetPath)))
                throw new ArgumentException($"An unrelated asset already occupies '{assetPath}'.", nameof(assetPath));

            string prefabPath = OwnedPrefabPath(data);
            if (data && (!data.ownerGuid.IsEmpty() && !OwnsOutput(data) ||
                data.Template && AssetDatabase.GetAssetPath(data.Template) != prefabPath))
                throw new InvalidOperationException("This data references another owner's output. Choose a new asset path.");
            if (!prefabPath.IsEmpty() && piecesRoot && AssetDatabase.GetAssetPath(piecesRoot) == prefabPath)
                throw new ArgumentException("Select the original pre-cut pieces instead of the generated prefab.", nameof(piecesRoot));

            var input = new FragmentBakeInput(source, piecesRoot);
            if (data && input.UsesGeneratedAssets(data.generatedObjects))
                throw new ArgumentException("The recipe refers to its own output. Assign the original pre-cut geometry and materials.");
            if (Matches(data, source, input, out _)) return data;
            var skinMap = input.BuildSkinMap();
            bool createPrefab = prefabPath.IsEmpty();
            if (createPrefab)
                prefabPath = AssetDatabase.GenerateUniqueAssetPath(assetPath.Substring(0, assetPath.Length - 6) + ".Fragments.prefab");

            var template = input.BuildTemplate(Path.GetFileNameWithoutExtension(prefabPath));
            try
            {
                return Save(source, input, template, data, assetPath, prefabPath, createPrefab, skinMap);
            }
            finally
            {
                Object.DestroyImmediate(template);
            }
        }

        /// <summary>Runs the same checks as baking, without creating a preview object or writing any assets.</summary>
        public static bool IsStale(FragmentData data, Component source, GameObject piecesRoot, out string reason)
        {
            try
            {
                return !Matches(data, source, new FragmentBakeInput(source, piecesRoot), out reason);
            }
            catch (Exception ex)
            {
                reason = ex.Message;
                return true;
            }
        }

        /// <summary>Lists the data file to empty and the owned prefab to remove. Source files are never included.</summary>
        public static string[] GeneratedAssets(FragmentData data)
        {
            if (!OwnsOutput(data)) return Array.Empty<string>();
            string path = AssetDatabase.GetAssetPath(data);
            string prefab = OwnedPrefabPath(data);
            return prefab.IsEmpty() ? new[] { path } : new[] { path, prefab };
        }

        /// <summary>Clears only generated content. The data asset remains available for rebaking through existing references.</summary>
        public static void Clear(FragmentData data)
        {
            if (!OwnsOutput(data)) return;
            string prefab = OwnedPrefabPath(data);
            if (data.Template && AssetDatabase.GetAssetPath(data.Template) != prefab)
                throw new InvalidOperationException("The current template is not the prefab created by this bake.");
            if (!prefab.IsEmpty() && !AssetDatabase.DeleteAsset(prefab))
                throw new InvalidOperationException($"Could not remove generated prefab '{prefab}'.");
            var obsolete = data.generatedObjects;
            data.Configure(null, null);
            data.ownerGuid = data.prefabGuid = null;
            data.generatedObjects = Array.Empty<Object>();
            data.generatedKeys = Array.Empty<string>();
            RemoveObsolete(data, obsolete);
            EditorUtility.SetDirty(data);
            AssetDatabase.SaveAssetIfDirty(data);
        }

        private static void ValidatePath(string path)
        {
            if (path.IsEmpty() || !path.StartsWith("Assets/", StringComparison.Ordinal) ||
                !path.EndsWith(".asset", StringComparison.OrdinalIgnoreCase) || path.Contains("\\") ||
                path.Contains("/../") || path.Contains("/./") || path.Contains("//") ||
                Path.GetFileNameWithoutExtension(path).IsEmpty() ||
                !AssetDatabase.IsValidFolder(path.Substring(0, path.LastIndexOf('/'))))
                throw new ArgumentException("Choose an .asset file inside an existing Assets folder.", nameof(path));
        }

        private static bool OwnsOutput(FragmentData data) => data && !data.ownerGuid.IsEmpty() &&
            AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(data)) == data.ownerGuid;

        private static string OwnedPrefabPath(FragmentData data)
        {
            if (!OwnsOutput(data) || data.prefabGuid.IsEmpty()) return null;
            string path = AssetDatabase.GUIDToAssetPath(data.prefabGuid);
            return !path.IsEmpty() && path.StartsWith("Assets/", StringComparison.Ordinal) &&
                   path.EndsWith(".prefab", StringComparison.OrdinalIgnoreCase) &&
                   AssetDatabase.LoadMainAssetAtPath(path) is GameObject ? path : null;
        }

        private static bool Matches(FragmentData data, Component source, FragmentBakeInput input, out string reason)
        {
            if (!data || !data.Template || !OwnsOutput(data) ||
                AssetDatabase.GetAssetPath(data.Template) != OwnedPrefabPath(data) ||
                !HasEmbeddedAssets(data, input))
            {
                reason = "Generated fragment data, prefab or embedded assets are missing.";
                return false;
            }
            if (input.Fingerprint != data.inputFingerprint)
            {
                reason = $"Fragment inputs changed since bake {data.inputFingerprint}. Rebuild the template.";
                return false;
            }
            return data.Validate(FragmentSourceResolver.Resolve(source), input.Motion, out reason);
        }

        private static bool HasEmbeddedAssets(FragmentData data, FragmentBakeInput input)
        {
            foreach (string key in input.Embedded.Values)
            {
                int index = Array.IndexOf(data.generatedKeys, key);
                if (index < 0 || index >= data.generatedObjects.Length || !IsOwnedObject(data, data.generatedObjects[index]))
                    return false;
            }
            return true;
        }

        private static bool IsOwnedObject(FragmentData data, Object item) =>
            item && item is Mesh or Material && AssetDatabase.IsSubAsset(item) &&
            AssetDatabase.GetAssetPath(item) == AssetDatabase.GetAssetPath(data);

        private static void RemoveObsolete(FragmentData data, Object[] obsolete)
        {
            foreach (var item in obsolete)
                if (IsOwnedObject(data, item) && Array.IndexOf(data.generatedObjects, item) < 0)
                    Undo.DestroyObjectImmediate(item);
        }

        private static FragmentData Save(Component source, FragmentBakeInput input, GameObject template,
            FragmentData data, string path, string prefabPath, bool createPrefab, FragmentSkinMap skinMap)
        {
            bool createData = !data;
            if (createData) data = ScriptableObject.CreateInstance<FragmentData>();
            var original = createData ? null : Object.Instantiate(data);
            var replacements = new Dictionary<Object, Object>();
            var backups = new Dictionary<Object, Object>();
            var generated = new List<Object>(data.generatedObjects);
            var keys = new List<string>(data.generatedKeys);
            while (keys.Count < generated.Count) keys.Add(null);
            GameObject oldTemplate = null;
            bool attemptedSave = false;
            try
            {
                if (!createPrefab) oldTemplate = PrefabUtility.LoadPrefabContents(prefabPath);
                if (createData) AssetDatabase.CreateAsset(data, path);
                if (!AssetDatabase.Contains(data))
                    throw new InvalidOperationException($"Could not create fragment data at '{path}'.");

                foreach (var entry in input.Embedded)
                {
                    var value = entry.Key;
                    int index = keys.IndexOf(entry.Value);
                    var asset = index >= 0 ? generated[index] : null;
                    if (IsOwnedObject(data, asset))
                    {
                        if (asset.GetType() != value.GetType())
                            throw new InvalidOperationException($"Ambiguous generated asset for '{value.name}'.");
                        if (!entry.Value.StartsWith("content:", StringComparison.Ordinal))
                        {
                            var backup = Object.Instantiate(asset);
                            backup.name = asset.name;
                            backups.Add(asset, backup);
                            EditorUtility.CopySerialized(value, asset);
                            asset.name = backup.name;
                            asset.hideFlags = HideFlags.None;
                            EditorUtility.SetDirty(asset);
                        }
                    }
                    else
                    {
                        asset = Object.Instantiate(value);
                        if (index < 0)
                        {
                            index = keys.Count;
                            keys.Add(entry.Value);
                            generated.Add(asset);
                        }
                        else generated[index] = asset;
                        asset.name = $"{value.GetType().Name} {index + 1}";
                        asset.hideFlags = HideFlags.None;
                        AssetDatabase.AddObjectToAsset(asset, data);
                        EditorUtility.SetDirty(asset);
                    }
                    replacements.Add(value, asset);
                }
                FragmentBakeInput.Remap(template, replacements);
                EditorUtility.SetDirty(data);
                AssetDatabase.SaveAssetIfDirty(data);
                attemptedSave = true;
                var prefab = PrefabUtility.SaveAsPrefabAsset(template, prefabPath, out bool saved);
                if (!saved || !prefab)
                    throw new InvalidOperationException($"Could not save fragment template at '{prefabPath}'.");

                data.Configure(source, prefab, skinMap);
                data.ownerGuid = AssetDatabase.AssetPathToGUID(path);
                data.prefabGuid = AssetDatabase.AssetPathToGUID(prefabPath);
                data.inputFingerprint = input.Fingerprint;
                data.generatedObjects = generated.ToArray();
                data.generatedKeys = keys.ToArray();
                if (!data.Validate(FragmentSourceResolver.Resolve(source), input.Motion, out var error))
                    throw new InvalidOperationException(error);
                EditorUtility.SetDirty(data);
                AssetDatabase.SaveAssetIfDirty(data);
                return data;
            }
            catch
            {
                if (createPrefab && attemptedSave && AssetDatabase.LoadMainAssetAtPath(prefabPath))
                    AssetDatabase.DeleteAsset(prefabPath);
                if (createData)
                {
                    if (AssetDatabase.Contains(data)) AssetDatabase.DeleteAsset(path);
                    else Object.DestroyImmediate(data);
                }
                else
                {
                    foreach (var pair in backups)
                    {
                        EditorUtility.CopySerialized(pair.Value, pair.Key);
                        EditorUtility.SetDirty(pair.Key);
                    }
                    original.name = data.name;
                    EditorUtility.CopySerialized(original, data);
                    RemoveObsolete(data, generated.ToArray());
                    EditorUtility.SetDirty(data);
                    AssetDatabase.SaveAssetIfDirty(data);
                    if (attemptedSave && oldTemplate) PrefabUtility.SaveAsPrefabAsset(oldTemplate, prefabPath);
                }
                throw;
            }
            finally
            {
                if (oldTemplate) PrefabUtility.UnloadPrefabContents(oldTemplate);
                if (original) Object.DestroyImmediate(original);
                foreach (var copy in backups.Values) Object.DestroyImmediate(copy);
            }
        }
    }
}
