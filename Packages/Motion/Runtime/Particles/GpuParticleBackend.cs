using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using UnityEngine;
using UnityEngine.Rendering;

namespace Yu5h1Lib
{
    /// <summary>
    ///   GPU solver behind a <see cref="ParticleWorld"/>, running its own copy of the compute
    ///   shader Resources/Yu5h1LibParticleSolver (which implements ParticleSolver 1.6.0) so worlds
    ///   never share uniform state. Extensions run inside its step and reach its particle buffers
    ///   through <see cref="IParticleDataBinder"/> (ParticleExtensions EXT-02, EXT-03). Storage is sized
    ///   from the world's capacity when the world is first enabled. Entity changes are written to
    ///   their own slots only, so other particles are never disturbed (ParticleWorld WORLD-06);
    ///   every kernel walks compact lists of the active particles, constraints and rigid groups,
    ///   rebuilt whenever entities are added, released, parked, put to sleep or resized (WORLD-10);
    ///   sleeping particles only join the neighbour structure as immovable contact partners
    ///   (ParticleExtensions EXT-13). State leaves the GPU only through asynchronous readback
    ///   (WORLD-14).
    /// </summary>
    internal sealed class GpuParticleBackend : IParticleBackend, IParticleDataBinder
    {
        const string ShaderName = "Yu5h1LibParticleSolver";
        const int Threads = 64;
        static readonly int PositionId = Shader.PropertyToID("_Position");
        static readonly int PreviousId = Shader.PropertyToID("_Previous");
        static readonly int VelocityId = Shader.PropertyToID("_Velocity");
        static readonly int MetaId = Shader.PropertyToID("_Meta");
        static readonly int ActiveParticlesId = Shader.PropertyToID("_ActiveParticles");
        static readonly int ActiveParticleCountId = Shader.PropertyToID("_ActiveParticleCount");
        static readonly int GroupsId = Shader.PropertyToID("_Groups");
        static readonly int MediaId = Shader.PropertyToID("_Media");
        static readonly int MediumCountId = Shader.PropertyToID("_MediumCount");
        static readonly int SleepPushId = Shader.PropertyToID("_SleepPush");
        static readonly int SimulationOriginId = Shader.PropertyToID("_SimulationOrigin");

        [StructLayout(LayoutKind.Sequential)]
        struct GpuMeta
        {
            public uint group;
            public uint category;
            public uint flags;
            public float radius;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct GpuConstraint
        {
            public int a;
            public int b;
            public float restLength;
            public float compliance;
            public float damping;
            public float breakForce;
            public uint broken;
            public uint padding;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct GpuGroup
        {
            public uint memberStart;
            public uint memberCount;
            public uint padding0;
            public uint padding1;
            public Vector4 rotation;
            public Vector4 centroid;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct GpuCollider
        {
            public uint shape;
            public uint mask;
            public uint settleOnPlate;
            public uint padding1;
            public Vector4 center;
            public Vector4 pointA;
            public Vector4 pointB;
            public Vector4 halfExtents;
            public Vector4 axisX;
            public Vector4 axisY;
            public Vector4 axisZ;
            public Vector4 linearVelocity;
            public Vector4 angularVelocity;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct GpuMedium
        {
            public Vector4 center;
            public Vector4 halfExtents;
            public Vector4 axisX;
            public Vector4 axisY;
            public Vector4 axisZ;
            public Vector4 flow;
            public Vector4 parameters;
        }

        sealed class Entity
        {
            public RangeInt particles;
            public RangeInt constraints;
            public RangeInt rigidGroups;
            public RangeInt members;
            public int group;
            public uint category;
            public bool parked;
            public bool sleeping;
            public ParticleEntityRequest rest;
        }

        static readonly string[] KernelNames =
        {
            "Predict", "ClearAccumulators", "SolveDistance", "SolveContacts", "ApplyAccumulated",
            "CollideShapes", "MatchRigidGroups", "UpdateVelocities", "ClearCells", "InsertCells",
            "ApplyMedia", "TransformRange", "TransformGroups", "UpdateConstraintParameters",
            "InsertSleepingCells", "PushSleepingByShapes", "RebaseParticles", "RebaseRigidGroups",
            "CollideSegments", "StabilizeRigidContacts"
        };

        readonly ComputeShader _shader;
        readonly int[] _kernels = new int[KernelNames.Length];
        readonly Dictionary<int, Entity> _entities = new Dictionary<int, Entity>();
        readonly ParticleRangeAllocator _memberSlots;
        readonly List<uint> _activeParticles = new List<uint>();
        readonly List<uint> _activeConstraints = new List<uint>();
        int _segmentCount;
        readonly List<uint> _activeGroups = new List<uint>();
        readonly List<uint> _sleepingParticles = new List<uint>();
        readonly List<ComputeBuffer> _buffers = new List<ComputeBuffer>();
        readonly ComputeBuffer _position;
        readonly ComputeBuffer _previous;
        readonly ComputeBuffer _velocity;
        readonly ComputeBuffer _meta;
        readonly ComputeBuffer _accumulated;
        readonly ComputeBuffer _accumulatedCount;
        readonly ComputeBuffer _activeParticleBuffer;
        readonly ComputeBuffer _activeConstraintBuffer;
        readonly ComputeBuffer _activeGroupBuffer;
        readonly ComputeBuffer _sleepingParticleBuffer;
        readonly ComputeBuffer _sleepPush;
        readonly ComputeBuffer _constraints;
        readonly ComputeBuffer _groups;
        readonly ComputeBuffer _groupMembers;
        readonly ComputeBuffer _groupOffsets;
        readonly ComputeBuffer _cellHead;
        readonly ComputeBuffer _cellNext;
        readonly ComputeBuffer _particleCell;
        readonly int _particleCapacity;
        readonly int _rigidGroupCapacity;
        readonly int _cellCount;
        ComputeBuffer _colliders;
        ComputeBuffer _media;
        ComputeBuffer _constraintStaging;
        GpuCollider[] _colliderData = Array.Empty<GpuCollider>();
#if UNITY_EDITOR
        internal enum SampleStage { Predicted, Collided, Matched, Stabilized, Velocity }

        /// <summary>Editor diagnostics may copy particle buffers between dispatches without a CPU wait.</summary>
        internal Action<int, SampleStage> SampleSubstep;

        /// <summary>Read a box from the most recent upload by its packed index, preserving the sampled axes.</summary>
        internal (Vector3 center, Vector3 right, Vector3 up) UploadedBox(int index)
        {
            GpuCollider pose = _colliderData[index];
            return (pose.center, pose.axisX, pose.axisY);
        }
#endif
        GpuMedium[] _mediumData = Array.Empty<GpuMedium>();
        Vector3 _origin;
        float _maxRadius;
        bool _listsDirty;
        bool _disposed;

        /// <summary>
        ///   Creates the backend, or returns null with a logged reason when the platform has no
        ///   compute shaders or the shader asset is missing.
        /// </summary>
        public static IParticleBackend TryCreate(ParticleWorld world)
        {
            if (!SystemInfo.supportsComputeShaders)
            {
                Debug.LogWarning($"ParticleWorld '{world.name}': this platform has no compute shaders; the world will not simulate.", world);
                return null;
            }
            var shader = Resources.Load<ComputeShader>(ShaderName);
            if (shader == null)
            {
                Debug.LogError($"ParticleWorld '{world.name}': compute shader Resources/{ShaderName} is missing.", world);
                return null;
            }
            return new GpuParticleBackend(shader, world.Capacity, world.SimulationOrigin);
        }

        GpuParticleBackend(ComputeShader shader, ParticleWorldCapacity capacity, Vector3 origin)
        {
            _shader = UnityEngine.Object.Instantiate(shader);
            _shader.hideFlags = HideFlags.HideAndDontSave;
            for (int k = 0; k < KernelNames.Length; k++)
                _kernels[k] = shader.FindKernel(KernelNames[k]);
            int particles = Mathf.Max(1, capacity.particles);
            int constraints = Mathf.Max(1, capacity.constraints);
            int groups = Mathf.Max(1, capacity.rigidGroups);
            _particleCapacity = particles;
            _rigidGroupCapacity = groups;
            _origin = origin;
            _cellCount = Mathf.NextPowerOfTwo(Mathf.Max(1024, particles * 2));
            _memberSlots = new ParticleRangeAllocator(particles);
            _position = Create(particles, 16);
            _previous = Create(particles, 16);
            _velocity = Create(particles, 16);
            _meta = Create(particles, Marshal.SizeOf<GpuMeta>());
            _accumulated = Create(particles * 3, 4);
            _accumulatedCount = Create(particles, 4);
            _activeParticleBuffer = Create(particles, 4);
            _activeConstraintBuffer = Create(constraints, 4);
            _activeGroupBuffer = Create(groups, 4);
            _sleepingParticleBuffer = Create(particles, 4);
            _sleepPush = Create(particles, 4);
            _sleepPush.SetData(new uint[Mathf.Max(1, particles)]);
            _constraints = Create(constraints, Marshal.SizeOf<GpuConstraint>());
            _groups = Create(groups, Marshal.SizeOf<GpuGroup>());
            _groupMembers = Create(particles, 4);
            _groupOffsets = Create(particles, 16);
            _cellHead = Create(_cellCount, 4);
            _cellNext = Create(particles, 4);
            _particleCell = Create(particles, 16);
            _colliders = Create(1, Marshal.SizeOf<GpuCollider>());
            _media = Create(1, Marshal.SizeOf<GpuMedium>());
            _constraintStaging = Create(1, Marshal.SizeOf<GpuConstraint>());
            BindAll();
        }

        public void Apply(IReadOnlyList<ParticleWorldChange> changes)
        {
            foreach (ParticleWorldChange change in changes)
            {
                switch (change.kind)
                {
                    case ParticleWorldChangeKind.Upload:
                        Upload(change);
                        break;
                    case ParticleWorldChangeKind.Release:
                        if (_entities.TryGetValue(change.entityId, out Entity released))
                        {
                            _memberSlots.Free(released.members);
                            _entities.Remove(change.entityId);
                        }
                        _listsDirty = true;
                        break;
                    case ParticleWorldChangeKind.Teleport:
                        Teleport(change);
                        break;
                    case ParticleWorldChangeKind.Reset:
                        if (_entities.TryGetValue(change.entityId, out Entity reset))
                            WriteRest(reset, change.pose, writeMembers: false, restVelocity: false);
                        break;
                    case ParticleWorldChangeKind.SetParked:
                        if (_entities.TryGetValue(change.entityId, out Entity parked))
                            parked.parked = change.parked;
                        _listsDirty = true;
                        break;
                    case ParticleWorldChangeKind.SetSleeping:
                        if (_entities.TryGetValue(change.entityId, out Entity sleeper))
                            SetSleeping(sleeper, change.sleeping);
                        _listsDirty = true;
                        break;
                    case ParticleWorldChangeKind.SetConstraints:
                        if (_entities.TryGetValue(change.entityId, out Entity tuned))
                            UpdateConstraintParameters(tuned);
                        _listsDirty |= change.segmentSelectionChanged;
                        break;
                    case ParticleWorldChangeKind.SetCategory:
                    case ParticleWorldChangeKind.SetRadius:
                    case ParticleWorldChangeKind.SetGroup:
                        if (_entities.TryGetValue(change.entityId, out Entity entity))
                        {
                            entity.group = change.group;
                            entity.category = change.category;
                            WriteMeta(entity);
                        }
                        _listsDirty = true;
                        break;
                }
            }
            if (_listsDirty)
                RebuildActiveLists();
        }

        public void Rebase(Vector3 origin, Vector3 delta)
        {
            _origin = origin;
            if (_disposed || delta.Equals(Vector3.zero) || _entities.Count == 0)
                return;
            _shader.SetVector("_RebaseDelta", delta);
            _shader.SetInt("_RebaseCount", _particleCapacity);
            Dispatch(16, _particleCapacity);
            _shader.SetInt("_RebaseCount", _rigidGroupCapacity);
            Dispatch(17, _rigidGroupCapacity);
        }

        public void Step(
            float deltaTime,
            ParticleSolverSettings settings,
            IReadOnlyList<ParticleColliderState> colliders,
            IReadOnlyList<ParticleMedium> media,
            int activeParticleCount,
            ParticleExtensionRunner extensions)
        {
            if (_disposed || (_activeParticles.Count == 0 && _sleepingParticles.Count == 0))
                return;
            UploadColliders(colliders, settings.interpolateColliders ? settings.substeps : 1,
                settings.sweepPlateContacts, settings.interpolateColliders,
                settings.stabilizeRigidContacts && settings.settleOnStaticPlates);
            UploadMedia(media);
            float substep = deltaTime / settings.substeps;
            _shader.SetFloat("_Substep", substep);
            _shader.SetFloat("_StepTime", deltaTime);
            _shader.SetVector("_Gravity", settings.gravity);
            _shader.SetFloat("_Damping", settings.damping);
            _shader.SetFloat("_Sor", settings.sor);
            _shader.SetFloat("_ContactWeight", settings.contactWeight);
            _shader.SetFloat("_FrictionStatic", settings.frictionStatic);
            _shader.SetFloat("_FrictionKinetic", settings.frictionKinetic);
            _shader.SetFloat("_MaxDepenetrationSpeed", settings.maxDepenetrationSpeed);
            _shader.SetInt("_SubstepCount", settings.substeps);
            _shader.SetFloat("_GroundY", settings.groundY - _origin.y);
            _shader.SetInt("_GroundMask", unchecked((int)settings.groundMask));
            _shader.SetVector(SimulationOriginId, _origin);
            _shader.SetFloat("_CellSize", Mathf.Max(2f * _maxRadius, 1e-4f));
            _shader.SetInt("_CellCount", _cellCount);

            int particles = _activeParticles.Count;
            bool stabilize = settings.stabilizeRigidContacts && _activeGroups.Count > 0 &&
                (settings.groundMask != 0 || colliders?.Count > 0);
            _shader.SetInt("_StabilizeRigidContacts", stabilize ? 1 : 0);
            for (int s = 0; s < settings.substeps && particles > 0; s++)
            {
                _shader.SetInt("_SubstepIndex", s);
                Dispatch(0, particles);
#if UNITY_EDITOR
                SampleSubstep?.Invoke(s, SampleStage.Predicted);
#endif
                Dispatch(8, _cellCount);
                Dispatch(9, particles);
                Dispatch(14, _sleepingParticles.Count);
                Dispatch(1, particles);
                Dispatch(2, _activeConstraints.Count);
                Dispatch(3, particles);
                Dispatch(4, particles);
                if (_segmentCount > 0 && colliders?.Count > 0)
                    Dispatch(18, _segmentCount);
                Dispatch(5, particles);
#if UNITY_EDITOR
                SampleSubstep?.Invoke(s, SampleStage.Collided);
#endif
                extensions?.RunSubstep(s);
                Dispatch(6, _activeGroups.Count);
#if UNITY_EDITOR
                SampleSubstep?.Invoke(s, SampleStage.Matched);
#endif
                if (stabilize)
                    Dispatch(19, _activeGroups.Count);
#if UNITY_EDITOR
                if (settings.stabilizeRigidContacts)
                    SampleSubstep?.Invoke(s, SampleStage.Stabilized);
#endif
                Dispatch(7, particles);
#if UNITY_EDITOR
                SampleSubstep?.Invoke(s, SampleStage.Velocity);
#endif
            }
            if (_mediumData.Length > 0 && media.Count > 0)
                Dispatch(10, particles);
            Dispatch(15, _sleepingParticles.Count);
            extensions?.RunPostStep();
        }

        /// <summary>
        ///   Particles the solver kernels walk: awake, not parked, not released (WORLD-10).
        /// </summary>
        internal int ActiveParticleListCount => _activeParticles.Count;

        /// <summary>
        ///   Sleeping particles that only join the neighbour structure (EXT-13).
        /// </summary>
        internal int SleepingParticleListCount => _sleepingParticles.Count;

        public void Bind(ComputeShader shader, int kernel)
        {
            if (_disposed)
                return;
            shader.SetBuffer(kernel, PositionId, _position);
            shader.SetBuffer(kernel, PreviousId, _previous);
            shader.SetBuffer(kernel, VelocityId, _velocity);
            shader.SetBuffer(kernel, MetaId, _meta);
            shader.SetBuffer(kernel, ActiveParticlesId, _activeParticleBuffer);
            shader.SetBuffer(kernel, GroupsId, _groups);
            shader.SetInt(ActiveParticleCountId, _activeParticles.Count);
            shader.SetVector(SimulationOriginId, _origin);
        }

        public void BindMedia(ComputeShader shader, int kernel)
        {
            if (_disposed)
                return;
            shader.SetBuffer(kernel, MediaId, _media);
            shader.SetInt(MediumCountId, _mediumData.Length);
        }

        public void BindSleep(ComputeShader shader, int kernel)
        {
            if (_disposed)
                return;
            shader.SetBuffer(kernel, SleepPushId, _sleepPush);
        }

        public void Bind(MaterialPropertyBlock block)
        {
            if (_disposed)
                return;
            block.SetBuffer(PositionId, _position);
            block.SetBuffer(PreviousId, _previous);
            block.SetBuffer(VelocityId, _velocity);
            block.SetBuffer(MetaId, _meta);
            block.SetBuffer(ActiveParticlesId, _activeParticleBuffer);
            block.SetBuffer(GroupsId, _groups);
            block.SetInt(ActiveParticleCountId, _activeParticles.Count);
            block.SetVector(SimulationOriginId, _origin);
        }

        public void RequestPositions(RangeInt particles, Action<Vector4[]> onComplete)
        {
            if (_disposed || particles.length <= 0)
            {
                onComplete?.Invoke(null);
                return;
            }
            Vector3 origin = _origin;
            AsyncGPUReadback.Request(_position, particles.length * 16, particles.start * 16, request =>
            {
                if (request.hasError)
                {
                    onComplete?.Invoke(null);
                    return;
                }
                Vector4[] array = request.GetData<Vector4>().ToArray();
                if (!origin.Equals(Vector3.zero))
                    for (int i = 0; i < array.Length; i++)
                    {
                        Vector4 p = array[i];
                        array[i] = new Vector4(p.x + origin.x, p.y + origin.y, p.z + origin.z, p.w);
                    }
                onComplete?.Invoke(array);
            });
        }

        public void RequestReadback(
            RangeInt particles,
            RangeInt constraints,
            RangeInt rigidGroups,
            ParticleReadback readback,
            Action<ParticleReadback> onComplete)
        {
            if (_disposed)
            {
                readback.Error = "The solver backend was disposed.";
                onComplete?.Invoke(readback);
                return;
            }
            int pending = 2 + (constraints.length > 0 ? 1 : 0) + (rigidGroups.length > 0 ? 1 : 0);
            bool failed = false;
            void Finish(AsyncGPUReadbackRequest request, Action<AsyncGPUReadbackRequest> fill)
            {
                if (request.hasError)
                    failed = true;
                else
                    fill(request);
                if (--pending > 0)
                    return;
                readback.Succeeded = !failed;
                if (failed)
                {
                    readback.Error = "GPU readback failed.";
                    readback.Positions = Array.Empty<Vector3>();
                    readback.Velocities = Array.Empty<Vector3>();
                    readback.BrokenConstraints = Array.Empty<bool>();
                    readback.RigidRotations = Array.Empty<Quaternion>();
                }
                onComplete?.Invoke(readback);
            }

            Vector3 origin = _origin;
            AsyncGPUReadback.Request(_position, particles.length * 16, particles.start * 16, r => Finish(r, done =>
                readback.Positions = ToVectors(done.GetData<Vector4>(), origin)));
            AsyncGPUReadback.Request(_velocity, particles.length * 16, particles.start * 16, r => Finish(r, done =>
                readback.Velocities = ToVectors(done.GetData<Vector4>(), Vector3.zero)));
            if (constraints.length > 0)
            {
                int stride = Marshal.SizeOf<GpuConstraint>();
                AsyncGPUReadback.Request(_constraints, constraints.length * stride, constraints.start * stride, r => Finish(r, done =>
                {
                    var data = done.GetData<GpuConstraint>();
                    var broken = new bool[data.Length];
                    for (int i = 0; i < data.Length; i++)
                        broken[i] = data[i].broken != 0u;
                    readback.BrokenConstraints = broken;
                }));
            }
            if (rigidGroups.length > 0)
            {
                int stride = Marshal.SizeOf<GpuGroup>();
                AsyncGPUReadback.Request(_groups, rigidGroups.length * stride, rigidGroups.start * stride, r => Finish(r, done =>
                {
                    var data = done.GetData<GpuGroup>();
                    var rotations = new Quaternion[data.Length];
                    for (int i = 0; i < data.Length; i++)
                        rotations[i] = new Quaternion(data[i].rotation.x, data[i].rotation.y, data[i].rotation.z, data[i].rotation.w);
                    readback.RigidRotations = rotations;
                }));
            }
        }

        public void Dispose()
        {
            if (_disposed)
                return;
            _disposed = true;
            foreach (ComputeBuffer buffer in _buffers)
                buffer?.Release();
            _buffers.Clear();
            if (Application.isPlaying)
                UnityEngine.Object.Destroy(_shader);
            else
                UnityEngine.Object.DestroyImmediate(_shader);
        }

        /// <summary>
        ///   Marks the entity's particles as sleeping or awake in their metadata and, when they fall
        ///   asleep, stops them where they are: previous position equals position and velocity is 0,
        ///   so waking resumes from rest. The push the entity's contacts recorded is cleared.
        /// </summary>
        void SetSleeping(Entity entity, bool sleeping)
        {
            entity.sleeping = sleeping;
            WriteMeta(entity);
            if (entity.particles.length == 0)
                return;
            _sleepPush.SetData(new uint[entity.particles.length], 0, entity.particles.start, entity.particles.length);
            if (!sleeping)
                return;
            _shader.SetMatrix("_RangeTransform", Matrix4x4.identity);
            _shader.SetVector("_RangeVelocity", Vector3.zero);
            _shader.SetInt("_RangeStart", entity.particles.start);
            _shader.SetInt("_RangeCount", entity.particles.length);
            Dispatch(11, entity.particles.length);
        }

        void Upload(ParticleWorldChange change)
        {
            ParticleEntityRequest rest = change.request;
            var entity = new Entity
            {
                particles = change.particles,
                constraints = change.constraints,
                rigidGroups = change.rigidGroups,
                group = change.group,
                category = change.category,
                rest = rest
            };
            int memberCount = 0;
            foreach (int[] members in rest.rigidGroups)
                memberCount += members.Length;
            if (!_memberSlots.TryAllocate(memberCount, out entity.members))
            {
                Debug.LogError($"Particle solver: no room for {memberCount} rigid group members; the entity's rigid groups will not hold their shape.");
                entity.members = new RangeInt(0, 0);
            }
            _entities[change.entityId] = entity;
            WriteRest(entity, change.pose, writeMembers: true, restVelocity: true);
            _listsDirty = true;
        }

        /// <summary>
        ///   Places the entity's rest layout at <paramref name="pose"/>: positions and previous
        ///   positions, metadata, unbroken constraints and rigid groups at the pose rotation.
        ///   Velocities are the allocated ones on upload and zero on reset (ParticleWorld WORLD-07);
        ///   member lists and rest offsets are written only on upload.
        /// </summary>
        void WriteRest(Entity entity, Pose pose, bool writeMembers, bool restVelocity)
        {
            ParticleEntityRequest rest = entity.rest;
            int count = entity.particles.length;
            var positions = new Vector4[count];
            var velocities = new Vector4[count];
            Vector3 simPosePosition = pose.position - _origin;
            for (int i = 0; i < count; i++)
            {
                ParticleSpawn spawn = rest.particles[i];
                Vector3 sim = simPosePosition + pose.rotation * spawn.position;
                positions[i] = new Vector4(sim.x, sim.y, sim.z, spawn.invMass);
                Vector3 velocity = restVelocity ? pose.rotation * spawn.velocity : Vector3.zero;
                velocities[i] = new Vector4(velocity.x, velocity.y, velocity.z, 0f);
            }
            _position.SetData(positions, 0, entity.particles.start, count);
            _previous.SetData(positions, 0, entity.particles.start, count);
            _velocity.SetData(velocities, 0, entity.particles.start, count);
            WriteMeta(entity);

            if (entity.constraints.length > 0)
            {
                var constraints = new GpuConstraint[entity.constraints.length];
                for (int c = 0; c < constraints.Length; c++)
                {
                    DistanceConstraintSpec spec = rest.constraints[c];
                    constraints[c] = new GpuConstraint
                    {
                        a = entity.particles.start + spec.a,
                        b = entity.particles.start + spec.b,
                        restLength = spec.restLength,
                        compliance = spec.compliance,
                        damping = spec.damping,
                        breakForce = spec.breakForce
                    };
                }
                _constraints.SetData(constraints, 0, entity.constraints.start, constraints.Length);
            }

            if (entity.rigidGroups.length == 0)
                return;
            var groups = new GpuGroup[entity.rigidGroups.length];
            var members = writeMembers ? new uint[entity.members.length] : null;
            var offsets = writeMembers ? new Vector4[entity.members.length] : null;
            int memberCursor = 0;
            bool hasMembers = entity.members.length > 0;
            for (int g = 0; g < groups.Length; g++)
            {
                int[] indices = rest.rigidGroups[g];
                Vector3 centroid = rest.RigidGroupCentroid(g);
                if (writeMembers && hasMembers)
                    for (int m = 0; m < indices.Length; m++)
                    {
                        members[memberCursor + m] = (uint)(entity.particles.start + indices[m]);
                        Vector3 offset = rest.particles[indices[m]].position - centroid;
                        offsets[memberCursor + m] = new Vector4(offset.x, offset.y, offset.z, 0f);
                    }
                Vector3 simCentroid = simPosePosition + pose.rotation * centroid;
                groups[g] = new GpuGroup
                {
                    memberStart = hasMembers ? (uint)(entity.members.start + memberCursor) : 0u,
                    memberCount = hasMembers ? (uint)indices.Length : 0u,
                    rotation = new Vector4(pose.rotation.x, pose.rotation.y, pose.rotation.z, pose.rotation.w),
                    centroid = new Vector4(simCentroid.x, simCentroid.y, simCentroid.z, 0f)
                };
                memberCursor += indices.Length;
            }
            if (writeMembers && hasMembers)
            {
                _groupMembers.SetData(members, 0, entity.members.start, members.Length);
                _groupOffsets.SetData(offsets, 0, entity.members.start, offsets.Length);
            }
            _groups.SetData(groups, 0, entity.rigidGroups.start, groups.Length);
        }

        /// <summary>
        ///   Copies the entity's current constraint parameters into its slots without touching
        ///   their broken flags (ParticleWorld WORLD-16).
        /// </summary>
        void UpdateConstraintParameters(Entity entity)
        {
            int count = entity.constraints.length;
            if (count == 0)
                return;
            var constraints = new GpuConstraint[count];
            for (int c = 0; c < count; c++)
            {
                DistanceConstraintSpec spec = entity.rest.constraints[c];
                constraints[c] = new GpuConstraint
                {
                    a = entity.particles.start + spec.a,
                    b = entity.particles.start + spec.b,
                    restLength = spec.restLength,
                    compliance = spec.compliance,
                    damping = spec.damping,
                    breakForce = spec.breakForce
                };
            }
            if (count > _constraintStaging.count)
            {
                Replace(ref _constraintStaging, Mathf.NextPowerOfTwo(count), Marshal.SizeOf<GpuConstraint>());
                BindAll();
            }
            _constraintStaging.SetData(constraints);
            _shader.SetInt("_RangeStart", entity.constraints.start);
            _shader.SetInt("_RangeCount", count);
            Dispatch(13, count);
        }

        void WriteMeta(Entity entity)
        {
            int count = entity.particles.length;
            var meta = new GpuMeta[count];
            for (int i = 0; i < count; i++)
                meta[i] = new GpuMeta
                {
                    group = (uint)entity.group,
                    category = entity.category,
                    flags = entity.sleeping ? 3u : 1u,
                    radius = entity.rest.particles[i].radius
                };
            _meta.SetData(meta, 0, entity.particles.start, count);
        }

        void Teleport(ParticleWorldChange change)
        {
            if (!_entities.TryGetValue(change.entityId, out Entity entity))
                return;
            Matrix4x4 simDelta = _origin.Equals(Vector3.zero)
                ? change.transformDelta
                : Matrix4x4.TRS(change.pose.position - _origin, change.pose.rotation, Vector3.one)
                  * Matrix4x4.TRS(change.previousPose.position - _origin, change.previousPose.rotation, Vector3.one).inverse;
            _shader.SetMatrix("_RangeTransform", simDelta);
            Quaternion rotation = simDelta.rotation;
            _shader.SetVector("_RangeRotation", new Vector4(rotation.x, rotation.y, rotation.z, rotation.w));
            _shader.SetVector("_RangeVelocity", change.velocity);
            _shader.SetInt("_RangeStart", entity.particles.start);
            _shader.SetInt("_RangeCount", entity.particles.length);
            Dispatch(11, entity.particles.length);
            if (entity.rigidGroups.length == 0)
                return;
            _shader.SetInt("_RangeStart", entity.rigidGroups.start);
            _shader.SetInt("_RangeCount", entity.rigidGroups.length);
            Dispatch(12, entity.rigidGroups.length);
        }

        void RebuildActiveLists()
        {
            _listsDirty = false;
            _activeParticles.Clear();
            _activeConstraints.Clear();
            _segmentCount = 0;
            _activeGroups.Clear();
            _sleepingParticles.Clear();
            _maxRadius = 0f;
            foreach (Entity entity in _entities.Values)
            {
                if (entity.parked)
                    continue;
                if (entity.sleeping)
                {
                    for (int i = 0; i < entity.particles.length; i++)
                    {
                        _sleepingParticles.Add((uint)(entity.particles.start + i));
                        _maxRadius = Mathf.Max(_maxRadius, entity.rest.particles[i].radius);
                    }
                    continue;
                }
                for (int i = 0; i < entity.particles.length; i++)
                {
                    _activeParticles.Add((uint)(entity.particles.start + i));
                    _maxRadius = Mathf.Max(_maxRadius, entity.rest.particles[i].radius);
                }
                for (int c = 0; c < entity.constraints.length; c++)
                {
                    uint index = (uint)(entity.constraints.start + c);
                    _activeConstraints.Add(index);
                    if (entity.rest.constraints[c].collideSegment)
                    {
                        _activeConstraints[_activeConstraints.Count - 1] = _activeConstraints[_segmentCount];
                        _activeConstraints[_segmentCount++] = index;
                    }
                }
                if (entity.members.length > 0)
                    for (int g = 0; g < entity.rigidGroups.length; g++)
                        _activeGroups.Add((uint)(entity.rigidGroups.start + g));
            }
            _activeParticles.Sort();
            if (_activeParticles.Count > 0)
                _activeParticleBuffer.SetData(_activeParticles);
            if (_activeConstraints.Count > 0)
                _activeConstraintBuffer.SetData(_activeConstraints);
            if (_activeGroups.Count > 0)
                _activeGroupBuffer.SetData(_activeGroups);
            if (_sleepingParticles.Count > 0)
                _sleepingParticleBuffer.SetData(_sleepingParticles);
            _shader.SetInt("_SleepingParticleCount", _sleepingParticles.Count);
            _shader.SetInt("_ActiveParticleCount", _activeParticles.Count);
            _shader.SetInt("_ActiveConstraintCount", _activeConstraints.Count);
            _shader.SetInt("_SegmentCount", _segmentCount);
            _shader.SetInt("_ActiveGroupCount", _activeGroups.Count);
        }

        /// <summary>
        ///   Pack sampled poses in substep order for one upload. A stationary scene shares one row.
        ///   Compute both ends in the current simulation frame, including on origin changes.
        /// </summary>
        void UploadColliders(IReadOnlyList<ParticleColliderState> colliders, int substeps, bool sweep, bool interpolate,
            bool settleOnStaticPlates)
        {
            int count = colliders?.Count ?? 0;
            int rows = 1;
            if (substeps > 1)
                for (int i = 0; i < count; i++)
                    if (colliders[i].moving)
                    {
                        rows = substeps;
                        break;
                    }
            bool history = sweep && interpolate;
            int size = checked(count * (rows + (history ? 1 : 0)));
            if (_colliderData.Length < size)
                _colliderData = new GpuCollider[Mathf.NextPowerOfTwo(size)];
            for (int k = 0; k < count; k++)
            {
                ParticleColliderState c = colliders[k];
                Vector3 center = c.center - _origin;
                var pose = new GpuCollider
                {
                    shape = (uint)c.shape,
                    mask = c.mask,
                    settleOnPlate = settleOnStaticPlates && !c.moving && c.shape == ParticleColliderShape.Box &&
                        c.halfExtents.y < Mathf.Min(c.halfExtents.x, c.halfExtents.z) ? 1u : 0u,
                    center = new Vector4(center.x, center.y, center.z, c.radius),
                    pointA = c.pointA - _origin,
                    pointB = c.pointB - _origin,
                    halfExtents = c.halfExtents,
                    axisX = c.axisX,
                    axisY = c.axisY,
                    axisZ = c.axisZ,
                    linearVelocity = c.linearVelocity,
                    angularVelocity = c.angularVelocity
                };
                _colliderData[(rows - 1) * count + k] = pose;
                if (rows == 1 && !history)
                    continue;
                bool turning = c.moving && !c.rotation.Equals(c.previousRotation);
                Quaternion inverse = turning ? Quaternion.Inverse(c.rotation) : Quaternion.identity;
                Vector3 start = c.previousCenter - _origin;
                for (int row = history ? -1 : 0; row < rows - 1; row++)
                {
                    float t = (row + 1f) / rows;
                    if (c.moving)
                    {
                        Vector3 position = Vector3.Lerp(start, center, t);
                        pose.center = new Vector4(position.x, position.y, position.z, c.radius);
                        Quaternion delta = turning
                            ? Quaternion.Slerp(c.previousRotation, c.rotation, t) * inverse
                            : Quaternion.identity;
                        if (c.shape == ParticleColliderShape.Capsule)
                        {
                            pose.pointA = position + delta * (c.pointA - c.center);
                            pose.pointB = position + delta * (c.pointB - c.center);
                        }
                        else if (turning && c.shape == ParticleColliderShape.Box)
                        {
                            pose.axisX = delta * c.axisX;
                            pose.axisY = delta * c.axisY;
                            pose.axisZ = delta * c.axisZ;
                        }
                    }
                    _colliderData[(row < 0 ? rows : row) * count + k] = pose;
                }
            }
            if (size > _colliders.count)
            {
                Replace(ref _colliders, _colliderData.Length, Marshal.SizeOf<GpuCollider>());
                BindAll();
            }
            if (size > 0)
                _colliders.SetData(_colliderData, 0, 0, size);
            _shader.SetInt("_ColliderCount", count);
            _shader.SetInt("_ColliderPoseCount", rows);
            _shader.SetInt("_PlateSweep", sweep ? (history ? 2 : 1) : 0);
        }

        void UploadMedia(IReadOnlyList<ParticleMedium> media)
        {
            int count = media?.Count ?? 0;
            if (_mediumData.Length != count)
                _mediumData = new GpuMedium[count];
            for (int k = 0; k < count; k++)
            {
                ParticleMedium m = media[k];
                Quaternion rotation = m.rotation.x == 0f && m.rotation.y == 0f && m.rotation.z == 0f && m.rotation.w == 0f
                    ? Quaternion.identity
                    : m.rotation;
                _mediumData[k] = new GpuMedium
                {
                    center = m.center - _origin,
                    halfExtents = m.halfExtents,
                    axisX = rotation * Vector3.right,
                    axisY = rotation * Vector3.up,
                    axisZ = rotation * Vector3.forward,
                    flow = new Vector4(m.flow.x, m.flow.y, m.flow.z, m.density),
                    parameters = new Vector4(m.dragCoefficient, 0f, 0f, 0f)
                };
            }
            if (count > _media.count)
            {
                Replace(ref _media, count, Marshal.SizeOf<GpuMedium>());
                BindAll();
            }
            if (count > 0)
                _media.SetData(_mediumData);
            _shader.SetInt("_MediumCount", count);
        }

        void Dispatch(int kernel, int threads)
        {
            if (threads <= 0)
                return;
            _shader.Dispatch(_kernels[kernel], (threads + Threads - 1) / Threads, 1, 1);
        }

        ComputeBuffer Create(int count, int stride)
        {
            var buffer = new ComputeBuffer(Mathf.Max(1, count), stride);
            _buffers.Add(buffer);
            return buffer;
        }

        void Replace(ref ComputeBuffer buffer, int count, int stride)
        {
            _buffers.Remove(buffer);
            buffer.Release();
            buffer = Create(count, stride);
        }

        void BindAll()
        {
            foreach (int kernel in _kernels)
            {
                _shader.SetBuffer(kernel, "_Position", _position);
                _shader.SetBuffer(kernel, "_Previous", _previous);
                _shader.SetBuffer(kernel, "_Velocity", _velocity);
                _shader.SetBuffer(kernel, "_Meta", _meta);
                _shader.SetBuffer(kernel, "_Accumulated", _accumulated);
                _shader.SetBuffer(kernel, "_AccumulatedCount", _accumulatedCount);
                _shader.SetBuffer(kernel, "_ActiveParticles", _activeParticleBuffer);
                _shader.SetBuffer(kernel, "_ActiveConstraints", _activeConstraintBuffer);
                _shader.SetBuffer(kernel, "_ActiveGroups", _activeGroupBuffer);
                _shader.SetBuffer(kernel, "_SleepingParticles", _sleepingParticleBuffer);
                _shader.SetBuffer(kernel, "_SleepPush", _sleepPush);
                _shader.SetBuffer(kernel, "_Constraints", _constraints);
                _shader.SetBuffer(kernel, "_Groups", _groups);
                _shader.SetBuffer(kernel, "_GroupMembers", _groupMembers);
                _shader.SetBuffer(kernel, "_GroupOffsets", _groupOffsets);
                _shader.SetBuffer(kernel, "_Colliders", _colliders);
                _shader.SetBuffer(kernel, "_Media", _media);
                _shader.SetBuffer(kernel, "_CellHead", _cellHead);
                _shader.SetBuffer(kernel, "_CellNext", _cellNext);
                _shader.SetBuffer(kernel, "_ParticleCell", _particleCell);
                _shader.SetBuffer(kernel, "_ConstraintStaging", _constraintStaging);
            }
        }

        static Vector3[] ToVectors(Unity.Collections.NativeArray<Vector4> data, Vector3 offset)
        {
            var vectors = new Vector3[data.Length];
            if (offset.Equals(Vector3.zero))
            {
                for (int i = 0; i < data.Length; i++)
                    vectors[i] = data[i];
                return vectors;
            }
            for (int i = 0; i < data.Length; i++)
            {
                Vector4 v = data[i];
                vectors[i] = new Vector3(v.x + offset.x, v.y + offset.y, v.z + offset.z);
            }
            return vectors;
        }
    }
}
