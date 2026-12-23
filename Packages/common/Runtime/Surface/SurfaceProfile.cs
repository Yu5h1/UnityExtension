using UnityEngine;

namespace Yu5h1Lib
{
    /// <summary>
    ///   How one kind of surface sounds and what it throws off when it takes part in a contact. Each side of a
    ///   contact answers with its own profile, so no pairing table between surfaces exists.
    /// </summary>
    public class SurfaceProfile : ScriptableObject
    {
        [SerializeField, Range(0f, 1f), Tooltip("The softer side of a contact decides how sharp it sounds and whether it sparks.")]
        private float _hardness = 1f;
        [SerializeField, Min(0.001f), Tooltip("Mass the clips were made for, in kilograms. Heavier objects play lower.")]
        private float _referenceMass = 1f;
        [SerializeField, Tooltip("Added to the loudness of every contact, in decibels.")]
        private float _volumeDb;
        [SerializeField] private AudioClip[] _lightClips;
        [SerializeField] private AudioClip[] _heavyClips;
        [SerializeField, Tooltip("A foot set down softly. Leave empty for a side that makes no step sound of its own.")]
        private AudioClip[] _stepClips;
        [SerializeField, Tooltip("A foot set down hard, and a body landing.")]
        private AudioClip[] _heavyStepClips;
        [SerializeField, Tooltip("Looped while something slides or rolls with this side. Leave empty for a side that makes no such sound.")]
        private AudioClip _slideClip;
        [SerializeField, Tooltip("Burst emitted by a footfall with enough energy. Leave empty for ground that raises nothing.")]
        private ParticleSystem _stepDebris;
        [SerializeField, Min(0), Tooltip("For a liquid: particles even the lightest footfall throws, more following the harder it lands. 0 leaves a light footfall clean.")]
        private int _splash;
        [SerializeField, Tooltip("Burst emitted on contacts with enough energy. Leave empty for a surface that sheds nothing.")]
        private ParticleSystem _debris;
        [SerializeField, Tooltip("Whether a hard enough contact with another hard surface throws sparks.")]
        private bool _sparks;

        public float Hardness { get => _hardness; set => _hardness = value; }
        public float ReferenceMass { get => _referenceMass; set => _referenceMass = value; }
        public float VolumeDb { get => _volumeDb; set => _volumeDb = value; }
        public AudioClip[] LightClips { get => _lightClips; set => _lightClips = value; }
        public AudioClip[] HeavyClips { get => _heavyClips; set => _heavyClips = value; }
        public AudioClip[] StepClips { get => _stepClips; set => _stepClips = value; }
        public AudioClip[] HeavyStepClips { get => _heavyStepClips; set => _heavyStepClips = value; }
        public AudioClip SlideClip { get => _slideClip; set => _slideClip = value; }
        public ParticleSystem StepDebris { get => _stepDebris; set => _stepDebris = value; }
        public int Splash { get => _splash; set => _splash = value; }
        public ParticleSystem Debris { get => _debris; set => _debris = value; }
        public bool Sparks { get => _sparks; set => _sparks = value; }
    }
}
