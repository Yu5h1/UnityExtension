// One source, an original primary recipe and optional additional recipes. The stage owns active groups.
using System;
using UnityEngine;
using UnityEngine.Events;

namespace Yu5h1Lib
{
    /// <summary>Editor geometry recipe. The demos also use this value to select prebuilt groups.</summary>
    public enum FragmentCutMethod { Parallel = 0, Voronoi = 1 }

    /// <summary>Prepares a source binding and reserves every required group before committing a hit.</summary>
    [DisallowMultipleComponent]
    public sealed partial class FragmentEffect : MonoBehaviour
    {
        [SerializeField, TypeRestriction(typeof(Component), filter = typeof(FragmentSourceResolver))]
        private UnityEngine.Object _source;
        [SerializeField] private string _elementName;
        [SerializeField] private bool _unscaledUI = true;
#if UNITY_EDITOR
        public static Func<FragmentEffect, string> CheckRecipe { get; set; }
        [SerializeField] private GameObject _piecesRoot;
        [SerializeField] private FragmentCutMethod _cutMethod;
        [SerializeField, Min(2)] private int _cutPieces = 24;
        [SerializeField] private int _cutSeed = 1;
        [SerializeField] private Material _cutInterior;
        public GameObject PiecesRoot { get => _piecesRoot; set => _piecesRoot = value; }

        /// <summary>Remember how to reproduce a bake, independently of playback and its random seed.</summary>
        public void SetCutRecipe(FragmentCutMethod method, int targetPieces, int seed, Material interior)
        {
            _cutMethod = method;
            _cutPieces = targetPieces;
            _cutSeed = seed;
            _cutInterior = interior;
        }
#endif
        [SerializeField, Inline] private FragmentData _data;
        [SerializeField] private FragmentMotion _motion;
        [SerializeField] private FragmentParticleWorld _particleWorld;
        [SerializeField, Min(0f)] private float _speed = 3f;
        [SerializeField, Min(0f)] private float _spin = 180f;
        [SerializeField] private Vector3 _direction = Vector3.up * 0.5f;
        [SerializeField] private int _seed = 1;
        [SerializeField, Min(0f)] private float _duration = 2f;
        [SerializeField, Min(0f)] private float _fade = 0.5f;
        [SerializeField] private AnimationCurve _fadeCurve = AnimationCurve.Linear(0f, 0f, 1f, 1f);
        [SerializeField] private bool _hold;
        [SerializeField, Min(0)] private int _prewarm = 1;
        [SerializeField, Min(0)] private int _retained = 3;
        [SerializeField, Min(1)] private int _capacity = 3;
        [SerializeField, Min(0)] private int _bodyBudget = 128;
        [SerializeField] private FragmentGroupSettings[] _additionalGroups = Array.Empty<FragmentGroupSettings>();
        [SerializeField] private UnityEvent _onPrepared = new();
        [SerializeField] private UnityEvent<int> _onPlay = new();
        [SerializeField] private UnityEvent<int> _onComplete = new();
        [SerializeField] private UnityEvent<int, FragmentEnd> _onRecycled = new();

        private IFragmentOps binding;
        private FragmentSkinPose pose;
        private UnityEngine.Object boundSource;
        private readonly FragmentPerformance performance = new();
        private FragmentSlot[] slots = Array.Empty<FragmentSlot>();
        private bool busy;
        private bool started;

        public Component Source { get => _source as Component; set { if (_source != value) Release(); _source = value; } }
        public string ElementName { get => _elementName; set { if (_elementName != value) Release(); _elementName = value; } }
        public bool UnscaledUI { get => _unscaledUI; set => _unscaledUI = value; }
        public int SkinCaptureCount => pose?.CaptureCount ?? 0;
        public double LastSkinBakeMilliseconds => pose?.LastBakeMilliseconds ?? 0d;
        public FragmentData Data { get => _data; set { if (_data != value) Release(); _data = value; } }
        public FragmentMotion Motion { get => _motion; set { if (_motion != value) Release(); _motion = value; } }
        public FragmentParticleWorld ParticleWorld
        {
            get => _particleWorld;
            set { if (_particleWorld != value) Release(); _particleWorld = value; }
        }
        /// <summary>Extra slots follow the serialized primary group. Changes apply on the next prepare or play.</summary>
        public FragmentGroupSettings[] AdditionalGroups
        {
            get => _additionalGroups ?? Array.Empty<FragmentGroupSettings>();
            set { Release(); _additionalGroups = value ?? Array.Empty<FragmentGroupSettings>(); }
        }
        public float Speed { get => _speed; set => _speed = value; }
        public float Spin { get => _spin; set => _spin = value; }
        public Vector3 Direction { get => _direction; set => _direction = value; }
        public int Seed { get => _seed; set => _seed = value; }
        public float Duration { get => _duration; set => _duration = value; }
        public float Fade { get => _fade; set => _fade = value; }
        public AnimationCurve FadeCurve { get => _fadeCurve; set => _fadeCurve = value; }
        public bool Hold { get => _hold; set => _hold = value; }
        public string LastError { get; private set; }
        public FragmentPlayback Current { get; private set; }
        public int LastSkippedGroupCount { get; private set; }
        public int ActiveCount => GetActiveCount(0);
        public int AvailableCount => GetAvailableCount(0);
        private FragmentPool PoolAt(int index) => (uint)index < (uint)slots.Length ? slots[index].Pool : null;
        public int GetActiveCount(int index) => PoolAt(index)?.Groups.CountActive ?? 0;
        public int GetAvailableCount(int index) => PoolAt(index)?.Groups.CountAvailable ?? 0;
        public UnityEvent OnPrepared => _onPrepared;
        public UnityEvent<int> OnPlay => _onPlay;
        public UnityEvent<int> OnComplete => _onComplete;
        public UnityEvent<int, FragmentEnd> OnRecycled => _onRecycled;

        public void Configure(Component source, FragmentData data, FragmentMotion motion)
        {
            Source = source;
            Data = data;
            Motion = motion;
        }

        public void SetPool(int prewarm, int retained, int capacity, int bodyBudget = 128)
        {
            if ((_prewarm, _retained, _capacity, _bodyBudget) == (prewarm, retained, capacity, bodyBudget)) return;
            Release();
            (_prewarm, _retained, _capacity, _bodyBudget) = (prewarm, retained, capacity, bodyBudget);
        }

        private void Start()
        {
            started = true;
            Prepare();
        }

        private void OnEnable()
        {
            if (started && !busy) Prepare();
        }

        private void OnDisable() => Release();
        private void OnDestroy()
        {
            RetireVariantPools();
            pose?.Dispose();
        }

        /// <summary>Drop the binding and idle impact caches. Cancel explicitly to end a live performance.</summary>
        public void Release()
        {
            RetireVariantPools();
            query = null;
            binding = null;
            boundSource = null;
            Array.Clear(slots, 0, slots.Length);
        }

        /// <summary>Prewarm the ordinary recipe without replacing a live impact's slots.</summary>
        public bool Prepare() => !busy && (LastVariantIndex < 0 || !performance.Busy) && Run(false, default, null, out _);

        /// <summary>Called by a UnityEvent when no extra velocity or host action is needed.</summary>
        public void Play()
        {
            var origin = Source ? Source.transform : transform;
            var hit = _data && _data.IsSurface
                ? new FragmentHit(new Vector3(0.5f, 0.5f, 0f), Vector3.up)
                : new FragmentHit(origin.position, origin.up);
            if (!TryPlay(hit, out _))
                Debug.LogWarning(LastError, this);
        }

        public void Cancel() => Current.Cancel();

        /// <summary>The synchronous commit may disable the source. It must not throw or unload the scene.</summary>
        public bool TryPlay(FragmentHit hit, out FragmentPlayback playback, Action commit = null)
        {
            playback = default;
            if (busy || performance.Busy) return Fail("A fragment play is already in progress.");
            if (!hit.IsFinite) return Fail("Invalid hit or negative strength.");
            return Run(true, hit, commit, out playback);
        }

        private bool Run(bool play, FragmentHit hit, Action commit, out FragmentPlayback playback,
            int variantIndex = -1, Vector3 impactLocal = default, bool captured = false)
        {
            busy = true;
            playback = default;
            try
            {
                if (variantIndex < 0) RetireVariantPools();
                if (!Bind(variantIndex))
                {
                    Release();
                    return false;
                }
                if (!play) return true;
                var snapshot = FragmentSourceSnapshot.Capture(binding);
                var surface = binding as IFragmentSurface;
                if (surface == null && (!float.IsFinite(snapshot.Scale.sqrMagnitude) ||
                    snapshot.Scale.x == 0 || snapshot.Scale.y == 0 || snapshot.Scale.z == 0))
                    return Fail("A nonzero finite source scale is required.");
                LastSkippedGroupCount = 0;
                try
                {
                    if (!performance.Reserve(slots, _bodyBudget, out int skipped, out int failed))
                    {
                        performance.Abort();
                        return Fail($"Group {failed} has insufficient pool, particle or scene body capacity.");
                    }
                    if (!captured && binding.Raw is SkinnedMeshRenderer skin) pose.Capture(skin);
                    if (!performance.Stage(slots, hit, snapshot, surface, pose, out string error))
                    {
                        performance.Abort();
                        return Fail(error);
                    }
                    commit?.Invoke();
                    if (surface != null && !performance.LayersAlive)
                    {
                        performance.Abort();
                        return Fail("The commit removed the UI host. Hide only the source image.");
                    }
                    Current = playback = performance.Begin(this, surface != null && _unscaledUI);
                    LastVariantIndex = variantIndex;
                    LastImpactLocal = impactLocal;
                    LastSkippedGroupCount = skipped;
                }
                catch
                {
                    performance.Abort();
                    throw;
                }
                try { _onPlay.Invoke(playback.Id); }
                catch (Exception error) { Debug.LogException(error); }
                return true;
            }
            catch (Exception error)
            {
                Release();
                Debug.LogException(error);
                return Fail(error.Message);
            }
            finally { busy = false; }
        }

        private bool Bind(int variantIndex)
        {
            LastError = null;
            if (!Application.isPlaying || !isActiveAndEnabled) return Fail("Enable the fragment effect in Play Mode.");
            if (!_data || !_source) return Fail("Assign a source and baked FragmentData.");
            var variant = variantIndex < 0 ? null : Variants[variantIndex];
            var main = variant == null ? _data : variant.Main;
            if (_bodyBudget < 0 || (_motion != FragmentMotion.Procedural && _bodyBudget < main.PieceCount))
                return Fail("Invalid fragment body budget.");
            if (!gameObject.scene.isLoaded) return Fail("The fragment scene is unloading.");
            var adapter = ResolveSource();
            if (!ResolveSlots(adapter, variant, out bool changed)) return false;
#if UNITY_EDITOR
            if (changed || adapter.Raw is SkinnedMeshRenderer && Variants.Length == 0)
            {
                string issue = CheckRecipe?.Invoke(this);
                if (!string.IsNullOrEmpty(issue)) return Fail(issue);
            }
#endif
            if (!changed) return true;
            if (adapter.Raw is SkinnedMeshRenderer skin) pose ??= new FragmentSkinPose(skin);
            if (!Warm()) return false;
            binding = adapter;
            boundSource = _source;
            try { _onPrepared.Invoke(); }
            catch (Exception exception) { Debug.LogException(exception); }
            if (!isActiveAndEnabled || !PoolAt(0)?.Stage || !_source || _source != boundSource ||
                binding != adapter || ResolveSource() != adapter)
                return Fail("The fragment binding changed during preparation.");
            // A listener can edit fields of an existing group without going through a setter.
            if (variant != null && ((uint)variantIndex >= Variants.Length || Variants[variantIndex] != variant))
                return Fail("The impact variant changed during preparation.");
            if (!ResolveSlots(adapter, variant, out changed)) return false;
            return !changed || Fail("The fragment groups changed during preparation.");
        }

        private IFragmentOps ResolveSource() => _source == boundSource && _source is not IAdapterShell
            ? binding : FragmentSourceResolver.Resolve(_source);

        private bool ResolveSlots(IFragmentOps adapter, FragmentVariant variant, out bool changed)
        {
            var extras = AdditionalGroups;
            changed = binding == null || adapter != binding || slots.Length != extras.Length + 1;
            if (variant != null && (extras.Length != 1 || extras[0] is not { Enabled: true, Optional: false }))
                return Fail("Impact variants require one enabled, required detail group.");
            if (adapter is IFragmentSurface surface && !surface.Resolve(_elementName, out string error))
                return Fail(error);
            if (slots.Length != extras.Length + 1) slots = new FragmentSlot[extras.Length + 1];
            for (int i = 0; i < slots.Length; ++i)
            {
                if (!ResolveSlot(i, i == 0 ? null : extras[i - 1], adapter, variant, out var slot))
                    return i == 0 ? false : Fail($"Group {i} — {LastError}");
                changed |= !slot.SameBinding(slots[i]);
                slots[i] = slot;
            }
            return true;
        }

        private bool ResolveSlot(int index, FragmentGroupSettings group, IFragmentOps adapter, FragmentVariant variant,
            out FragmentSlot slot)
        {
            slot = default;
            if (index != 0 && group == null) return Fail("Missing group settings.");
            if (group != null && !group.Enabled) return true;
            var data = variant != null ? (index == 0 ? variant.Main : variant.Detail) :
                group == null ? _data : group.Data;
            var motion = group == null ? _motion : group.Motion;
            if (!data) return Fail("Assign baked FragmentData.");
            if (!data.Validate(adapter, motion, out string error)) return Fail(error);
            slot.Optional = group != null && group.Optional;
            slot.Prewarm = group?.Prewarm ?? _prewarm;
            slot.Retained = group?.Retained ?? _retained;
            slot.Capacity = group?.Capacity ?? _capacity;
            if (slot.Capacity < 1 || slot.Prewarm < 0 || slot.Prewarm > slot.Retained || slot.Prewarm > slot.Capacity)
                return Fail("Invalid fragment prewarm, retention or group capacity.");
            slot.Settings = new FragmentPlaybackSettings(this, group);
            if (!slot.Settings.IsValid) return Fail("Invalid fragment motion or lifetime.");
#if UNITY_EDITOR
            slot.PiecesRoot = variant != null ? (index == 0 ? variant.MainPiecesRoot : variant.DetailPiecesRoot) :
                group == null ? _piecesRoot : group.PiecesRoot;
#endif
            bool particles = motion == FragmentMotion.PhysicsParticles;
            if ((motion == FragmentMotion.Physics3D || particles) && !SupportsRigidPose(adapter.Raw.transform))
                return Fail("Bake reflected, non-uniform or sheared geometry before using 3D physics.");
            var scene = gameObject.scene;
            FragmentParticleWorld world = null;
            if (particles)
            {
                if (adapter.Raw.transform.lossyScale != Vector3.one)
                    return Fail("Bake the source at unit scale for Physics Particles.");
                world = group == null ? _particleWorld : group.ParticleWorld;
                if (!world || !world.isActiveAndEnabled || world.gameObject.scene != scene)
                    return Fail("Assign an active fragment particle world in this scene.");
                if (!world.Prepare()) return Fail(world.LastError);
            }
            slot.Pool = variant == null
                ? FragmentStage.Get(scene, data, motion, world, index, slot.Optional, adapter as IFragmentSurface)
                : VariantPool(index, data, motion, world);
            return slot.Pool != null || Fail("The fragment stage is closing.");
        }

        private bool Warm()
        {
            // Check the combined request before any required group takes persistent GPU slots.
            for (int i = 0; i < slots.Length; ++i)
            {
                ref readonly var slot = ref slots[i];
                if (slot.Optional || slot.Pool == null || !slot.Pool.World || slot.Prewarm == 0) continue;
                var world = slot.Pool.World;
                long needed = 0;
                for (int j = 0; j <= i; ++j)
                {
                    ref readonly var required = ref slots[j];
                    var pool = required.Pool;
                    if (required.Optional || pool == null || pool.World != world) continue;
                    int count = required.Prewarm - pool.Groups.CountActive - pool.Groups.CountAvailable;
                    if (count <= 0) continue;
                    needed += (long)count * pool.Bodies;
                }
                if (!slot.Pool.Stage.MakeRoom(world, needed))
                    return Fail($"Insufficient fragment particle capacity for prewarm of group {i}.");
            }
            for (int pass = 0; pass < 2; ++pass)
            for (int i = 0; i < slots.Length; ++i)
            {
                ref readonly var slot = ref slots[i];
                var pool = slot.Pool;
                if (pool == null || slot.Optional != (pass == 1)) continue;
                int count = slot.Prewarm;
                if (slot.Optional && pool.World && count > 0)
                {
                    // Parked GPU pieces retain slots. Leave room for required groups with zero prewarm.
                    int free = pool.World.Capacity - pool.World.ReservedCount;
                    foreach (var required in slots)
                        if (!required.Optional && required.Pool != null && required.Pool.World == pool.World &&
                            required.Pool.Groups.CountAvailable == 0)
                            free -= required.Pool.Bodies;
                    int parked = pool.Groups.CountActive + pool.Groups.CountAvailable;
                    count = Mathf.Min(count, parked + Mathf.Max(0, free) / pool.Bodies);
                }
                if (!pool.Warm(count, slot.Retained))
                    return Fail($"Insufficient fragment particle capacity for prewarm of group {i}.");
            }
            return true;
        }

        private static bool SupportsRigidPose(Transform source)
        {
            var matrix = source.localToWorldMatrix;
            float size = source.lossyScale.x;
            if (!(size > 0f) || !float.IsFinite(size)) return false;
            for (int i = 0; i < 3; ++i)
            {
                Vector3 axis = matrix.GetColumn(i);
                Vector3 expected = Matrix4x4.Rotate(source.rotation).GetColumn(i);
                if ((axis / size - expected).sqrMagnitude > 0.000001f) return false;
            }
            return true;
        }

        private bool Fail(string error)
        {
            LastError = error;
            return false;
        }
    }
}
