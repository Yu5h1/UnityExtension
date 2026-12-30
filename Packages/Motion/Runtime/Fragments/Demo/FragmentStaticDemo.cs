// Swap two Editor-baked static models on the same renderer, fragment effect and particle world.
using System;
using UnityEngine;

namespace Yu5h1Lib
{
    /// <summary>Switches a sealed vessel and a basalt stone between two required fragment groups.</summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(FragmentEffect), typeof(MeshRenderer), typeof(MeshFilter))]
    public sealed class FragmentStaticDemo : MonoBehaviour
    {
        [SerializeField, HideInInspector] private FragmentGroupSettings basaltMain, basaltDetail;
        [SerializeField, HideInInspector] private Material[] basaltExterior;
        [SerializeField, HideInInspector] private FragmentData generatedMain, generatedDetail;
        [SerializeField, HideInInspector] private FragmentCutPair vesselVoronoi, basaltVoronoi;
        [SerializeField, HideInInspector] private FragmentVariant[] basaltImpacts = Array.Empty<FragmentVariant>();
        private FragmentVariant[] vesselImpacts;
        private FragmentCutPair vessel, basalt;
        private Material[] vesselExterior;
        private Action hideSource;
        private bool striking;
        private Ray? lastRay;
        private FragmentLabControls controls;

        public FragmentEffect Effect { get; private set; }
        public MeshRenderer Source { get; private set; }
        public FragmentCrateMode Mode { get; private set; }
        public FragmentCutMethod CutMethod { get; private set; }
        public bool HasVoronoi { get; private set; }
        public bool HasImpactVariants => HasVoronoi && Effect.Variants.Length > 0;
        public FragmentPlayback Playback { get; private set; }
        public bool IsBroken => Playback.IsActive;
        public string ModelName { get; private set; } = "Vessel";
        public string LastError { get; private set; }
        public bool ShowControls { get; set; } = true;

#if UNITY_EDITOR
        /// <summary>The active model belongs to the effect. Save only the alternate recipe on the demo.</summary>
        public void SetBasalt(FragmentGroupSettings main, FragmentGroupSettings detail, Material[] exterior)
        {
            basaltMain = main;
            basaltDetail = detail;
            basaltExterior = exterior;
        }

        /// <summary>Store the alternate model's impact sets alongside its original pair of groups.</summary>
        public void SetBasaltImpacts(FragmentVariant[] variants) => basaltImpacts = variants;

        /// <summary>Record the generated defaults so custom edits keep their own recipe and controls.</summary>
        public void SetVoronoi(FragmentGroupSettings[] ceramic, FragmentGroupSettings[] stone)
        {
            var effect = GetComponent<FragmentEffect>();
            generatedMain = effect.Data;
            generatedDetail = effect.AdditionalGroups[0].Data;
            vesselVoronoi = new FragmentCutPair(ceramic[0], ceramic[1]);
            basaltVoronoi = new FragmentCutPair(stone[0], stone[1]);
            FragmentCutPair.SetBudget(effect);
        }
#endif

        private void Awake()
        {
            Effect = GetComponent<FragmentEffect>();
            Source = GetComponent<MeshRenderer>();
            hideSource = () => Source.enabled = false;
            Effect.OnRecycled.AddListener(OnRecycled);
            if (HasBothGroups())
            {
                vessel = FragmentCutPair.Capture(Effect);
                vesselImpacts = Effect.Variants;
                basalt = new FragmentCutPair(basaltMain, basaltDetail);
                vesselExterior = Source.sharedMaterials;
                HasVoronoi = generatedMain == vessel.Main.Data && generatedDetail == vessel.Detail.Data &&
                    vessel.Matches(GetComponent<MeshFilter>().sharedMesh) && basalt.Matches(basalt.Mesh) &&
                    vesselVoronoi.Matches(vessel.Mesh) && basaltVoronoi.Matches(basalt.Mesh);
                Mode = Effect.Motion != vessel.Detail.Motion ? FragmentCrateMode.Hybrid :
                    Effect.Motion == FragmentMotion.PhysicsParticles ? FragmentCrateMode.PhysicsParticles :
                    FragmentCrateMode.Rigidbody;
            }
            controls = new FragmentLabControls(Select, Strike, Push, Replay, ResetObject, DrawModels, SelectCut, StrikeAtScreen);
        }

        private void OnDisable()
        {
            if (Source) ResetObject();
        }

        private void OnDestroy()
        {
            if (Effect) Effect.OnRecycled.RemoveListener(OnRecycled);
        }

        private void OnRecycled(int id, FragmentEnd reason)
        {
            if (id != Playback.Id || reason == FragmentEnd.SceneUnloaded) return;
            Playback = default;
            if (Source) Source.enabled = true;
        }

        private bool HasBothGroups() => Effect && Effect.Source == Source && Effect.Data &&
            Effect.AdditionalGroups.Length == 1 &&
            Effect.AdditionalGroups[0] is { Enabled: true, Optional: false } detail && detail.Data;

        /// <summary>Return an active performance before replacing the model. Keep the selected physics mode.</summary>
        public bool SelectModel(string name) => SelectRecipe(name, CutMethod);

        /// <summary>Swap the current model's pre-baked partition without touching its physics selection.</summary>
        public bool SelectCut(FragmentCutMethod method)
        {
            if (striking) return false;
            if (method == CutMethod)
            {
                if (IsBroken && lastRay.HasValue) ResetObject();
                return true;
            }
            if (!HasVoronoi || method is not (FragmentCutMethod.Parallel or FragmentCutMethod.Voronoi))
                return Fail("Choose a baked cut from the generated static sample.");
            return SelectRecipe(ModelName, method);
        }

        private bool SelectRecipe(string name, FragmentCutMethod method)
        {
            if (striking) return false;
            if (name != "Vessel" && name != "Basalt") return Fail("Choose Vessel or Basalt.");
            bool stone = name == "Basalt";
            var original = stone ? basalt : vessel;
            var pair = method == FragmentCutMethod.Parallel ? original : stone ? basaltVoronoi : vesselVoronoi;
            var mesh = original.Mesh;
            var exterior = stone ? basaltExterior : vesselExterior;
            var filter = GetComponent<MeshFilter>();
            if (!pair.Matches(mesh) || exterior == null || exterior.Length != mesh.subMeshCount ||
                (method != CutMethod && filter.sharedMesh != mesh))
                return Fail("Rebuild the sample to restore both models.");
            ResetObject();
            if (name == ModelName && method == CutMethod) return true;
            if (name != ModelName)
            {
                filter.sharedMesh = mesh;
                Source.sharedMaterials = exterior;
                Effect.Variants = stone ? basaltImpacts : vesselImpacts;
            }
            pair.Apply(Effect, Mode);
            ModelName = name;
            CutMethod = method;
            return true;
        }

        /// <summary>Change the motion of both required groups without replacing any source object.</summary>
        public bool Select(FragmentCrateMode mode)
        {
            if (striking) return false;
            if (mode != FragmentCrateMode.Rigidbody && mode != FragmentCrateMode.PhysicsParticles &&
                mode != FragmentCrateMode.Hybrid) return Fail("Select Rigidbody, Physics Particles or Hybrid.");
            if (!HasBothGroups()) return Fail("Rebuild the sample to restore both groups.");
            ResetObject();
            Mode = mode;
            FragmentCutPair.SetMode(Effect, mode);
            return true;
        }

        public bool PrepareComparison()
        {
            if (striking || IsBroken) return Fail("Reset the sample before prewarming.");
            if (!HasBothGroups()) return Fail("Both groups must be present and required.");
            LastError = null;
            return Effect.Prepare() || Fail(Effect.LastError);
        }

        public bool Strike() => Strike(null);

        /// <summary>Hit the nearest visible surface of the current model and play its closest pre-cut set.</summary>
        public bool StrikeAt(Ray ray) => HasImpactVariants && Strike(ray);

        /// <summary>Accept screen pixels from the bottom left, ignoring the sample's controls.</summary>
        public bool StrikeAtScreen(Vector2 pixel) =>
            FragmentLabControls.TryRay(pixel, LastError, out var ray) && StrikeAt(ray);

        private bool Strike(Ray? ray)
        {
            if (striking || IsBroken) return false;
            if (!HasBothGroups()) return Fail("Check the model and both groups.");
            LastError = null;
            striking = true;
            try
            {
                var hit = new FragmentHit(Source.bounds.center + new Vector3(.08f, -.12f, -.06f), Vector3.up)
                {
                    velocity = Vector3.up * .8f,
                    angularVelocity = new Vector3(1.25f, .32f, 2.1f)
                };
                FragmentPlayback playback;
                bool played = ray.HasValue
                    ? Effect.TryPlayNearest(ray.Value, ref hit, out playback, hideSource)
                    : Effect.TryPlay(hit, out playback, hideSource);
                if (!played || !playback.IsActive)
                {
                    if (!played && ray.HasValue && Effect.LastError == null) return false;
                    Source.enabled = true;
                    return Fail(Effect.LastError ?? "The hit was cancelled.");
                }
                lastRay = ray;
                Playback = playback;
                return true;
            }
            finally { striking = false; }
        }

        public int Push() => Playback.Push(Vector3.up * 3.5f);

        public bool Replay()
        {
            if (striking) return false;
            var ray = IsBroken ? lastRay : null;
            ResetObject();
            return Strike(ray);
        }

        public void ResetObject()
        {
            if (striking) return;
            Playback.Cancel();
            Playback = default;
            Source.enabled = true;
            LastError = null;
        }

        private bool Fail(string message)
        {
            LastError = message;
            return false;
        }

        private void LateUpdate() => controls.UpdateView(IsBroken);

        private void DrawModels(float x, float y)
        {
            if (controls.Button(x + 14, y, 130, "Vessel", ModelName == "Vessel")) SelectModel("Vessel");
            if (controls.Button(x + 150, y, 130, "Basalt", ModelName == "Basalt")) SelectModel("Basalt");
        }

        private void OnGUI()
        {
            if (!ShowControls || !Effect) return;
            bool ceramic = ModelName == "Vessel";
            controls.Draw(Effect, Mode, IsBroken, HasBothGroups(), LastError,
                ceramic ? "VESSEL   /   Fragment lab" : "BASALT   /   Fragment lab",
                ceramic ? "STATIC MESH     /     GLAZE  +  CLAY" : "STATIC MESH     /     ROCK  +  MINERAL",
                IsBroken ? "Released" : "Assembled", 1f, HasVoronoi ? CutMethod : null);
        }
    }
}
