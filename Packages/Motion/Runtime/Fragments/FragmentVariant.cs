// An impact swaps geometry for one performance. Motion, launch, lifetime and the default recipes stay on the effect.
using System;
using UnityEngine;

namespace Yu5h1Lib
{
    /// <summary>One pre-cut partition with a density center in undeformed source mesh coordinates.</summary>
    [Serializable]
    public sealed class FragmentVariant
    {
        public string Label;
        public Vector3 Center;
        [Inline] public FragmentData Main, Detail;
#if UNITY_EDITOR
        public GameObject MainPiecesRoot, DetailPiecesRoot;
#endif
    }

    public sealed partial class FragmentEffect
    {
        [SerializeField] private FragmentVariant[] _variants = Array.Empty<FragmentVariant>();
        private FragmentVariantQuery query;
        private FragmentPool[] variantPools;

        public FragmentVariant[] Variants
        {
            get => _variants ?? Array.Empty<FragmentVariant>();
            set
            {
                if (_variants == value) return;
                Release();
                _variants = value ?? Array.Empty<FragmentVariant>();
                LastVariantIndex = -1;
                LastImpactLocal = default;
            }
        }

        /// <summary>Index of the last successful impact, or -1 for ordinary playback.</summary>
        public int LastVariantIndex { get; private set; } = -1;
        public Vector3 LastImpactLocal { get; private set; }

#if UNITY_EDITOR
        /// <summary>Snap an authoring point to the same undeformed surface used for impact selection.</summary>
        public static Vector3 ProjectCutCenter(Mesh mesh, Vector3 center)
        {
            var hit = new FragmentHit(center, Vector3.up);
            if (!mesh || !mesh.isReadable || !hit.IsFinite ||
                !new FragmentVariantQuery(mesh).TryPick(Matrix4x4.identity, null, null, ref hit, out var local))
                throw new ArgumentException("Provide a readable mesh with at least one triangle and a finite center.");
            return local;
        }
#endif

        /// <summary>Returns the geometry actually reserved for a live group or its current prepared slot.</summary>
        public FragmentData GetPlaybackData(int group) => performance.GroupAt(group)?.Data ?? PoolAt(group)?.Data;

        /// <summary>
        ///   Pick the first front-facing surface under a world ray, then choose in bind space.
        ///   On success the hit receives the world point, center and normal. A miss leaves LastError null.
        /// </summary>
        public bool TryPlayNearest(Ray ray, ref FragmentHit hit, out FragmentPlayback playback, Action commit = null)
        {
            var picked = hit;
            if (!TryImpact(ray, -1, ref picked, out playback, commit)) return false;
            hit = picked;
            return true;
        }

        /// <summary>Project a world contact to the closest surface point, preserving the supplied launch.</summary>
        public bool TryPlayNearest(FragmentHit hit, out FragmentPlayback playback, Action commit = null) =>
            TryImpact(null, -1, ref hit, out playback, commit);

        /// <summary>Repeat a specific partition while sampling the current animated pose.</summary>
        public bool TryPlayVariant(int index, FragmentHit hit, out FragmentPlayback playback, Action commit = null)
        {
            playback = default;
            if ((uint)index >= Variants.Length) return Fail("Choose an existing impact variant.");
            return TryImpact(null, index, ref hit, out playback, commit);
        }

        private bool TryImpact(Ray? ray, int requested, ref FragmentHit hit, out FragmentPlayback playback, Action commit)
        {
            playback = default;
            if (busy || performance.Busy) return Fail("A fragment play is already in progress.");
            LastError = null;
            if (!Application.isPlaying || !isActiveAndEnabled || !_source || !_data)
                return Fail("Enable the fragment effect and assign a source and default geometry.");
            if (Variants.Length == 0) return Fail("Assign at least one baked impact variant.");
            if (!hit.IsFinite || ray.HasValue && (!float.IsFinite(ray.Value.origin.sqrMagnitude +
                ray.Value.direction.sqrMagnitude) || !(ray.Value.direction.sqrMagnitude > 0f)))
                return Fail("Provide a finite hit and a nonzero ray direction.");
            try
            {
                var raw = ResolveSource()?.Raw;
                var skin = raw as SkinnedMeshRenderer;
                var mesh = skin ? skin.sharedMesh : raw is MeshRenderer renderer &&
                    renderer.TryGetComponent<MeshFilter>(out var filter) ? filter.sharedMesh : null;
                if (!mesh || !mesh.isReadable || mesh != _data.SourceAsset)
                    return Fail("Impact selection needs the readable mesh used to bake the source.");
                var variants = Variants;
                foreach (var entry in variants)
                    if (entry == null || !entry.Main || !entry.Detail || entry.Main == entry.Detail ||
                        entry.Main.SourceAsset != mesh || entry.Detail.SourceAsset != mesh ||
                        !float.IsFinite(entry.Center.sqrMagnitude))
                        return Fail("Each impact variant needs a finite center and two groups baked for this mesh.");
                if (query == null || query.Source != mesh) query = new FragmentVariantQuery(mesh);
                if (skin)
                {
                    pose ??= new FragmentSkinPose(skin);
                    pose.Capture(skin);
                }
                if (!query.TryPick(raw.transform.localToWorldMatrix, skin ? pose.Vertices : null, ray,
                    ref hit, out var local))
                    return ray.HasValue ? false : Fail("No usable triangle for the impact.");
                int index = requested;
                if (index < 0)
                {
                    float best = float.PositiveInfinity;
                    for (int i = 0; i < variants.Length; ++i)
                    {
                        float distance = (variants[i].Center - local).sqrMagnitude;
                        if (!(distance < best)) continue;
                        best = distance;
                        index = i;
                    }
                }
                if (index < 0 || !hit.IsFinite) return Fail("Invalid impact position.");
                return Run(true, hit, commit, out playback, index, local, skin != null);
            }
            catch (Exception error)
            {
                return Fail(error.Message);
            }
        }

        /// <summary>
        ///   Impact caches are effect-local. Retiring the previous geometry releases its parked bodies
        ///   immediately without evicting another effect's groups or the ordinary scene cache.
        /// </summary>
        private FragmentPool VariantPool(int index, FragmentData data, FragmentMotion motion, FragmentParticleWorld world)
        {
            var stage = FragmentStage.ForScene(gameObject.scene);
            if (!stage) return null;
            variantPools ??= new FragmentPool[2];
            var pool = variantPools[index];
            if (pool != null && pool.Stage == stage && pool.Data == data && pool.Version == data.Version &&
                pool.Motion == motion && pool.World == world) return pool;
            pool?.Retire();
            return variantPools[index] = new FragmentPool(stage, data, motion, world, false, null);
        }

        private void RetireVariantPools()
        {
            if (variantPools == null) return;
            for (int i = 0; i < variantPools.Length; ++i)
            {
                variantPools[i]?.Retire();
                variantPools[i] = null;
            }
        }
    }
}
