// Load the AnimationEditor face character with its original four-weight skin and A-bind matrices.
using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;
using static Yu5h1Lib.EditorExtension.FragmentSkinCharacter;

namespace Yu5h1Lib.EditorExtension
{
    internal static class FragmentCutCharacter
    {
        private const string Input = "Packages/com.yu5h1.motion/Editor/Fragments/FragmentCutCharacter.bytes";

        internal static SkinnedMeshRenderer Create(string folder)
        {
            var asset = AssetDatabase.LoadAssetAtPath<TextAsset>(Input);
            if (!asset) throw new FileNotFoundException(Input);
            using var reader = new BinaryReader(new MemoryStream(asset.bytes));
            if (new string(reader.ReadChars(4)) != "CUT1") throw new InvalidDataException(Input);
            var skin = GameObjectUtility.Create<SkinnedMeshRenderer>();
            skin.name = "Vector";
            var bones = new Transform[reader.ReadInt32()];
            var bind = new Matrix4x4[bones.Length];
            var mirror = Matrix4x4.Scale(new Vector3(-1, 1, 1));
            for (int i = 0; i < bones.Length; i++)
            {
                var bone = bones[i] = new GameObject(reader.ReadString()).transform;
                int parent = reader.ReadInt32();
                bone.SetParent(parent < 0 ? skin.transform : bones[parent], false);
                bone.localPosition = ReadVector(reader);
                var matrix = new Matrix4x4();
                for (int n = 0; n < 16; ++n) matrix[n] = reader.ReadSingle();
                bind[i] = mirror * matrix * mirror;
            }
            var mesh = ReadMesh(reader, bind);
            AssetDatabase.CreateAsset(mesh, folder + "/Vector.asset");
            skin.bones = bones;
            skin.rootBone = bones[0];
            skin.sharedMesh = mesh;
            skin.quality = SkinQuality.Bone4;
            skin.sharedMaterials = new[]
            {
                FragmentSkinStage.Lit(folder, "Flight suit", Color.white, Uniform(folder)),
                FragmentSkinStage.Lit(folder, "Helmet", Color.white, Face(folder))
            };
            skin.localBounds = new Bounds(Vector3.up, new Vector3(3, 3, 3));
            skin.updateWhenOffscreen = true;
            AddClips(reader, folder, skin, bones);
            return skin;
        }

        private static Mesh ReadMesh(BinaryReader reader, Matrix4x4[] bind)
        {
            var positions = new List<Vector3>();
            var normals = new List<Vector3>();
            var weights = new List<BoneWeight>();
            var uv = new List<Vector2>();
            var indices = new[] { new List<int>(), new List<int>() };
            int count = reader.ReadInt32();
            for (int part = 0; part < count; ++part)
            {
                int material = reader.ReadInt32();
                int length = reader.ReadInt32();
                int first = positions.Count;
                for (int i = 0; i < length; ++i)
                {
                    var point = ReadVector(reader);
                    positions.Add(point);
                    normals.Add(ReadVector(reader));
                    weights.Add(new BoneWeight
                    {
                        boneIndex0 = reader.ReadByte(), boneIndex1 = reader.ReadByte(),
                        boneIndex2 = reader.ReadByte(), boneIndex3 = reader.ReadByte(),
                        weight0 = reader.ReadSingle(), weight1 = reader.ReadSingle(),
                        weight2 = reader.ReadSingle(), weight3 = reader.ReadSingle()
                    });
                    uv.Add(material == 0 ? new Vector2(.5f + point.x * .95f, point.y / 1.5f) :
                        new Vector2((material + .5f) / 12f, .5f));
                }
                int n = reader.ReadInt32();
                var list = indices[material == 0 ? 0 : 1];
                for (int i = 0; i < n; i += 3)
                {
                    int a = reader.ReadUInt16(), b = reader.ReadUInt16(), c = reader.ReadUInt16();
                    list.Add(first + a);
                    list.Add(first + c);
                    list.Add(first + b);
                }
            }
            var mesh = new Mesh { name = "Vector", subMeshCount = 2 };
            mesh.SetVertices(positions);
            mesh.SetNormals(normals);
            mesh.SetUVs(0, uv);
            mesh.boneWeights = weights.ToArray();
            mesh.bindposes = bind;
            mesh.SetTriangles(indices[0], 0);
            mesh.SetTriangles(indices[1], 1);
            mesh.RecalculateBounds();
            return mesh;
        }

        private static Texture2D Face(string folder)
        {
            var map = new Texture2D(12, 1, TextureFormat.RGBA32, false)
                { name = "Visor", filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
            for (int i = 0; i < 12; i++)
                map.SetPixel(i, 0, i switch
                {
                    1 => new Color(.74f, .85f, .92f),
                    2 => new Color(.07f, .15f, .24f),
                    8 or 9 => new Color(.14f, 1, .93f),
                    _ => new Color(.075f, .15f, .23f)
                });
            map.Apply();
            AssetDatabase.CreateAsset(map, folder + "/Visor.asset");
            return map;
        }

        private static Texture2D Uniform(string folder)
        {
            const int w = 512, h = 768;
            var map = new Texture2D(w, h, TextureFormat.RGBA32, true)
                { name = "Suit panels", wrapMode = TextureWrapMode.Clamp };
            var pixels = new Color32[w * h];
            Color32 navy = new(23, 45, 71, 255), ice = new(190, 224, 236, 255), teal = new(16, 191, 188, 255);
            Color32 blue = new(34, 98, 159, 255), glow = new(115, 251, 226, 255);
            for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                float u = Mathf.Abs((x + .5f) / w - .5f) / .95f;
                float v = (y + .5f) * 1.5f / h;
                Color32 tint;
                if (u > .208f)
                {
                    tint = v < .77f || v > 1.385f ? navy : v < 1.015f ? ice : v < 1.12f ? navy : blue;
                    if (Mathf.Abs(v - .793f) < .016f || Mathf.Abs(v - 1.26f) < .022f) tint = teal;
                }
                else if (v < 1f)
                {
                    tint = v < .18f || v > .86f || Mathf.Abs(v - .49f) < .075f ? navy : blue;
                    if (v > .20f && v < .405f && u > .071f) tint = ice;
                    if (Mathf.Abs(v - .18f) < .014f || Mathf.Abs(v - .605f) < .016f) tint = teal;
                }
                else
                {
                    float stripe = v - .54f * u;
                    tint = stripe < 1.08f ? navy : stripe < 1.215f ? blue : stripe < 1.27f ? ice : navy;
                    if (Mathf.Abs(stripe - 1.19f) < .018f) tint = teal;
                    if (Mathf.Abs(v - 1.303f) + u < .033f) tint = glow;
                }
                pixels[y * w + x] = tint;
            }
            map.SetPixels32(pixels);
            map.Apply();
            AssetDatabase.CreateAsset(map, folder + "/Suit.asset");
            return map;
        }
    }
}
