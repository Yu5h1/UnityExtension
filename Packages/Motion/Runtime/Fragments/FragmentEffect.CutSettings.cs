// Persist cutting controls in the authoring scene only. Players need just the baked variants.
#if UNITY_EDITOR
using System;
using UnityEngine;

namespace Yu5h1Lib
{
    public sealed partial class FragmentEffect
    {
        [SerializeField] private FragmentDensity _cutDensity = new()
        {
            Radius = .5f, Concentration = .8f, Falloff = AnimationCurve.Linear(0, 1, 1, 0)
        };
        [SerializeField] private Vector3[] _cutCenters = Array.Empty<Vector3>();
        [SerializeField, Min(2)] private int _variantPieces = 24;

        public FragmentDensity CutDensity => _cutDensity;
        public Vector3[] CutCenters => _cutCenters ?? Array.Empty<Vector3>();
        public int VariantPieces => _variantPieces;

        /// <summary>Configure the next impact bake without replacing the current groups.</summary>
        public void SetCutCenters(Vector3[] centers, FragmentDensity density, int targetPieces)
        {
            _cutCenters = centers == null ? Array.Empty<Vector3>() : (Vector3[])centers.Clone();
            _cutDensity = density;
            _variantPieces = targetPieces;
        }
    }
}
#endif
