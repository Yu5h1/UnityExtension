// Keep both partitions of a demo model together and size the shared world for every parked group.
using System;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace Yu5h1Lib.EditorExtension
{
    /// <summary>Generate the two switchable recipes from the same source, material and target count.</summary>
    internal sealed class FragmentCutSample
    {
        private const int Seed = 1234;
        private readonly Material inside;
        private readonly int target;
        internal readonly FragmentGroupSettings[] Parallel, Voronoi;
        internal readonly FragmentImpactSample Impact;

        internal FragmentCutSample(string folder, string model, Renderer source, Material inside, int target,
            FragmentParticleWorld world)
        {
            this.inside = inside;
            this.target = target;
            string cuts = ChildFolder(folder, model + " cuts");
            Parallel = Bake(FragmentCutMethod.Parallel);
            Voronoi = Bake(FragmentCutMethod.Voronoi);
            Impact = new FragmentImpactSample(cuts, source, inside, Seed);

            FragmentGroupSettings[] Bake(FragmentCutMethod method)
            {
                string parent = ChildFolder(cuts, method.ToString());
                var groups = FragmentCutAuthoring.Bake(source, inside, target, parent, method, Seed);
                groups[1].Motion = FragmentMotion.PhysicsParticles;
                groups[1].ParticleWorld = world;
                return groups;
            }
        }

        private static string ChildFolder(string parent, string name)
        {
            string path = $"{parent}/{name}";
            if (AssetDatabase.GUIDToAssetPath(AssetDatabase.CreateFolder(parent, name)) != path)
                throw new IOException($"Could not create {path}.");
            return path;
        }

        internal void SetRecipe(FragmentEffect effect)
        {
            effect.SetCutRecipe(FragmentCutMethod.Parallel, target, Seed, inside);
            Impact.Assign(effect);
        }

        /// <summary>Required GPU fragments keep their slots while parked, even after changing the model.</summary>
        internal static void Reserve(FragmentParticleWorld world, params FragmentCutSample[] models)
        {
            int count = 0, largest = 0;
            foreach (var model in models)
            {
                foreach (var group in model.Parallel) count += group.Data.PieceCount;
                foreach (var group in model.Voronoi) count += group.Data.PieceCount;
                foreach (var variant in model.Impact.Variants)
                    largest = Mathf.Max(largest, variant.Main.PieceCount + variant.Detail.PieceCount);
            }
            count += largest;
            if (count > world.Capacity && !world.Configure(count, world.Floor, world.InterpolateColliders,
                world.StabilizeRigidContacts, world.SweepPlateContacts, world.Damping, world.SettleOnStaticPlates))
                throw new InvalidOperationException(world.LastError);
        }
    }
}
