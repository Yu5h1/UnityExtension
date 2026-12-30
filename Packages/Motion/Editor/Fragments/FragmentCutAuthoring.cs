// Both mesh sources share the two-group bake. Only after both groups persist may callers change their effect.
using System;
using System.IO;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Yu5h1Lib.EditorExtension
{
    /// <summary>Editor-only geometric slicing of a closed static or skinned mesh in source space.</summary>
    public static partial class FragmentCutAuthoring
    {
        internal static bool CanCut(Renderer source) => source && source is MeshRenderer or SkinnedMeshRenderer;

        /// <summary>Retains the original skinned authoring entry for existing callers.</summary>
        public static FragmentGroupSettings[] Bake(SkinnedMeshRenderer skin, Material inside,
            int targetPieces, string parent = "Assets") => Bake((Renderer)skin, inside, targetPieces, parent);

        /// <summary>Keep existing recipes on parallel slicing.</summary>
        public static FragmentGroupSettings[] Bake(Renderer renderer, Material inside,
            int targetPieces, string parent = "Assets") =>
            Bake(renderer, inside, targetPieces, parent, FragmentCutMethod.Parallel, 1);

        /// <summary>Save the larger half and details as two independent groups using native 3D physics.</summary>
        public static FragmentGroupSettings[] Bake(Renderer renderer, Material inside,
            int targetPieces, string parent, FragmentCutMethod method, int seed) =>
            Bake(renderer, inside, targetPieces, parent, method, seed, default);

        /// <summary>Generate the same density pattern used by the source-space preview.</summary>
        public static FragmentGroupSettings[] Bake(Renderer renderer, Material inside,
            int targetPieces, string parent, FragmentCutMethod method, int seed, FragmentDensity density)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidOperationException("Exit Play mode to cut a mesh.");
            if (!CanCut(renderer) || FragmentSourceResolver.Resolve(renderer) is not IFragmentSource adapter)
                throw new ArgumentException("Select a MeshRenderer or SkinnedMeshRenderer.", nameof(renderer));
            if (!adapter.Validate(out string error)) throw new ArgumentException(error, nameof(renderer));
            if (adapter.Asset is not Mesh source || !source || !source.isReadable)
                throw new ArgumentException("Enable Read/Write on the source mesh.", nameof(renderer));
            if (!inside || !inside.shader || !EditorUtility.IsPersistent(inside))
                throw new ArgumentException("Choose a saved interior material.");
            if (targetPieces < 2) throw new ArgumentOutOfRangeException(nameof(targetPieces), "Use at least two pieces.");
            ValidateParent(parent);
            var materials = renderer.sharedMaterials;
            if (materials.Length != source.subMeshCount ||
                Array.Exists(materials, x => !x || !x.shader || !EditorUtility.IsPersistent(x)))
                throw new ArgumentException("Assign one saved exterior material per submesh.");
            Array.Resize(ref materials, materials.Length + 1);
            materials[^1] = inside;

            bool skinned = renderer is SkinnedMeshRenderer;
            string folderName = skinned ? "Skin fragments" : "Mesh fragments";
            var pieces = Cut(source, targetPieces, skinned, method, seed, density);
            GameObject large = null, detail = null;
            string guid = null;
            try
            {
                if (pieces.Length < 2) throw new InvalidOperationException("The mesh produced fewer than two pieces.");
                if (skinned)
                    foreach (var p in pieces)
                        FragmentSkinMap.WriteSourceMap(p.Mesh, p.SourceTriangles, p.Barycentrics, p.ExteriorVertexCount, true);
                Array.Sort(pieces, (a, b) =>
                {
                    // Keep legacy group membership. Irregular cells use their enclosed volume.
                    int order = method == FragmentCutMethod.Parallel
                        ? Volume(b.Mesh.bounds.size).CompareTo(Volume(a.Mesh.bounds.size))
                        : b.Volume.CompareTo(a.Volume);
                    return order != 0 ? order : string.CompareOrdinal(a.Mesh.name, b.Mesh.name);
                });
                guid = AssetDatabase.CreateFolder(parent, folderName);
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
                    AttachBox(filter.gameObject, mesh.bounds.size, skinned);
                }
                return new[]
                {
                    SaveGroup(folder, renderer, large, null),
                    SaveGroup(folder, renderer, detail, null)
                };
            }
            catch
            {
                if (!string.IsNullOrEmpty(guid))
                {
                    var failed = AssetDatabase.GUIDToAssetPath(guid);
                    if (failed.StartsWith(parent + "/" + folderName, StringComparison.Ordinal) &&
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

        internal static FragmentGroupSettings SaveGroup(string folder, Renderer renderer,
            GameObject group, FragmentParticleWorld world)
        {
            string path = $"{folder}/{group.name} input.prefab";
            PrefabUtility.SaveAsPrefabAsset(group, path, out bool saved);
            if (!saved) throw new IOException($"Could not save {path}.");
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
            var input = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            var data = FragmentBaker.Bake(renderer, input, $"{folder}/{group.name} fragments.asset");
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

        internal static FragmentGeometry.Piece[] Cut(Mesh source, int targetPieces, bool skinned,
            FragmentCutMethod method, int seed, FragmentDensity density = default) => method switch
        {
            FragmentCutMethod.Parallel => FragmentGeometry.Cut(source, targetPieces, skinned),
            FragmentCutMethod.Voronoi => FragmentGeometry.CutVoronoi(source, targetPieces, skinned, seed, density),
            _ => throw new ArgumentOutOfRangeException(nameof(method))
        };

        private static float Volume(Vector3 size) => size.x * size.y * size.z;

        /// <summary>
        ///   Thin slices can rotate through the floor in one step. Bake speculative detection into the
        ///   static mesh template so each native body restores it whenever the pool lends it out.
        /// </summary>
        private static void AttachBox(GameObject piece, Vector3 size, bool skinned)
        {
            int axis = size.x < size.y ? 0 : 1;
            if (size.z < size[axis]) axis = 2;
            if (size[axis] <= 0f) throw new ArgumentException($"Section {piece.name} has zero thickness.");
            size *= .78f;
            size[axis] *= .9f;
            var box = piece.AddComponent<BoxCollider>();
            box.center = Vector3.zero;
            box.size = size;
            var body = piece.AddComponent<Rigidbody>();
            body.mass = Mathf.Clamp(Volume(size) * 140f, .025f, 2.5f);
            if (!skinned) body.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;
        }
    }
}
