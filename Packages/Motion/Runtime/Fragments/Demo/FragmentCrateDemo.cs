// Playable host for the generated crate scene. Owns damage and reset while FragmentEffect owns playback.
using System;
using System.Collections.Generic;
using UnityEngine;

namespace Yu5h1Lib
{
    /// <summary>Hybrid keeps the boards on native physics and drives only the chips with particles.</summary>
    public enum FragmentCrateMode { Rigidbody, PhysicsParticles, Hybrid }

    /// <summary>Replays a single impact with the same boards, chip layout and launch conditions in each mode.</summary>
    [DisallowMultipleComponent]
    public sealed class FragmentCrateDemo : MonoBehaviour
    {
        public const float Integrity = 40f;
        public const float Threshold = 8f;
        private const string ChipGroupName = "Cedar chips";
        public static IReadOnlyList<int> DebrisCounts { get; } = Array.AsReadOnly(new[] { 0, 32, 128, 512 });
        private static readonly string[] ModeLabels = { "Rigidbody", "Physics Particles", "Hybrid" };
        private static readonly string[] CountLabels = { "0", "32", "128", "512" };

        [Serializable]
        public struct DebrisSet
        {
            [Inline] public FragmentData data;
#if UNITY_EDITOR
            public GameObject pieces;
#endif
        }

        [SerializeField] private Material _arcMaterial;
        [SerializeField] private DebrisSet[] _sets = Array.Empty<DebrisSet>();
        public Material ArcMaterial { get => _arcMaterial; set => _arcMaterial = value; }
        public FragmentEffect Effect { get; private set; }
        public FragmentPlayback Playback { get; private set; }

        /// <summary>Exposes live chip pool counts to benchmark copies imported before the single-effect sample.</summary>
        public readonly struct DebrisPoolView
        {
            private readonly FragmentEffect effect;
            internal DebrisPoolView(FragmentEffect effect) => this.effect = effect;
            public int ActiveCount => effect ? effect.GetActiveCount(1) : 0;
            public int AvailableCount => effect ? effect.GetAvailableCount(1) : 0;
        }

        [Obsolete("Use Effect.GetActiveCount(1) or Effect.GetAvailableCount(1) for the chip pool.")]
        public DebrisPoolView DebrisEffect => new DebrisPoolView(Effect);

        [Obsolete("Use Playback.GetGroup(1) to inspect chips. Push or cancel the whole Playback.")]
        public FragmentGroupPlayback DebrisPlayback => Playback.GetGroup(1);

        public FragmentCrateMode Mode { get; private set; }
        public int DebrisCount { get; private set; }
        public int ActivePieces => Playback.PieceCount;
        public string LastError { get; private set; }
        public bool ShowControls { get; set; } = true;
        public int DamageCount { get; private set; }
        public int BreakCount { get; private set; }
        public bool IsBroken => Health <= 0;
        public float Health { get; private set; } = Integrity;
        public event Action<float> Damaged;
        public event Action Broken;

        private Collider _shell;
        private MeshRenderer _intact;
        private string _status;
        private bool _applying;
        private float _fadeAt = float.PositiveInfinity;
        private float _pendingDamage;
        private Action _commit;

#if UNITY_EDITOR
        [Obsolete("Use ConfigureDebris(sets). The separate chip effect is ignored.")]
        public void ConfigureDebris(FragmentEffect debris, DebrisSet[] sets) => ConfigureDebris(sets);

        /// <summary>Stores pre-cut, reusable chip loads in the generated scene.</summary>
        public void ConfigureDebris(DebrisSet[] sets)
        {
            _sets = sets;
            InstallChipGroup(GetComponent<FragmentEffect>());
        }
#endif

        /// <summary>Older samples already contain the three baked loads. Keep any authored groups intact.</summary>
        private void InstallChipGroup(FragmentEffect effect)
        {
            if (!effect || effect.AdditionalGroups is { Length: > 0 } || _sets == null || _sets.Length == 0)
                return;
            var chips = new FragmentGroupSettings
            {
                Name = ChipGroupName,
                Enabled = false,
                Optional = false,
                Data = _sets[0].data,
#if UNITY_EDITOR
                PiecesRoot = _sets[0].pieces,
#endif
                Motion = FragmentMotion.Physics3D,
                ParticleWorld = effect.ParticleWorld,
                Prewarm = 0,
                Retained = 1,
                Capacity = 1
            };
            effect.AdditionalGroups = new[] { chips };
        }

        private FragmentGroupSettings ChipGroup
        {
            get
            {
                var groups = Effect.AdditionalGroups;
                if (groups == null || groups.Length == 0 || groups[0]?.Name != ChipGroupName || _sets == null)
                    return null;
                foreach (var set in _sets)
                    if (set.data && set.data == groups[0].Data) return groups[0];
                return null;
            }
        }

        private void Awake()
        {
            Effect = GetComponent<FragmentEffect>();
            InstallChipGroup(Effect);
            _shell = GetComponent<Collider>();
            _intact = GetComponent<MeshRenderer>();
            _commit = CommitImpact;
        }

        /// <summary>Resets the performance and selects a load without playing it or changing the source mesh.</summary>
        public bool Select(FragmentCrateMode mode, int debrisCount)
        {
            if (_applying)
                return false;
            if (!Effect || !Effect.Data)
                return Fail("Assign the baked crate boards before selecting a mode.");
            if (mode != FragmentCrateMode.Rigidbody && mode != FragmentCrateMode.PhysicsParticles &&
                mode != FragmentCrateMode.Hybrid)
                return Fail("Select Rigidbody, Physics Particles or Hybrid.");

            DebrisSet selected = default;
            var chips = ChipGroup;
            if (debrisCount != 0)
            {
                if (chips == null)
                    return Fail("Missing the sample's chip group. Rebuild the crate sample to compare chip counts.");
                for (int i = 1; i < DebrisCounts.Count && i <= _sets.Length; i++)
                    if (DebrisCounts[i] == debrisCount)
                        selected = _sets[i - 1];
                if (!selected.data || selected.data.PieceCount != debrisCount)
                    return Fail($"No matching baked set for {debrisCount} chips. Rebuild the crate sample.");
            }

            ResetCrate();
            Mode = mode;
            DebrisCount = debrisCount;
            Effect.Motion = mode == FragmentCrateMode.PhysicsParticles
                ? FragmentMotion.PhysicsParticles : FragmentMotion.Physics3D;
            Effect.Hold = true;
            if (chips != null)
            {
                chips.Enabled = debrisCount != 0;
                chips.Motion = mode == FragmentCrateMode.Rigidbody || debrisCount == 0
                    ? FragmentMotion.Physics3D : FragmentMotion.PhysicsParticles;
                if (chips.Enabled)
                {
                    chips.Optional = false;
                    chips.Data = selected.data;
#if UNITY_EDITOR
                    chips.PiecesRoot = selected.pieces;
#endif
                }
            }
            return true;
        }

        /// <summary>Prewarms one complete group for each active load before a timed strike.</summary>
        public bool PrepareComparison()
        {
            if (_applying || IsBroken)
                return Fail("Reset the crate before prewarming.");
            if (!Effect || !Effect.Data || (DebrisCount > 0 && ChipGroup == null))
                return Fail("Rebuild the crate sample to restore its fragment effects.");
            LastError = null;
            int budget = Effect.Data.PieceCount + DebrisCounts[DebrisCounts.Count - 1];
            Effect.SetPool(1, 1, 1, budget);
            if (DebrisCount > 0)
                ChipGroup.Prewarm = 1;
            return Effect.Prepare() || Fail(Effect.LastError);
        }

        private bool Fail(string error)
        {
            LastError = error;
            return false;
        }

        /// <summary>Strikes the upper left of the front panel. A strength of one deals forty damage.</summary>
        public bool Strike(float strength = 1f)
            => Impact(strength, transform.TransformPoint(new Vector3(-0.65f, 0.4f, -0.78f)),
                transform.TransformDirection(new Vector3(0.6f, 0.7f, 1f).normalized));

        private void OnCollisionEnter(Collision collision)
        {
            if (collision.contactCount == 0 || !collision.rigidbody)
                return;
            var contact = collision.GetContact(0);
            Impact(collision.relativeVelocity.magnitude / 5f, contact.point, contact.normal);
        }

        private bool Impact(float strength, Vector3 point, Vector3 normal)
        {
            if (IsBroken || _applying || !float.IsFinite(strength))
                return false;
            LastError = null;
            float damage = strength * Integrity;
            if (damage < Threshold)
            {
                if (ShowControls) _status = $"Absorbed {damage:0} / minimum {Threshold:0}";
                return false;
            }

            _applying = true;
            try
            {
                if (damage < Health)
                {
                    ApplyDamage(damage);
                    Damaged?.Invoke(damage);
                    return true;
                }

                var origin = Vector3.Lerp(transform.position, point, 0.16f);
                var hit = new FragmentHit(origin, normal, strength)
                {
                    velocity = normal.normalized * (0.52f * strength)
                };
                _pendingDamage = damage;
                float health = Health;
                int damageCount = DamageCount;
                if (!Effect.TryPlay(hit, out var playback, _commit) || !playback.IsActive)
                {
                    Health = health;
                    DamageCount = damageCount;
                    _shell.enabled = _intact.enabled = true;
                    return Fail(Effect.LastError ?? "The fragment playback was cancelled before the crate could break.");
                }

                Playback = playback;
                if (Effect.Motion == FragmentMotion.Physics3D)
                {
                    var root = playback.Root.transform;
                    for (int i = 0; i < root.childCount; i++)
                        root.GetChild(i).GetComponent<Collider>().contactOffset = 0.0015f;
                }
                else if (Effect.Motion == FragmentMotion.Procedural && _arcMaterial && !Effect.Hold)
                    _fadeAt = Time.time + Mathf.Max(0f, Effect.Duration - Effect.Fade);
                BreakCount++;
                if (ShowControls) _status = $"{playback.GetGroup(0).PieceCount} boards + {playback.GetGroup(1).PieceCount} chips";
                Damaged?.Invoke(damage);
                Broken?.Invoke();
                return true;
            }
            finally
            {
                _applying = false;
            }
        }

        private void CommitImpact()
        {
            _shell.enabled = false;
            _intact.enabled = false;
            ApplyDamage(_pendingDamage);
        }

        /// <summary>Keep depth writes on while boards overlap, then switch the separated boards to alpha blending.</summary>
        private void LateUpdate()
        {
            if (Time.time < _fadeAt)
                return;
            _fadeAt = float.PositiveInfinity;
            if (!Playback.IsActive || !_arcMaterial)
                return;
            foreach (Transform piece in Playback.Root.transform)
                piece.GetComponent<Renderer>().sharedMaterial = _arcMaterial;
        }

        private void ApplyDamage(float damage)
        {
            Health = Mathf.Max(0f, Health - damage);
            DamageCount++;
            if (ShowControls) _status = $"Impact   {damage:0} damage";
        }

        /// <summary>Applies the same change in velocity to both groups, regardless of simulation backend.</summary>
        public int Push()
        {
            if (!Playback.IsActive || Effect.Motion == FragmentMotion.Procedural)
                return 0;
            var velocity = new Vector3(-1.5f, 3.5f, -1.9f);
            int count = Playback.Push(velocity);
            if (ShowControls) _status = $"Second impulse   {count} pieces";
            return count;
        }

        /// <summary>Returns the active lease before revealing the intact renderer and collider.</summary>
        public void ResetCrate()
        {
            if (_applying)
                return;
            Playback.Cancel();
            Playback = default;
            _fadeAt = float.PositiveInfinity;
            _shell.enabled = _intact.enabled = true;
            Health = Integrity;
            DamageCount = BreakCount = 0;
            LastError = null;
            _status = null;
        }

        /// <summary>Replays the selected comparison with the same angle and strength.</summary>
        public bool Replay(FragmentCrateMode mode, int debrisCount) => Select(mode, debrisCount) && Strike();

        /// <summary>Replays the same hit on the same asset, keeping physical pieces available for a second push.</summary>
        public bool Replay(FragmentMotion motion)
        {
            if (motion == FragmentMotion.PhysicsParticles)
                return Replay(FragmentCrateMode.PhysicsParticles, 0);
            if (motion == FragmentMotion.Physics3D)
                return Replay(FragmentCrateMode.Rigidbody, 0);
            if (motion != FragmentMotion.Procedural || !Select(FragmentCrateMode.Rigidbody, 0))
                return false;
            Effect.Motion = motion;
            Effect.Hold = false;
            return Strike();
        }

        private void OnGUI()
        {
            if (!ShowControls)
                return;
            const float width = 600f;
            float scale = Mathf.Min(1.2f, Screen.width / (width + 24f), Screen.height / 420f);
            if (scale <= 0f)
                return;
            var matrix = GUI.matrix;
            var color = GUI.color;
            bool enabled = GUI.enabled;
            GUI.matrix = Matrix4x4.Scale(new Vector3(scale, scale, 1));
            try
            {
                float x = (Screen.width / scale - width) * 0.5f;
                float y = Screen.height / scale - 90f;
                var navy = new Color(0.045f, 0.075f, 0.11f, 0.96f);
                Panel(new Rect(x, 12, width, 50), navy);
                GUI.color = Color.white;
                DrawSelection(x, 21);
                if (!string.IsNullOrEmpty(LastError))
                {
                    Panel(new Rect(x, 66, width, 54), navy);
                    GUI.color = new Color(1, 0.77f, 0.43f);
                    GUI.Label(new Rect(x + 12, 71, width - 24, 45), LastError);
                }
                Panel(new Rect(x, y, width, 78), navy);
                Panel(new Rect(x, y, width * Health / Integrity, 3), new Color(0.98f, 0.65f, 0.24f));
                GUI.color = Color.white;
                bool arc = Effect.Motion == FragmentMotion.Procedural;
                string mode = arc ? "Arc" : ModeLabels[(int)Mode];
                string hint = Mode == FragmentCrateMode.Hybrid
                    ? "Rigidbody boards / Particle chips" : "Hit the crate or replay a mode";
                GUI.Label(new Rect(x + 12, y + 9, width - 24, 24),
                    $"<b>CRATE</b>   /   {mode}      {Health:0} HP      {_status ?? hint}");
                GUI.enabled = !IsBroken;
                if (GUI.Button(new Rect(x + 10, y + 36, 66, 31), "Tap  4"))
                    Strike(0.1f);
                if (GUI.Button(new Rect(x + 80, y + 36, 78, 31), "Hit  40"))
                    Strike();
                GUI.enabled = Playback.IsActive && !arc;
                if (GUI.Button(new Rect(x + 162, y + 36, 65, 31), "Push"))
                    Push();
                GUI.enabled = true;
                if (GUI.Button(new Rect(x + 231, y + 36, 65, 31), "Reset"))
                    ResetCrate();
                if (GUI.Button(new Rect(x + 300, y + 36, 88, 31), "Replay"))
                {
                    if (arc) Replay(FragmentMotion.Procedural);
                    else Replay(Mode, DebrisCount);
                }
                if (GUI.Button(new Rect(x + 401, y + 36, 89, 31), "Replay  3D"))
                    Replay(FragmentMotion.Physics3D);
                if (GUI.Button(new Rect(x + 494, y + 36, 96, 31), "Replay  Arc"))
                    Replay(FragmentMotion.Procedural);
            }
            finally
            {
                GUI.enabled = enabled;
                GUI.color = color;
                GUI.matrix = matrix;
            }
        }

        private void DrawSelection(float x, float y)
        {
            int current = Effect.Motion == FragmentMotion.Procedural ? -1 : (int)Mode;
            int mode = GUI.Toolbar(new Rect(x + 10, y, 337, 32), current, ModeLabels);
            GUI.Label(new Rect(x + 365, y + 5, 52, 22), "CHIPS");
            int index = 0;
            for (int i = 1; i < DebrisCounts.Count; i++)
                if (DebrisCount == DebrisCounts[i]) index = i;
            int selected = GUI.Toolbar(new Rect(x + 413, y, 177, 32), index, CountLabels);
            if (mode != current || selected != index)
                Select(mode < 0 ? FragmentCrateMode.Rigidbody : (FragmentCrateMode)mode, DebrisCounts[selected]);
        }

        private static void Panel(Rect rect, Color color)
        {
            GUI.color = color;
            GUI.DrawTexture(rect, Texture2D.whiteTexture);
        }
    }
}
