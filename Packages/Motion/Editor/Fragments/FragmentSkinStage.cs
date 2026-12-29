using System;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace Yu5h1Lib.EditorExtension
{
    internal static class FragmentSkinStage
    {
        internal static FragmentParticleWorld Create(string folder)
        {
            var floor = GameObject.CreatePrimitive(PrimitiveType.Cube);
            floor.name = "Practice floor";
            floor.transform.position = Vector3.down * .15f;
            floor.transform.localScale = new Vector3(32, .3f, 32);
            floor.GetComponent<MeshRenderer>().sharedMaterial = Lit(folder, "Track", Color.white, Markings(folder));
            var camera = GameObjectUtility.Create<Camera>();
            camera.name = "Track camera";
            camera.tag = "MainCamera";
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(.032f, .062f, .094f);
            camera.transform.position = new Vector3(3.22f, 1.66f, 2.65f);
            camera.transform.LookAt(new Vector3(0, .88f, 0));
            camera.fieldOfView = 37f;
            camera.nearClipPlane = .05f;
            camera.farClipPlane = 70f;
            var key = GameObjectUtility.Create<Light>();
            key.name = "Softbox";
            key.type = LightType.Directional;
            key.color = new Color(1f, .95f, .87f);
            key.intensity = .81f;
            key.shadows = LightShadows.Soft;
            key.shadowNormalBias = .18f;
            key.transform.rotation = Quaternion.LookRotation(new Vector3(-.2f, -1, -.85f));
            var rim = GameObjectUtility.Create<Light>();
            rim.name = "Edge light";
            rim.type = LightType.Point;
            rim.intensity = 2.1f;
            rim.range = 5f;
            rim.color = new Color(.32f, .82f, 1f);
            rim.transform.position = new Vector3(-1.35f, 2f, -.9f);
            var world = GameObjectUtility.Create<FragmentParticleWorld>();
            world.name = "Fragment particle world";
            if (!world.Configure(128, floor.GetComponent<BoxCollider>(), true, true, true, .35f, true))
                throw new InvalidOperationException(world.LastError);
            return world;
        }

        internal static Material Lit(string folder, string name, Color tint, Texture2D texture)
        {
            var shader = Shader.Find(GraphicsSettings.currentRenderPipeline ? "Universal Render Pipeline/Lit" : "Standard");
            if (!shader) throw new InvalidOperationException("The sample requires Built-in Standard or URP Lit.");
            var material = new Material(shader) { name = name, color = tint, mainTexture = texture };
            material.SetFloat(material.HasProperty("_Smoothness") ? "_Smoothness" : "_Glossiness", .25f);
            AssetDatabase.CreateAsset(material, $"{folder}/{name}.mat");
            return material;
        }

        private static Texture2D Markings(string folder)
        {
            const int side = 1024;
            var map = new Texture2D(side, side, TextureFormat.RGBA32, true)
                { name = "Range markings", wrapMode = TextureWrapMode.Clamp, anisoLevel = 8 };
            var pixels = new Color32[side * side];
            for (int y = 0; y < side; y++)
            for (int x = 0; x < side; x++)
            {
                float u = Mathf.Abs(x - (side - 1) * .5f) / 32f;
                float v = Mathf.Abs(y - (side - 1) * .5f) / 32f;
                float r = Mathf.Sqrt(u * u + v * v);
                float grid = Mathf.Min(Mathf.Abs(u - Mathf.Round(u)), Mathf.Abs(v - Mathf.Round(v)));
                float s = 1f / (1f + .074f * r * r);
                var color = Color.Lerp(new Color(.016f, .035f, .062f), new Color(.115f, .195f, .26f), s);
                if (r > 1.1f && grid < .018f) color *= 1.2f;
                if (Mathf.Abs(r - 1.02f) < .019f) color = new Color(.26f, .61f, .69f);
                if (Mathf.Abs(r - 1.12f) < .036f && Mathf.Min(u, v) < .24f) color = new Color(.95f, .64f, .18f);
                if (Mathf.Abs(r - 2.5f) < .022f) color *= 1.45f;
                pixels[y * side + x] = color;
            }
            map.SetPixels32(pixels);
            map.Apply();
            AssetDatabase.CreateAsset(map, folder + "/Range.asset");
            return map;
        }
    }
}
