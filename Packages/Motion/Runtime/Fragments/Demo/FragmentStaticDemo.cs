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
        private FragmentGroupSettings vesselMain, vesselDetail;
        private Material[] vesselExterior;
        private Action hideSource;
        private bool striking;
        private FragmentLabControls controls;

        public FragmentEffect Effect { get; private set; }
        public MeshRenderer Source { get; private set; }
        public FragmentCrateMode Mode { get; private set; }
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
#endif

        private void Awake()
        {
            Effect = GetComponent<FragmentEffect>();
            Source = GetComponent<MeshRenderer>();
            hideSource = () => Source.enabled = false;
            Effect.OnRecycled.AddListener(OnRecycled);
            if (HasBothGroups())
            {
                vesselMain = new FragmentGroupSettings { Data = Effect.Data };
#if UNITY_EDITOR
                vesselMain.PiecesRoot = Effect.PiecesRoot;
#endif
                vesselDetail = Effect.AdditionalGroups[0];
                vesselExterior = Source.sharedMaterials;
                Mode = Effect.Motion != vesselDetail.Motion ? FragmentCrateMode.Hybrid :
                    Effect.Motion == FragmentMotion.PhysicsParticles ? FragmentCrateMode.PhysicsParticles :
                    FragmentCrateMode.Rigidbody;
            }
            controls = new FragmentLabControls(Select, Strike, Push, Replay, ResetObject, DrawModels);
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
        public bool SelectModel(string name)
        {
            if (striking) return false;
            if (name != "Vessel" && name != "Basalt") return Fail("Choose Vessel or Basalt.");
            bool stone = name == "Basalt";
            var main = stone ? basaltMain : vesselMain;
            var detail = stone ? basaltDetail : vesselDetail;
            var exterior = stone ? basaltExterior : vesselExterior;
            if (main?.Data == null || detail?.Data == null || main.Data.SourceAsset is not Mesh mesh ||
                !mesh || detail.Data.SourceAsset != mesh || exterior == null || exterior.Length != mesh.subMeshCount)
                return Fail("Rebuild the sample to restore both models.");
            ResetObject();
            if (name == ModelName) return true;
            GetComponent<MeshFilter>().sharedMesh = mesh;
            Source.sharedMaterials = exterior;
            Effect.Data = main.Data;
#if UNITY_EDITOR
            Effect.PiecesRoot = main.PiecesRoot;
#endif
            Effect.AdditionalGroups = new[] { detail };
            Effect.SetPool(1, 1, 1, main.Data.PieceCount + detail.Data.PieceCount);
            ModelName = name;
            return Select(Mode);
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
            Effect.Motion = mode == FragmentCrateMode.PhysicsParticles
                ? FragmentMotion.PhysicsParticles : FragmentMotion.Physics3D;
            Effect.AdditionalGroups[0].Motion = mode == FragmentCrateMode.Rigidbody
                ? FragmentMotion.Physics3D : FragmentMotion.PhysicsParticles;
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
                IsBroken ? "Released" : "Assembled", 1f);
        }
    }
}
