// One stage-local Motion solver shares its floor, impulse upload and asynchronous pose readback across pools.
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using UnityEngine;
using UnityEngine.Rendering;

namespace Yu5h1Lib
{
    /// <summary>Hosts four-point rigid debris. Only Prepare creates a solver or allocates graphics resources.</summary>
    [DisallowMultipleComponent]
    public sealed class FragmentParticleWorld : MonoBehaviour, IParticleExtension
    {
        private const string ShaderName = "Yu5h1LibFragmentParticles";
        [SerializeField, Min(1)] private int capacity;
        [SerializeField] private BoxCollider floor;
        [SerializeField] private bool interpolateColliders;
        [SerializeField] private bool stabilizeRigidContacts;
        [SerializeField] private bool sweepPlateContacts;
        [SerializeField, Min(0f)] private float damping;
        [SerializeField] private bool settleOnStaticPlates;

        [StructLayout(LayoutKind.Sequential)]
        private struct FragmentImpulse
        {
            internal const int Stride = 32;
            internal Vector4 velocityAndStart, spinAndGroup;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct FragmentPose
        {
            internal const int Stride = 32;
            internal Vector4 positionAndGroup;
            internal Quaternion rotation;
        }

        private ParticleWorld solver;
        private ParticleBoxCollider proxy;
        private ComputeShader shader;
        private ComputeBuffer impulses, poses;
        private int apply, collect, count;
        private bool dirty, failed;
        private FragmentParticleBody[] bodies;
        private FragmentImpulse[] inputs;
        private PoseRequest[] requests;
        private ParticleEntityRequest[] refit;
        private List<ParticleEntity> replacements;

        public int Capacity => bodies?.Length ?? capacity;
        public BoxCollider Floor => floor;
        public bool InterpolateColliders => interpolateColliders;
        public bool StabilizeRigidContacts => stabilizeRigidContacts;
        public bool SweepPlateContacts => sweepPlateContacts;
        public float Damping => damping;
        public bool SettleOnStaticPlates => settleOnStaticPlates;
        public int ReservedCount => solver ? solver.UsedRigidGroups : 0;
        public int ActiveCount => solver ? solver.ActiveParticleCount / FragmentParticleBody.Members : 0;
        public int StepCount => solver ? solver.StepCount : 0;
        public int ReadbackStep { get; private set; }
        /// <summary>Number of parked four-point layouts replaced after a skin changed size.</summary>
        public int RefitCount { get; private set; }
        public string LastError { get; private set; }
        public bool Ready => !failed && isActiveAndEnabled && solver && solver.isActiveAndEnabled &&
            floor && floor.enabled && !floor.isTrigger && floor.gameObject.activeInHierarchy &&
            proxy && proxy.BoundWorld == solver;

        /// <summary>Stores the common budget, floor and optional collider interpolation for this stage.</summary>
        public bool Configure(int capacity, BoxCollider floor, bool interpolateColliders = false)
            => Configure(capacity, floor, interpolateColliders, false, false);

        /// <summary>Chooses contact handling before the first successful preparation of this world.</summary>
        public bool Configure(int capacity, BoxCollider floor, bool interpolateColliders,
            bool stabilizeRigidContacts, bool sweepPlateContacts, float damping = 0f, bool settleOnStaticPlates = false)
        {
            if (solver) return Fail("A prepared fragment world cannot be reconfigured.");
            if (capacity < 1 || !floor) return Fail("A positive fragment capacity and a floor box are required.");
            if (!float.IsFinite(damping) || damping < 0f) return Fail("Damping must be finite and non-negative.");
            this.capacity = capacity;
            this.floor = floor;
            this.interpolateColliders = interpolateColliders;
            this.stabilizeRigidContacts = stabilizeRigidContacts;
            this.sweepPlateContacts = sweepPlateContacts;
            this.damping = damping;
            this.settleOnStaticPlates = settleOnStaticPlates;
            LastError = null;
            return true;
        }

        /// <summary>After repositioning a pooled floor, start its next step from the new pose without sweeping the reset.</summary>
        public void MarkFloorTeleported()
        {
            if (proxy) proxy.MarkTeleported();
        }

        /// <summary>Checks the GPU path before any fragment group can be acquired or its source hidden.</summary>
        public bool Prepare()
        {
            if (failed) return false;
            if (Ready) return true;
            if (!Application.isPlaying || !isActiveAndEnabled || capacity < 1)
                return Fail("Particle fragments require an enabled, configured world in Play mode.");
            if (!floor || !floor.enabled || floor.isTrigger || !floor.gameObject.activeInHierarchy ||
                floor.gameObject.scene != gameObject.scene)
                return Fail("Assign an enabled, solid floor box in the fragment world's scene.");
            if (solver) return Fail("The fragment solver or floor proxy is unavailable.");
            if (!SystemInfo.supportsComputeShaders || !SystemInfo.supportsAsyncGPUReadback)
                return Fail("Particle fragments require compute shaders and asynchronous GPU readback.");
            if (HasImplicitBindings())
                return Fail("Assign an explicit ParticleWorld to other particle sources and colliders before preparing fragments.");
            try
            {
                if (!ResourcesUtility.TryInstantiateFromResources(out shader, ShaderName))
                    return Fail($"Missing Resources/{ShaderName}.compute.");
                shader.hideFlags = HideFlags.HideAndDontSave;
                apply = shader.FindKernel("ApplyImpulses");
                collect = shader.FindKernel("CollectPoses");
                if (!shader.IsSupported(apply) || !shader.IsSupported(collect))
                    throw new InvalidOperationException("The fragment compute kernels are unavailable.");
                CreateSolver();
                if (!solver.TryBind(shader, apply) || proxy.BoundWorld != solver)
                    throw new InvalidOperationException("Could not bind the fragment GPU solver or its floor.");
                bodies = new FragmentParticleBody[capacity];
                inputs = new FragmentImpulse[capacity];
                impulses = new ComputeBuffer(capacity, FragmentImpulse.Stride);
                poses = new ComputeBuffer(capacity, FragmentPose.Stride);
                requests = new[] { new PoseRequest(this), new PoseRequest(this), new PoseRequest(this) };
                if (!solver.RegisterExtension(this, out string error))
                    throw new InvalidOperationException(error);
                LastError = null;
                return true;
            }
            catch (Exception error)
            {
                ReleaseResources();
                return Fail(error.Message);
            }
        }

        /// <summary>Adding a world must not redirect or disconnect existing implicit bindings in loaded scenes.</summary>
        private static bool HasImplicitBindings()
        {
            foreach (var source in ObjectUtility.FindObjects<PhysicsParticle>())
                if (!source.World) return true;
            foreach (var emitter in ObjectUtility.FindObjects<ParticleEmitter>())
                if (!emitter.World) return true;
            foreach (var collider in ObjectUtility.FindObjects<ParticleCollider>())
                if (!collider.World) return true;
            foreach (var target in ObjectUtility.FindObjects<ParticleMotionTarget>())
                if (!target.World) return true;
            foreach (var volume in ObjectUtility.FindObjects<ParticleVolume>())
                if (!volume.World) return true;
            return false;
        }

        private void CreateSolver()
        {
            var host = new GameObject("Fragment solver");
            host.SetActive(false);
            host.transform.SetParent(transform, false);
            solver = host.AddComponent<ParticleWorld>();
            solver.Capacity.particles = checked(capacity * FragmentParticleBody.Members);
            solver.Capacity.constraints = 0;
            solver.Capacity.rigidGroups = capacity;
            solver.Settings.substeps = 8;
            solver.Settings.gravity = Physics.gravity;
            solver.Settings.groundMask = 0;
            solver.Settings.interpolateColliders = interpolateColliders;
            solver.Settings.stabilizeRigidContacts = stabilizeRigidContacts;
            solver.Settings.sweepPlateContacts = sweepPlateContacts;
            solver.Settings.damping = damping;
            solver.Settings.settleOnStaticPlates = settleOnStaticPlates;
            host.SetActive(true);

            var shape = new GameObject("Fragment floor");
            shape.SetActive(false);
            shape.transform.SetParent(floor.transform, false);
            shape.transform.localPosition = floor.center;
            shape.transform.localScale = floor.size;
            proxy = shape.AddComponent<ParticleBoxCollider>();
            proxy.World = solver;
            shape.SetActive(true);
        }

        private bool Fail(string error)
        {
            LastError = error;
            return false;
        }

        internal FragmentParticleBody Rent(Transform piece)
        {
            if (!Ready) throw new InvalidOperationException(LastError ?? "The fragment world is not ready.");
            if (ReservedCount >= Capacity)
                throw new InvalidOperationException($"All {Capacity} particle fragment slots are reserved.");
            var body = new FragmentParticleBody(this, solver, piece);
            bodies[body.Group] = body;
            return body;
        }

        internal void Forget(int group) => bodies[group] = null;
        internal void InvalidateInputs() => dirty = true;

        /// <summary>
        ///   Validate while the old slot still exists. A parked slot releases exactly four particles
        ///   and one rigid group, so the replacement fits even at capacity. A failed allocation
        ///   invalidates the lease and the normal stage rollback discards it before commit.
        /// </summary>
        internal bool TryRefit(FragmentParticleBody body, Vector3 size, float mass, ref ParticleEntity entity, out string error)
        {
            error = "Only an intact, parked fragment can change its particle layout.";
            if (!body.Intact || body.Active || bodies[body.Group] != body) return false;
            refit ??= new[] { new ParticleEntityRequest() };
            if (!FragmentParticleBody.Layout(refit[0], size, mass, out error)) return false;
            replacements ??= new List<ParticleEntity>(1);
            replacements.Clear();
            Forget(body.Group);
            entity.Release();
            if (solver.Allocate(refit, replacements, ParticleAllocationMode.AllOrNothing, out error) != 1)
                return false;
            entity = replacements[0];
            bodies[entity.RigidGroups.start] = body;
            ++RefitCount;
            return true;
        }

        ParticleExtensionStage IParticleExtension.Stage => ParticleExtensionStage.PostStep;
        ParticleExtensionWrites IParticleExtension.Writes => ParticleExtensionWrites.Velocities;

        /// <summary>Launches and pushes are consumed once, after queued resets and before the first substep.</summary>
        void IParticleExtension.Prepare(ParticleExtensionContext context)
        {
            if (!dirty || !Ready) return;
            count = 0;
            foreach (var body in bodies)
            {
                if (body == null || !body.Active) continue;
                body.ConsumeImpulse(out inputs[count].velocityAndStart, out inputs[count].spinAndGroup);
                count++;
            }
            dirty = false;
            if (count == 0) return;
            impulses.SetData(inputs, 0, 0, count);
            Dispatch(context, apply);
        }

        /// <summary>Bound the number of pending requests and skip a sample if all slots are in flight.</summary>
        void IParticleExtension.Execute(ParticleExtensionContext context)
        {
            if (count == 0 || !Ready) return;
            foreach (var request in requests)
            {
                if (request.Pending) continue;
                Dispatch(context, collect);
                request.Submit(context.Step);
                break;
            }
        }

        private void Dispatch(ParticleExtensionContext context, int kernel)
        {
            context.Bind(shader, kernel);
            shader.SetInt("_FragmentCount", count);
            shader.SetBuffer(kernel, "_FragmentImpulses", impulses);
            if (kernel == collect) shader.SetBuffer(kernel, "_FragmentPoses", poses);
            ParticleExtensionContext.Dispatch(shader, kernel, count);
        }

        private sealed class PoseRequest
        {
            private readonly FragmentParticleWorld owner;
            private readonly Action<AsyncGPUReadbackRequest> completed;
            private int step;
            internal bool Pending { get; private set; }

            internal PoseRequest(FragmentParticleWorld owner)
            {
                this.owner = owner;
                completed = Complete;
            }

            internal void Submit(int step)
            {
                this.step = step;
                Pending = true;
                AsyncGPUReadback.Request(owner.poses, owner.count * FragmentPose.Stride, 0, completed);
            }

            private void Complete(AsyncGPUReadbackRequest request)
            {
                Pending = false;
                if (!owner || !owner.Ready || owner.ReadbackStep >= step) return;
                if (request.hasError)
                {
                    owner.failed = true;
                    owner.Fail("The fragment GPU pose readback failed.");
                    return;
                }
                var data = request.GetData<FragmentPose>();
                for (int i = 0; i < data.Length; i++)
                {
                    var pose = data[i];
                    int group = (int)pose.positionAndGroup.w;
                    owner.bodies[group]?.ApplyPose(step, pose.positionAndGroup, pose.rotation);
                }
                owner.ReadbackStep = step;
            }
        }

        private void OnEnable()
        {
            if (solver) solver.enabled = true;
            if (proxy) proxy.enabled = true;
        }

        private void OnDisable()
        {
            if (proxy) proxy.enabled = false;
            if (solver) solver.enabled = false;
        }

        private void OnDestroy() => ReleaseResources();

        private void ReleaseResources()
        {
            if (proxy)
            {
                proxy.enabled = false;
                Destroy(proxy.gameObject);
                proxy = null;
            }
            if (solver)
            {
                solver.UnregisterExtension(this);
                solver.enabled = false;
                Destroy(solver.gameObject);
                solver = null;
            }
            impulses?.Release();
            poses?.Release();
            impulses = poses = null;
            if (shader) Destroy(shader);
            shader = null;
        }
    }
}
