// One CPU skinning sample serves all groups staged by a single effect before the source is disabled.
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Scripting;
using Yu5h1Lib.Common;
using Stopwatch = System.Diagnostics.Stopwatch;
using Object = UnityEngine.Object;

namespace Yu5h1Lib
{
    /// <summary>Identifies the bind mesh independently of the current bone or blend shape animation.</summary>
    [AdapterRegistration(typeof(SkinnedMeshRenderer), typeof(IFragmentOps))]
    public sealed class SkinnedMeshFragmentAdapter : OpsBase<SkinnedMeshRenderer>, IFragmentSource
    {
        [Preserve] public SkinnedMeshFragmentAdapter(SkinnedMeshRenderer renderer) : base(renderer) { }

        public Object Asset => c ? c.sharedMesh : null;

        public bool Validate(out string error)
        {
            error = "The SkinnedMeshRenderer needs a shared mesh with bone weights or blend shapes.";
            if (Asset is not Mesh mesh || !mesh || mesh.vertexCount == 0 ||
                !mesh.HasVertexAttribute(VertexAttribute.BlendWeight) && mesh.blendShapeCount == 0)
                return false;
            error = null;
            return true;
        }
    }

    /// <summary>Owns reusable, source-local sample buffers. Does not retain the renderer after capture.</summary>
    public sealed class FragmentSkinPose : IDisposable
    {
        private readonly Mesh snapshot;
        internal readonly List<Vector3> Positions, Normals;
        internal readonly List<Vector4> Tangents;

        public int CaptureCount { get; private set; }
        /// <summary>Borrowed source-local positions of the current sample, valid until the next capture.</summary>
        public IReadOnlyList<Vector3> Vertices => Positions;
        public double LastBakeMilliseconds { get; private set; }

        public FragmentSkinPose(SkinnedMeshRenderer source)
        {
            int capacity = source.sharedMesh.vertexCount;
            Positions = new List<Vector3>(capacity);
            Normals = new List<Vector3>(capacity);
            Tangents = new List<Vector4>(capacity);
            snapshot = new Mesh { name = "Fragment skin pose", hideFlags = HideFlags.HideAndDontSave };
            snapshot.MarkDynamic();
        }

        /// <summary>Measures only BakeMesh, excluding transfer to the reusable CPU lists and piece updates.</summary>
        public void Capture(SkinnedMeshRenderer source)
        {
            if (!snapshot) throw new ObjectDisposedException(nameof(FragmentSkinPose));
            snapshot.Clear();
            long start = Stopwatch.GetTimestamp();
            source.BakeMesh(snapshot, false);
            LastBakeMilliseconds = (Stopwatch.GetTimestamp() - start) * 1000d / Stopwatch.Frequency;
            if (snapshot.vertexCount == 0 || snapshot.vertexCount != source.sharedMesh.vertexCount)
                throw new InvalidOperationException("Could not sample the current skinned mesh.");
            snapshot.GetVertices(Positions);
            snapshot.GetNormals(Normals);
            snapshot.GetTangents(Tangents);
            ++CaptureCount;
        }

        public void Dispose() => Release(snapshot);

        internal static void Release(Mesh mesh)
        {
            if (!mesh) return;
            if (Application.isPlaying) Object.Destroy(mesh);
            else Object.DestroyImmediate(mesh);
        }
    }
}
