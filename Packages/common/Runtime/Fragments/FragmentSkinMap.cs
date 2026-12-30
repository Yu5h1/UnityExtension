// Bind-space correspondence is baked once. Neither a renderer nor its animated pose belongs to the asset.
using System;
using System.Collections.Generic;
using UnityEngine;

namespace Yu5h1Lib
{
    /// <summary>Maps pre-cut vertices to triangles or interior tetrahedra on the undeformed source.</summary>
    [Serializable]
    public sealed partial class FragmentSkinMap
    {
        internal const string MotionError =
            "Use bare meshes for Procedural skin fragments, or give every piece unit scale, a dynamic Rigidbody and a single centered solid BoxCollider for 3D physics.";

        [Serializable]
        internal struct Sample
        {
            public int A, B, C;
            public Vector3 Weights;

            internal Vector3 Read(List<Vector3> values) =>
                values[A] * Weights.x + values[B] * Weights.y + values[C] * Weights.z;
        }

        [Serializable]
        private struct Piece
        {
            public Sample[] Vertices;
            public int ExteriorCount;
            public bool FitParticleProxy;
            public Interior[] Interiors;
            public bool CutOnly;

            internal bool Mapped => ExteriorCount > 0 || CutOnly;
        }

        /// <summary>
        ///   Three separated bind vertices define a repeatable local frame. Its inverse converts a
        ///   sampled frame into the piece rotation, including any rotation authored on its transform.
        /// </summary>
        [Serializable]
        internal struct Frame
        {
            public int A, B, C;
            public Quaternion Inverse;
            public Vector3 Size;

            internal static Frame Create(Mesh mesh, string name)
            {
                var points = mesh.vertices;
                var bounds = new Bounds(points[0], Vector3.zero);
                int a = 0, b = 0, c = 0;
                for (int i = 0; i < points.Length; i++)
                {
                    bounds.Encapsulate(points[i]);
                    if ((points[i] - points[0]).sqrMagnitude > (points[a] - points[0]).sqrMagnitude) a = i;
                }
                for (int i = 0; i < points.Length; i++)
                    if ((points[i] - points[a]).sqrMagnitude > (points[b] - points[a]).sqrMagnitude) b = i;
                var axis = points[b] - points[a];
                float largest = 0f;
                for (int i = 0; i < points.Length; i++)
                {
                    float area = Vector3.Cross(axis, points[i] - points[a]).sqrMagnitude;
                    if (area <= largest) continue;
                    largest = area;
                    c = i;
                }
                var frame = new Frame { A = a, B = b, C = c, Size = bounds.size };
                if (!frame.TryRotation(points, out var basis))
                    throw new ArgumentException($"Skin piece '{name}' needs three finite, non-collinear vertices for physics.");
                frame.Inverse = Quaternion.Inverse(basis);
                return frame;
            }

            internal bool TryRotation(Vector3[] points, out Quaternion rotation)
            {
                rotation = Quaternion.identity;
                Vector3 axis = points[B] - points[A];
                Vector3 normal = Vector3.Cross(axis, points[C] - points[A]);
                float length = axis.sqrMagnitude, area = normal.sqrMagnitude;
                if (!float.IsFinite(length + area) || !(length > 1e-14f && area > length * length * 1e-10f))
                    return false;
                rotation = Quaternion.LookRotation(axis / Mathf.Sqrt(length), normal / Mathf.Sqrt(area));
                return true;
            }
        }

        [SerializeField] private int _vertexCount;
        [SerializeField] private Piece[] _pieces;
        [SerializeField] private Frame[] _frames;
        [NonSerialized] private List<Collider> shapes;
        [NonSerialized] private List<Material> slots;

        internal int SourceCount => _vertexCount;
        internal Sample[] Samples(int index) => _pieces[index].Vertices;
        internal Interior[] Interiors(int index) => _pieces[index].Interiors;
        internal bool IsMapped(int index) => _pieces[index].Mapped;
        internal int ExteriorCount(int index) => _pieces[index].ExteriorCount;
        internal bool FitsParticleProxy(int index) => _pieces[index].FitParticleProxy;
        internal Frame? PhysicalFrame(int index) => _frames is { Length: > 0 } ? _frames[index] : null;
        internal static bool SupportsMotion(FragmentMotion motion, bool physical) =>
            motion == FragmentMotion.Procedural ||
            physical && (motion == FragmentMotion.Physics3D || motion == FragmentMotion.PhysicsParticles);

        /// <summary>Builds an in-memory recipe or an editor bake. No scene or transient mesh references are kept.</summary>
        public static FragmentSkinMap Create(Mesh source, GameObject template)
        {
            if (!source || !source.isReadable || !template || template.transform.childCount == 0)
                throw new ArgumentException("Provide a readable skin mesh and a non-empty pre-cut group.");
            for (int sub = 0; sub < source.subMeshCount; ++sub)
                if (source.GetTopology(sub) != MeshTopology.Triangles)
                    throw new ArgumentException($"Skin mesh '{source.name}' must consist of triangles.");
            var surface = new Surface(source);
            var map = new FragmentSkinMap
            {
                _vertexCount = source.vertexCount,
                _pieces = new Piece[template.transform.childCount]
            };
            bool physical = template.transform.GetChild(0).TryGetComponent<Rigidbody>(out _);
            if (physical) map._frames = new Frame[map._pieces.Length];
            for (int i = 0; i < map._pieces.Length; ++i)
            {
                var piece = template.transform.GetChild(i);
                var mesh = map.PieceMesh(piece, physical);
                if (!mesh)
                    throw new ArgumentException($"Skin piece '{piece.name}' needs a readable, non-empty MeshFilter and MeshRenderer. " + MotionError);
                var triangles = new List<int>();
                var weights = new List<Vector3>();
                if (TryReadSourceMap(mesh, triangles, weights, out int exterior, out bool fit))
                {
                    if (!map.HasMaterials(piece, mesh, source))
                        throw new ArgumentException($"Skin piece '{piece.name}' needs all source material slots and a final cut slot.");
                    map._pieces[i] = new Piece
                    {
                        Vertices = surface.Bind(source, piece, mesh, triangles, weights, exterior, out var interiors),
                        Interiors = interiors,
                        CutOnly = exterior == 0,
                        ExteriorCount = exterior,
                        FitParticleProxy = fit
                    };
                }
                else map._pieces[i].Vertices = surface.Project(piece, mesh);
                if (physical) map._frames[i] = Frame.Create(mesh, piece.name);
            }
            return map;
        }

        internal bool Validate(Mesh source, GameObject template, FragmentMotion motion, out string error)
        {
            error = MotionError;
            bool physical = _frames is { Length: > 0 };
            if (!SupportsMotion(motion, physical)) return false;
            error = "The skinned mesh or pre-cut pieces no longer match their vertex map. Rebuild the fragment data.";
            if (!source || source.vertexCount != _vertexCount || _pieces?.Length != template.transform.childCount ||
                physical && _frames.Length != _pieces.Length)
                return false;
            for (int i = 0; i < _pieces.Length; ++i)
            {
                var child = template.transform.GetChild(i);
                var mesh = PieceMesh(child, physical);
                if (!mesh || _pieces[i].Vertices?.Length != mesh.vertexCount) return false;
                if (_pieces[i].Mapped && !HasMaterials(child, mesh, source)) return false;
            }
            error = null;
            return true;
        }

        private Mesh PieceMesh(Transform piece, bool physical)
        {
            if (!piece.TryGetComponent<MeshFilter>(out var filter) || !piece.TryGetComponent<MeshRenderer>(out _) ||
                piece.TryGetComponent<Rigidbody2D>(out _) || piece.TryGetComponent<Collider2D>(out _))
                return null;
            if (piece.TryGetComponent<Rigidbody>(out var body) != physical) return null;
            if (physical)
            {
                shapes ??= new List<Collider>(1);
                piece.GetComponents(shapes);
                var shape = shapes.Count == 1 ? shapes[0] : null;
                shapes.Clear();
                if (piece.localScale != Vector3.one || body.isKinematic ||
                    shape is not BoxCollider box || !box.enabled || box.isTrigger || box.center != Vector3.zero ||
                    !(box.size.x > 0f && box.size.y > 0f && box.size.z > 0f) || !float.IsFinite(box.size.sqrMagnitude))
                    return null;
            }
            else if (piece.TryGetComponent<Collider>(out _)) return null;
            var mesh = filter.sharedMesh;
            return mesh && mesh.isReadable && mesh.vertexCount > 0 ? mesh : null;
        }

        /// <summary>Searches only points in each triangle's axis interval. UV and normal resolve split vertices.</summary>
        private sealed partial class Surface
        {
            private readonly Vector3[] vertices, normals;
            private readonly Vector2[] uv;
            private readonly int[] triangles;
            private readonly float tolerance;
            private readonly int axis;

            internal Surface(Mesh source)
            {
                vertices = source.vertices;
                triangles = source.triangles;
                normals = source.normals;
                uv = source.uv;
                var size = source.bounds.size;
                axis = size.x >= size.y ? 0 : 1;
                if (size.z > size[axis]) axis = 2;
                tolerance = Mathf.Max(1e-6f, size[axis] * 1e-5f);
            }

            internal Sample[] Project(Transform piece, Mesh mesh)
            {
                var points = mesh.vertices;
                var pieceUV = mesh.uv;
                var pieceNormals = mesh.normals;
                var matrix = Matrix4x4.TRS(piece.localPosition, piece.localRotation, piece.localScale);
                if (!float.IsFinite(matrix.determinant) || matrix.determinant <= 0f)
                    throw new ArgumentException($"Bake invalid or reflected transforms into skin piece '{piece.name}'.");
                var normalMatrix = matrix.inverse.transpose;
                var sorted = new int[points.Length];
                var scores = new float[points.Length];
                var samples = new Sample[points.Length];
                for (int i = 0; i < points.Length; ++i)
                {
                    sorted[i] = i;
                    scores[i] = float.PositiveInfinity;
                    points[i] = matrix.MultiplyPoint3x4(points[i]);
                    if (pieceNormals.Length > 0)
                        pieceNormals[i] = normalMatrix.MultiplyVector(pieceNormals[i]).normalized;
                }
                Array.Sort(sorted, (i, j) => points[i][axis].CompareTo(points[j][axis]));
                for (int t = 0; t < triangles.Length; t += 3)
                {
                    int a = triangles[t], b = triangles[t + 1], c = triangles[t + 2];
                    Vector3 x = vertices[a], y = vertices[b], z = vertices[c];
                    var normal = Vector3.Cross(y - x, z - x);
                    float area = normal.sqrMagnitude;
                    if (!(area > 0f)) continue;
                    float min = Mathf.Min(x[axis], Mathf.Min(y[axis], z[axis])) - tolerance;
                    float max = Mathf.Max(x[axis], Mathf.Max(y[axis], z[axis])) + tolerance;
                    int low = 0, high = sorted.Length;
                    while (low < high)
                    {
                        int mid = (low + high) / 2;
                        if (points[sorted[mid]][axis] < min) low = mid + 1;
                        else high = mid;
                    }
                    for (int k = low; k < sorted.Length; ++k)
                    {
                        int i = sorted[k];
                        var p = points[i];
                        if (p[axis] > max) break;
                        float u = Vector3.Dot(Vector3.Cross(y - p, z - p), normal) / area;
                        float v = Vector3.Dot(Vector3.Cross(z - p, x - p), normal) / area;
                        float w = 1f - u - v;
                        if (u < -1e-5f || v < -1e-5f || w < -1e-5f) continue;
                        float score = (p - (u * x + v * y + w * z)).sqrMagnitude / (tolerance * tolerance);
                        if (score > 1f) continue;
                        if (uv.Length > 0 && pieceUV.Length > 0)
                            score += (pieceUV[i] - (u * uv[a] + v * uv[b] + w * uv[c])).sqrMagnitude;
                        if (normals.Length > 0 && pieceNormals.Length > 0)
                            score += (pieceNormals[i] - (u * normals[a] + v * normals[b] + w * normals[c]).normalized).sqrMagnitude;
                        if (!(score < scores[i])) continue;
                        scores[i] = score;
                        samples[i] = new Sample { A = a, B = b, C = c, Weights = new Vector3(u, v, w) };
                    }
                }
                for (int i = 0; i < scores.Length; ++i)
                    if (!float.IsFinite(scores[i]))
                        throw new ArgumentException($"Skin piece '{piece.name}' vertex {i} is outside the source surface. " +
                            "Align the pre-cut group with the undeformed mesh and keep cut points on its triangles.");
                return samples;
            }
        }
    }
}
