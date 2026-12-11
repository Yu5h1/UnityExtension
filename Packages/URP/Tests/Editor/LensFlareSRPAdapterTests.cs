using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering;

namespace Yu5h1Lib.Tests
{
    /// <summary>
    /// The URP flare adapter is registered by the editor bootstrap and lets common's
    /// <see cref="LightAddon"/> drive a real <see cref="LensFlareComponentSRP"/>.
    /// </summary>
    public class LensFlareSRPAdapterTests
    {
        private GameObject _root;
        private Light _light;
        private LensFlareComponentSRP _flare;

        [SetUp]
        public void SetUp()
        {
            _root = new GameObject("flame light");
            _light = _root.AddComponent<Light>();
            _flare = _root.AddComponent<LensFlareComponentSRP>();
        }

        [TearDown]
        public void TearDown()
        {
            Object.DestroyImmediate(_root);
        }

        [Test]
        public void BootstrapRegistersTheAdapter()
        {
            Assert.That(AdapterFactory<Component>.Adapters.TryGetValue(typeof(IFlareOps), out var types), Is.True);
            Assert.That(types, Does.Contain(typeof(LensFlareComponentSRP)));
            Assert.That(AdapterFactory<Component>.TryCreate(_flare, out IFlareOps ops), Is.True);
            Assert.That(ops, Is.InstanceOf<LensFlareSRPAdapter>());
        }

        [Test]
        public void AdapterReadsAndWritesIntensity()
        {
            var ops = AdapterFactory<Component>.Create<IFlareOps>(_flare);
            _flare.intensity = 0.25f;
            Assert.That(ops.intensity, Is.EqualTo(0.25f));
            ops.intensity = 2f;
            Assert.That(_flare.intensity, Is.EqualTo(2f));
        }

        [Test]
        public void LightAddonDrivesTheFlare()
        {
            _light.intensity = 2f;
            var addon = _root.AddComponent<LightAddon>();
            addon.referenceLightIntensity = 4f;
            addon.maxIntensity = 3f;
            addon.flareTarget = _flare;
            Assert.That(_flare.intensity, Is.EqualTo(1.5f).Within(1e-5f));

            _light.enabled = false;
            addon.Sync();
            Assert.That(_flare.intensity, Is.EqualTo(0f));
        }
    }
}
