// One world-space hit snapshot drives both the preview and every motion backend.
using UnityEngine;

namespace Yu5h1Lib
{
    /// <summary>Velocity is in m/s. Angular velocity is in rad/s about the world-space center.</summary>
    public struct FragmentHit
    {
        public Vector3 point, normal, velocity, angularVelocity, center;
        public float strength;

        public FragmentHit(Vector3 point, Vector3 normal, float strength = 1f)
        {
            this.point = center = point;
            this.normal = normal;
            this.strength = strength;
            velocity = angularVelocity = Vector3.zero;
        }

        internal bool IsFinite => float.IsFinite(strength) && strength >= 0f &&
            float.IsFinite(point.sqrMagnitude + normal.sqrMagnitude + velocity.sqrMagnitude +
                           angularVelocity.sqrMagnitude + center.sqrMagnitude);
    }

    /// <summary>Seeded point velocities, independent of Unity's random state and evaluation order.</summary>
    public static class FragmentLaunch
    {
        public static void Calculate(FragmentHit hit, Vector3 position, int seed, int index, float speed,
            float spin, Vector3 direction, out Vector3 velocity, out Vector3 angularVelocity)
        {
            uint state = unchecked(((uint)seed * 747796405u + (uint)index * 2891336453u) ^ 277803737u);
            Vector3 axis = new Vector3(Sample(ref state), Sample(ref state), Sample(ref state));
            Vector3 delta = position - hit.point;
            Vector3 radial = delta.sqrMagnitude > 1e-8f ? delta.normalized : hit.normal.normalized;
            Vector3 outward = radial + direction;
            if (outward.sqrMagnitude < 1e-8f) outward = Vector3.up;
            float factor = hit.strength * (1f + 0.15f * Sample(ref state)) / (1f + delta.magnitude);
            velocity = hit.velocity + Vector3.Cross(hit.angularVelocity, position - hit.center)
                       + outward.normalized * (speed * factor);
            angularVelocity = hit.angularVelocity + axis.normalized * (spin * Mathf.Deg2Rad * factor);
        }

        private static float Sample(ref uint state)
        {
            state = unchecked(state * 1664525u + 1013904223u);
            return (state >> 8) / 8388608f - 1f;
        }
    }

    /// <summary>Final state published only after the matching group has been returned.</summary>
    public enum FragmentEnd { Completed, Cancelled, SceneUnloaded }

    /// <summary>Read-only view of a particular group in one playback generation.</summary>
    public readonly struct FragmentGroupPlayback
    {
        private readonly FragmentPerformance play;
        private readonly int id, index;

        internal FragmentGroupPlayback(FragmentPerformance play, int id, int index)
        {
            this.play = play;
            this.id = id;
            this.index = index;
        }

        private FragmentGroup Group => play != null && play.Matches(id) ? play.GroupAt(index) : null;
        public bool IsActive => Group != null;
        public GameObject Root => Group?.Root;
        public int PieceCount => Group?.Count ?? 0;
    }

    /// <summary>One generation owns every participating group. Stale tokens cannot affect later plays.</summary>
    public readonly struct FragmentPlayback
    {
        private readonly FragmentPerformance play;

        internal FragmentPlayback(FragmentPerformance play, int id)
        {
            this.play = play;
            Id = id;
        }

        public int Id { get; }
        public bool IsActive => play != null && play.Matches(Id);
        public int ActiveGroupCount => IsActive ? play.ActiveCount : 0;
        public int PieceCount => IsActive ? play.PieceCount : 0;
        public GameObject Root => GetGroup(0).Root;

        /// <summary>Zero is the primary group. Disabled, skipped or returned slots have no live view.</summary>
        public FragmentGroupPlayback GetGroup(int index) => IsActive && play.GroupAt(index) != null
            ? new FragmentGroupPlayback(play, Id, index) : default;

        /// <summary>Applies a world-space velocity change to all live 3D bodies in this generation.</summary>
        public int Push(Vector3 velocityChange) => IsActive ? play.Push(velocityChange) : 0;
        public bool Cancel() => IsActive && play.Finish(FragmentEnd.Cancelled);
    }
}
