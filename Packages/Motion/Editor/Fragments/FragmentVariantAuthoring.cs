// An impact set is transactional. Each partition has distinct roots so the ordinary bake owns its assets.
using System;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace Yu5h1Lib.EditorExtension
{
    public static partial class FragmentCutAuthoring
    {
        /// <summary>
        /// Bake two groups per source-local center. The caller assigns only a complete set.
        /// Keep density and seed identical to the one-center preview.
        /// </summary>
        public static FragmentVariant[] BakeVariants(Renderer renderer, Material inside, int targetPieces,
            string parent, int seed, FragmentDensity density, Vector3[] centers)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidOperationException("Exit Play mode before baking variants.");
            if (density.Distribution != FragmentDistribution.Radial || !float.IsFinite(density.Radius) || density.Radius <= 0)
                throw new ArgumentException("Choose Radial with a positive radius.");
            if (centers == null || centers.Length == 0)
                throw new ArgumentException("Add at least one impact center.");
            for (int i = 0; i < centers.Length; ++i)
            {
                if (!float.IsFinite(centers[i].sqrMagnitude))
                    throw new ArgumentException($"Center {i + 1} must be finite.");
                for (int j = 0; j < i; ++j)
                    if (centers[i] == centers[j])
                        throw new ArgumentException($"Centers {i + 1} and {j + 1} overlap.");
            }
            ValidateParent(parent);
            var partitions = new FragmentVariant[centers.Length];
            string guid = AssetDatabase.CreateFolder(parent, "Impact variants");
            string path = AssetDatabase.GUIDToAssetPath(guid);
            if (string.IsNullOrEmpty(guid) || !path.StartsWith(parent + "/Impact variants", StringComparison.Ordinal))
                throw new IOException("Cannot create the impact folder.");
            try
            {
                for (int i = 0; i < partitions.Length; ++i)
                {
                    string label = $"Impact {i + 1}";
                    var folder = AssetDatabase.GUIDToAssetPath(AssetDatabase.CreateFolder(path, label));
                    if (folder != $"{path}/{label}") throw new IOException($"Cannot create {label}.");
                    density.Center = centers[i];
                    var pair = Bake(renderer, inside, targetPieces, folder, FragmentCutMethod.Voronoi, seed, density);
                    partitions[i] = new FragmentVariant
                    {
                        Label = label, Center = density.Center,
                        Main = pair[0].Data, Detail = pair[1].Data,
                        MainPiecesRoot = pair[0].PiecesRoot, DetailPiecesRoot = pair[1].PiecesRoot
                    };
                }
                return partitions;
            }
            catch
            {
                if (AssetDatabase.AssetPathToGUID(path) == guid) AssetDatabase.DeleteAsset(path);
                throw;
            }
        }

        private static void ValidateParent(string parent)
        {
            if (parent == null || parent != "Assets" && !parent.StartsWith("Assets/", StringComparison.Ordinal) ||
                Array.Exists(parent.Split('/'), x => x is "." or ".." || x.Length == 0 || x.Contains('\\')) ||
                !AssetDatabase.IsValidFolder(parent))
                throw new ArgumentException("Choose an existing folder under Assets.");
        }
    }
}
