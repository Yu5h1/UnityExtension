// A radial field biases both the site budget between shells and the samples within each shell.
using System;
using System.Collections.Generic;
using UnityEngine;

namespace Yu5h1Lib.EditorExtension
{
    internal static partial class FragmentGeometry
    {
        private sealed partial class Voronoi
        {
            internal static void Validate(FragmentDensity density)
            {
                if ((uint)density.Distribution > (uint)FragmentDistribution.Radial)
                    throw new ArgumentOutOfRangeException(nameof(density), "Unknown Voronoi distribution.");
                if (!float.IsFinite(density.MinSpacing) || density.MinSpacing < 0)
                    throw new ArgumentOutOfRangeException(nameof(density), "MinSpacing must be finite and non-negative.");
                if (density.Distribution != FragmentDistribution.Radial) return;
                if (!float.IsFinite(density.Center.sqrMagnitude) || !float.IsFinite(density.Radius) || density.Radius <= 0)
                    throw new ArgumentException("Radial density needs a finite local center and positive radius.", nameof(density));
                if (!float.IsFinite(density.Concentration) || density.Concentration < 0 || density.Concentration > 1)
                    throw new ArgumentOutOfRangeException(nameof(density), "Concentration must be between zero and one.");
            }

            /// <summary>Retain the whole-mesh allocation for some sites, including shells outside the sphere.</summary>
            internal static double[] ShellWeights(List<Solid> shells, FragmentDensity density, out RadialField[] fields)
            {
                var weights = new double[shells.Count];
                fields = density.Distribution == FragmentDistribution.Radial && density.Concentration > 0
                    ? new RadialField[shells.Count] : null;
                double total = 0, local = 0, strength = 0;
                for (int i = 0; i < shells.Count; i++)
                {
                    total += weights[i] = Math.Abs(shells[i].SignedVolume);
                    if (fields == null) continue;
                    var field = fields[i] = new RadialField(shells[i], density);
                    local += field.Support;
                    strength = Math.Max(strength, field.Strength);
                }
                if (local > 0)
                    for (int i = 0; i < weights.Length; i++)
                        weights[i] = weights[i] * (1 - strength) + total * strength * fields[i].Support / local;
                return weights;
            }

            internal sealed class RadialField
            {
                internal readonly Point Center;
                internal readonly bool Inside;
                internal readonly double Support, Strength;
                private readonly double radius;
                private readonly AnimationCurve falloff;
                private readonly Point[] closest;
                private readonly double[] cumulative;
                private readonly int[] indices;
                private readonly int count;

                /// <summary>
                ///   A large triangle can contain the impact far from all its corners. Integrate a bounded area
                ///   per reachable triangle, and sample close to its projection even on a coarse six-sided box.
                /// </summary>
                internal RadialField(Solid shell, FragmentDensity density)
                {
                    Center = new Point(density.Center);
                    radius = density.Radius;
                    falloff = density.Falloff;
                    int size = shell.Faces.Count;
                    closest = new Point[size];
                    cumulative = new double[size];
                    indices = new int[size];
                    double nearest = double.PositiveInfinity, area = 0, angle = 0;
                    for (int i = 0; i < size; i++)
                    {
                        var ring = shell.Faces[i].Ring;
                        Point a = new(ring[0].Position);
                        Point b = new(ring[1].Position);
                        Point c = new(ring[2].Position);
                        angle += SolidAngle(a - Center, b - Center, c - Center);
                        var q = closest[i] = Closest(a, b, c, Center);
                        double distance = (q - Center).SquaredLength;
                        nearest = Math.Min(nearest, distance);
                        if (distance >= radius * radius) continue;
                        double surface = .5 * Math.Sqrt(Point.Cross(b - a, c - a).SquaredLength);
                        area += Math.Min(surface, radius * radius - distance) * (1 - distance / (radius * radius));
                        indices[count] = i;
                        cumulative[count++] = area;
                    }
                    Inside = nearest > radius * radius * 1e-6 && Math.Abs(angle) > 2 * Math.PI;
                    if (!Inside && count == 0) return;
                    double from = Inside ? 0 : Math.Sqrt(nearest) / radius;
                    double peak = 0;
                    for (int i = 0; i < 32; i++)
                        peak = Math.Max(peak, Influence(from + (1 - from) * i / 32));
                    Strength = .75 * density.Concentration * peak;
                    double available = Inside ? 4 * Math.PI * radius * radius * radius / 3 : area * radius;
                    Support = Math.Min(Math.Abs(shell.SignedVolume), available) * peak;
                }

                internal int LocalCount(int total) => (int)Math.Round(total * Strength, MidpointRounding.AwayFromZero);

                internal double Score(Point p, double separation)
                {
                    double weight = Influence(Math.Sqrt((p - Center).SquaredLength) / radius);
                    return separation * weight * weight;
                }

                private double Influence(double distance)
                {
                    if (distance >= 1) return 0;
                    if (falloff == null || falloff.length == 0) return 1 - distance;
                    float value = falloff.Evaluate((float)distance);
                    if (!float.IsFinite(value)) throw new ArgumentException("Radial falloff must evaluate to finite values.");
                    return Mathf.Clamp01(value);
                }

                internal int ChooseFace(System.Random random)
                {
                    var sample = random.NextDouble() * cumulative[count - 1];
                    int index = Array.BinarySearch(cumulative, 0, count, sample);
                    return indices[index < 0 ? ~index : index];
                }

                internal Point NearSurface(int index, Point target, System.Random random)
                {
                    var origin = closest[index];
                    var delta = target - origin;
                    return origin + delta * (Math.Min(1, ExitDistance(origin, delta)) * (.02 + .95 * random.NextDouble()));
                }

                internal double ExitDistance(Point start, Point direction)
                {
                    var delta = start - Center;
                    double a = direction.SquaredLength;
                    if (a == 0) return 0;
                    double b = Point.Dot(delta, direction);
                    double c = delta.SquaredLength - radius * radius;
                    return (Math.Sqrt(Math.Max(0, b * b - a * c)) - b) / a;
                }

                private static double SolidAngle(Point a, Point b, Point c)
                {
                    double x = Math.Sqrt(a.SquaredLength), y = Math.Sqrt(b.SquaredLength), z = Math.Sqrt(c.SquaredLength);
                    return 2 * Math.Atan2(Point.Dot(a, Point.Cross(b, c)), x * y * z + Point.Dot(a, b) * z +
                        Point.Dot(b, c) * x + Point.Dot(c, a) * y);
                }

                private static Point Closest(Point a, Point b, Point c, Point p)
                {
                    var ab = b - a;
                    var ac = c - a;
                    var normal = Point.Cross(ab, ac);
                    double area = normal.SquaredLength;
                    double u = Point.Dot(Point.Cross(p - a, ac), normal);
                    double v = Point.Dot(Point.Cross(ab, p - a), normal);
                    if (u >= 0 && v >= 0 && u + v <= area) return a + ab * (u / area) + ac * (v / area);
                    var first = OnSegment(a, b, p);
                    var second = OnSegment(b, c, p);
                    var third = OnSegment(c, a, p);
                    if ((second - p).SquaredLength < (first - p).SquaredLength) first = second;
                    return (third - p).SquaredLength < (first - p).SquaredLength ? third : first;
                }

                private static Point OnSegment(Point a, Point b, Point p)
                {
                    var delta = b - a;
                    double t = Point.Dot(p - a, delta) / delta.SquaredLength;
                    return a + delta * Math.Min(1, Math.Max(0, t));
                }
            }
        }
    }
}
