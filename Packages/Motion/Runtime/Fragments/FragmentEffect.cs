// One source and one baked template per effect. In-flight groups belong to the scene.
using System;
using UnityEngine;
using UnityEngine.Events;

namespace Yu5h1Lib
{
    /// <summary>Prepares a source binding and reserves an intact group before committing a hit.</summary>
    [DisallowMultipleComponent]
    public sealed class FragmentEffect : MonoBehaviour
    {
        [SerializeField, TypeRestriction(typeof(Component), filter = typeof(FragmentSourceResolver))]
        private UnityEngine.Object _source;
#if UNITY_EDITOR
        public static Func<FragmentEffect, string> CheckRecipe { get; set; }
        [SerializeField] private GameObject _piecesRoot;
        public GameObject PiecesRoot { get => _piecesRoot; set => _piecesRoot = value; }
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
        [SerializeField] private UnityEvent _onPrepared = new();
        [SerializeField] private UnityEvent<int> _onPlay = new();
        [SerializeField] private UnityEvent<int> _onComplete = new();
        [SerializeField] private UnityEvent<int, FragmentEnd> _onRecycled = new();

        private IFragmentOps binding;
        private UnityEngine.Object boundSource;
        private FragmentPool pool;
        private bool busy;
        private bool started;

        public Component Source { get => _source as Component; set { if (_source != value) Release(); _source = value; } }
        public FragmentData Data { get => _data; set { if (_data != value) Release(); _data = value; } }
        public FragmentMotion Motion { get => _motion; set { if (_motion != value) Release(); _motion = value; } }
        public FragmentParticleWorld ParticleWorld
        {
            get => _particleWorld;
            set { if (_particleWorld != value) Release(); _particleWorld = value; }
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
        public int ActiveCount => pool?.Groups.CountActive ?? 0;
        public int AvailableCount => pool?.Groups.CountAvailable ?? 0;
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

        /// <summary>Forgets only the binding. Cancel explicitly to end the current performance.</summary>
        public void Release()
        {
            binding = null;
            boundSource = null;
            pool = null;
        }

        public bool Prepare() => !busy && Run(false, default, null, out _);

        /// <summary>Called by a UnityEvent when no extra velocity or host action is needed.</summary>
        public void Play()
        {
            var origin = Source ? Source.transform : transform;
            if (!TryPlay(new FragmentHit(origin.position, origin.up), out _))
                Debug.LogWarning(LastError, this);
        }

        public void Cancel() => Current.Cancel();

        /// <summary>The synchronous commit may disable the source. It must not throw or unload the scene.</summary>
        public bool TryPlay(FragmentHit hit, out FragmentPlayback playback, Action commit = null)
        {
            playback = default;
            if (busy || Current.IsActive) return Fail("A fragment play is already in progress.");
            if (!hit.IsFinite) return Fail("Invalid hit or negative strength.");
            return Run(true, hit, commit, out playback);
        }

        private bool Run(bool play, FragmentHit hit, Action commit, out FragmentPlayback playback)
        {
            busy = true;
            playback = default;
            try
            {
                if (!Bind()) return false;
                if (!play) return true;
                var snapshot = FragmentSourceSnapshot.Capture(binding);
                if (!float.IsFinite(snapshot.Scale.sqrMagnitude) ||
                    snapshot.Scale.x == 0 || snapshot.Scale.y == 0 || snapshot.Scale.z == 0)
                    return Fail("A nonzero finite source scale is required.");
                var group = pool.Reserve(_capacity, _bodyBudget);
                if (group == null) return Fail("Insufficient fragment group or scene body capacity.");
                try
                {
                    group.Stage(this, hit, snapshot);
                    commit?.Invoke();
                    Current = playback = group.Begin();
                }
                catch
                {
                    group.Abort();
                    throw;
                }
                try { _onPlay.Invoke(playback.Id); }
                catch (Exception error) { Debug.LogException(error); }
                return true;
            }
            catch (Exception error)
            {
                Debug.LogException(error);
                return Fail(error.Message);
            }
            finally { busy = false; }
        }

        private bool Bind()
        {
            LastError = null;
            if (!Application.isPlaying || !isActiveAndEnabled) return Fail("Enable the fragment effect in Play Mode.");
            if (!_data || !_source) return Fail("Assign a source and baked FragmentData.");
            if (_capacity < 1 || _retained < 0 || _prewarm < 0 || _prewarm > _retained ||
                _prewarm > _capacity || _bodyBudget < 0 ||
                (_motion != FragmentMotion.Procedural && _bodyBudget < _data.PieceCount))
                return Fail("Invalid fragment prewarm, retention, group capacity or body budget.");
            if (_speed < 0 || _spin < 0 || _duration < 0 || _fade < 0 ||
                !float.IsFinite(_speed + _spin + _duration + _fade + _direction.sqrMagnitude))
                return Fail("Invalid fragment motion or lifetime.");
            var adapter = _source == boundSource && _source is not IAdapterShell
                ? binding : FragmentSourceResolver.Resolve(_source);
            if (!_data.Validate(adapter, _motion, out string error)) return Fail(error);
            bool particles = _motion == FragmentMotion.PhysicsParticles;
            if ((_motion == FragmentMotion.Physics3D || particles) && !SupportsRigidPose(adapter.Raw.transform))
                return Fail("Bake reflected, non-uniform or sheared geometry before using 3D physics.");
            var scene = gameObject.scene;
            if (!scene.isLoaded) return Fail("The fragment scene is unloading.");
            if (particles)
            {
                if (adapter.Raw.transform.lossyScale != Vector3.one)
                    return Fail("Bake the source at unit scale for Physics Particles.");
                if (!_particleWorld || !_particleWorld.isActiveAndEnabled || _particleWorld.gameObject.scene != scene)
                    return Fail("Assign an active fragment particle world in this scene.");
                if (!_particleWorld.Prepare()) return Fail(_particleWorld.LastError);
            }
            var selected = FragmentStage.Get(scene, _data, _motion, particles ? _particleWorld : null);
            if (selected == null) return Fail("The fragment stage is closing.");
            if (pool == selected && adapter == binding) return true;
#if UNITY_EDITOR
            string issue = CheckRecipe?.Invoke(this);
            if (!string.IsNullOrEmpty(issue)) return Fail(issue);
#endif
            if (!selected.Warm(_prewarm, _retained)) return Fail("Insufficient fragment particle capacity for prewarm.");
            pool = selected;
            binding = adapter;
            boundSource = _source;
            try { _onPrepared.Invoke(); }
            catch (Exception exception) { Debug.LogException(exception); }
            return pool == selected && isActiveAndEnabled && selected.Stage && _source == boundSource ||
                   Fail("The fragment binding changed during preparation.");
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
