// The packed fixture is built by Samples~/FragmentBenchmark/pack_skin_sample.py.
// Keep the original skin, add the training suit in bind space, and persist ordinary Unity assets.
using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace Yu5h1Lib.EditorExtension
{
    internal static class FragmentSkinCharacter
    {
        private const string Input = "Packages/com.yu5h1.motion/Editor/Fragments/FragmentSkinCharacter.bytes";

        internal static SkinnedMeshRenderer Create(string folder)
        {
            var asset = AssetDatabase.LoadAssetAtPath<TextAsset>(Input);
            if (!asset) throw new FileNotFoundException(Input);
            using var reader = new BinaryReader(new MemoryStream(asset.bytes));
            if (new string(reader.ReadChars(4)) != "SKN1") throw new InvalidDataException(Input);
            var skin = GameObjectUtility.Create<SkinnedMeshRenderer>();
            skin.name = "Relay";
            var bones = new Transform[reader.ReadInt32()];
            var bind = new Matrix4x4[bones.Length];
            for (int i = 0; i < bones.Length; i++)
            {
                var bone = bones[i] = new GameObject(reader.ReadString()).transform;
                int parent = reader.ReadInt32();
                bone.SetParent(parent < 0 ? skin.transform : bones[parent], false);
                bone.localPosition = ReadVector(reader);
                bind[i] = bone.worldToLocalMatrix;
            }
            var suit = new Suit();
            var mesh = suit.Build(reader, bind);
            AssetDatabase.CreateAsset(mesh, folder + "/Relay.asset");
            skin.bones = bones;
            skin.rootBone = bones[0];
            skin.sharedMesh = mesh;
            skin.sharedMaterial = Suit.Material(folder);
            skin.localBounds = new Bounds(Vector3.up, new Vector3(3, 3, 3));
            skin.updateWhenOffscreen = true;
            AddClips(reader, folder, skin, bones);
            return skin;
        }

        internal static void AddClips(BinaryReader reader, string folder, SkinnedMeshRenderer skin, Transform[] bones)
        {
            var player = skin.gameObject.AddComponent<UnityEngine.Animation>();
            player.playAutomatically = false;
            foreach (string name in new[] { "Run", "Strike" })
            {
                var clip = Clip(reader, name, bones, skin.transform);
                AssetDatabase.CreateAsset(clip, folder + "/" + name + ".anim");
                player.AddClip(clip, name);
                if (!player.clip) player.clip = clip;
            }
        }

        // Reflect X from glTF into Unity; the winding and quaternion axes must change too.
        internal static Vector3 ReadVector(BinaryReader reader) =>
            new Vector3(-reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());

        private static AnimationClip Clip(BinaryReader reader, string name, Transform[] bones, Transform root)
        {
            var clip = new AnimationClip { name = name, legacy = true, frameRate = 30, wrapMode = WrapMode.Loop };
            var rotated = new bool[bones.Length];
            int tracks = reader.ReadInt32();
            for (int t = 0; t < tracks; t++)
            {
                int index = reader.ReadByte(), components = reader.ReadByte(), count = reader.ReadInt32();
                bool rotation = components == 4;
                if (rotation) rotated[index] = true;
                string path = AnimationUtility.CalculateTransformPath(bones[index], root);
                var keys = new Keyframe[components][];
                for (int c = 0; c < components; c++) keys[c] = new Keyframe[count];
                for (int i = 0; i < count; i++)
                {
                    float time = reader.ReadSingle();
                    for (int c = 0; c < components; c++)
                    {
                        bool flip = rotation ? c == 1 || c == 2 : c == 0;
                        keys[c][i] = new Keyframe(time, reader.ReadSingle() * (flip ? -1f : 1f));
                    }
                }
                for (int c = 0; c < components; c++)
                {
                    var curve = new AnimationCurve(keys[c]);
                    for (int i = 0; i < count; i++)
                    {
                        AnimationUtility.SetKeyLeftTangentMode(curve, i, AnimationUtility.TangentMode.Linear);
                        AnimationUtility.SetKeyRightTangentMode(curve, i, AnimationUtility.TangentMode.Linear);
                    }
                    clip.SetCurve(path, typeof(Transform), (rotation ? "localRotation." : "localPosition.") + "xyzw"[c], curve);
                }
            }
            // The attack animates fingers that the running clip omits. Do not retain its last pose.
            for (int i = 1; i < bones.Length; i++)
                if (!rotated[i])
                    for (int c = 0; c < 4; c++)
                        clip.SetCurve(AnimationUtility.CalculateTransformPath(bones[i], root), typeof(Transform),
                            "localRotation." + "xyzw"[c], AnimationCurve.Constant(0f, clip.length, c == 3 ? 1f : 0f));
            clip.EnsureQuaternionContinuity();
            return clip;
        }

        private sealed class Suit
        {
            private const int Coal = 0, Ivory = 1, Gold = 2, Tide = 3, Glass = 4, Steel = 5, Orange = 6;
            private readonly List<Vector3> points = new(), normals = new();
            private readonly List<Vector2> uv = new();
            private readonly List<BoneWeight> weights = new();
            private readonly List<int> triangles = new();

            internal static Material Material(string folder)
            {
                var colors = new Color32[]
                {
                    new(29, 43, 59, 255), new(222, 236, 244, 255), new(255, 172, 28, 255),
                    new(60, 250, 239, 255), new(10, 23, 37, 255), new(81, 105, 129, 255),
                    new(241, 74, 26, 255), new(255, 255, 255, 255)
                };
                var map = new Texture2D(8, 64, TextureFormat.RGBA32, false)
                    { name = "Suit palette", filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
                for (int y = 0; y < 64; y++)
                    for (int x = 0; x < 8; x++) map.SetPixel(x, y, colors[x]);
                map.Apply();
                AssetDatabase.CreateAsset(map, folder + "/Palette.asset");
                return FragmentSkinStage.Lit(folder, "Porcelain", Color.white, map);
            }

            private void Add(Vector3 point, Vector3 normal, int bone, int color)
            {
                points.Add(point);
                normals.Add(normal);
                // Separate UV rows disambiguate coincident vertices on adjacent joints.
                uv.Add(new Vector2((color + 0.5f) / 8, (bone + 0.5f) / 64));
                weights.Add(new BoneWeight { boneIndex0 = bone, weight0 = 1 });
            }

            internal Mesh Build(BinaryReader reader, Matrix4x4[] bind)
            {
                int vertices = reader.ReadInt32();
                for (int i = 0; i < vertices; i++)
                {
                    var point = ReadVector(reader);
                    var normal = ReadVector(reader);
                    int bone = reader.ReadByte();
                    Add(point, normal, bone, bone >= 21 ? Steel : Coal);
                }
                int count = reader.ReadInt32();
                for (int i = 0; i < count; i += 3)
                {
                    int a = reader.ReadUInt16(), b = reader.ReadUInt16(), c = reader.ReadUInt16();
                    triangles.Add(a);
                    triangles.Add(c);
                    triangles.Add(b);
                }

                // Compact mechanical helmet on the fixture's empty head joint.
                Armor(15, Ivory, 0, 1.678f, 0, .246f, .273f, .232f);
                Armor(15, Glass, 0, 1.675f, .065f, .251f, .112f, .159f);
                Armor(15, Tide, 0, 1.68f, .145f, .156f, .021f, .013f);
                Armor(15, Gold, 0, 1.793f, .004f, .054f, .057f, .176f);
                Armor(7, Ivory, 0, 1.321f, .015f, .377f, .233f, .256f);
                Armor(7, Coal, 0, 1.34f, .139f, .192f, .119f, .032f);
                Armor(7, Tide, 0, 1.344f, .159f, .083f, .025f, .016f);
                Armor(4, Steel, 0, 1.143f, .011f, .194f, .118f, .219f);
                Armor(1, Gold, 0, 1.013f, 0, .254f, .074f, .24f);
                for (int j = 0; j < 2; j++)
                {
                    float s = j == 0 ? -1f : 1f;
                    Armor(15, Gold, s * .126f, 1.663f, -.018f, .046f, .112f, .102f);
                    Armor(11 + j, Gold, s * .251f, 1.39f, 0, .143f, .172f, .174f);
                    Armor(11 + j, Steel, s * .378f, 1.39f, 0, .084f, .106f, .112f);
                    Armor(16 + j, Ivory, s * .576f, 1.39f, 0, .178f, .117f, .13f);
                    Armor(16 + j, Orange, s * .63f, 1.39f, 0, .035f, .121f, .134f);
                    Armor(18 + j, Gold, s * .739f, 1.392f, 0, .095f, .093f, .111f);
                    Armor(2 + j, Ivory, s * .1f, .69f, .004f, .15f, .275f, .177f);
                    Armor(5 + j, Gold, s * .1f, .44f, .041f, .138f, .122f, .116f);
                    Armor(5 + j, Ivory, s * .1f, .264f, 0, .12f, .238f, .144f);
                    Armor(8 + j, Steel, s * .1f, .029f, .055f, .134f, .102f, .245f);
                    Armor(8 + j, Gold, s * .1f, .027f, .142f, .135f, .07f, .087f);
                }
                var mesh = new Mesh { name = "Relay", bindposes = bind };
                mesh.SetVertices(points);
                mesh.SetNormals(normals);
                mesh.SetUVs(0, uv);
                mesh.SetTriangles(triangles, 0);
                mesh.boneWeights = weights.ToArray();
                return mesh;
            }

            // Four octagonal rings with inset caps give the shell a bevel without a second renderer.
            private void Armor(int bone, int paint, float x, float y, float z, float w, float h, float d)
            {
                int start = points.Count;
                var center = new Vector3(x, y, z);
                for (int ring = 0; ring < 4; ring++)
                {
                    bool end = ring == 0 || ring == 3;
                    float up = ring < 2 ? -1f : 1f;
                    for (int k = 0; k < 8; k++)
                    {
                        float a = (k + .5f) * Mathf.PI / 4;
                        float u = Mathf.Cos(a), v = Mathf.Sin(a);
                        float radius = end ? .397f : .54f;
                        Add(center + new Vector3(w * radius * u, h * up * (end ? .5f : .32f), d * radius * v),
                            new Vector3(u, up * (end ? 2.8f : .24f), v).normalized, bone, paint);
                        if (ring == 0) continue;
                        int b = start + (ring - 1) * 8, i = b + k, next = b + (k + 1) % 8;
                        triangles.AddRange(new[] { i, i + 8, next, next, i + 8, next + 8 });
                    }
                }
                for (int k = 1; k < 7; k++)
                    triangles.AddRange(new[] { start, start + k, start + k + 1, start + 24, start + 25 + k, start + 24 + k });
            }
        }
    }
}
