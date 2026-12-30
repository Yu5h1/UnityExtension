// Build two finished models, then cut their original surfaces through the same authoring API as the Inspector.
using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace Yu5h1Lib.EditorExtension
{
    /// <summary>Generate a two-model static sample sharing one renderer, effect and particle world.</summary>
    public static class FragmentStaticSample
    {
        [MenuItem("Tools/Yu5h1Lib/Fragments/Create Static Mesh Sample")]
        private static void Open() => FragmentSampleScene.Open("Static Fragments", Create);

        /// <summary>Save a new scene and both sets of baked assets in a new folder under Assets.</summary>
        public static string Create(string folder) => FragmentSampleScene.Create(folder, "Static Fragments", Populate);

        private static void Populate(string folder, FragmentParticleWorld world)
        {
            var source = GameObjectUtility.Create<MeshRenderer>();
            source.name = "Kiln";
            var filter = source.gameObject.AddComponent<MeshFilter>();
            var stone = MakeModel(folder, true, source, filter, world);
            var stoneExterior = source.sharedMaterials;
            var vessel = MakeModel(folder, false, source, filter, world);
            FragmentCutSample.Reserve(world, vessel, stone);
            var groups = vessel.Parallel;
            var effect = source.gameObject.AddComponent<FragmentEffect>();
            effect.Configure(source, groups[0].Data, FragmentMotion.Physics3D);
            effect.PiecesRoot = groups[0].PiecesRoot;
            effect.ParticleWorld = world;
            effect.Hold = true;
            effect.Speed = 3.1f;
            effect.Spin = 295f;
            effect.Direction = new Vector3(.42f, .7f, -.5f);
            effect.SetPool(1, 1, 1, groups[0].Data.PieceCount + groups[1].Data.PieceCount);
            effect.AdditionalGroups = new[] { groups[1] };
            vessel.SetRecipe(effect);
            var demo = source.gameObject.AddComponent<FragmentStaticDemo>();
            demo.SetBasalt(stone.Parallel[0], stone.Parallel[1], stoneExterior);
            demo.SetBasaltImpacts(stone.Impact.Variants);
            demo.SetVoronoi(vessel.Voronoi, stone.Voronoi);
        }

        private static FragmentCutSample MakeModel(string folder, bool stone, MeshRenderer source, MeshFilter filter,
            FragmentParticleWorld world)
        {
            var mesh = Shape(stone);
            AssetDatabase.CreateAsset(mesh, $"{folder}/{mesh.name}.asset");
            filter.sharedMesh = mesh;
            var body = stone
                ? FragmentSkinStage.Lit(folder, "Lava stone", new Color(.23f, .29f, .36f), null)
                : FragmentSkinStage.Lit(folder, "Cobalt glaze", Color.white, Glaze(folder));
            var trim = stone
                ? FragmentSkinStage.Lit(folder, "Oxidised seam", new Color(.29f, .72f, .66f), null)
                : FragmentSkinStage.Lit(folder, "Ochre trim", new Color(.98f, .62f, .19f), null);
            var core = stone
                ? FragmentSkinStage.Lit(folder, "Mineral core", new Color(.23f, .96f, .83f), null)
                : FragmentSkinStage.Lit(folder, "Fired clay", new Color(1f, .39f, .16f), null);
            if (core.HasProperty("_EmissionColor"))
            {
                core.EnableKeyword("_EMISSION");
                core.SetColor("_EmissionColor", core.color * .35f);
                core.globalIlluminationFlags &= ~MaterialGlobalIlluminationFlags.EmissiveIsBlack;
                EditorUtility.SetDirty(core);
            }
            source.sharedMaterials = new[] { body, trim };
            AssetDatabase.SaveAssetIfDirty(core);
            return new FragmentCutSample(folder, mesh.name, source, core, 16, world);
        }

        /// <summary>Form a closed silhouette with a flush lid or irregular stone facets and a narrow mineral band.</summary>
        private static Mesh Shape(bool stone)
        {
            (float height, float radius)[] rings = stone
                ? new[] { (0f,.48f), (.23f,.69f), (.55f,.73f), (.78f,.7f), (.846f,.7f), (1.19f,.63f),
                    (1.45f,.45f), (1.67f,.25f) }
                : new[] { (0f,.31f), (.045f,.34f), (.088f,.34f), (.135f,.31f), (.205f,.38f), (.37f,.49f),
                    (.59f,.565f), (.77f,.58f), (.95f,.55f), (1.11f,.46f), (1.235f,.32f), (1.29f,.26f),
                    (1.37f,.265f), (1.39f,.32f), (1.43f,.32f), (1.45f,.292f), (1.485f,.317f),
                    (1.51f,.31f), (1.568f,.19f), (1.59f,.075f), (1.618f,.048f), (1.667f,.088f), (1.72f,.043f) };
            int sides = stone ? 11 : 36;
            int last = rings.Length - 1;
            var points = new List<Vector3>();
            var normals = new List<Vector3>();
            var uv = new List<Vector2>();
            var slots = new[] { new List<int>(), new List<int>() };

            Vector3 Point(int ring, int edge)
            {
                int i = edge % sides;
                float angle = (float)i / sides * 2f * Mathf.PI;
                var (y, radius) = rings[ring];
                float x = 0f;
                if (stone)
                {
                    int row = ring == 4 ? 3 : ring;
                    float noise = Mathf.Sin(4.27f * i + 1.75f * row);
                    y += ring == 0 || ring == last ? 0 : .082f * Mathf.Sin(angle + .65f) + .039f * noise;
                    radius *= 1f + noise * .09f + .053f * Mathf.Cos(angle * 3f);
                    angle += .103f * Mathf.Cos(row * 1.61f);
                    x = .11f * (y - .73f);
                }
                return new Vector3(x + radius * Mathf.Cos(angle), y, radius * Mathf.Sin(angle) * (stone ? .86f : 1f));
            }

            void Face(int slot, int a, int b, int c)
            {
                var normal = Vector3.Cross(Point(b / sides, b) - Point(a / sides, a),
                    Point(c / sides, c) - Point(a / sides, a)).normalized;
                Add(a);
                Add(b);
                Add(c);
                void Add(int index)
                {
                    int ring = index / sides, edge = index % sides;
                    var p = Point(ring, edge);
                    var n = normal;
                    if (!stone && a / sides != b / sides)
                    {
                        var tangent = Point(ring, edge + 1) - Point(ring, edge + sides - 1);
                        var slope = Point(Math.Min(last, ring + 1), edge) - Point(Math.Max(0, ring - 1), edge);
                        n = Vector3.Cross(slope, tangent).normalized;
                    }
                    slots[slot].Add(points.Count);
                    points.Add(p);
                    normals.Add(n);
                    float u = edge == 0 && (a % sides == sides - 1 || b % sides == sides - 1 || c % sides == sides - 1)
                        ? 1f : (float)edge / sides;
                    uv.Add(new Vector2(u, p.y / rings[last].height));
                }
            }

            for (int ring = 0; ring < last; ++ring)
            {
                int slot = (stone ? ring == 3 : ring is 1 or 13 or 14 or 16 or 20 or 21) ? 1 : 0;
                for (int edge = 0; edge < sides; ++edge)
                {
                    int a = ring * sides + edge, b = ring * sides + (edge + 1) % sides;
                    Face(slot, a, a + sides, b);
                    Face(slot, b, a + sides, b + sides);
                }
            }
            for (int i = 1; i < sides - 1; ++i)
            {
                Face(0, 0, i, i + 1);
                Face(stone ? 0 : 1, last * sides, last * sides + i + 1, last * sides + i);
            }
            var mesh = new Mesh { name = stone ? "Basalt" : "Vessel" };
            mesh.SetVertices(points);
            mesh.SetNormals(normals);
            mesh.SetUVs(0, uv);
            mesh.subMeshCount = 2;
            mesh.SetTriangles(slots[0], 0);
            mesh.SetTriangles(slots[1], 1);
            return mesh;
        }

        /// <summary>Repeat a cobalt and ivory petal motif around the vessel, between two gilded rings.</summary>
        private static Texture2D Glaze(string folder)
        {
            const int width = 768, height = 512;
            var texture = new Texture2D(width, height, TextureFormat.RGBA32, true) { name = "Petal glaze" };
            var pixels = new Color32[width * height];
            var ink = new Color(.045f, .193f, .385f);
            var sky = new Color(.09f, .49f, .69f);
            var ivory = new Color(.95f, .94f, .82f);
            var gold = new Color(.99f, .65f, .21f);
            for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
            {
                float u = (x + .5f) / width;
                float v = (y + .5f) / height;
                float arc = Mathf.Abs(v - .442f);
                float t = u * 16f * Mathf.PI;
                float scallop = .122f + .047f * Mathf.Cos(t);
                var color = Color.Lerp(ink, sky, Mathf.Clamp01(arc * 5f));
                if (arc < scallop) color = ivory;
                if (Mathf.Abs(arc - scallop) < .007f) color = gold;
                float dx = Mathf.Abs(Mathf.Repeat(u * 8f + .5f, 1f) - .5f);
                if (dx + arc * 2.65f < .32f) color = ink;
                if (dx + arc * 2.65f < .22f) color = sky;
                if (dx + arc * 2.65f < .077f) color = gold;
                if (arc > .18f) color = Mathf.Cos(t * 2f) > .73f ? sky : ink;
                if (Mathf.Abs(arc - .186f) < .008f || Mathf.Abs(arc - .215f) < .004f) color = gold;
                if (arc > .27f) color = ink;
                if (Mathf.Abs(arc - .29f) < .017f) color = ivory;
                pixels[y * width + x] = color;
            }
            texture.SetPixels32(pixels);
            texture.Apply();
            AssetDatabase.CreateAsset(texture, folder + "/Glaze.asset");
            return texture;
        }
    }
}
