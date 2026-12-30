// Deterministic solid Voronoi cutting, shared by mesh and skinned mesh authoring.
using System;
using System.Collections.Generic;
using UnityEngine;

namespace Yu5h1Lib.EditorExtension
{
    internal static partial class FragmentGeometry
    {
        // Each shell examines n(n - 1)/2 pair sections, each potentially trimmed by n - 2 planes.
        internal const int MaxVoronoiSitesPerShell = 128;

        /// <summary>Each connected shell has its own sites. A cell can contain disconnected fragments.</summary>
        internal static Piece[] CutVoronoi(Mesh source, int targetPieces, bool skinned, int seed)
        {
            var shells = ReadShells(source, targetPieces, skinned);
            if (targetPieces > (long)shells.Count * MaxVoronoiSitesPerShell)
                throw new ArgumentOutOfRangeException(nameof(targetPieces), targetPieces,
                    $"Voronoi allows at most {MaxVoronoiSitesPerShell} sites per closed shell. Reduce the target count.");
            var channels = new Channels(source, skinned);
            var counts = new int[shells.Count];
            for (int i = 0; i < counts.Length; i++) counts[i] = 1;
            for (int n = counts.Length; n < targetPieces; n++)
            {
                int largest = 0;
                for (int i = 1; i < counts.Length; i++)
                    if (Math.Abs(shells[i].SignedVolume) / counts[i] > Math.Abs(shells[largest].SignedVolume) / counts[largest])
                        largest = i;
                if (counts[largest] == MaxVoronoiSitesPerShell)
                    throw new ArgumentOutOfRangeException(nameof(targetPieces), targetPieces,
                        $"Shell starting at triangle {shells[largest].Faces[0].Ring[0].Triangle} exceeds the Voronoi " +
                        $"limit of {MaxVoronoiSitesPerShell} sites. Reduce the target count.");
                counts[largest]++;
            }

            var random = new System.Random(seed);
            if (seed < 0) random.NextDouble();
            var parts = new List<Solid>();
            for (int i = 0; i < shells.Count; i++)
            {
                if (counts[i] == 1) parts.Add(shells[i]);
                else parts.AddRange(new Voronoi(shells[i], counts[i]).Cut(random));
            }
            return BuildPieces(channels, parts);
        }

        private sealed partial class Voronoi
        {
            private readonly Solid shell;
            private readonly int orientation;
            private readonly Point[] sites;
            private readonly double[] cumulativeArea;
            private readonly Dictionary<Vector3, int> sourceIds = new();

            internal Voronoi(Solid shell, int count)
            {
                this.shell = shell;
                orientation = Math.Sign(shell.SignedVolume);
                sites = new Point[count];
                cumulativeArea = new double[shell.Faces.Count];
                double sum = 0;
                for (int i = 0; i < shell.Faces.Count; i++)
                {
                    var ring = shell.Faces[i].Ring;
                    foreach (var p in ring) sourceIds.TryAdd(p.Position, ~sourceIds.Count);
                    Point a = new(ring[0].Position);
                    Point b = new(ring[1].Position);
                    Point c = new(ring[2].Position);
                    sum += Math.Sqrt(Point.Cross(b - a, c - a).SquaredLength);
                    cumulativeArea[i] = sum;
                }
            }

            internal List<Solid> Cut(System.Random random)
            {
                // Retry only this shell, in the same deterministic sequence, for ambiguous intersections,
                // holes unsupported by the shared cap triangulator, or an edge collapsed at mesh precision.
                string reason = null;
                for (int attempt = 0; attempt < 8; attempt++)
                {
                    try
                    {
                        PlaceSites(random);
                        return Partition();
                    }
                    catch (InvalidSection error) { reason = error.Message; }
                    catch (InvalidOperationException error) { reason = error.Message; }
                }
                throw new InvalidOperationException($"Cannot safely cap Voronoi shell at triangle " +
                    $"{shell.Faces[0].Ring[0].Triangle} with {sites.Length} sites. {reason}");
            }

            // Pick separated interior samples. Inward rays on area-weighted triangles find the first
            // filled interval even on thin limbs, where random samples in an AABB usually miss.
            private void PlaceSites(System.Random random)
            {
                for (int i = 0; i < sites.Length; i++)
                {
                    double best = 0;
                    for (int candidate = 0; candidate < 8; candidate++)
                    {
                        int index = Array.BinarySearch(cumulativeArea,
                            random.NextDouble() * cumulativeArea[cumulativeArea.Length - 1]);
                        if (index < 0) index = ~index;
                        var ring = shell.Faces[index].Ring;
                        Point a = new(ring[0].Position);
                        Point e = new Point(ring[1].Position) - a;
                        Point f = new Point(ring[2].Position) - a;
                        double u = random.NextDouble(), v = random.NextDouble();
                        if (u + v > 1) (u, v) = (1 - u, 1 - v);
                        Point start = a + e * u + f * v;
                        Point direction = Point.Cross(e, f) * -orientation;
                        double length = RayLength(start, direction, index);
                        if (double.IsPositiveInfinity(length)) continue;
                        Point p = start + direction * (length * (.15 + .7 * random.NextDouble()));
                        double nearest = double.PositiveInfinity;
                        for (int j = 0; j < i; j++) nearest = Math.Min(nearest, (p - sites[j]).SquaredLength);
                        if (nearest <= best) continue;
                        best = nearest;
                        sites[i] = p;
                        if (i == 0) break;
                    }
                    if (best == 0) throw new InvalidSection("No distinct interior site found.");
                }
            }

            private double RayLength(Point start, Point direction, int from)
            {
                double first = double.PositiveInfinity;
                for (int i = 0; i < shell.Faces.Count; i++)
                {
                    if (i == from) continue;
                    var ring = shell.Faces[i].Ring;
                    Point a = new(ring[0].Position);
                    Point e = new Point(ring[1].Position) - a;
                    Point f = new Point(ring[2].Position) - a;
                    var normal = Point.Cross(direction, f);
                    double det = Point.Dot(e, normal);
                    if (det == 0) continue;
                    var offset = start - a;
                    double u = Point.Dot(offset, normal) / det;
                    if (u < 0 || u > 1) continue;
                    var side = Point.Cross(offset, e);
                    double v = Point.Dot(side, direction) / det;
                    if (v < 0 || u + v > 1) continue;
                    double t = Point.Dot(side, f) / det;
                    if (t > 0 && t < first) first = t;
                }
                return first;
            }

            // Keep arbitrary plane intersections in double precision until their common topology
            // has been resolved. Mesh positions and barycentric channels are rounded only at output.
            private readonly struct Point
            {
                private readonly double x, y, z;
                internal Point(Vector3 v) : this(v.x, v.y, v.z) { }
                private Point(double x, double y, double z) => (this.x, this.y, this.z) = (x, y, z);
                internal Vector3 Vector => new((float)x, (float)y, (float)z);
                internal double SquaredLength => Dot(this, this);
                internal static double Dot(Point a, Point b) => a.x * b.x + a.y * b.y + a.z * b.z;
                internal static Point Cross(Point a, Point b) =>
                    new(a.y * b.z - a.z * b.y, a.z * b.x - a.x * b.z, a.x * b.y - a.y * b.x);
                public static Point operator +(Point a, Point b) => new(a.x + b.x, a.y + b.y, a.z + b.z);
                public static Point operator -(Point a, Point b) => new(a.x - b.x, a.y - b.y, a.z - b.z);
                public static Point operator *(Point p, double s) => new(p.x * s, p.y * s, p.z * s);
            }

            private readonly struct Bisector
            {
                internal readonly Point Normal;
                private readonly Point middle;

                internal Bisector(Point a, Point b)
                {
                    middle = (a + b) * .5;
                    Normal = b - a;
                }

                internal double Distance(Point p) => Point.Dot(p - middle, Normal);
            }
        }
    }
}
