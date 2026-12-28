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
        private readonly Matrix4x4 inverse, normalMatrix;
        private readonly Vector3[] positions, normals;
        private readonly Vector4[] tangents;

        public FragmentSkinPiece(MeshFilter filter, FragmentSkinMap map, int index)
        {
            samples = map.Samples(index);
            piece = filter.transform;
            var axes = Matrix4x4.TRS(Vector3.zero, piece.localRotation, piece.localScale);
            inverse = axes.inverse;
            normalMatrix = axes.transpose;
            positions = new Vector3[samples.Length];
            normals = new Vector3[samples.Length];
            if (filter.sharedMesh.HasVertexAttribute(VertexAttribute.Tangent))
                tangents = new Vector4[samples.Length];
            mesh = Object.Instantiate(filter.sharedMesh);
            mesh.hideFlags = HideFlags.HideAndDontSave;
            mesh.MarkDynamic();
            filter.sharedMesh = mesh;
        }

        /// <summary>Centers the pivot on the posed geometry before launch. The group supplies the source world pose.</summary>
        public void Apply(FragmentSkinPose pose)
        {
            var center = Vector3.zero;
            for (int i = 0; i < samples.Length; ++i)
            {
                positions[i] = samples[i].Read(pose.Positions);
                center += positions[i];
            }
            center /= samples.Length;
            if (!float.IsFinite(center.sqrMagnitude))
                throw new InvalidOperationException($"Invalid skinned position for fragment '{piece.name}'.");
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
        }

        public void Dispose() => FragmentSkinPose.Release(mesh);
    }
}
