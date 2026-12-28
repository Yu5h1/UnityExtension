// Closed timber solids use separate UV strips for wood grain, exposed end grain and fasteners.
using System;
using UnityEngine;

namespace Yu5h1Lib.EditorExtension
{
    internal static class CrateMesh
    {
        public static Mesh Board(Vector3 size, int index, bool rivets)
        {
            var vertices = new Vector3[24];
            var uv = new Vector2[24];
            var triangles = new int[36];
            int face = 0;
            float longest = Mathf.Max(size.x, Mathf.Max(size.y, size.z));

            void Side(Vector3 center, Vector3 u, Vector3 v, bool front = false)
            {
                if (u.sqrMagnitude < v.sqrMagnitude)
                    (u, v) = (v, -u);
                int row = u.magnitude < longest - 0.001f ? 3 : front && rivets ? 2 : index % 2;
                int start = face * 4;
                for (int i = 0; i < 4; i++)
                {
                    int a = i == 1 || i == 2 ? 1 : 0;
                    int b = i >= 2 ? 1 : 0;
                    vertices[start + i] = center + (a - 0.5f) * u + (b - 0.5f) * v;
                    uv[start + i] = new Vector2(0.003f + 0.994f * a, (row + 0.01f + b * 0.98f) * 0.25f);
                }
                int t = face * 6;
                triangles[t] = triangles[t + 3] = start;
                triangles[t + 1] = start + 1;
                triangles[t + 2] = triangles[t + 4] = start + 2;
                triangles[t + 5] = start + 3;
                face++;
            }

            var x = Vector3.right * size.x;
            var y = Vector3.up * size.y;
            var z = Vector3.forward * size.z;
            Side(-z / 2f, -x, y, true);
            Side(z / 2f, x, y);
            Side(-x / 2f, z, y);
            Side(x / 2f, -z, y);
            Side(-y / 2f, x, z);
            Side(y / 2f, x, -z);
            var mesh = new Mesh { vertices = vertices, uv = uv, triangles = triangles };
            mesh.RecalculateNormals();
            mesh.RecalculateTangents();
            return mesh;
        }

        public static Texture2D Wood() => Map(512, (u, v) =>
        {
            int row = (int)(v * 4);
            float y = v * 4 - row;
            float band = y + Mathf.PerlinNoise(u * 3, v * 8) * 0.11f;
            float grain = Mathf.PerlinNoise(u * 9, band * 66);
            float wave = row == 3 ? 28 * Mathf.Sqrt(u * u + y * y) : band * 67f + 3 * grain;
            float shade = 0.82f + 0.24f * grain + 0.055f * Mathf.Sin(wave);
            float edge = Mathf.Min(Mathf.Min(u, 1 - u) * 4, Mathf.Min(y, 1 - y));
            shade *= Mathf.Lerp(0.55f, 1f, Mathf.Clamp01(edge * 21));
            if (row == 2)
            {
                float bolt = new Vector2((Mathf.Min(u, 1 - u) - 0.065f) * 9f, y - 0.5f).magnitude;
                if (bolt < 0.185f)
                    return bolt > 0.145f ? new Color(0.16f, 0.12f, 0.08f) :
                        Color.Lerp(new Color(0.22f, 0.25f, 0.27f), Color.white, (y - 0.35f) * 2.6f);
            }

            Color color = row switch
            {
                0 => new Color(0.76f, 0.39f, 0.16f),
                1 => new Color(0.87f, 0.51f, 0.22f),
                2 => new Color(0.99f, 0.69f, 0.34f),
                _ => new Color(0.66f, 0.31f, 0.13f)
            };
            return color * shade;
        });

        public static Texture2D Range() => Map(1024, (u, v) =>
        {
            var p = new Vector2(u - 0.5f, v - 0.5f) * 32;
            float r = p.magnitude;
            float grid = Mathf.Min(Mathf.Abs(p.x - Mathf.Round(p.x)), Mathf.Abs(p.y - Mathf.Round(p.y)));
            float line = 1 + 0.35f * Mathf.Clamp01(1 - Mathf.Min(grid, Mathf.Abs(r - 1.82f)) / 0.034f);
            var floor = Color.Lerp(new Color(0.25f, 0.36f, 0.43f), new Color(0.09f, 0.14f, 0.2f), r / 5f) * line;
            float ring = Mathf.Clamp01((0.04f - Mathf.Abs(r - 1.72f)) / 0.03125f);
            ring *= Mathf.Clamp01((Mathf.Abs(p.x * p.y) - 0.13f) / 0.06f);
            return Color.Lerp(floor, new Color(0.9f, 0.55f, 0.24f), ring);
        });

        private static Texture2D Map(int size, Func<float, float, Color> sample)
        {
            var texture = new Texture2D(size, size, TextureFormat.RGBA32, true) { wrapMode = TextureWrapMode.Clamp };
            var pixels = new Color32[size * size];
            for (int i = 0; i < pixels.Length; i++)
            {
                var color = sample((i % size + 0.5f) / size, (i / size + 0.5f) / size);
                color.a = 1;
                pixels[i] = color;
            }
            texture.SetPixels32(pixels);
            texture.Apply();
            return texture;
        }
    }
}
