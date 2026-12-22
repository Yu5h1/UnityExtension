using System;
using System.Linq;
using NUnit.Framework;
using Yu5h1Lib.EditorExtension;

namespace Yu5h1Lib.Tests
{
    /// <summary>The offline impact sound tool: repeatable, never clipping and never starting or ending with a click.</summary>
    public class ImpactSoundSynthTests
    {
        private const int SampleRate = 44100;

        private static ImpactSoundRecipe Recipe() => new ImpactSoundRecipe
        {
            name = "test",
            seed = 7,
            seconds = 0.3f,
            modes = new[]
            {
                new ImpactMode { hz = 440f, decay = 0.2f, gain = 1f },
                new ImpactMode { hz = 1730f, decay = 0.08f, gain = 0.5f }
            },
            noiseDecay = 0.02f,
            noiseLowHz = 500f,
            noiseHighHz = 6000f,
            light = new ImpactStrike { contactMs = 1.2f, noise = 0.3f },
            heavy = new ImpactStrike { contactMs = 0.3f, noise = 0.8f },
            variants = 3
        };

        [Test]
        public void SameRecipeAndVariant_GiveTheSameSamples()
        {
            CollectionAssert.AreEqual(
                ImpactSoundSynth.Render(Recipe(), false, 1, SampleRate),
                ImpactSoundSynth.Render(Recipe(), false, 1, SampleRate));
        }

        [Test]
        public void VariantsAndStrengths_Differ()
        {
            float[] light = ImpactSoundSynth.Render(Recipe(), false, 0, SampleRate);
            CollectionAssert.AreNotEqual(light, ImpactSoundSynth.Render(Recipe(), false, 1, SampleRate));
            CollectionAssert.AreNotEqual(light, ImpactSoundSynth.Render(Recipe(), true, 0, SampleRate));
        }

        [Test]
        public void Output_HasHeadroomAndSilentEnds([Values(false, true)] bool heavy)
        {
            float[] samples = ImpactSoundSynth.Render(Recipe(), heavy, 0, SampleRate);

            Assert.AreEqual((int)(0.3f * SampleRate), samples.Length);
            Assert.AreEqual(0.7f, samples.Max(Math.Abs), 0.001f);
            Assert.AreEqual(0f, samples[0], 0.001f);
            Assert.AreEqual(0f, samples[samples.Length - 1], 0.001f);
        }

        [Test]
        public void Wav_IsSixteenBitMono()
        {
            byte[] wav = ImpactSoundSynth.ToWav(new[] { 0f, 0.5f, -1f }, SampleRate);

            Assert.AreEqual(44 + 6, wav.Length);
            Assert.AreEqual(1, BitConverter.ToInt16(wav, 22));
            Assert.AreEqual(SampleRate, BitConverter.ToInt32(wav, 24));
            Assert.AreEqual(16, BitConverter.ToInt16(wav, 34));
            Assert.AreEqual(-32767, BitConverter.ToInt16(wav, 48));
        }
    }
}
