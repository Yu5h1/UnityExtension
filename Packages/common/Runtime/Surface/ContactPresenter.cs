using System;
using System.Collections.Generic;
using UnityEngine;

namespace Yu5h1Lib
{
    /// <summary>
    ///   Turns reported contacts into sound and particles. It drops slow contacts, keeps the strongest report of
    ///   each pair, spaces repeats of a pair and caps how many sounds play at once. Nothing it does feeds back into
    ///   physics or rules.
    ///   A repeat of a pair plays inside the interval only when it would be heard as louder, so that what was heard
    ///   last stays within three decibels of the strongest strike.
    /// </summary>
    [DefaultExecutionOrder(100)]
    public class ContactPresenter : SingletonBehaviour<ContactPresenter>
    {
        /// <summary>What one presented contact produced.</summary>
        public struct Presentation
        {
            public SurfaceContact Contact;
            public bool Heavy;
            public AudioClip FirstClip;
            public AudioClip SecondClip;
            public float FirstVolume;
            public float SecondVolume;
            public int Sparks;
            public int Debris;
        }

        private class Loop
        {
            public UnityEngine.Object Body;
            public AudioClip Clip;
            public AudioSource Voice;
            public float Target;
            public int Frame;
        }

        private struct Played
        {
            public SurfaceContact Contact;
            public bool Heavy;
            public float Time;
        }

        [SerializeField, Inline, Tooltip("Used for a side without a Surface marker.")]
        private SurfaceProfile _defaultSurface;
        [SerializeField, Tooltip("Burst emitted when two hard surfaces strike.")]
        private ParticleSystem _sparks;

        [Header("Gating")]
        [SerializeField, Min(0f)] private float _minSpeed = 0.5f;
        [SerializeField, Min(0f)] private float _pairInterval = 0.08f;
        [SerializeField, Min(1f), Tooltip("A repeat within the interval plays anyway when it carries this many times the " +
            "energy, or when it is the first of them to reach the heavy clips.")]
        private float _overrideEnergyRatio = 2f;
        [SerializeField, Min(1)] private int _maxVoices = 24;

        [Header("Loudness and pitch")]
        [SerializeField, Min(0.001f), Tooltip("Energy in joules that plays at full volume.")]
        private float _referenceEnergy = 60f;
        [SerializeField] private float _minVolumeDb = -40f;
        [SerializeField] private float _maxVolumeDb;
        [SerializeField] private Vector2 _pitchRange = new Vector2(0.8f, 1.25f);
        [SerializeField, Min(0.01f), Tooltip("Distance up to which a voice keeps its full volume.")]
        private float _fullVolumeDistance = 3f;
        [SerializeField, Min(0f), Tooltip("Energy times the softer hardness from which the heavy clips are used.")]
        private float _heavyEnergy = 6f;

        [Header("Footfalls")]
        [SerializeField, Min(0f), Tooltip("Energy of a footfall from which the heavy step clips are used.")]
        private float _heavyStepEnergy = 2f;
        [SerializeField, Tooltip("Loudest a footfall can be. Kept under a light strike so that steps never cover a hit.")]
        private float _maxStepVolumeDb = -21f;
        [SerializeField, Min(0.001f), Tooltip("Energy in joules at which a footfall reaches its surface's own volume.")]
        private float _stepReferenceEnergy = 2300f;
        [SerializeField, Min(0f), Tooltip("Decibels a footfall gains for ten times the energy. Flatter than the ten of other contacts, so that a slow step is still heard beside a fast one.")]
        private float _stepDecibelsPerDecade = 5f;
        [SerializeField, Min(0f)] private float _stepDebrisEnergy = 0.3f;
        [SerializeField, Min(0f), Tooltip("Particles a footfall on a splashing surface throws for the square root of its energy, on top of what even the lightest throws.")]
        private float _splashPerRootJoule = 4f;
        [SerializeField, Min(1), Tooltip("Voices kept for footfalls, apart from those of other contacts.")]
        private int _maxStepVoices = 8;

        [Header("Sliding")]
        [SerializeField, Min(0), Tooltip("Sliding loops heard at once; a louder one takes the place of the quietest.")]
        private int _maxSlideVoices = 6;
        [SerializeField, Min(0.01f), Tooltip("Sliding speed at which a loop plays at its surface's own volume.")]
        private float _slideReferenceSpeed = 3f;
        [SerializeField, Tooltip("Loudest a sliding loop can be. Kept under strikes.")]
        private float _maxSlideVolumeDb = -12f;
        [SerializeField, Min(0.001f)] private float _slideRiseSeconds = 0.05f;
        [SerializeField, Min(0.001f)] private float _slideFallSeconds = 0.2f;

        [Header("Particles")]
        [SerializeField, Range(0f, 1f)] private float _sparkHardness = 0.8f;
        [SerializeField, Min(0f)] private float _sparkEnergy = 5f;
        [SerializeField, Min(0f)] private float _sparksPerJoule = 1f;
        [SerializeField, Min(0)] private int _maxSparks = 24;
        [SerializeField, Min(0f)] private float _debrisEnergy = 2f;
        [SerializeField, Min(0f)] private float _debrisPerJoule = 0.6f;
        [SerializeField, Min(0)] private int _maxDebris = 16;

        private readonly List<SurfaceContact> _pending = new List<SurfaceContact>();
        private readonly List<Played> _recent = new List<Played>();
        private readonly List<AudioSource> _voices = new List<AudioSource>();
        private readonly List<AudioSource> _stepVoices = new List<AudioSource>();
        private readonly List<AudioSource> _slideVoices = new List<AudioSource>();
        private readonly List<Loop> _loops = new List<Loop>();
        private readonly Dictionary<ParticleSystem, ParticleSystem> _emitters = new Dictionary<ParticleSystem, ParticleSystem>();
        private readonly Dictionary<AudioClip[], int> _lastClips = new Dictionary<AudioClip[], int>();

        public event Action<Presentation> Presented;

        public ParticleSystem Sparks { get => _sparks; set => _sparks = value; }
        public int MaxVoices { get => _maxVoices; set => _maxVoices = value; }
        public IReadOnlyList<AudioSource> Voices => _voices;
        public IReadOnlyList<AudioSource> StepVoices => _stepVoices;
        public IReadOnlyList<AudioSource> SlideVoices => _slideVoices;
        public int MaxSlideVoices { get => _maxSlideVoices; set => _maxSlideVoices = value; }

        protected override void OnInstantiated()
        {
        }

        protected override void OnInitializing()
        {
        }

        /// <summary>Queues a contact; reports of one pair made before the next presentation merge into the strongest.</summary>
        public void Report(in SurfaceContact contact)
        {
            if (!isActiveAndEnabled || (!contact.Footfall && contact.Speed < _minSpeed)) return;

            for (int i = 0; i < _pending.Count; i++)
            {
                if (!_pending[i].IsSamePair(contact)) continue;
                if (contact.Energy > _pending[i].Energy) _pending[i] = contact;
                return;
            }
            _pending.Add(contact);
        }

        /// <summary>
        /// Presents at once a contact that was already gated where it was measured, such as one heard on another
        /// machine: no speed limit, no merging and no pair interval.
        /// </summary>
        public void PresentNow(in SurfaceContact contact)
        {
            if (isActiveAndEnabled && TryDescribe(contact, out var first, out var second, out float softer, out bool heavy))
            {
                Present(contact, first, second, softer, heavy);
            }
        }

        /// <summary>
        /// Keeps the sliding loops of a body going for this frame. The first side is the sliding body; each side with
        /// a sliding clip answers with its own loop. A loop that is not asked for again fades out.
        /// </summary>
        public void Slide(in SurfaceContact contact)
        {
            if (!isActiveAndEnabled || !TryDescribe(contact, out var first, out var second, out _, out _)) return;
            Sustain(first, contact.FirstMass, contact);
            if (second != first) Sustain(second, contact.FirstMass, contact);
        }

        /// <summary>Cuts a body's sliding loops at once, for one that was picked up, moved or switched off.</summary>
        public void StopSlide(UnityEngine.Object body)
        {
            for (int i = _loops.Count - 1; i >= 0; i--)
            {
                if (_loops[i].Body == body) End(i);
            }
        }

        private void Sustain(SurfaceProfile profile, float mass, in SurfaceContact contact)
        {
            if (profile == null || profile.SlideClip == null || contact.Speed <= 0f) return;

            float decibels = profile.VolumeDb + 20f * Mathf.Log10(contact.Speed / _slideReferenceSpeed);
            float volume = Mathf.Pow(10f, Mathf.Clamp(decibels, _minVolumeDb, _maxSlideVolumeDb) / 20f);
            Loop loop = null;
            foreach (Loop playing in _loops)
            {
                if (playing.Body == contact.First && playing.Clip == profile.SlideClip) loop = playing;
            }
            if (loop == null)
            {
                AudioSource voice = TakeSlideVoice(volume);
                if (voice == null) return;
                loop = new Loop { Body = contact.First, Clip = profile.SlideClip, Voice = voice };
                _loops.Add(loop);
                voice.clip = profile.SlideClip;
                voice.loop = true;
                voice.volume = 0f;
                voice.time = UnityEngine.Random.Range(0f, profile.SlideClip.length * 0.9f);
                voice.Play();
            }

            loop.Target = volume;
            loop.Frame = Time.frameCount;
            loop.Voice.transform.position = contact.Point;
            loop.Voice.pitch = mass > 0f
                ? Mathf.Clamp(Mathf.Pow(mass / profile.ReferenceMass, -1f / 3f), _pitchRange.x, _pitchRange.y)
                : 1f;
        }

        private AudioSource TakeSlideVoice(float volume)
        {
            foreach (AudioSource voice in _slideVoices)
            {
                if (!_loops.Exists(loop => loop.Voice == voice)) return voice;
            }
            if (_slideVoices.Count < _maxSlideVoices)
            {
                AudioSource voice = NewVoice("Slide Voice");
                _slideVoices.Add(voice);
                return voice;
            }

            int quietest = -1;
            for (int i = 0; i < _loops.Count; i++)
            {
                if (quietest < 0 || _loops[i].Target < _loops[quietest].Target) quietest = i;
            }
            if (quietest < 0 || _loops[quietest].Target >= volume) return null;
            AudioSource taken = _loops[quietest].Voice;
            End(quietest);
            return taken;
        }

        private void FadeLoops()
        {
            float loudest = Mathf.Pow(10f, _maxSlideVolumeDb / 20f);
            for (int i = _loops.Count - 1; i >= 0; i--)
            {
                Loop loop = _loops[i];
                if (loop.Body == null)
                {
                    End(i);
                    continue;
                }
                bool asked = Time.frameCount - loop.Frame <= 1;
                float target = asked ? loop.Target : 0f;
                float seconds = target > loop.Voice.volume ? _slideRiseSeconds : _slideFallSeconds;
                loop.Voice.volume = Time.deltaTime > 0f
                    ? Mathf.MoveTowards(loop.Voice.volume, target, loudest * Time.deltaTime / seconds)
                    : 0f;
                if (!asked && loop.Voice.volume <= 0f) End(i);
            }
        }

        private void End(int index)
        {
            AudioSource voice = _loops[index].Voice;
            if (voice != null) voice.Stop();
            _loops.RemoveAt(index);
        }

        private void OnDisable()
        {
            for (int i = _loops.Count - 1; i >= 0; i--) End(i);
        }

        private bool TryDescribe(
            in SurfaceContact contact,
            out SurfaceProfile first,
            out SurfaceProfile second,
            out float softer,
            out bool heavy)
        {
            first = contact.FirstSurface != null ? contact.FirstSurface : _defaultSurface;
            second = contact.SecondSurface != null ? contact.SecondSurface : _defaultSurface;
            softer = 0f;
            heavy = false;
            if (first == null && second == null) return false;

            softer = Mathf.Min(Hardness(first, second), Hardness(second, first));
            heavy = contact.Footfall
                ? contact.Energy >= _heavyStepEnergy
                : contact.Energy * softer >= _heavyEnergy;
            return true;
        }

        private void LateUpdate()
        {
            float now = Time.time;
            _recent.RemoveAll(played => now - played.Time >= _pairInterval);
            for (int i = 0; i < _pending.Count; i++)
            {
                SurfaceContact contact = _pending[i];
                if (!TryDescribe(contact, out var first, out var second, out float softer, out bool heavy) ||
                    IsRepeat(contact, heavy)) continue;
                _recent.Add(new Played { Contact = contact, Heavy = heavy, Time = now });
                Present(contact, first, second, softer, heavy);
            }
            _pending.Clear();
            FadeLoops();
        }

        private bool IsRepeat(in SurfaceContact contact, bool heavy)
        {
            for (int i = 0; i < _recent.Count; i++)
            {
                if (_recent[i].Contact.IsSamePair(contact) && (_recent[i].Heavy || !heavy) &&
                    contact.Energy < _recent[i].Contact.Energy * _overrideEnergyRatio)
                {
                    return true;
                }
            }
            return false;
        }

        private void Present(
            in SurfaceContact contact,
            SurfaceProfile first,
            SurfaceProfile second,
            float softer,
            bool heavy)
        {
            float energy = contact.Energy;
            var presentation = new Presentation { Contact = contact, Heavy = heavy };

            presentation.FirstClip = Voice(first, contact.FirstMass, contact, presentation.Heavy, null, out presentation.FirstVolume);
            presentation.SecondClip = Voice(second, contact.SecondMass, contact, presentation.Heavy, presentation.FirstClip, out presentation.SecondVolume);

            if (contact.Footfall)
            {
                if (second != null && second.StepDebris != null)
                {
                    float amount = second.Splash > 0
                        ? second.Splash + Mathf.Sqrt(energy) * _splashPerRootJoule
                        : energy >= _stepDebrisEnergy ? energy * _debrisPerJoule : 0f;
                    presentation.Debris = Emit(second.StepDebris, contact, amount, _maxDebris);
                }
                Presented?.Invoke(presentation);
                return;
            }

            if (_sparks != null && softer >= _sparkHardness && energy >= _sparkEnergy &&
                (first != null && first.Sparks || second != null && second.Sparks))
            {
                presentation.Sparks = Emit(_sparks, contact, energy * _sparksPerJoule, _maxSparks);
            }
            if (energy >= _debrisEnergy)
            {
                if (first != null && first.Debris != null)
                {
                    presentation.Debris += Emit(first.Debris, contact, energy * _debrisPerJoule, _maxDebris);
                }
                if (second != null && second.Debris != null && (first == null || second.Debris != first.Debris))
                {
                    presentation.Debris += Emit(second.Debris, contact, energy * _debrisPerJoule, _maxDebris);
                }
            }
            Presented?.Invoke(presentation);
        }

        private static float Hardness(SurfaceProfile side, SurfaceProfile other)
        {
            return side != null ? side.Hardness : other.Hardness;
        }

        private AudioClip Voice(
            SurfaceProfile profile,
            float mass,
            in SurfaceContact contact,
            bool heavy,
            AudioClip taken,
            out float volume)
        {
            volume = 0f;
            if (profile == null) return null;
            AudioClip[] clips = contact.Footfall
                ? heavy ? profile.HeavyStepClips : profile.StepClips
                : heavy ? profile.HeavyClips : profile.LightClips;
            AudioClip clip = Pick(clips, taken);
            if (clip == null) return null;

            float reference = contact.Footfall ? _stepReferenceEnergy : _referenceEnergy;
            float perDecade = contact.Footfall ? _stepDecibelsPerDecade : 10f;
            float decibels = profile.VolumeDb + perDecade * Mathf.Log10(Mathf.Max(contact.Energy, 0.0001f) / reference);
            float loudest = contact.Footfall ? _maxStepVolumeDb : _maxVolumeDb;
            volume = Mathf.Pow(10f, Mathf.Clamp(decibels, _minVolumeDb, loudest) / 20f);
            AudioSource voice = contact.Footfall
                ? TakeVoice(_stepVoices, _maxStepVoices, volume)
                : TakeVoice(_voices, _maxVoices, volume);
            if (voice == null)
            {
                volume = 0f;
                return null;
            }

            voice.transform.position = contact.Point;
            voice.clip = clip;
            voice.volume = volume;
            voice.pitch = mass > 0f
                ? Mathf.Clamp(Mathf.Pow(mass / profile.ReferenceMass, -1f / 3f), _pitchRange.x, _pitchRange.y)
                : 1f;
            voice.Play();
            return clip;
        }

        /// <summary>Varies the clip from one contact to the next, and between two sides that share a profile.</summary>
        private AudioClip Pick(AudioClip[] clips, AudioClip taken)
        {
            if (clips == null || clips.Length == 0) return null;
            int index = UnityEngine.Random.Range(0, clips.Length);
            _lastClips.TryGetValue(clips, out int last);
            for (int step = 0; step < clips.Length - 1 && (index == last - 1 || clips[index] == taken); step++)
            {
                index = (index + 1) % clips.Length;
            }
            _lastClips[clips] = index + 1;
            return clips[index];
        }

        private AudioSource TakeVoice(List<AudioSource> pool, int limit, float volume)
        {
            AudioSource quietest = null;
            for (int i = 0; i < pool.Count; i++)
            {
                if (!pool[i].isPlaying) return pool[i];
                if (quietest == null || pool[i].volume < quietest.volume) quietest = pool[i];
            }

            if (pool.Count < limit)
            {
                AudioSource voice = NewVoice("Contact Voice");
                pool.Add(voice);
                return voice;
            }

            if (quietest == null || quietest.volume >= volume) return null;
            quietest.Stop();
            return quietest;
        }

        private AudioSource NewVoice(string name)
        {
            var holder = new GameObject(name);
            holder.transform.SetParent(transform, false);
            var voice = holder.AddComponent<AudioSource>();
            voice.playOnAwake = false;
            voice.spatialBlend = 1f;
            voice.dopplerLevel = 0f;
            voice.rolloffMode = AudioRolloffMode.Logarithmic;
            voice.minDistance = _fullVolumeDistance;
            return voice;
        }

        private int Emit(ParticleSystem source, in SurfaceContact contact, float amount, int max)
        {
            int count = Mathf.Min(max, Mathf.CeilToInt(amount));
            if (count <= 0) return 0;
            if (!_emitters.TryGetValue(source, out ParticleSystem emitter) || emitter == null)
            {
                emitter = Instantiate(source, transform);
                _emitters[source] = emitter;
            }
            Vector3 normal = contact.Normal.sqrMagnitude > 0f ? contact.Normal : Vector3.up;
            emitter.transform.SetPositionAndRotation(contact.Point, Quaternion.LookRotation(normal));
            emitter.Emit(count);
            return count;
        }
    }
}
