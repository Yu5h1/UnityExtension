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
        internal static Piece[] CutVoronoi(Mesh source, int targetPieces, bool skinned, int seed) =>
            CutVoronoi(source, targetPieces, skinned, seed, default);

        internal static Piece[] CutVoronoi(Mesh source, int targetPieces, bool skinned, int seed,
            FragmentDensity density)
        {
            Voronoi.Validate(density);
            var shells = ReadShells(source, targetPieces, skinned);
            if (targetPieces > (long)shells.Count * MaxVoronoiSitesPerShell)
                throw new ArgumentOutOfRangeException(nameof(targetPieces), targetPieces,
                    $"Voronoi allows at most {MaxVoronoiSitesPerShell} sites per closed shell. Reduce the target count.");
            var channels = new Channels(source, skinned);
            var weights = Voronoi.ShellWeights(shells, density, out var fields);
            var counts = new int[shells.Count];
            for (int i = 0; i < counts.Length; i++) counts[i] = 1;
            for (int n = counts.Length; n < targetPieces; n++)
            {
                int largest = 0;
                for (int i = 1; i < counts.Length; i++)
                    if (weights[i] / counts[i] > weights[largest] / counts[largest])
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
                else parts.AddRange(new Voronoi(shells[i], counts[i], density, fields?[i]).Cut(random));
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
            private readonly FragmentDensity density;
            private readonly RadialField field;

            internal Voronoi(Solid shell, int count, FragmentDensity density, RadialField field)
            {
                this.shell = shell;
                this.density = density;
                this.field = field;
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

            /// <summary>
            ///   Interleave local and global samples to keep a coarser fracture away from the hit.
            ///   Global samples retain the original eight-candidate sequence when no spacing is requested.
            /// </summary>
            private void PlaceSites(System.Random random)
            {
                double spacing = (double)density.MinSpacing * density.MinSpacing;
                int local = field?.LocalCount(sites.Length) ?? 0;
                for (int i = 0; i < sites.Length; i++)
                {
                    bool focus = local > 0 && (i == 0 || i * local / sites.Length != (i - 1) * local / sites.Length);
                    double best = 0;
                    int count = focus ? 12 : 8;
                    int limit = focus || spacing > 0 ? 32 : count;
                    for (int candidate = 0; candidate < count || best == 0 && candidate < limit; candidate++)
                    {
                        bool near = focus && candidate < count;
                        if (!TrySample(random, near, out var p)) continue;
                        double nearest = double.PositiveInfinity;
                        for (int j = 0; j < i; j++) nearest = Math.Min(nearest, (p - sites[j]).SquaredLength);
                        if (nearest < spacing) continue;
                        double score = near ? field.Score(p, i == 0 ? 1 : nearest) : nearest;
                        if (score <= best) continue;
                        best = score;
                        sites[i] = p;
                        if (density.Distribution == FragmentDistribution.Random || i == 0 && !near) break;
                    }
                    if (best == 0) throw new InvalidSection(spacing > 0 ?
                        "No site meets MinSpacing. Reduce minimum spacing or the target count." : "No distinct interior site found.");
                }
            }

            /// <summary>Inward rays find a filled interval even on limbs or thin walls where box sampling often misses.</summary>
            private bool TrySample(System.Random random, bool near, out Point p)
            {
                p = default;
                int index;
                Point start, direction;
                if (near && field.Inside)
                {
                    index = -1;
                    start = field.Center;
                    direction = Point.RandomDirection(random);
                }
                else
                {
                    index = near ? field.ChooseFace(random) :
                        Array.BinarySearch(cumulativeArea, random.NextDouble() * cumulativeArea[cumulativeArea.Length - 1]);
                    if (index < 0) index = ~index;
                    var ring = shell.Faces[index].Ring;
                    Point a = new(ring[0].Position);
                    Point e = new Point(ring[1].Position) - a;
                    Point f = new Point(ring[2].Position) - a;
                    double u = random.NextDouble(), v = random.NextDouble();
                    if (u + v > 1) (u, v) = (1 - u, 1 - v);
                    start = a + e * u + f * v;
                    if (near) start = field.NearSurface(index, start, random);
                    direction = Point.Cross(e, f) * -orientation;
                }
                double length = RayLength(start, direction, index);
                if (double.IsPositiveInfinity(length)) return false;
                if (near) length = Math.Min(length, field.ExitDistance(start, direction));
                if (!(length > 0)) return false;
                double t = near ? .04 + .9 * random.NextDouble() : .15 + .7 * random.NextDouble();
                p = start + direction * (length * t);
                return true;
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
            internal readonly struct Point
            {
                private readonly double x, y, z;
                internal Point(Vector3 v) : this(v.x, v.y, v.z) { }
                private Point(double x, double y, double z) => (this.x, this.y, this.z) = (x, y, z);
                internal Vector3 Vector => new((float)x, (float)y, (float)z);
                internal double SquaredLength => Dot(this, this);
                internal static Point RandomDirection(System.Random random)
                {
                    double z = 2 * random.NextDouble() - 1;
                    double angle = 2 * Math.PI * random.NextDouble();
                    double radius = Math.Sqrt(1 - z * z);
                    return new Point(radius * Math.Cos(angle), radius * Math.Sin(angle), z);
                }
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
