using System;

namespace Yu5h1Lib.EditorExtension
{
    /// <summary>One damped sinusoid of a struck body.</summary>
    [Serializable]
    public class ImpactMode
    {
        public float hz;
        /// <summary>Seconds for this mode to fall by 60 dB.</summary>
        public float decay;
        public float gain;
    }

    /// <summary>How one strength of strike excites the body.</summary>
    [Serializable]
    public class ImpactStrike
    {
        /// <summary>Duration of the contact force pulse. Shorter excites higher modes, so it sounds harder.</summary>
        public float contactMs;
        /// <summary>Level of the broadband contact noise relative to the modes.</summary>
        public float noise;
    }

    /// <summary>Numbers describing how one material sounds when struck.</summary>
    [Serializable]
    public class ImpactSoundRecipe
    {
        public string name;
        public int seed;
        public float seconds;
        public ImpactMode[] modes;
        public float noiseDecay;
        public float noiseLowHz;
        public float noiseHighHz;
        public ImpactStrike light;
        public ImpactStrike heavy;
        public int variants;
    }

    /// <summary>A set of recipes that are generated together.</summary>
    [Serializable]
    public class ImpactSoundRecipeSet
    {
        public int sampleRate;
        public ImpactSoundRecipe[] sounds;
    }

    /// <summary>
    ///   Renders struck-body sounds as a bank of damped sinusoids driven by a short force pulse, plus filtered
    ///   contact noise. The same recipe, strength and variant always give the same samples.
    /// </summary>
    public static class ImpactSoundSynth
    {
        private const float PeakLevel = 0.7f;
        private const float FrequencyJitter = 0.035f;
        private const float DecayJitter = 0.15f;
        private const float GainJitter = 0.35f;
        private const float FadeSeconds = 0.01f;

        public static float[] Render(ImpactSoundRecipe recipe, bool heavy, int variant, int sampleRate)
        {
            ImpactStrike strike = heavy ? recipe.heavy : recipe.light;
            var random = new Random(recipe.seed * 1000 + variant * 2 + (heavy ? 1 : 0));
            int length = (int)(recipe.seconds * sampleRate);
            float[] excitation = Excite(strike, recipe, random, sampleRate);
            var output = new float[length];

            foreach (ImpactMode mode in recipe.modes)
            {
                float hz = mode.hz * Jitter(random, FrequencyJitter);
                float decay = mode.decay * Jitter(random, DecayJitter);
                float gain = mode.gain * Jitter(random, GainJitter);
                if (hz >= sampleRate * 0.45f) continue;
                Resonate(output, excitation, hz, decay, gain * PulseResponse(hz, strike.contactMs), sampleRate);
            }

            for (int i = 0; i < excitation.Length && i < length; i++)
            {
                output[i] += excitation[i] * strike.noise;
            }

            Finish(output, sampleRate);
            return output;
        }

        /// <summary>A half-cosine pulse carries less energy above the inverse of its own duration.</summary>
        private static float PulseResponse(float hz, float contactMs)
        {
            float ratio = hz * contactMs * 0.001f;
            return 1f / (1f + ratio * ratio);
        }

        private static float[] Excite(ImpactStrike strike, ImpactSoundRecipe recipe, Random random, int sampleRate)
        {
            float contact = strike.contactMs * 0.001f;
            int length = (int)((contact + recipe.noiseDecay) * sampleRate) + 1;
            var noise = new float[length];
            float low = 0f;
            float high = 0f;
            float lowStep = Step(recipe.noiseLowHz, sampleRate);
            float highStep = Step(recipe.noiseHighHz, sampleRate);
            for (int i = 0; i < length; i++)
            {
                float time = i / (float)sampleRate;
                float rise = Math.Min(1f, time / Math.Max(contact * 0.5f, 1f / sampleRate));
                float envelope = rise * (float)Math.Pow(10.0, -3.0 * time / recipe.noiseDecay);
                float white = (float)(random.NextDouble() * 2.0 - 1.0);
                low += (white - low) * lowStep;
                high += (low - high) * highStep;
                noise[i] = (low - high) * envelope;
            }
            return noise;
        }

        private static float Step(float hz, int sampleRate)
        {
            return 1f - (float)Math.Exp(-2.0 * Math.PI * hz / sampleRate);
        }

        private static void Resonate(float[] output, float[] excitation, float hz, float decay, float gain, int sampleRate)
        {
            double radius = Math.Pow(10.0, -3.0 / (decay * sampleRate));
            double angle = 2.0 * Math.PI * hz / sampleRate;
            double feedback = 2.0 * radius * Math.Cos(angle);
            double damping = radius * radius;
            double scale = gain * Math.Sin(angle);
            double previous = 0.0;
            double current = 0.0;
            for (int i = 0; i < output.Length; i++)
            {
                double next = feedback * current - damping * previous;
                if (i == 0) next += scale;
                previous = current;
                current = next;
                output[i] += (float)previous;
            }
        }

        private static float Jitter(Random random, float amount)
        {
            return 1f + ((float)random.NextDouble() * 2f - 1f) * amount;
        }

        private static void Finish(float[] output, int sampleRate)
        {
            float peak = 0f;
            for (int i = 0; i < output.Length; i++) peak = Math.Max(peak, Math.Abs(output[i]));
            if (peak <= 0f) return;
            int fade = (int)(FadeSeconds * sampleRate);
            for (int i = 0; i < output.Length; i++)
            {
                float tail = Math.Min(1f, (output.Length - 1 - i) / (float)fade);
                output[i] *= PeakLevel / peak * tail;
            }
        }

        /// <summary>16-bit mono PCM WAV.</summary>
        public static byte[] ToWav(float[] samples, int sampleRate)
        {
            var bytes = new byte[44 + samples.Length * 2];
            WriteText(bytes, 0, "RIFF");
            WriteInt(bytes, 4, bytes.Length - 8);
            WriteText(bytes, 8, "WAVE");
            WriteText(bytes, 12, "fmt ");
            WriteInt(bytes, 16, 16);
            WriteShort(bytes, 20, 1);
            WriteShort(bytes, 22, 1);
            WriteInt(bytes, 24, sampleRate);
            WriteInt(bytes, 28, sampleRate * 2);
            WriteShort(bytes, 32, 2);
            WriteShort(bytes, 34, 16);
            WriteText(bytes, 36, "data");
            WriteInt(bytes, 40, samples.Length * 2);
            for (int i = 0; i < samples.Length; i++)
            {
                float clamped = Math.Max(-1f, Math.Min(1f, samples[i]));
                WriteShort(bytes, 44 + i * 2, (short)Math.Round(clamped * 32767f));
            }
            return bytes;
        }

        private static void WriteText(byte[] bytes, int offset, string text)
        {
            for (int i = 0; i < text.Length; i++) bytes[offset + i] = (byte)text[i];
        }

        private static void WriteShort(byte[] bytes, int offset, short value)
        {
            bytes[offset] = (byte)value;
            bytes[offset + 1] = (byte)(value >> 8);
        }

        private static void WriteInt(byte[] bytes, int offset, int value)
        {
            for (int i = 0; i < 4; i++) bytes[offset + i] = (byte)(value >> (i * 8));
        }
    }
}
