using UnityEngine;

namespace Yu5h1Lib
{
    /// <summary>
    /// Makes a lens flare follow this GameObject's <see cref="Light"/>, whatever drives the light
    /// (Timeline, Animator, script). Each frame the flare's intensity becomes
    /// <c>max(0, intensityCurve(light.intensity / referenceIntensity)) * maxFlareIntensity</c>, and 0 while
    /// the light is missing, disabled, outside the active hierarchy or at zero intensity.
    /// <para>The flare is any Component with a registered <see cref="IFlareOps"/> adapter; the render
    /// pipeline packages register their own (URP: <c>LensFlareComponentSRP</c> in com.yu5h1.urpextension),
    /// so this addon stays free of pipeline references. An empty, destroyed or unregistered flare is
    /// skipped and the light plays on untouched.</para>
    /// <para>The flare's own intensity becomes an output: set the brightness on
    /// <see cref="maxFlareIntensity"/>, since anything written on the flare is overwritten. Syncing runs in
    /// <c>LateUpdate</c>, after Timeline and Animator have written the light, and in Edit Mode as well so a
    /// Timeline preview shows the flare. Disabling this addon, or its GameObject, sets the flare to 0, and
    /// enabling it syncs at once, so a pooled object never shows the previous flare.</para>
    /// </summary>
    [ExecuteAlways]
    public class LightAddon : ComponentController<Light>
    {
        private const float MinReferenceIntensity = 0.0001f;

        [Tooltip("Flare that follows this light. It needs a registered flare adapter (URP: Lens Flare (SRP), from com.yu5h1.urpextension). Leave empty to leave flares alone.")]
        [SerializeField] private Component flare;

        [Tooltip("Light intensity that maps to 1 on the curve's horizontal axis.")]
        [SerializeField, Min(MinReferenceIntensity)] private float referenceIntensity = 1f;

        [Tooltip("Maps light intensity ÷ reference intensity (horizontal) to a flare factor (vertical).")]
        [SerializeField] private AnimationCurve intensityCurve = AnimationCurve.Linear(0f, 0f, 1f, 1f);

        [Tooltip("Flare intensity when the curve gives 1.")]
        [SerializeField, Min(0f)] private float maxFlareIntensity = 1f;

        private Component resolvedFor;
        private IFlareOps flareOps;

        public Component flareTarget
        {
            get => flare;
            set { flare = value; Sync(); }
        }

        public float referenceLightIntensity
        {
            get => referenceIntensity;
            set => referenceIntensity = Mathf.Max(MinReferenceIntensity, value);
        }

        public AnimationCurve curve
        {
            get => intensityCurve;
            set => intensityCurve = value;
        }

        public float maxIntensity
        {
            get => maxFlareIntensity;
            set => maxFlareIntensity = Mathf.Max(0f, value);
        }

        /// <summary>The adapter for <see cref="flareTarget"/>, or null when there is nothing to drive.</summary>
        public IFlareOps flareAdapter => TryGetFlare(out var ops) ? ops : null;

        private Light sourceLight
        {
            get
            {
                if (!component)
                    Init(true);
                return component;
            }
        }

        private void Reset() => Init();

        private void OnEnable() => Sync();

        private void LateUpdate() => Sync();

        private void OnDisable()
        {
            if (TryGetFlare(out var ops))
                ops.intensity = 0f;
        }

        private void OnValidate()
        {
            if (isActiveAndEnabled)
                Sync();
        }

        /// <summary>The flare intensity the light currently calls for.</summary>
        public float EvaluateFlareIntensity()
        {
            var light = sourceLight;
            if (!light || !light.enabled || !light.gameObject.activeInHierarchy || light.intensity <= 0f)
                return 0f;
            var factor = intensityCurve.Evaluate(light.intensity / Mathf.Max(MinReferenceIntensity, referenceIntensity));
            return Mathf.Max(0f, factor) * maxFlareIntensity;
        }

        /// <summary>Writes the current flare intensity now instead of waiting for <c>LateUpdate</c>.</summary>
        public void Sync()
        {
            if (!TryGetFlare(out var ops))
                return;
            var value = EvaluateFlareIntensity();
            if (ops.intensity != value)
                ops.intensity = value;
        }

        /// <summary>
        /// Resolves the adapter once per flare reference and keeps it until the reference changes or the
        /// flare is destroyed. While the adapter registry is still empty (Edit Mode before the bootstrap
        /// has run) nothing is cached, so the next frame tries again instead of reporting a false miss.
        /// </summary>
        private bool TryGetFlare(out IFlareOps ops)
        {
            ops = null;
            if (!flare)
            {
                resolvedFor = null;
                flareOps = null;
                return false;
            }
            if (!ReferenceEquals(flare, resolvedFor))
            {
                if (AdapterFactory<Component>.Adapters.Count == 0)
                    return false;
                Resolve();
            }
            ops = flareOps;
            return ops != null;
        }

        private void Resolve()
        {
            resolvedFor = flare;
            flareOps = null;
            var type = flare.GetType();
            if (AdapterFactory<Component>.Adapters.TryGetValue(typeof(IFlareOps), out var types) &&
                types.Exists(t => t.IsAssignableFrom(type)) &&
                AdapterFactory<Component>.TryCreate(flare, out IFlareOps created))
            {
                flareOps = created;
                return;
            }
            Debug.LogWarning($"{nameof(LightAddon)} on '{name}': {type.Name} has no registered {nameof(IFlareOps)} adapter, so it does not follow the light. For Lens Flare (SRP), add com.yu5h1.urpextension to the project.", this);
        }
    }
}
