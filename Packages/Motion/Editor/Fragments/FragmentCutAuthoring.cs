// Bake one closed skin into two disjoint groups. Only after both groups persist may callers change their effect.
using System;
using System.IO;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Yu5h1Lib.EditorExtension
{
    /// <summary>Editor-only geometric slicing of a readable, closed skinned mesh in its undeformed space.</summary>
    public static class FragmentCutAuthoring
    {
        /// <summary>
        ///   Save new mesh and prefab assets below an existing project folder. The first group holds the
        ///   larger half by bounding volume. The second contains details. Both start with native 3D physics.
        /// </summary>
        public static FragmentGroupSettings[] Bake(SkinnedMeshRenderer skin, Material inside,
            int targetPieces, string parent = "Assets")
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidOperationException("Exit Play mode to cut a character.");
            if (!skin || !skin.sharedMesh || !skin.sharedMesh.isReadable)
                throw new ArgumentException("Select a readable SkinnedMeshRenderer mesh.");
            if (!inside || !inside.shader || !EditorUtility.IsPersistent(inside))
                throw new ArgumentException("Choose a saved interior material.");
            if (targetPieces < 2) throw new ArgumentOutOfRangeException(nameof(targetPieces), "Use at least two pieces.");
            if (parent == null || parent != "Assets" && !parent.StartsWith("Assets/", StringComparison.Ordinal) ||
                Array.Exists(parent.Split('/'), x => x is "." or ".." || x.Length == 0 || x.Contains('\\')) ||
                !AssetDatabase.IsValidFolder(parent))
                throw new ArgumentException("Choose an existing folder under Assets.");
            var source = skin.sharedMesh;
            var materials = skin.sharedMaterials;
            if (materials.Length != source.subMeshCount ||
                Array.Exists(materials, x => !x || !x.shader || !EditorUtility.IsPersistent(x)))
                throw new ArgumentException("Assign one saved exterior material per submesh.");
            Array.Resize(ref materials, materials.Length + 1);
            materials[^1] = inside;

            var pieces = FragmentGeometry.Cut(source, targetPieces);
            GameObject large = null, detail = null;
            string guid = null;
            try
            {
                if (pieces.Length < 2) throw new InvalidOperationException("The mesh produced fewer than two pieces.");
                foreach (var p in pieces)
                    FragmentSkinMap.WriteSourceMap(p.Mesh, p.SourceTriangles, p.Barycentrics, p.ExteriorVertexCount, true);
                Array.Sort(pieces, (a, b) =>
                {
                    int order = Volume(b.Mesh.bounds.size).CompareTo(Volume(a.Mesh.bounds.size));
                    return order != 0 ? order : string.CompareOrdinal(a.Mesh.name, b.Mesh.name);
                });
                guid = AssetDatabase.CreateFolder(parent, "Skin fragments");
                string folder = AssetDatabase.GUIDToAssetPath(guid);
                if (string.IsNullOrEmpty(guid) || !folder.StartsWith(parent + "/", StringComparison.Ordinal))
                    throw new IOException("Cannot create the fragment folder.");
                large = new GameObject("Body");
                detail = new GameObject("Details");
                for (int i = 0; i < pieces.Length; ++i)
                {
                    var piece = pieces[i];
                    var mesh = piece.Mesh;
                    mesh.name = $"Section {i + 1:D3}";
                    AssetDatabase.CreateAsset(mesh, $"{folder}/{mesh.name}.asset");
                    if (!EditorUtility.IsPersistent(mesh)) throw new IOException($"Cannot save {mesh.name}.");
                    var root = i < (pieces.Length + 1) / 2 ? large : detail;
                    var filter = GameObjectUtility.Create<MeshFilter>(root.transform);
                    filter.name = mesh.name;
                    filter.transform.localPosition = piece.Center;
                    filter.sharedMesh = mesh;
                    filter.gameObject.AddComponent<MeshRenderer>().sharedMaterials = materials;
                    AttachBox(filter.gameObject, mesh.bounds.size);
                }
                return new[]
                {
                    SaveGroup(folder, skin, large, null),
                    SaveGroup(folder, skin, detail, null)
                };
            }
            catch
            {
                if (!string.IsNullOrEmpty(guid))
                {
                    var failed = AssetDatabase.GUIDToAssetPath(guid);
                    if (failed.StartsWith(parent + "/Skin fragments", StringComparison.Ordinal) &&
                        AssetDatabase.AssetPathToGUID(failed) == guid)
                        AssetDatabase.DeleteAsset(failed);
                }
                throw;
            }
            finally
            {
                if (large) Object.DestroyImmediate(large);
                if (detail) Object.DestroyImmediate(detail);
                foreach (var piece in pieces)
                    if (piece.Mesh && !EditorUtility.IsPersistent(piece.Mesh)) Object.DestroyImmediate(piece.Mesh);
            }
        }

        internal static FragmentGroupSettings SaveGroup(string folder, SkinnedMeshRenderer skin,
            GameObject group, FragmentParticleWorld world)
        {
            string path = $"{folder}/{group.name} input.prefab";
            PrefabUtility.SaveAsPrefabAsset(group, path, out bool saved);
            if (!saved) throw new IOException($"Could not save {path}.");
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
            var input = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            var data = FragmentBaker.Bake(skin, input, $"{folder}/{group.name} fragments.asset");
            if (!data.Supports(FragmentMotion.Physics3D) || !data.Supports(FragmentMotion.PhysicsParticles))
                throw new InvalidOperationException($"Both physics modes must support {group.name}.");
            return new FragmentGroupSettings
            {
                Name = group.name,
                PiecesRoot = input,
                Data = data,
                Motion = world ? FragmentMotion.PhysicsParticles : FragmentMotion.Physics3D,
                ParticleWorld = world,
                Prewarm = 1,
                Retained = 1,
                Capacity = 1
            };
        }

        private static float Volume(Vector3 size) => size.x * size.y * size.z;

        private static void AttachBox(GameObject piece, Vector3 size)
        {
            int axis = size.x < size.y ? 0 : 1;
            if (size.z < size[axis]) axis = 2;
            if (size[axis] <= 0f) throw new ArgumentException($"Section {piece.name} has zero thickness.");
            size *= .78f;
            size[axis] *= .9f;
            var box = piece.AddComponent<BoxCollider>();
            box.center = Vector3.zero;
            box.size = size;
            piece.AddComponent<Rigidbody>().mass = Mathf.Clamp(Volume(size) * 140f, .025f, 2.5f);
        }
    }
}
