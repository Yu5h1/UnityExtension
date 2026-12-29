// A borrowed mesh retains authored topology, material slots and UVs across pose changes.
using System;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace Yu5h1Lib
{
    /// <summary>Updates one pool member or preview copy. Shared assets are never modified.</summary>
    public sealed class FragmentSkinPiece : IDisposable
    {
        private readonly FragmentSkinMap.Sample[] samples;
        private readonly Mesh mesh;
        private readonly Transform piece;
        private readonly FragmentSkinMap.Frame? frame;
        private readonly BoxCollider proxy;
        private readonly Vector3 proxySize;
        private readonly Matrix4x4 bindInverse, bindNormal;
        private readonly Vector3[] positions, normals;
        private readonly Vector4[] tangents;

        public FragmentSkinPiece(MeshFilter filter, FragmentSkinMap map, int index)
        {
            samples = map.Samples(index);
            piece = filter.transform;
            var axes = Matrix4x4.TRS(Vector3.zero, piece.localRotation, piece.localScale);
            bindInverse = axes.inverse;
            bindNormal = axes.transpose;
            frame = map.PhysicalFrame(index);
            if (frame.HasValue && piece.TryGetComponent<BoxCollider>(out var box))
            {
                proxy = box;
                proxySize = box.size;
            }
            positions = new Vector3[samples.Length];
            normals = new Vector3[samples.Length];
            if (filter.sharedMesh.HasVertexAttribute(VertexAttribute.Tangent))
                tangents = new Vector4[samples.Length];
            mesh = Object.Instantiate(filter.sharedMesh);
            mesh.hideFlags = HideFlags.HideAndDontSave;
            mesh.MarkDynamic();
            filter.sharedMesh = mesh;
        }

        /// <summary>Samples a visual preview, independent of any live physics objects.</summary>
        public void Apply(FragmentSkinPose pose)
        {
            if (!TryApply(pose, FragmentMotion.Procedural, out string error))
                throw new InvalidOperationException(error);
        }

        /// <summary>
        ///   Stages the mesh and collision frame while the group is inactive. A pose that cannot
        ///   drive the requested proxy fails before the caller hides the original renderer.
        /// </summary>
        public bool TryApply(FragmentSkinPose pose, FragmentMotion motion, out string error)
        {
            if (!FragmentSkinMap.SupportsMotion(motion, frame.HasValue))
            {
                error = FragmentSkinMap.MotionError;
                return false;
            }
            error = null;
            var center = Vector3.zero;
            for (int i = 0; i < samples.Length; ++i)
            {
                positions[i] = samples[i].Read(pose.Positions);
                center += positions[i];
            }
            center /= samples.Length;
            if (!float.IsFinite(center.sqrMagnitude))
            {
                error = $"Invalid skinned position for fragment '{piece.name}'.";
                return false;
            }
            Matrix4x4 inverse = bindInverse, normalMatrix = bindNormal;
            if (frame.HasValue)
            {
                var reference = frame.Value;
                if (!reference.TryRotation(positions, out var basis))
                {
                    error = $"Skin piece '{piece.name}' collapsed in the sampled pose. Check the skin weights.";
                    return false;
                }
                var rotation = basis * reference.Inverse;
                inverse = normalMatrix = Matrix4x4.Rotate(Quaternion.Inverse(rotation));
                var bounds = new Bounds(inverse.MultiplyVector(positions[0] - center), Vector3.zero);
                for (int i = 1; i < positions.Length; i++)
                    bounds.Encapsulate(inverse.MultiplyVector(positions[i] - center));
                if (!TryFitProxy(motion, reference.Size, bounds.size, out error)) return false;
                center += rotation * bounds.center;
                piece.localRotation = rotation;
            }
            piece.localPosition = center;
            bool hasNormals = pose.Normals.Count > 0;
            bool hasTangents = tangents != null && pose.Tangents.Count > 0;
            for (int i = 0; i < samples.Length; ++i)
            {
                positions[i] = inverse.MultiplyVector(positions[i] - center);
                ref readonly var sample = ref samples[i];
                if (hasNormals)
                    normals[i] = normalMatrix.MultiplyVector(sample.Read(pose.Normals)).normalized;
                if (!hasTangents) continue;
                var weights = sample.Weights;
                var value = pose.Tangents[sample.A] * weights.x + pose.Tangents[sample.B] * weights.y +
                    pose.Tangents[sample.C] * weights.z;
                tangents[i] = inverse.MultiplyVector(value).normalized;
                tangents[i].w = Mathf.Sign(value.w);
            }
            mesh.SetVertices(positions);
            if (hasNormals) mesh.SetNormals(normals);
            else mesh.RecalculateNormals();
            if (hasTangents) mesh.SetTangents(tangents);
            else if (tangents != null && mesh.HasVertexAttribute(VertexAttribute.TexCoord0))
                mesh.RecalculateTangents();
            mesh.RecalculateBounds();
            return true;
        }

        /// <summary>
        ///   Keep authored margins as a fraction of the original extents. Four-point layouts
        ///   stay allocated between plays, so reject changes over 5% per axis plus sampling noise.
        /// </summary>
        private bool TryFitProxy(FragmentMotion motion, Vector3 rest, Vector3 posed, out string error)
        {
            error = null;
            if (motion == FragmentMotion.Procedural) return true;
            if (!proxy || !float.IsFinite(posed.sqrMagnitude))
            {
                error = $"Missing or invalid skin proxy for fragment '{piece.name}'.";
                return false;
            }
            float tolerance = Mathf.Max(1e-6f, rest.magnitude * 1e-4f);
            Vector3 size = proxySize;
            for (int i = 0; i < 3; ++i)
            {
                if (motion == FragmentMotion.PhysicsParticles)
                {
                    if (Mathf.Abs(posed[i] - rest[i]) > rest[i] * 0.05f + tolerance)
                    {
                        error = $"Skin piece '{piece.name}' changed size beyond its four-point proxy. Split it into rigid parts or use Rigidbody.";
                        return false;
                    }
                }
                else
                {
                    size[i] = rest[i] > tolerance ? proxySize[i] * posed[i] / rest[i] :
                        Mathf.Max(proxySize[i], posed[i]);
                    if (!float.IsFinite(size[i]) || size[i] <= 0f)
                    {
                        error = $"Skin piece '{piece.name}' has a collapsed collision axis.";
                        return false;
                    }
                }
            }
            proxy.center = Vector3.zero;
            proxy.size = size;
            return true;
        }

        public void Dispose() => FragmentSkinPose.Release(mesh);
    }
}
