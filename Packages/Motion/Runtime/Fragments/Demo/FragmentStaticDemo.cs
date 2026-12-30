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
        private FragmentCutPair vessel, basalt;
        private Material[] vesselExterior;
        private Action hideSource;
        private bool striking;
        private FragmentLabControls controls;

        public FragmentEffect Effect { get; private set; }
        public MeshRenderer Source { get; private set; }
        public FragmentCrateMode Mode { get; private set; }
        public FragmentCutMethod CutMethod { get; private set; }
        public bool HasVoronoi { get; private set; }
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

        /// <summary>Record the generated defaults so custom edits keep their own recipe and controls.</summary>
        public void SetVoronoi(FragmentGroupSettings[] ceramic, FragmentGroupSettings[] stone)
        {
            var effect = GetComponent<FragmentEffect>();
            generatedMain = effect.Data;
            generatedDetail = effect.AdditionalGroups[0].Data;
            vesselVoronoi = new FragmentCutPair(ceramic[0], ceramic[1]);
            basaltVoronoi = new FragmentCutPair(stone[0], stone[1]);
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
                basalt = new FragmentCutPair(basaltMain, basaltDetail);
                vesselExterior = Source.sharedMaterials;
                HasVoronoi = generatedMain == vessel.Main.Data && generatedDetail == vessel.Detail.Data &&
                    vessel.Matches(GetComponent<MeshFilter>().sharedMesh) && basalt.Matches(basalt.Mesh) &&
                    vesselVoronoi.Matches(vessel.Mesh) && basaltVoronoi.Matches(basalt.Mesh);
                Mode = Effect.Motion != vessel.Detail.Motion ? FragmentCrateMode.Hybrid :
                    Effect.Motion == FragmentMotion.PhysicsParticles ? FragmentCrateMode.PhysicsParticles :
                    FragmentCrateMode.Rigidbody;
            }
            controls = new FragmentLabControls(Select, Strike, Push, Replay, ResetObject, DrawModels, SelectCut);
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
            if (method == CutMethod) return true;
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

        public bool Strike()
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
                if (!Effect.TryPlay(hit, out var playback, hideSource) || !playback.IsActive)
                {
                    Source.enabled = true;
                    return Fail(Effect.LastError ?? "The hit was cancelled.");
                }
                Playback = playback;
                return true;
            }
            finally { striking = false; }
        }

        public int Push() => Playback.Push(Vector3.up * 3.5f);

        public bool Replay()
        {
            if (striking) return false;
            ResetObject();
            return Strike();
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
