// Extra recipes share one source and inherit launch and lifetime defaults from the effect.
using System;
using UnityEngine;

namespace Yu5h1Lib
{
    /// <summary>One additional pre-cut group. Optional groups yield to required groups when capacity runs out.</summary>
    [Serializable]
    public sealed class FragmentGroupSettings
    {
        public string Name = "Group";
        public bool Enabled = true;
        public bool Optional;
#if UNITY_EDITOR
        public GameObject PiecesRoot;
#endif
        [Inline] public FragmentData Data;
        public FragmentMotion Motion;
        public FragmentParticleWorld ParticleWorld;
        public bool OverrideLaunch;
        public int Seed = 1;
        [Min(0f)] public float Speed = 3f;
        [Min(0f)] public float Spin = 180f;
        public Vector3 Direction = Vector3.up * 0.5f;
        public bool OverrideLifetime;
        public bool Hold;
        [Min(0f)] public float Duration = 2f;
        [Min(0f)] public float Fade = 0.5f;
        public AnimationCurve FadeCurve = AnimationCurve.Linear(0f, 0f, 1f, 1f);
        [Min(0)] public int Prewarm = 1;
        [Min(0)] public int Retained = 3;
        [Min(1)] public int Capacity = 3;
    }

    /// <summary>Effective values shared by preview and runtime, sampled before committing a hit.</summary>
    public readonly struct FragmentPlaybackSettings
    {
        public readonly int Seed;
        public readonly float Speed, Spin, Duration, Fade;
        public readonly Vector3 Direction;
        public readonly bool Hold;
        public readonly AnimationCurve FadeCurve;

        public FragmentPlaybackSettings(FragmentEffect effect, FragmentGroupSettings group = null)
        {
            bool launch = group != null && group.OverrideLaunch;
            bool lifetime = group != null && group.OverrideLifetime;
            Seed = launch ? group.Seed : effect.Seed;
            Speed = launch ? group.Speed : effect.Speed;
            Spin = launch ? group.Spin : effect.Spin;
            Direction = launch ? group.Direction : effect.Direction;
            Hold = lifetime ? group.Hold : effect.Hold;
            Duration = lifetime ? group.Duration : effect.Duration;
            Fade = lifetime ? group.Fade : effect.Fade;
            FadeCurve = lifetime ? group.FadeCurve : effect.FadeCurve;
        }

        internal bool IsValid => Speed >= 0f && Spin >= 0f && Duration >= 0f && Fade >= 0f &&
            float.IsFinite(Speed + Spin + Duration + Fade + Direction.sqrMagnitude);
    }

    /// <summary>Resolved before reserving any group. An empty slot is disabled.</summary>
    internal struct FragmentSlot
    {
        internal FragmentPool Pool;
        internal bool Optional;
        internal int Prewarm, Retained, Capacity;
        internal FragmentPlaybackSettings Settings;
#if UNITY_EDITOR
        internal GameObject PiecesRoot;
#endif

        internal bool SameBinding(in FragmentSlot previous) =>
            Pool == previous.Pool && Optional == previous.Optional && Prewarm == previous.Prewarm &&
#if UNITY_EDITOR
            PiecesRoot == previous.PiecesRoot &&
#endif
            Retained == previous.Retained && Capacity == previous.Capacity;
    }
}
