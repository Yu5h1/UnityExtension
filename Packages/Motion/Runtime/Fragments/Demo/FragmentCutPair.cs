// A demo swaps both required groups together while its renderer and physics world stay in place.
using System;
using UnityEngine;

namespace Yu5h1Lib
{
    /// <summary>One baked partition for a single model and cut method.</summary>
    [Serializable]
    internal struct FragmentCutPair
    {
        public FragmentGroupSettings Main, Detail;

        internal FragmentCutPair(FragmentGroupSettings main, FragmentGroupSettings detail)
        {
            Main = main;
            Detail = detail;
        }

        internal static FragmentCutPair Capture(FragmentEffect effect)
        {
            var main = new FragmentGroupSettings { Data = effect.Data };
#if UNITY_EDITOR
            main.PiecesRoot = effect.PiecesRoot;
#endif
            return new FragmentCutPair(main, effect.AdditionalGroups[0]);
        }

        internal Mesh Mesh => Main?.Data ? Main.Data.SourceAsset as Mesh : null;

        internal bool Matches(Mesh mesh) => mesh && Mesh == mesh &&
            Main is { Enabled: true, Optional: false } &&
            Detail is { Enabled: true, Optional: false } && Detail.Data &&
            Detail.Data != Main.Data && Detail.Data.SourceAsset == mesh;

        internal void Apply(FragmentEffect effect, FragmentCrateMode mode)
        {
            effect.Data = Main.Data;
#if UNITY_EDITOR
            effect.PiecesRoot = Main.PiecesRoot;
#endif
            effect.AdditionalGroups = new[] { Detail };
            SetBudget(effect);
            SetMode(effect, mode);
        }

        /// <summary>Only one impact partition or one ordinary cut is active at a time.</summary>
        internal static void SetBudget(FragmentEffect effect)
        {
            int budget = effect.Data.PieceCount + effect.AdditionalGroups[0].Data.PieceCount;
            foreach (var variant in effect.Variants)
                if (variant != null && variant.Main && variant.Detail)
                    budget = Mathf.Max(budget, variant.Main.PieceCount + variant.Detail.PieceCount);
            effect.SetPool(1, 1, 1, budget);
        }

        internal static void SetMode(FragmentEffect effect, FragmentCrateMode mode)
        {
            effect.Motion = mode == FragmentCrateMode.PhysicsParticles
                ? FragmentMotion.PhysicsParticles : FragmentMotion.Physics3D;
            effect.AdditionalGroups[0].Motion = mode == FragmentCrateMode.Rigidbody
                ? FragmentMotion.Physics3D : FragmentMotion.PhysicsParticles;
        }
    }
}
