// Density redistributes sites without changing source coverage, cap closure, or renderer semantics.
using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using Yu5h1Lib.EditorExtension;
using static Yu5h1Lib.Tests.FragmentGeometryTests;
using Object = UnityEngine.Object;
using Piece = Yu5h1Lib.EditorExtension.FragmentGeometry.Piece;

namespace Yu5h1Lib.Tests
{
    public sealed class FragmentDensityTests
    {
        private Mesh source;
        private readonly List<Piece> owned = new();

        [TearDown]
        public void CleanUp()
        {
            foreach (var piece in owned)
                if (piece.Mesh) Object.DestroyImmediate(piece.Mesh);
            owned.Clear();
            if (source) Object.DestroyImmediate(source);
        }

        private Piece[] Cut(FragmentDensity density, int count = 16, bool skinned = false)
        {
            var pieces = FragmentGeometry.CutVoronoi(source, count, skinned, 1234, density);
            owned.AddRange(pieces);
            return pieces;
        }

        private static void Compare(Piece[] a, Piece[] b)
        {
            Assert.AreEqual(a.Length, b.Length);
            for (int i = 0; i < a.Length; i++)
            {
                Assert.AreEqual(a[i].Center, b[i].Center);
                Assert.AreEqual(a[i].Volume, b[i].Volume);
                CollectionAssert.AreEqual(a[i].Mesh.vertices, b[i].Mesh.vertices);
                CollectionAssert.AreEqual(a[i].Mesh.triangles, b[i].Mesh.triangles);
            }
        }

        [Test]
        public void DefaultAndInactiveFieldsKeepTheOriginalPartition()
        {
            source = Voxels(Vector3.one, true, Vector3Int.zero);
            var original = FragmentGeometry.CutVoronoi(source, 16, false, 1234);
            owned.AddRange(original);
            Compare(original, Cut(default));
            var profile = FragmentDensity.Radial(Vector3.zero, .7f);
            profile.Concentration = 0;
            Compare(original, Cut(profile));
            profile.Concentration = 1;
            profile.Falloff = AnimationCurve.Linear(0, 0, 1, 0);
            Compare(original, Cut(profile));
            Compare(original, Cut(FragmentDensity.Radial(Vector3.left * 3, .5f)));
        }

        [Test]
        public void RandomUsesTheSeedAndSpacingAcrossBothRenderers()
        {
            source = Voxels(Vector3.one, true, Vector3Int.zero);
            var density = new FragmentDensity { Distribution = FragmentDistribution.Random, MinSpacing = .04f };
            var a = Cut(density);
            Compare(a, Cut(density, skinned: true));
            Assert.AreNotEqual(a[0].Volume, Cut(default)[0].Volume);
            Assert.AreEqual(1, a.Sum(p => p.Volume), 1e-5);
        }

        [TestCase(0f)]
        [TestCase(-.02f)]
        [TestCase(.5f)]
        public void EqualCountDistanceBandsGetCoarserAwayFromTheImpact(float depth)
        {
            source = Voxels(Vector3.one, true, Vector3Int.zero);
            var density = FragmentDensity.Radial(new Vector3(.47f, .52f, depth), .42f);
            var pieces = Cut(density, 30);
            Assert.AreEqual(30, pieces.Length);
            foreach (var piece in pieces)
                Assert.AreEqual(piece.Volume, CheckClosed(piece.Mesh), 1e-5);
            Assert.AreEqual(1, pieces.Sum(p => p.Volume), 1e-5);
            Compare(pieces, Cut(density, 30, true));
            var sorted = pieces.OrderBy(p => (p.Center - density.Center).sqrMagnitude).ToArray();
            double near = sorted.Take(10).Average(p => p.Volume);
            double middle = sorted.Skip(10).Take(10).Average(p => p.Volume);
            double far = sorted.Skip(20).Average(p => p.Volume);
            TestContext.WriteLine($"depth {depth}, mean volumes {near:G6}, {middle:G6}, {far:G6}");
            Assert.Less(near, middle);
            Assert.Less(middle, far);
            Assert.Less(near, far * .5);
        }

        [Test]
        public void MovingTheImpactTransfersSitesToTheOtherClosedShell()
        {
            source = Voxels(Vector3.one, true, Vector3Int.zero, new Vector3Int(3, 0, 0));
            var profile = FragmentDensity.Radial(new Vector3(.5f, .5f, 0), .7f);
            profile.Falloff = null;
            var left = Cut(profile, 20);
            profile.Center += Vector3.right * 3;
            var right = Cut(profile, 20);
            foreach (var pieces in new[] { left, right })
            {
                Assert.AreEqual(20, pieces.Length);
                Assert.AreEqual(1, pieces.Where(p => p.Center.x < 2).Sum(p => p.Volume), 1e-5);
                Assert.AreEqual(1, pieces.Where(p => p.Center.x > 2).Sum(p => p.Volume), 1e-5);
            }
            Assert.GreaterOrEqual(left.Count(p => p.Center.x < 2), 14);
            Assert.GreaterOrEqual(right.Count(p => p.Center.x > 2), 14);
        }

        [Test]
        public void InvalidOrUnsatisfiableDensityFailsBeforeMeshOutput()
        {
            source = Voxels(Vector3.one, true, Vector3Int.zero);
            Assert.Throws<ArgumentException>(() => Cut(FragmentDensity.Radial(Vector3.zero, 0)));
            Assert.Throws<ArgumentException>(() => Cut(FragmentDensity.Radial(Vector3.positiveInfinity, 1)));
            var profile = FragmentDensity.Radial(Vector3.zero, 1);
            profile.Concentration = float.NaN;
            Assert.Throws<ArgumentOutOfRangeException>(() => Cut(profile));
            profile.Concentration = .8f;
            profile.MinSpacing = -1;
            Assert.Throws<ArgumentOutOfRangeException>(() => Cut(profile));
            profile.MinSpacing = 2;
            var failure = Assert.Throws<InvalidOperationException>(() => Cut(profile));
            StringAssert.Contains("MinSpacing", failure.Message);
            Assert.IsEmpty(owned);
        }
    }
}
