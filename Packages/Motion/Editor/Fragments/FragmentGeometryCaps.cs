// A cut is a set of directed rings. Triangulate each ring once and mirror its triangles onto the other side.
using System;
using System.Collections.Generic;
using UnityEngine;

namespace Yu5h1Lib.EditorExtension
{
    internal static partial class FragmentGeometry
    {
        private sealed class InvalidSection : Exception
        {
            internal InvalidSection(string message) : base(message) { }
        }

        private sealed class Section
        {
            private readonly Dictionary<Vector3, Sample> next = new();
            private readonly List<Vector3> starts = new();
            private readonly int x, y, sign;
            private readonly Vector3 planeNormal;
            internal double SmallestArea { get; private set; } = double.PositiveInfinity;

            internal Section(int axis, int orientation)
            {
                x = (axis + 1) % 3;
                y = (axis + 2) % 3;
                sign = orientation;
            }

            // Project along the dominant component, preserving the winding in projected coordinates.
            internal Section(Vector3 normal, int orientation)
            {
                int axis = Mathf.Abs(normal.x) >= Mathf.Abs(normal.y) ? 0 : 1;
                if (Mathf.Abs(normal.z) > Mathf.Abs(normal[axis])) axis = 2;
                x = (axis + 1) % 3;
                y = (axis + 2) % 3;
                int direction = Math.Sign(normal[axis]);
                sign = orientation * direction;
                planeNormal = normal * direction;
            }

            internal void Add(Sample from, Sample to)
            {
                if (from.Position.Equals(to.Position) || !next.TryAdd(from.Position, to))
                    throw new InvalidSection("A cut edge collapsed or branched.");
                starts.Add(from.Position);
            }

            internal void Close(List<Face> low, List<Face> high)
            {
                if (starts.Count == 0) throw new InvalidSection("No cut contour.");
                var rings = new List<List<Sample>>();
                foreach (var start in starts)
                {
                    if (!next.ContainsKey(start)) continue;
                    var ring = new List<Sample>();
                    var key = start;
                    do
                    {
                        if (!next.TryGetValue(key, out var sample))
                            throw new InvalidSection("An open cut contour cannot be capped.");
                        next.Remove(key);
                        ring.Add(sample);
                        key = sample.Position;
                    } while (!key.Equals(start));
                    if (ring.Count < 3) throw new InvalidSection("A cut contour has fewer than three edges.");
                    CheckIntersections(ring, ring);
                    foreach (var other in rings)
                    {
                        CheckIntersections(ring, other);
                        if (Inside(ring, other[0].Position) || Inside(other, ring[0].Position))
                            throw new InvalidSection("Nested cut contours would fill a hole.");
                    }
                    rings.Add(ring);
                }
                foreach (var ring in rings) Triangulate(ring, low, high);
            }

            private double Turn(Vector3 a, Vector3 b, Vector3 c) =>
                ((double)b[x] - a[x]) * ((double)c[y] - a[y]) - ((double)b[y] - a[y]) * ((double)c[x] - a[x]);

            private bool Inside(List<Sample> ring, Vector3 point)
            {
                var a = ring[ring.Count - 1].Position;
                bool inside = false;
                foreach (var sample in ring)
                {
                    var b = sample.Position;
                    if ((a[y] > point[y]) != (b[y] > point[y]) &&
                        (Turn(a, b, point) > 0) == (b[y] > a[y])) inside = !inside;
                    a = b;
                }
                return inside;
            }

            private void CheckIntersections(List<Sample> first, List<Sample> second)
            {
                for (int i = 0; i < first.Count; i++)
                {
                    var a = first[i].Position;
                    var b = first[(i + 1) % first.Count].Position;
                    for (int j = first == second ? i + 2 : 0; j < second.Count; j++)
                    {
                        if (first == second && i == 0 && j == first.Count - 1) continue;
                        var c = second[j].Position;
                        var d = second[(j + 1) % second.Count].Position;
                        if (Math.Min(a[x], b[x]) > Math.Max(c[x], d[x]) ||
                            Math.Min(c[x], d[x]) > Math.Max(a[x], b[x]) ||
                            Math.Min(a[y], b[y]) > Math.Max(c[y], d[y]) ||
                            Math.Min(c[y], d[y]) > Math.Max(a[y], b[y])) continue;
                        if (Turn(a, b, c) * Turn(a, b, d) <= 0 && Turn(c, d, a) * Turn(c, d, b) <= 0)
                            throw new InvalidSection("Cut contours intersect or touch.");
                    }
                }
            }

            /// <summary>Prefer well-shaped ears. A diagonal cannot bypass a collinear vertex on the perimeter.</summary>
            private void Triangulate(List<Sample> ring, List<Face> low, List<Face> high)
            {
                double area = 0;
                for (int i = 2; i < ring.Count; i++)
                    area += sign * Turn(ring[0].Position, ring[i - 1].Position, ring[i].Position);
                if (area <= 0) throw new InvalidSection("A cap has reversed winding or no area.");
                SmallestArea = Math.Min(SmallestArea, area * 0.5);
                double epsilon = area * 1e-10;
                while (ring.Count >= 3)
                {
                    int best = -1;
                    double quality = 0;
                    for (int i = 0; i < ring.Count; i++)
                    {
                        int prev = (i + ring.Count - 1) % ring.Count;
                        int nextIndex = (i + 1) % ring.Count;
                        var a = ring[prev].Position;
                        var b = ring[i].Position;
                        var c = ring[nextIndex].Position;
                        double turn = sign * Turn(a, b, c);
                        if (turn <= epsilon) continue;
                        double score = turn / ((a - b).sqrMagnitude + (b - c).sqrMagnitude + (c - a).sqrMagnitude);
                        if (score <= quality) continue;
                        bool blocked = false;
                        for (int j = 0; j < ring.Count; j++)
                        {
                            if (j == i || j == prev || j == nextIndex) continue;
                            var p = ring[j].Position;
                            if (sign * Turn(a, b, p) >= -epsilon && sign * Turn(b, c, p) >= -epsilon &&
                                sign * Turn(c, a, p) >= -epsilon)
                            {
                                blocked = true;
                                break;
                            }
                        }
                        if (blocked) continue;
                        quality = score;
                        best = i;
                    }
                    if (best < 0) throw new InvalidSection("No non-degenerate ear in a cut contour.");
                    var first = ring[(best + ring.Count - 1) % ring.Count];
                    var middle = ring[best];
                    var last = ring[(best + 1) % ring.Count];
                    low.Add(new Face(-1, sign, new[] { first, middle, last }, planeNormal));
                    high.Add(new Face(-1, -sign, new[] { first, last, middle }, planeNormal));
                    ring.RemoveAt(best);
                }
            }
        }
    }
}
