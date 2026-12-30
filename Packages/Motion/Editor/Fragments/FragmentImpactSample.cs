// Sample surface locations once on the generated meshes. The runtime selects a complete, saved partition.
using UnityEngine;

namespace Yu5h1Lib.EditorExtension
{
    /// <summary>Five contact zones in the visible face of Kiln or the undeformed mesh of Vector.</summary>
    internal sealed class FragmentImpactSample
    {
        private readonly Vector3[] centers;
        private readonly FragmentDensity density;
        private readonly int target;
        internal readonly FragmentVariant[] Variants;

        internal FragmentImpactSample(string folder, Renderer renderer, Material inside, int seed)
        {
            bool animated = renderer is SkinnedMeshRenderer;
            var mesh = animated ? ((SkinnedMeshRenderer)renderer).sharedMesh : renderer.GetComponent<MeshFilter>().sharedMesh;
            var anchors = animated ? Character() : Kiln(mesh.name == "Basalt");
            centers = new Vector3[anchors.Length];
            for (int i = 0; i < centers.Length; ++i)
                centers[i] = FragmentEffect.ProjectCutCenter(mesh, anchors[i].point);
            target = animated ? 44 : 16;
            density = FragmentDensity.Radial(centers[0], animated ? .26f : mesh.name == "Basalt" ? .70f : .55f);
            density.Concentration = animated ? 1f : mesh.name == "Basalt" ? .8f : .9f;
            Variants = FragmentCutAuthoring.BakeVariants(renderer, inside, target, folder, seed, density, centers);
            for (int i = 0; i < Variants.Length; ++i) Variants[i].Label = anchors[i].name;
        }

        internal void Assign(FragmentEffect effect)
        {
            effect.Variants = Variants;
            effect.SetCutCenters(centers, density, target);
        }

        private static (string name, Vector3 point)[] Character() => new[]
        {
            ("Chest", new Vector3(0f, 1.24f, .145f)),
            ("Head", new Vector3(0f, 1.55f, .12f)),
            ("Left arm", new Vector3(-.32f, 1.05f, .065f)),
            ("Right arm", new Vector3(.32f, 1.05f, .065f)),
            ("Leg", new Vector3(.095f, .49f, .065f))
        };

        private static (string name, Vector3 point)[] Kiln(bool stone)
        {
            var front = new Vector3(3.22f, 0f, 2.65f).normalized;
            var side = Vector3.Cross(front, Vector3.up);
            var middle = Vector3.up * .85f;
            var shoulder = middle + front * (stone ? .50f : .40f);
            return new[]
            {
                ("Center", middle + front * (stone ? .67f : .58f)),
                ("Top", Vector3.up * 1.35f + front * (stone ? .52f : .31f)),
                ("Base", Vector3.up * .34f + front * (stone ? .64f : .47f)),
                ("Left", shoulder - side * .44f),
                ("Right", shoulder + side * .44f)
            };
        }
    }
}
