// Surface selection shares the playback skin sample. Only the winning triangle is mapped back to bind space.
using System;
using System.Collections.Generic;
using UnityEngine;

namespace Yu5h1Lib
{
    /// <summary>Retains one readable source's original topology and a reusable world-space vertex buffer.</summary>
    internal sealed class FragmentVariantQuery
    {
        internal Mesh Source { get; }
        private readonly int[] triangles;
        private readonly Vector3[] bind, world;

        internal FragmentVariantQuery(Mesh mesh)
        {
            for (int i = 0; i < mesh.subMeshCount; i++)
                if (mesh.GetTopology(i) != MeshTopology.Triangles)
                    throw new ArgumentException("Impact selection requires triangle submeshes.");
            Source = mesh;
            triangles = mesh.triangles;
            bind = mesh.vertices;
            world = new Vector3[bind.Length];
        }

        internal bool TryPick(Matrix4x4 matrix, IReadOnlyList<Vector3> pose, Ray? ray, ref FragmentHit hit,
            out Vector3 local)
        {
            local = default;
            pose ??= bind;
            if (pose.Count != world.Length) throw new ArgumentException("The impact source topology changed.");
            for (int i = 0; i < world.Length; ++i) world[i] = matrix.MultiplyPoint3x4(pose[i]);
            int winner = -1;
            float best = float.PositiveInfinity;
            Vector3 weights = default, normal = default;
            for (int i = 0; i < triangles.Length; i += 3)
            {
                Vector3 a = world[triangles[i]], b = world[triangles[i + 1]], c = world[triangles[i + 2]];
                var n = Vector3.Cross(b - a, c - a);
                float area = n.sqrMagnitude;
                if (!(area > 0f) || !float.IsFinite(area)) continue;
                Vector3 p = hit.point;
                float metric = 0f;
                if (ray.HasValue)
                {
                    var r = ray.Value;
                    float slope = Vector3.Dot(n, r.direction);
                    if (!(slope < 0f)) continue;
                    metric = Vector3.Dot(n, a - r.origin) / slope;
                    if (!(metric >= 0f && metric < best)) continue;
                    p = r.GetPoint(metric);
                }
                else p -= n * (Vector3.Dot(p - a, n) / area);
                float u = Vector3.Dot(Vector3.Cross(b - p, c - p), n) / area;
                float v = Vector3.Dot(Vector3.Cross(c - p, a - p), n) / area;
                var w = new Vector3(u, v, 1f - u - v);
                if (w.x < -1e-6f || w.y < -1e-6f || w.z < -1e-6f)
                {
                    if (ray.HasValue) continue;
                    w = ClosestEdge(a, b, c, hit.point);
                }
                if (!ray.HasValue) metric = (a * w.x + b * w.y + c * w.z - hit.point).sqrMagnitude;
                if (!(metric < best)) continue;
                winner = i;
                best = metric;
                weights = w;
                normal = n;
            }
            if (winner < 0) return false;
            local = bind[triangles[winner]] * weights.x + bind[triangles[winner + 1]] * weights.y +
                bind[triangles[winner + 2]] * weights.z;
            if (ray.HasValue)
            {
                hit.point = hit.center = ray.Value.GetPoint(best);
                hit.normal = normal / normal.magnitude;
            }
            return true;
        }

        private static Vector3 ClosestEdge(Vector3 a, Vector3 b, Vector3 c, Vector3 point)
        {
            float ab = Along(a, b, point), bc = Along(b, c, point), ca = Along(c, a, point);
            float x = (a + (b - a) * ab - point).sqrMagnitude;
            float y = (b + (c - b) * bc - point).sqrMagnitude;
            float z = (c + (a - c) * ca - point).sqrMagnitude;
            if (x <= y && x <= z) return new Vector3(1f - ab, ab, 0f);
            if (y <= z) return new Vector3(0f, 1f - bc, bc);
            return new Vector3(ca, 0f, 1f - ca);
        }

        private static float Along(Vector3 a, Vector3 b, Vector3 point) =>
            Mathf.Clamp01(Vector3.Dot(point - a, b - a) / (b - a).sqrMagnitude);
    }
}
