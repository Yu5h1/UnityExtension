// Build each exterior patch and each shared cap once, retaining the topology of every intersection.
using System;
using System.Collections.Generic;
using VertexKey = System.ValueTuple<int, int, int, int>;

namespace Yu5h1Lib.EditorExtension
{
    internal static partial class FragmentGeometry
    {
        private sealed partial class Voronoi
        {
            private readonly Dictionary<VertexKey, Sample> samples = new();

            private List<Solid> Partition()
            {
                samples.Clear();
                var cells = new List<Face>[sites.Length];
                for (int i = 0; i < cells.Length; i++)
                {
                    cells[i] = new List<Face>();
                    ClipExterior(i, cells[i]);
                }
                for (int i = 0; i < cells.Length; i++)
                    for (int j = i + 1; j < cells.Length; j++)
                        Cap(i, j, cells[i], cells[j]);

                var result = new List<Solid>();
                double volume = 0;
                foreach (var cell in cells)
                {
                    if (cell.Count == 0) throw new InvalidSection("A Voronoi cell is empty.");
                    foreach (var part in ClosedParts(cell, -1))
                    {
                        if (Math.Sign(part.SignedVolume) != orientation)
                            throw new InvalidSection("A cut reversed a fragment's orientation.");
                        volume += part.SignedVolume;
                        result.Add(part);
                    }
                }
                if (Math.Abs(volume - shell.SignedVolume) > Math.Abs(shell.SignedVolume) * 5e-5)
                    throw new InvalidSection("The Voronoi cells failed to conserve closed volume.");
                return result;
            }

            // Each new vertex has exactly four defining labels. In increasing order these are
            // two negative welded edge endpoints + two sites, one negative triangle + three sites,
            // or four sites. No coordinate quantization can accidentally weld two nearby sheets.
            private static VertexKey Key(int a, int b, int c, int d)
            {
                if (a > b) (a, b) = (b, a);
                if (c > d) (c, d) = (d, c);
                if (a > c) (a, c) = (c, a);
                if (b > d) (b, d) = (d, b);
                if (b > c) (b, c) = (c, b);
                return (a, b, c, d);
            }

            private VertexKey Edge(Sample[] ring, int end, int i, int j) =>
                Key(sourceIds[ring[(end + 2) % 3].Position], sourceIds[ring[end].Position], i, j);

            private readonly struct Corner
            {
                internal readonly Point P, Weights;
                // The incoming edge is either an original triangle edge (~endCorner) or a site bisector.
                internal readonly int Incoming;

                internal Corner(Point p, Point weights, int incoming)
                {
                    P = p;
                    Weights = weights;
                    Incoming = incoming;
                }
            }

            private void ClipExterior(int site, List<Face> output)
            {
                var polygon = new List<Corner>(8);
                var clipped = new List<Corner>(8);
                foreach (var face in shell.Faces)
                {
                    var ring = face.Ring;
                    polygon.Clear();
                    for (int i = 0; i < 3; i++)
                        polygon.Add(new Corner(new Point(ring[i].Position), new Point(ring[i].Weights), ~i));
                    for (int j = 0; j < sites.Length && polygon.Count > 0; j++)
                    {
                        if (site == j) continue;
                        var plane = new Bisector(sites[site], sites[j]);
                        clipped.Clear();
                        var a = polygon[polygon.Count - 1];
                        double da = plane.Distance(a.P);
                        foreach (var b in polygon)
                        {
                            double db = plane.Distance(b.P);
                            if ((da < 0) != (db < 0))
                            {
                                double t = da / (da - db);
                                clipped.Add(new Corner(a.P + (b.P - a.P) * t, a.Weights + (b.Weights - a.Weights) * t,
                                    da < 0 ? b.Incoming : j));
                            }
                            if (db < 0) clipped.Add(b);
                            a = b;
                            da = db;
                        }
                        (polygon, clipped) = (clipped, polygon);
                    }
                    if (polygon.Count == 0) continue;
                    if (polygon.Count < 3) throw new InvalidSection("An exterior polygon collapsed.");
                    var vertices = new Sample[polygon.Count];
                    int triangle = ring[0].Triangle;
                    for (int i = 0; i < polygon.Count; i++)
                    {
                        var v = polygon[i];
                        int a = v.Incoming, b = polygon[(i + 1) % polygon.Count].Incoming;
                        if (a < 0 && b < 0)
                        {
                            vertices[i] = ring[~a];
                            continue;
                        }
                        var key = a < 0 || b < 0 ? Edge(ring, ~Math.Min(a, b), site, Math.Max(a, b)) :
                            Key(~triangle, site, a, b);
                        if (!samples.TryGetValue(key, out var shared))
                        {
                            shared = new Sample(v.P.Vector, v.Weights.Vector, triangle);
                            samples.Add(key, shared);
                        }
                        // A hard seam shares the exact position, but retains each face's own interpolants.
                        vertices[i] = shared.Triangle == triangle ? shared :
                            new Sample(shared.Position, v.Weights.Vector, triangle);
                    }
                    output.Add(new Face(face.Slot, 0, vertices));
                }
            }

            private readonly struct Node
            {
                internal readonly Point P;
                internal readonly VertexKey Id;
                internal Node(Point p, VertexKey id) { P = p; Id = id; }
            }

            private readonly struct Segment
            {
                internal readonly Node From, To;
                internal readonly int Owner;
                internal Segment(Node from, Node to, int owner) { From = from; To = to; Owner = owner; }
            }

            // Intersect the original shell with the pair's bisector, then trim the directed section
            // by every other site. This also constructs cells with no exterior triangles at all.
            private void Cap(int i, int j, List<Face> low, List<Face> high)
            {
                var plane = new Bisector(sites[i], sites[j]);
                var edges = new List<Segment>();
                foreach (var face in shell.Faces)
                {
                    var ring = face.Ring;
                    var a = new Point(ring[2].Position);
                    double da = plane.Distance(a);
                    Node enter = default, exit = default;
                    bool crosses = false;
                    for (int k = 0; k < 3; k++)
                    {
                        var b = new Point(ring[k].Position);
                        double db = plane.Distance(b);
                        if ((da < 0) != (db < 0))
                        {
                            var hit = new Node(a + (b - a) * (da / (da - db)), Edge(ring, k, i, j));
                            if (db < 0) enter = hit;
                            else exit = hit;
                            crosses = true;
                        }
                        a = b;
                        da = db;
                    }
                    if (crosses) edges.Add(new Segment(enter, exit, ~ring[0].Triangle));
                }

                var clipped = new List<Segment>(edges.Count);
                var hits = new List<(double Order, Node Hit, bool Exit)>();
                for (int k = 0; k < sites.Length && edges.Count != 0; k++)
                {
                    if (k == i || k == j) continue;
                    var trim = new Bisector(sites[i], sites[k]);
                    var axis = Point.Cross(plane.Normal, trim.Normal);
                    hits.Clear();
                    clipped.Clear();
                    foreach (var edge in edges)
                    {
                        var a = edge.From;
                        var b = edge.To;
                        double da = trim.Distance(a.P);
                        double db = trim.Distance(b.P);
                        if ((da < 0) == (db < 0))
                        {
                            if (da < 0) clipped.Add(edge);
                            continue;
                        }
                        var hit = new Node(a.P + (b.P - a.P) * (da / (da - db)), Key(i, j, k, edge.Owner));
                        hits.Add((Point.Dot(hit.P - sites[i], axis), hit, da < 0));
                        clipped.Add(da < 0 ? new Segment(a, hit, edge.Owner) : new Segment(hit, b, edge.Owner));
                    }
                    // Pair crossings along the trim line. Each filled interval is independent, even
                    // when a concave section splits into several loops in the same clipping step.
                    if (hits.Count % 2 != 0) throw new InvalidSection("Unpaired section boundary.");
                    hits.Sort((a, b) => a.Order.CompareTo(b.Order));
                    for (int n = 0; n < hits.Count; n += 2)
                    {
                        var a = hits[n];
                        var b = hits[n + 1];
                        if (a.Exit == b.Exit) throw new InvalidSection("Overlapping or inconsistent contours.");
                        clipped.Add(a.Exit ? new Segment(a.Hit, b.Hit, k) : new Segment(b.Hit, a.Hit, k));
                    }
                    (edges, clipped) = (clipped, edges);
                }
                if (edges.Count == 0) return;
                var normal = plane.Normal * (1 / Math.Sqrt(plane.Normal.SquaredLength));
                var section = new Section(normal.Vector, orientation);
                foreach (var edge in edges) section.Add(Resolve(edge.From), Resolve(edge.To));
                section.Close(low, high);
            }

            private Sample Resolve(Node node)
            {
                if (samples.TryGetValue(node.Id, out var sample)) return sample;
                if (node.Id.Item1 < 0) throw new InvalidSection("A section does not meet the exterior.");
                var p = node.P.Vector;
                sample = new Sample(p, p, ~shell.Faces[0].Ring[0].Triangle);
                samples.Add(node.Id, sample);
                return sample;
            }
        }
    }
}
