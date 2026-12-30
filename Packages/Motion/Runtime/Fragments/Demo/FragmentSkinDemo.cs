// The animation clock stays on the visible character. Both groups share the one hit snapshot.
using System;
using UnityEngine;

namespace Yu5h1Lib
{
    /// <summary>Samples the animated character, then launches its two non-overlapping sets of pieces together.</summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(FragmentEffect), typeof(SkinnedMeshRenderer), typeof(UnityEngine.Animation))]
    public sealed class FragmentSkinDemo : MonoBehaviour
    {
        private UnityEngine.Animation clips;
        private AnimationClip clip;
        private Action hideSource;
        private bool striking;

        public FragmentEffect Effect { get; private set; }
        public SkinnedMeshRenderer Source { get; private set; }
        public FragmentCrateMode Mode { get; private set; } = FragmentCrateMode.Hybrid;
        public FragmentPlayback Playback { get; private set; }
        public bool IsBroken => Playback.IsActive;
        public string LastError { get; private set; }
        public bool ShowControls { get; set; } = true;
        public string ClipName { get; private set; } = "Run";
        public float Phase { get; private set; }
        public bool Paused { get; private set; }

        private void Awake()
        {
            Effect = GetComponent<FragmentEffect>();
            Source = GetComponent<SkinnedMeshRenderer>();
            clips = GetComponent<UnityEngine.Animation>();
            if (HasBothGroups())
            {
                var secondary = Effect.AdditionalGroups[0].Motion;
                Mode = Effect.Motion != secondary ? FragmentCrateMode.Hybrid :
                    secondary == FragmentMotion.PhysicsParticles ? FragmentCrateMode.PhysicsParticles :
                    FragmentCrateMode.Rigidbody;
            }
            hideSource = () => Source.enabled = false;
            Effect.OnRecycled.AddListener(OnRecycled);
            SelectClip(ClipName);
        }

        private void OnDisable()
        {
            if (Source) ResetCharacter();
        }

        private void OnDestroy()
        {
            if (Effect) Effect.OnRecycled.RemoveListener(OnRecycled);
        }

        private void OnRecycled(int id, FragmentEnd reason)
        {
            if (id != Playback.Id || reason == FragmentEnd.SceneUnloaded) return;
            Playback = default;
            if (Source) Source.enabled = true;
        }

        private void Update()
        {
            if (Paused || IsBroken || !clip) return;
            Sample(Mathf.Repeat(Phase + Time.deltaTime / clip.length, 1f));
        }

        private void Sample(float phase)
        {
            Phase = phase;
            clip.SampleAnimation(Source.gameObject, phase * clip.length);
        }

        /// <summary>Start a named animation on the same rig without replacing its mesh or the baked groups.</summary>
        public bool SelectClip(string name)
        {
            if (striking) return false;
            var next = clips && !name.IsEmpty() ? clips.GetClip(name) : null;
            if (!next || next.length <= 0f) return Fail($"Missing or empty animation '{name}'.");
            ResetCharacter();
            ClipName = name;
            clip = next;
            Sample(0f);
            return true;
        }

        /// <summary>Pin a reproducible hit pose. The next Strike captures exactly this phase.</summary>
        public bool SamplePose(float phase01)
        {
            if (striking) return false;
            if (!clip || !float.IsFinite(phase01)) return Fail("Select a valid animation and a finite sample phase.");
            ResetCharacter();
            Paused = true;
            Sample(Mathf.Clamp01(phase01));
            return true;
        }

        public void Freeze() => Paused = true;

        public void Resume()
        {
            if (IsBroken) ResetCharacter();
            else Paused = false;
        }

        public bool Select(FragmentCrateMode mode)
        {
            if (striking) return false;
            if (mode != FragmentCrateMode.Rigidbody && mode != FragmentCrateMode.PhysicsParticles &&
                mode != FragmentCrateMode.Hybrid) return Fail("Select Rigidbody, Physics Particles or Hybrid.");
            if (!HasBothGroups()) return Fail("Rebuild the character sample to restore both groups.");
            bool frozen = Paused && !IsBroken;
            ResetCharacter();
            Paused = frozen;
            Mode = mode;
            Effect.Motion = mode == FragmentCrateMode.PhysicsParticles
                ? FragmentMotion.PhysicsParticles : FragmentMotion.Physics3D;
            Effect.AdditionalGroups[0].Motion = mode == FragmentCrateMode.Rigidbody
                ? FragmentMotion.Physics3D : FragmentMotion.PhysicsParticles;
            return true;
        }

        internal bool HasBothGroups() =>
            Effect && Effect.Source == Source && Effect.Data && Effect.AdditionalGroups.Length == 1 &&
            Effect.AdditionalGroups[0] is { Enabled: true, Optional: false } detail && detail.Data;

        public bool PrepareComparison()
        {
            if (striking || IsBroken) return Fail("Reset the character before prewarming.");
            if (!HasBothGroups()) return Fail("Both groups must be present and required.");
            LastError = null;
            return Effect.Prepare() || Fail(Effect.LastError);
        }

        public bool Strike()
        {
            if (striking || IsBroken) return false;
            if (!clip || !HasBothGroups()) return Fail("Check the animation and both pre-cut groups.");
            LastError = null;
            striking = true;
            try
            {
                var hit = new FragmentHit(transform.TransformPoint(new Vector3(0f, 1.02f, 0f)), Vector3.up)
                {
                    velocity = Vector3.up * .65f,
                    angularVelocity = new Vector3(.18f, 0f, .8f)
                };
                if (!Effect.TryPlay(hit, out var playback, hideSource) || !playback.IsActive)
                {
                    Source.enabled = true;
                    return Fail(Effect.LastError ?? "The character hit was cancelled.");
                }
                Playback = playback;
                Paused = true;
                // The default PhysX contact offset is comparable to the finger diameters.
                for (int group = 0; group < 2; ++group)
                {
                    var motion = group == 0 ? Effect.Motion : Effect.AdditionalGroups[0].Motion;
                    if (motion != FragmentMotion.Physics3D) continue;
                    var root = Playback.GetGroup(group).Root.transform;
                    for (int i = 0; i < root.childCount; ++i)
                    {
                        var child = root.GetChild(i);
                        child.GetComponent<BoxCollider>().contactOffset = .001f;
                        var body = child.GetComponent<Rigidbody>();
                        body.maxDepenetrationVelocity = 1.5f;
                        // A fingertip can travel several diameters per step on its way to the static floor.
                        body.collisionDetectionMode = group == 0 ? CollisionDetectionMode.Continuous :
                            CollisionDetectionMode.ContinuousSpeculative;
                    }
                }
                return true;
            }
            finally { striking = false; }
        }

        /// <summary>Use the current phase again, with no intervening animation tick.</summary>
        public bool Replay()
        {
            if (striking) return false;
            ResetCharacter();
            return Strike();
        }

        public int Push() => Playback.Push(new Vector3(0f, 3.5f, 0f));

        public void ResetCharacter()
        {
            if (striking) return;
            Playback.Cancel();
            Playback = default;
            Source.enabled = true;
            Paused = false;
            LastError = null;
        }

        private bool Fail(string message)
        {
            LastError = message;
            return false;
        }
    }
}
