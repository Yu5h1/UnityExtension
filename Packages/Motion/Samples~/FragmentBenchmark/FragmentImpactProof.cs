// Independently aim at visible triangles and measure baked volumes in the undeformed source frame.
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using UnityEngine;

namespace Yu5h1Lib
{
    internal sealed class FragmentImpactProof
    {
        internal readonly Vector3[] Posed;
        private readonly Vector3[] bind;
        private readonly int[] triangles;
        private readonly Camera camera;

        internal FragmentImpactProof(Renderer source, Mesh mesh, Mesh temp)
        {
            camera = Camera.main;
            bind = mesh.vertices;
            triangles = mesh.triangles;
            if (source is SkinnedMeshRenderer skin) skin.BakeMesh(temp, false);
            Posed = source is SkinnedMeshRenderer ? temp.vertices : mesh.vertices;
            var matrix = source.localToWorldMatrix;
            for (int i = 0; i < Posed.Length; ++i) Posed[i] = matrix.MultiplyPoint3x4(Posed[i]);
        }

        /// <summary>Test a visible triangle centroid, including occlusion by the moving arms.</summary>
        internal Vector2 Aim(FragmentVariant[] variants, int index, out Vector3 local)
        {
            var center = variants[index].Center;
            var sorted = new List<(float distance, int face)>();
            for (int i = 0; i < triangles.Length; i += 3)
            {
                int a = triangles[i], b = triangles[i + 1], c = triangles[i + 2];
                var normal = Vector3.Cross(Posed[b] - Posed[a], Posed[c] - Posed[a]);
                // A silhouette can project a whole triangle to a fraction of a pixel.
                // Target an interior face whose depth is stable under screen-space rounding.
                var view = camera.transform.position - Posed[a];
                if (Vector3.Dot(normal, view) <= .1f * normal.magnitude * view.magnitude) continue;
                sorted.Add((((bind[a] + bind[b] + bind[c]) / 3f - center).sqrMagnitude, i));
            }
            sorted.Sort();
            foreach (var (distance, i) in sorted)
            {
                int a = triangles[i], b = triangles[i + 1], c = triangles[i + 2];
                local = (bind[a] + bind[b] + bind[c]) / 3f;
                bool nearest = true;
                for (int j = 0; j < variants.Length; j++)
                    if (index != j && (local - variants[j].Center).sqrMagnitude < distance) nearest = false;
                if (!nearest) continue;
                var world = (Posed[a] + Posed[b] + Posed[c]) / 3f;
                Vector2 pixel = camera.WorldToScreenPoint(world);
                if (!camera.pixelRect.Contains(pixel) || pixel.y < Screen.height * .15f || pixel.y > Screen.height * .84f)
                    continue;
                var ray = camera.ScreenPointToRay(pixel);
                if (Visible(ray, i, Vector3.Distance(ray.origin, world))) return pixel;
            }
            throw new InvalidOperationException($"Cannot target {variants[index].Label} on this pose.");
        }

        private bool Visible(Ray ray, int face, float target)
        {
            for (int i = 0; i < triangles.Length; i += 3)
            {
                var a = Posed[triangles[i]];
                var e1 = Posed[triangles[i + 1]] - a;
                var e2 = Posed[triangles[i + 2]] - a;
                var p = Vector3.Cross(ray.direction, e2);
                float det = Vector3.Dot(e1, p);
                if (i == face && det < 1e-8f) return false;
                if (det <= 0f || i == face) continue;
                var d = ray.origin - a;
                float u = Vector3.Dot(d, p);
                if (u < 0 || u > det) continue;
                var q = Vector3.Cross(d, e1);
                float v = Vector3.Dot(ray.direction, q);
                if (v < 0 || u + v > det) continue;
                float t = Vector3.Dot(e2, q) / det;
                if (t >= 0 && t < target - .00001f) return false;
            }
            return true;
        }

        /// <summary>Order by distance from the actual mapped click to the volume centroid. Split by count.</summary>
        internal static double[] Volumes(FragmentVariant pair, Vector3 impact)
        {
            var pieces = new List<(float distance, double volume)>();
            foreach (var data in new[] { pair.Main, pair.Detail })
            foreach (Transform piece in data.Template.transform)
            {
                var mesh = piece.GetComponent<MeshFilter>().sharedMesh;
                var vertices = mesh.vertices;
                var ids = mesh.triangles;
                double sum = 0;
                var moment = Vector3.zero;
                for (int i = 0; i < ids.Length; i += 3)
                {
                    Vector3 a = vertices[ids[i]], b = vertices[ids[i + 1]], c = vertices[ids[i + 2]];
                    float v = Vector3.Dot(a, Vector3.Cross(b, c));
                    sum += v;
                    moment += (a + b + c) * v;
                }
                if (!(Math.Abs(sum) > 0)) throw new InvalidOperationException("Zero volume.");
                var centroid = piece.localPosition + moment / (4f * (float)sum);
                pieces.Add(((centroid - impact).sqrMagnitude, Math.Abs(sum) / 6));
            }
            pieces.Sort();
            int edge = pieces.Count / 3;
            var means = new double[3];
            for (int i = 0; i < pieces.Count; ++i)
            {
                int band = i < edge ? 0 : i >= pieces.Count - edge ? 2 : 1;
                means[band] += pieces[i].volume / (band == 1 ? pieces.Count - 2 * edge : edge);
            }
            return means;
        }

#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
        [StructLayout(LayoutKind.Sequential)]
        private struct Counters
        {
            public uint Size, Faults;
            public UIntPtr PeakWorkingSet, WorkingSet, PeakPaged, Paged, PeakNonpaged, Nonpaged, Pagefile, PeakPagefile, Private;
        }

        [DllImport("kernel32.dll")]
        private static extern IntPtr GetCurrentProcess();

        [DllImport("psapi.dll")]
        private static extern bool GetProcessMemoryInfo(IntPtr process, ref Counters counters, uint size);
#endif

        /// <summary>Private commit of this Windows Player, including managed and native allocations.</summary>
        internal static long PrivateBytes()
        {
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
            var counters = new Counters { Size = (uint)Marshal.SizeOf<Counters>() };
            if (!GetProcessMemoryInfo(GetCurrentProcess(), ref counters, counters.Size))
                throw new InvalidOperationException("Private memory sampling failed.");
            return (long)counters.Private.ToUInt64();
#else
            throw new PlatformNotSupportedException("Run the impact memory benchmark in a Windows Player.");
#endif
        }
    }
}
