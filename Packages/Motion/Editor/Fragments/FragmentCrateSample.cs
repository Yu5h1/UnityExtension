// Generates one matching shell and board set plus three nested chip loads for repeatable comparisons.
using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace Yu5h1Lib.EditorExtension
{
    /// <summary>Builds a self-contained sample using only Motion and its required packages.</summary>
    public static class FragmentCrateSample
    {
        [MenuItem("Tools/Yu5h1Lib/Fragments/Create Crate Sample")]
        private static void CreateFromMenu()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                return;
            for (int i = 0; i < SceneManager.sceneCount; i++)
            {
                var open = SceneManager.GetSceneAt(i);
                if (open.path.IsEmpty() && (open.rootCount != 0 || open.isDirty) &&
                    (!EditorUtility.DisplayDialog("Save the open scene",
                        "Save your untitled scene before creating the crate sample.", "Save As…", "Cancel") ||
                     !EditorSceneManager.SaveScene(open)))
                    return;
            }
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
                return;
            var path = Create(AssetDatabase.GenerateUniqueAssetPath("Assets/Fragment Crate"));
            EditorSceneManager.OpenScene(path);
        }

        /// <summary>Creates a fresh folder under Assets. Returns the saved scene path and restores the previous scene.</summary>
        public static string Create(string folder)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidOperationException("Build the sample outside Play mode.");
            var previous = SceneManager.GetActiveScene();
            bool blank = previous.path.IsEmpty() && previous.rootCount == 0 && !previous.isDirty &&
                SceneManager.sceneCount == 1;
            if (!blank)
                for (int i = 0; i < SceneManager.sceneCount; i++)
                    if (SceneManager.GetSceneAt(i).path.IsEmpty())
                        throw new InvalidOperationException("Save the untitled scene before generating the sample.");
            folder = folder?.Replace('\\', '/').TrimEnd('/');
            if (folder == null || !folder.StartsWith("Assets/", StringComparison.Ordinal) ||
                Array.Exists(folder.Split('/'), segment => segment == "." || segment == ".." || segment.Length == 0))
                throw new ArgumentException("Use a folder under Assets.", nameof(folder));
            if (AssetDatabase.IsValidFolder(folder) || Directory.Exists(folder))
                throw new IOException($"Choose a new folder. {folder} already exists.");

            string parent = "Assets";
            foreach (string part in folder.Substring(7).Split('/'))
            {
                if (!AssetDatabase.IsValidFolder(parent + "/" + part))
                {
                    string guid = AssetDatabase.CreateFolder(parent, part);
                    if (AssetDatabase.GUIDToAssetPath(guid) != parent + "/" + part)
                        throw new IOException($"Could not create {parent}/{part}.");
                }
                parent += "/" + part;
            }

            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,
                blank ? NewSceneMode.Single : NewSceneMode.Additive);
            try
            {
                if (SceneManager.GetActiveScene() != scene)
                    SceneManager.SetActiveScene(scene);
                if (!scene.IsValid() || !scene.isLoaded || SceneManager.GetActiveScene() != scene)
                    throw new InvalidOperationException("Could not activate the sample scene.");
                var world = CreateStage(folder);
                CreateCrate(folder, world);
                string path = folder + "/Fragment Crate.unity";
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

        private static void CreateCrate(string folder, FragmentParticleWorld world)
        {
            var timber = CreateMaterial(folder, "Cedar", CrateMesh.Wood());
            var fade = CreateFadeMaterial(folder, timber);
            var boards = new GameObject("Precut cedar");
            var parts = new List<CombineInstance>();

            void Plank(string name, Vector3 at, Vector3 size, float tilt = 0f, bool rivets = false)
            {
                var mesh = CrateMesh.Board(size, parts.Count, rivets);
                mesh.name = name;
                mesh = SaveInput(mesh, $"{folder}/{name}.asset");
                var filter = GameObjectUtility.Create<MeshFilter>(boards.transform);
                filter.name = name;
                filter.sharedMesh = mesh;
                filter.transform.SetPositionAndRotation(at, Quaternion.Euler(0, 0, tilt));
                filter.gameObject.AddComponent<MeshRenderer>().sharedMaterial = timber;
                filter.gameObject.AddComponent<BoxCollider>().size = size;
                var body = filter.gameObject.AddComponent<Rigidbody>();
                body.mass = Mathf.Max(0.5f, size.x * size.y * size.z * 8f);
                body.collisionDetectionMode = CollisionDetectionMode.Discrete;
                parts.Add(new CombineInstance { mesh = mesh, transform = filter.transform.localToWorldMatrix });
            }

            float x = -1f;
            foreach (float span in new[] { 0.41f, 0.55f, 0.48f, 0.56f })
            {
                Plank($"Panel {parts.Count + 1}", new Vector3(x + span * 0.5f, 0, -0.65f),
                    new Vector3(span - 0.012f, 1.39f, 0.1f));
                x += span;
            }
            Plank("Back", new Vector3(0, 0, 0.65f), new Vector3(2f, 1.39f, 0.1f));
            Plank("Left", new Vector3(-0.947f, 0, 0), new Vector3(0.1f, 1.39f, 1.19f));
            Plank("Right", new Vector3(0.947f, 0, 0), new Vector3(0.1f, 1.39f, 1.19f));
            Plank("Base", new Vector3(0, -0.75f, 0), new Vector3(2f, 0.1f, 1.4f));
            for (int i = 0; i < 3; i++)
                Plank($"Lid {i + 1}", new Vector3(0, 0.75f, (i - 1) * 0.466f), new Vector3(2f, 0.1f, 0.454f));
            Plank("Top rail", new Vector3(0, 0.66f, -0.76f), new Vector3(2.03f, 0.24f, 0.1f), 0, true);
            Plank("Foot rail", new Vector3(0, -0.66f, -0.76f), new Vector3(2.03f, 0.24f, 0.1f), 0, true);
            Plank("Brace", new Vector3(0, 0, -0.76f), new Vector3(1.93f, 0.19f, 0.1f), 27, true);

            var intact = new Mesh { name = "Assembled crate" };
            intact.CombineMeshes(parts.ToArray());
            intact = SaveInput(intact, folder + "/Assembled crate.asset");
            var precut = SavePrecut(boards, folder + "/Precut.prefab");
            Object.DestroyImmediate(boards);

            var source = GameObjectUtility.Create<MeshRenderer>();
            source.name = "Cedar crate";
            source.transform.position = new Vector3(0, 0.81f, 0);
            source.sharedMaterial = timber;
            source.gameObject.AddComponent<MeshFilter>().sharedMesh = intact;
            var shell = source.gameObject.AddComponent<BoxCollider>();
            shell.center = intact.bounds.center;
            shell.size = intact.bounds.size;
            var data = FragmentBaker.Bake(source, precut, folder + "/Crate fragments.asset");
            var effect = source.gameObject.AddComponent<FragmentEffect>();
            effect.Configure(source, data, FragmentMotion.Physics3D);
            effect.PiecesRoot = precut;
            effect.ParticleWorld = world;
            effect.Speed = 5.8f;
            effect.Spin = 280;
            effect.Direction = new Vector3(0.08f, 0.48f, 0.04f);
            effect.Hold = true;
            effect.Duration = 0.7f;
            effect.Fade = 0.45f;
            var demo = source.gameObject.AddComponent<FragmentCrateDemo>();
            demo.ArcMaterial = fade;
            var debris = GameObjectUtility.Create<FragmentEffect>(source.transform);
            debris.name = "Cedar chips";
            debris.enabled = false;
            debris.Configure(source, null, FragmentMotion.Physics3D);
            debris.ParticleWorld = world;
            var sets = CreateDebris(folder, source, timber);
            int budget = data.PieceCount + sets[sets.Length - 1].data.PieceCount;
            effect.SetPool(0, 1, 1, budget);
            debris.SetPool(0, 1, 1, budget);
            demo.ConfigureDebris(debris, sets);
        }

        /// <summary>Every larger load extends the same permutation of an eight-by-eight-by-eight grid inside the shell.</summary>
        private static FragmentCrateDemo.DebrisSet[] CreateDebris(string folder, MeshRenderer source, Material timber)
        {
            var size = new Vector3(0.1f, 0.045f, 0.1f);
            var mesh = SaveInput(CrateMesh.Board(size, 1, false), folder + "/Cedar Chip.asset");
            var root = new GameObject("Cedar chips");
            root.SetActive(false);
            var counts = FragmentCrateDemo.DebrisCounts;
            var sets = new FragmentCrateDemo.DebrisSet[counts.Count - 1];
            for (int j = 1; j < counts.Count; j++)
            {
                int count = counts[j];
                for (int i = root.transform.childCount; i < count; i++)
                {
                    int cell = (i * 173 + 37) % 512;
                    var chip = GameObjectUtility.Create<MeshFilter>(root.transform);
                    chip.name = $"Chip {i + 1:D3}";
                    chip.sharedMesh = mesh;
                    chip.transform.localPosition = new Vector3((cell % 8 - 3.5f) * 0.197f,
                        (cell / 8 % 8 - 3.5f) * 0.153f, (cell / 64 - 3.5f) * 0.144f);
                    chip.gameObject.AddComponent<MeshRenderer>().sharedMaterial = timber;
                    chip.gameObject.AddComponent<BoxCollider>().size = size;
                    chip.gameObject.AddComponent<Rigidbody>().mass = 0.025f;
                }
                var precut = SavePrecut(root, $"{folder}/Chips {count}.prefab");
                sets[j - 1] = new FragmentCrateDemo.DebrisSet
                {
                    pieces = precut,
                    data = FragmentBaker.Bake(source, precut, $"{folder}/Chips {count}.asset")
                };
            }
            Object.DestroyImmediate(root);
            return sets;
        }

        private static GameObject SavePrecut(GameObject group, string path)
        {
            PrefabUtility.SaveAsPrefabAsset(group, path, out bool saved);
            if (!saved)
                throw new IOException($"Could not save {path}.");
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
            return AssetDatabase.LoadAssetAtPath<GameObject>(path);
        }

        private static FragmentParticleWorld CreateStage(string folder)
        {
            var floor = GameObject.CreatePrimitive(PrimitiveType.Cube);
            floor.name = "Impact range";
            floor.transform.position = new Vector3(0, -0.15f, 0);
            floor.transform.localScale = new Vector3(32, 0.3f, 32);
            floor.GetComponent<MeshRenderer>().sharedMaterial = CreateMaterial(folder, "Range", CrateMesh.Range());
            var camera = GameObjectUtility.Create<Camera>();
            camera.tag = "MainCamera";
            camera.transform.position = new Vector3(3.45f, 3.6f, -6.6f);
            camera.transform.LookAt(new Vector3(0, 0.6f, 0));
            camera.fieldOfView = 36f;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(0.075f, 0.12f, 0.16f);
            var sun = GameObjectUtility.Create<Light>();
            sun.name = "Warm key";
            sun.type = LightType.Directional;
            sun.color = new Color(1f, 0.91f, 0.79f);
            sun.intensity = 1.45f;
            sun.shadows = LightShadows.Soft;
            sun.transform.rotation = Quaternion.Euler(48, 25, 0);
            var rim = GameObjectUtility.Create<Light>();
            rim.name = "Cool rim";
            rim.type = LightType.Point;
            rim.color = new Color(0.49f, 0.83f, 1f);
            rim.intensity = 4.5f;
            rim.range = 6f;
            rim.transform.position = new Vector3(2.8f, 2.5f, 1.1f);
            var world = GameObjectUtility.Create<FragmentParticleWorld>();
            world.name = "Fragment particle world";
            if (!world.Configure(700, floor.GetComponent<BoxCollider>()))
                throw new InvalidOperationException(world.LastError);
            return world;
        }

        private static Material CreateMaterial(string folder, string name, Texture2D map)
        {
            var shader = Shader.Find(GraphicsSettings.currentRenderPipeline ? "Universal Render Pipeline/Lit" : "Standard");
            if (!shader)
                throw new InvalidOperationException("The sample needs the built-in Standard shader or URP Lit.");
            map.name = name;
            map = SaveInput(map, $"{folder}/{name}.asset");
            var material = new Material(shader) { name = name, mainTexture = map };
            if (material.HasProperty("_Smoothness"))
                material.SetFloat("_Smoothness", 0.19f);
            return SaveInput(material, $"{folder}/{name}.mat");
        }

        private static Material CreateFadeMaterial(string folder, Material timber)
        {
            var material = new Material(timber) { name = "Cedar Fade" };
            bool urp = material.HasProperty("_Surface");
            material.SetFloat(urp ? "_Surface" : "_Mode", urp ? 1f : 2f);
            material.SetOverrideTag("RenderType", "Transparent");
            material.SetInt("_SrcBlend", (int)BlendMode.SrcAlpha);
            material.SetInt("_DstBlend", (int)BlendMode.OneMinusSrcAlpha);
            material.SetInt("_ZWrite", 0);
            material.EnableKeyword(urp ? "_SURFACE_TYPE_TRANSPARENT" : "_ALPHABLEND_ON");
            material.renderQueue = (int)RenderQueue.Transparent;
            return SaveInput(material, $"{folder}/Cedar Fade.mat");
        }

        private static T SaveInput<T>(T asset, string path) where T : Object
        {
            AssetDatabase.CreateAsset(asset, path);
            AssetDatabase.SaveAssetIfDirty(asset);
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
            return AssetDatabase.LoadAssetAtPath<T>(path);
        }
    }
}
