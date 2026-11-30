using System.Text.RegularExpressions;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using Yu5h1Lib.Common;

namespace Yu5h1Lib.Tests
{
    /// <summary>
    /// <see cref="LightAddon"/> against a stand-in flare registered through
    /// <see cref="AdapterRegistrationAttribute"/>, so the mapping and lifecycle are checked without a render
    /// pipeline. The URP adapter has its own tests in com.yu5h1.urpextension.
    /// </summary>
    public class LightAddonTests
    {
        private sealed class FakeFlare : MonoBehaviour
        {
            public float intensity = 1f;
        }

        private sealed class UnregisteredFlare : MonoBehaviour { }

        [AdapterRegistration(typeof(FakeFlare), typeof(IFlareOps))]
        private sealed class FakeFlareAdapter : OpsBase<FakeFlare>, IFlareOps
        {
            public FakeFlareAdapter(FakeFlare flare) : base(flare) { }

            public float intensity { get => c.intensity; set => c.intensity = value; }
        }

        private GameObject _root;
        private Light _light;
        private LightAddon _addon;
        private FakeFlare _flare;

        [SetUp]
        public void SetUp()
        {
            _root = new GameObject("flame light");
            _light = _root.AddComponent<Light>();
            _light.intensity = 1f;
            _flare = _root.AddComponent<FakeFlare>();
            _addon = _root.AddComponent<LightAddon>();
            _addon.referenceLightIntensity = 4f;
            _addon.maxIntensity = 3f;
            _addon.flareTarget = _flare;
        }

        [TearDown]
        public void TearDown()
        {
            Object.DestroyImmediate(_root);
        }

        [Test]
        public void EditorBootstrapRegistersAttributedAdapters()
        {
            Assert.That(AdapterFactory<Component>.Adapters.TryGetValue(typeof(IFlareOps), out var types), Is.True);
            Assert.That(types, Does.Contain(typeof(FakeFlare)));
            Assert.That(_addon.flareAdapter, Is.InstanceOf<FakeFlareAdapter>());
        }

        [Test]
        public void FlareFollowsCurveOfLightOverReference()
        {
            _light.intensity = 2f;
            _addon.Sync();
            Assert.That(_flare.intensity, Is.EqualTo(1.5f).Within(1e-5f));
        }

        [Test]
        public void CustomCurveShapesTheFlare()
        {
            _addon.curve = new AnimationCurve(new Keyframe(0f, 0f), new Keyframe(0.5f, 1f), new Keyframe(1f, 1f));
            _light.intensity = 2f;
            _addon.Sync();
            Assert.That(_flare.intensity, Is.EqualTo(3f).Within(1e-5f));
        }

        [Test]
        public void LightAboveReferenceHoldsTheCurveEnd()
        {
            _light.intensity = 40f;
            _addon.Sync();
            Assert.That(_flare.intensity, Is.EqualTo(3f).Within(1e-5f));
        }

        [Test]
        public void NegativeCurveOutputGivesZero()
        {
            _addon.curve = AnimationCurve.Linear(0f, -1f, 1f, -1f);
            _light.intensity = 2f;
            _addon.Sync();
            Assert.That(_flare.intensity, Is.EqualTo(0f));
        }

        [Test]
        public void ZeroLightIntensityGivesZero()
        {
            _light.intensity = 0f;
            _addon.Sync();
            Assert.That(_flare.intensity, Is.EqualTo(0f));
        }

        [Test]
        public void DisabledLightGivesZero()
        {
            _light.intensity = 2f;
            _light.enabled = false;
            _addon.Sync();
            Assert.That(_flare.intensity, Is.EqualTo(0f));
        }

        [Test]
        public void DisablingTheAddonZeroesTheFlare()
        {
            _light.intensity = 2f;
            _addon.Sync();
            _addon.enabled = false;
            Assert.That(_flare.intensity, Is.EqualTo(0f));
        }

        [Test]
        public void DeactivatingTheObjectZeroesTheFlare()
        {
            _light.intensity = 2f;
            _addon.Sync();
            _root.SetActive(false);
            Assert.That(_flare.intensity, Is.EqualTo(0f));
        }

        [Test]
        public void ReactivatingSyncsAtOnce()
        {
            _root.SetActive(false);
            _light.intensity = 4f;
            _root.SetActive(true);
            Assert.That(_flare.intensity, Is.EqualTo(3f).Within(1e-5f));
        }

        [Test]
        public void EmptyFlareLeavesTheLightAlone()
        {
            _addon.flareTarget = null;
            _light.intensity = 2f;
            Assert.DoesNotThrow(_addon.Sync);
            Assert.That(_addon.flareAdapter, Is.Null);
            Assert.That(_light.intensity, Is.EqualTo(2f));
        }

        [Test]
        public void DestroyedFlareIsSkipped()
        {
            Object.DestroyImmediate(_flare);
            _light.intensity = 2f;
            Assert.DoesNotThrow(_addon.Sync);
            Assert.That(_addon.flareAdapter, Is.Null);
            Assert.That(_light.intensity, Is.EqualTo(2f));
        }

        [Test]
        public void UnregisteredFlareWarnsOnceAndIsSkipped()
        {
            var other = _root.AddComponent<UnregisteredFlare>();
            LogAssert.Expect(LogType.Warning, new Regex("UnregisteredFlare has no registered IFlareOps adapter"));
            _addon.flareTarget = other;
            _addon.Sync();
            _addon.Sync();
            LogAssert.NoUnexpectedReceived();
            Assert.That(_addon.flareAdapter, Is.Null);
        }

        [Test]
        public void ReassignedFlareIsResolvedAgain()
        {
            var second = new GameObject("second flare").AddComponent<FakeFlare>();
            try
            {
                second.intensity = 7f;
                _light.intensity = 2f;
                _addon.flareTarget = second;
                Assert.That(second.intensity, Is.EqualTo(1.5f).Within(1e-5f));
            }
            finally
            {
                Object.DestroyImmediate(second.gameObject);
            }
        }
    }
}
