// Create a fragment demo in an isolated scene, preserving the active scene and existing sample assets.
using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace Yu5h1Lib.EditorExtension
{
    /// <summary>Builds a playable character with two disjoint sets of pre-cut triangles and one FragmentEffect.</summary>
    public static class FragmentSkinSample
    {
        [MenuItem("Tools/Yu5h1Lib/Fragments/Create Skinned Character Sample")]
        private static void CreateFromMenu() => FragmentSampleScene.Open("Fragment Character", Create);

        [MenuItem("Tools/Yu5h1Lib/Fragments/Create Weighted Character Sample")]
        private static void CreateCutFromMenu() => FragmentSampleScene.Open("Weighted Character", CreateWeighted);

        /// <summary>Save a new sample without replacing existing assets or changing the active saved scene.</summary>
        public static string Create(string folder) =>
            FragmentSampleScene.Create(folder, "Fragment Character", (path, world) =>
                Configure(path, FragmentSkinCharacter.Create(path), world));

        /// <summary>Build a closed, multi-weight character with geometry cuts, two physics groups and an inside material.</summary>
        public static string CreateWeighted(string folder) =>
            FragmentSampleScene.Create(folder, "Weighted Character", ConfigureCut);

        private static void ConfigureCut(string folder, FragmentParticleWorld world)
        {
            var skin = FragmentCutCharacter.Create(folder);
            var inside = FragmentSkinStage.Lit(folder, "Coral core", new Color(1f, .22f, .065f), null);
            if (inside.HasProperty("_EmissionColor"))
            {
                inside.EnableKeyword("_EMISSION");
                inside.SetColor("_EmissionColor", new Color(.48f, .041f, .005f));
                inside.globalIlluminationFlags &= ~MaterialGlobalIlluminationFlags.EmissiveIsBlack;
                EditorUtility.SetDirty(inside);
                AssetDatabase.SaveAssetIfDirty(inside);
            }
            var cuts = new FragmentCutSample(folder, skin.name, skin, inside, 24, world);
            FragmentCutSample.Reserve(world, cuts);
            var demo = ConfigureDemo(skin, world, cuts.Parallel[0], cuts.Parallel[1]);
            cuts.SetRecipe(demo.GetComponent<FragmentEffect>());
            demo.SetVoronoi(cuts.Voronoi);
        }

        private static void Configure(string folder, SkinnedMeshRenderer skin, FragmentParticleWorld world)
        {
            var main = new GameObject("Body");
            var detail = new GameObject("Details");
            try
            {
                Split(folder, skin, main.transform, detail.transform);
                var body = FragmentCutAuthoring.SaveGroup(folder, skin, main, world);
                var small = FragmentCutAuthoring.SaveGroup(folder, skin, detail, world);
                ConfigureDemo(skin, world, body, small);
            }
            finally
            {
                Object.DestroyImmediate(main);
                Object.DestroyImmediate(detail);
            }
        }

        private static FragmentSkinDemo ConfigureDemo(SkinnedMeshRenderer skin, FragmentParticleWorld world,
            FragmentGroupSettings body, FragmentGroupSettings small)
        {
            var effect = skin.gameObject.AddComponent<FragmentEffect>();
            effect.Configure(skin, body.Data, FragmentMotion.Physics3D);
            effect.PiecesRoot = body.PiecesRoot;
            effect.ParticleWorld = world;
            effect.Hold = true;
            effect.Speed = 3.4f;
            effect.Spin = 320f;
            effect.Direction = new Vector3(0.04f, 0.55f, -0.1f);
            effect.SetPool(1, 1, 1, body.Data.PieceCount + small.Data.PieceCount);
            effect.AdditionalGroups = new[] { small };
            var demo = skin.gameObject.AddComponent<FragmentSkinDemo>();
            demo.gameObject.AddComponent<FragmentSkinPanel>();
            return demo;
        }

        /// <summary>Every triangle belongs to exactly one bone. Keep the source winding, normals and texture seams.</summary>
        private static void Split(string folder, SkinnedMeshRenderer skin, Transform main, Transform detail)
        {
            var mesh = skin.sharedMesh;
            if (!mesh || !mesh.isReadable || mesh.subMeshCount != 1 ||
                mesh.GetTopology(0) != MeshTopology.Triangles || !skin.sharedMaterial)
                throw new InvalidOperationException("The character sample needs one readable triangular skin and material.");
            var bones = skin.bones;
            var weights = mesh.boneWeights;
            var vertices = mesh.vertices;
            var normals = mesh.normals;
            var uv = mesh.uv;
            var indices = mesh.triangles;
            if (weights.Length != vertices.Length || normals.Length != vertices.Length || uv.Length != vertices.Length)
                throw new InvalidOperationException("Each sample vertex needs a bone weight, a normal and a UV.");
            var byBone = new List<int>[bones.Length];
            int Owner(int index)
            {
                var weight = weights[index];
                if (weight.weight0 != 1f || (uint)weight.boneIndex0 >= bones.Length || !bones[weight.boneIndex0])
                    throw new InvalidOperationException($"Vertex {index} must have one valid rigid bone.");
                return weight.boneIndex0;
            }

            for (int i = 0; i < indices.Length; i += 3)
            {
                int bone = Owner(indices[i]);
                if (Owner(indices[i + 1]) != bone || Owner(indices[i + 2]) != bone)
                    throw new InvalidOperationException($"Triangle {i / 3} spans multiple bones.");
                var part = byBone[bone] ??= new List<int>();
                part.Add(indices[i]);
                part.Add(indices[i + 1]);
                part.Add(indices[i + 2]);
            }

            int emitted = 0;
            for (int b = 0; b < byBone.Length; b++)
            {
                var part = byBone[b];
                if (part == null) continue;
                var remap = new Dictionary<int, int>();
                var points = new List<Vector3>();
                var directions = new List<Vector3>();
                var coords = new List<Vector2>();
                for (int i = 0; i < part.Count; ++i)
                {
                    int index = part[i];
                    if (!remap.TryGetValue(index, out int slot))
                    {
                        slot = points.Count;
                        remap.Add(index, slot);
                        points.Add(vertices[index]);
                        directions.Add(normals[index]);
                        coords.Add(uv[index]);
                    }
                    part[i] = slot;
                }

                var bounds = new Bounds(points[0], Vector3.zero);
                foreach (var point in points) bounds.Encapsulate(point);
                for (int i = 0; i < points.Count; ++i) points[i] -= bounds.center;
                var output = new Mesh { name = bones[b].name };
                output.SetVertices(points);
                output.SetNormals(directions);
                output.SetUVs(0, coords);
                output.SetTriangles(part, 0);
                string path = $"{folder}/Segment {b:D2}.asset";
                AssetDatabase.CreateAsset(output, path);
                var segment = AssetDatabase.LoadAssetAtPath<Mesh>(path);
                if (!segment || !segment.isReadable || segment.GetIndexCount(0) != part.Count)
                    throw new IOException($"Could not persist the triangles for bone {b}.");
                emitted += part.Count;

                // Only the hands and fingers are smaller than 14 cm on the reference character.
                var size = bounds.size;
                bool small = Mathf.Max(size.x, Mathf.Max(size.y, size.z)) < 0.14f;
                var filter = GameObjectUtility.Create<MeshFilter>(small ? detail : main);
                filter.name = bones[b].name;
                filter.transform.localPosition = bounds.center;
                filter.sharedMesh = segment;
                filter.gameObject.AddComponent<MeshRenderer>().sharedMaterial = skin.sharedMaterial;
                // Inset the contact volume around the joints, and keep a unique thin axis for the four samples.
                int axis = size.x < size.y ? 0 : 1;
                if (size.z < size[axis]) axis = 2;
                if (size[axis] <= 0f) throw new InvalidOperationException($"Bone {b} has no volume.");
                size *= 0.84f;
                size[axis] *= 0.9f;
                var box = filter.gameObject.AddComponent<BoxCollider>();
                box.center = Vector3.zero;
                box.size = size;
                var body = filter.gameObject.AddComponent<Rigidbody>();
                body.mass = Mathf.Clamp(size.x * size.y * size.z * 150f, 0.025f, 2.5f);
            }
            if (emitted != indices.Length || main.childCount == 0 || detail.childCount == 0)
                throw new InvalidOperationException("The two groups must partition the entire character.");
        }
    }

    /// <summary>Save one isolated sample and restore the original active scene.</summary>
    internal static class FragmentSampleScene
    {
        internal static void Open(string name, Func<string, string> create)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) return;
            for (int i = 0; i < SceneManager.sceneCount; ++i)
            {
                var open = SceneManager.GetSceneAt(i);
                if (open.path.IsEmpty() && (open.rootCount != 0 || open.isDirty || SceneManager.sceneCount > 1) &&
                    (!EditorUtility.DisplayDialog("Save the open scene",
                        "Save your untitled scene before creating the fragment sample.", "Save As…", "Cancel") ||
                     !EditorSceneManager.SaveScene(open))) return;
            }
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            var path = create(AssetDatabase.GenerateUniqueAssetPath("Assets/" + name));
            EditorSceneManager.OpenScene(path);
        }

        internal static string Create(string folder, string name, Action<string, FragmentParticleWorld> populate)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidOperationException("Create the sample outside Play mode.");
            var previous = SceneManager.GetActiveScene();
            bool blank = SceneManager.sceneCount == 1 && previous.path.IsEmpty() &&
                previous.rootCount == 0 && !previous.isDirty;
            if (!blank)
                for (int i = 0; i < SceneManager.sceneCount; ++i)
                    if (SceneManager.GetSceneAt(i).path.IsEmpty())
                        throw new InvalidOperationException("Save the untitled scene before creating the fragment sample.");
            folder = folder?.Replace('\\', '/').TrimEnd('/');
            if (folder == null || !folder.StartsWith("Assets/", StringComparison.Ordinal) ||
                Array.Exists(folder.Split('/'), segment => segment is "." or ".." || segment.Length == 0))
                throw new ArgumentException("Choose a new folder under Assets.", nameof(folder));
            if (Directory.Exists(folder) || File.Exists(folder) || AssetDatabase.IsValidFolder(folder))
                throw new IOException($"Choose a new folder. {folder} already exists.");
            string parent = "Assets";
            foreach (var part in folder.Substring(7).Split('/'))
            {
                string next = $"{parent}/{part}";
                if (!AssetDatabase.IsValidFolder(next) &&
                    AssetDatabase.GUIDToAssetPath(AssetDatabase.CreateFolder(parent, part)) != next)
                    throw new IOException($"Could not create {next}.");
                parent = next;
            }

            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,
                blank ? NewSceneMode.Single : NewSceneMode.Additive);
            try
            {
                if (SceneManager.GetActiveScene() != scene && !SceneManager.SetActiveScene(scene))
                    throw new InvalidOperationException("Could not activate the fragment sample scene.");
                var world = FragmentSkinStage.Create(folder);
                populate(folder, world);
                string path = $"{folder}/{name}.unity";
                if (!EditorSceneManager.SaveScene(scene, path))
                    throw new IOException($"Could not save {path}.");
                return path;
            }
            finally
            {
                if (blank)
                    EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
                else
                {
                    SceneManager.SetActiveScene(previous);
                    EditorSceneManager.CloseScene(scene, true);
                }
            }
        }
    }
}
