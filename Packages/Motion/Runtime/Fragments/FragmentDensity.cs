// Authoring settings for Voronoi sites in source mesh space, before any skin deformation.
using System;
using UnityEngine;

namespace Yu5h1Lib
{
    /// <summary>Uniform preserves the original separated sampling. Random accepts the first suitable sample.</summary>
    public enum FragmentDistribution { Uniform = 0, Random = 1, Radial = 2 }

    /// <summary>Radius and minimum spacing are in source-local units. Zero spacing disables the minimum.</summary>
    [Serializable]
    public struct FragmentDensity
    {
        public FragmentDistribution Distribution;
        public Vector3 Center;
        [Min(0)] public float Radius;
        [Range(0, 1)] public float Concentration;
        [Min(0)] public float MinSpacing;

        /// <summary>Relative influence over distance divided by radius. An empty curve falls linearly from one to zero.</summary>
        public AnimationCurve Falloff;

        /// <summary>Concentrate smaller cells near a bind-space point while retaining coverage of the entire mesh.</summary>
        public static FragmentDensity Radial(Vector3 center, float radius) => new()
        {
            Distribution = FragmentDistribution.Radial,
            Center = center,
            Radius = radius,
            Concentration = .8f,
            Falloff = AnimationCurve.Linear(0, 1, 1, 0)
        };
    }
}
