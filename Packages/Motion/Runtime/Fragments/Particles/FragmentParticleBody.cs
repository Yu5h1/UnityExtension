// Each baked board keeps its four GPU samples while parked. Its mesh follows the solved rigid group.
using System;
using UnityEngine;

namespace Yu5h1Lib
{
    /// <summary>One centred, unscaled box sampled near the corners of its broad face.</summary>
    internal sealed class FragmentParticleBody : IFragmentMotion, IDisposable
    {
        internal const int Members = 4;
        private readonly FragmentParticleWorld owner;
        private readonly Transform piece;
        private readonly BoxCollider box;
        private readonly float mass;
        private ParticleEntity entity;
        private int start;
        private Vector3 allocatedSize;
        private Vector3 velocity, spin;
        private int firstStep;

        internal int Group { get; private set; }
        internal bool Intact => owner && owner.Ready && entity.IsValid;
        internal bool Active => firstStep != 0;

        internal FragmentParticleBody(FragmentParticleWorld owner, ParticleWorld world, Transform piece)
        {
            this.owner = owner;
            this.piece = piece;
            if (!piece.TryGetComponent<BoxCollider>(out box) || box.center != Vector3.zero ||
                piece.localScale != Vector3.one || !piece.TryGetComponent<Rigidbody>(out var body))
                throw new ArgumentException("Particle fragments need a Rigidbody and a centred BoxCollider at unit scale.");
            mass = body.mass;
            var request = new ParticleEntityRequest();
            if (!Layout(request, box.size, mass, out string error) || !world.TryAllocate(request, out entity, out error))
                throw new InvalidOperationException(error);
            Park(box.size);
            body.collisionDetectionMode = CollisionDetectionMode.Discrete;
            body.interpolation = RigidbodyInterpolation.None;
            body.isKinematic = true;
            body.detectCollisions = false;
        }

        private void Park(Vector3 size)
        {
            Group = entity.RigidGroups.start;
            start = entity.Particles.start;
            allocatedSize = size;
            entity.SetParked(true);
        }

        /// <summary>
        ///   Compare with the currently allocated layout, including after a return to the bind pose.
        ///   Keep one thickness strictly smaller than both face axes even for a nearly square section.
        /// </summary>
        internal bool Fit(out string error)
        {
            error = null;
            var target = box.size;
            float tolerance = Mathf.Max(1e-6f, allocatedSize.magnitude * 1e-4f);
            bool resize = false;
            for (int i = 0; i < 3; ++i)
                resize |= Mathf.Abs(allocatedSize[i] - target[i]) > allocatedSize[i] * 0.05f + tolerance;
            if (!resize)
            {
                box.size = allocatedSize;
                return true;
            }
            int normal = ThinAxis(target);
            float side = Mathf.Min(target[(normal + 1) % 3], target[(normal + 2) % 3]);
            target[normal] = Mathf.Min(target[normal], side * 0.98f);
            if (!owner.TryRefit(this, target, mass, ref entity, out error)) return false;
            Park(target);
            box.size = target;
            return true;
        }

        private static int ThinAxis(Vector3 size)
        {
            int normal = size.x < size.y ? 0 : 1;
            return size.z < size[normal] ? 2 : normal;
        }

        internal static bool Layout(ParticleEntityRequest request, Vector3 size, float mass, out string error)
        {
            int normal = ThinAxis(size);
            int a = (normal + 1) % 3, b = (normal + 2) % 3;
            float radius = size[normal] * 0.5f;
            float x = size[a] * 0.5f - radius, y = size[b] * 0.5f - radius;
            error = "A four-point fragment needs one thickness smaller than both face dimensions.";
            if (!(radius > 0f && x > 0f && y > 0f)) return false;
            request.groupMode = ParticleGroupMode.NewGroup;
            request.particles.Clear();
            for (int i = 0; i < Members; i++)
            {
                Vector3 corner = Vector3.zero;
                corner[a] = (i & 1) == 0 ? -x : x;
                corner[b] = (i & 2) == 0 ? -y : y;
                request.particles.Add(new ParticleSpawn { position = corner, radius = radius, invMass = Members / mass });
            }
            if (request.rigidGroups.Count == 0) request.rigidGroups.Add(new[] { 0, 1, 2, 3 });
            return request.TryValidate(out error);
        }

        public void Begin(Vector3 velocity, Vector3 angularVelocity)
        {
            entity.Reset(new Pose(piece.position, piece.rotation));
            entity.SetParked(false);
            firstStep = owner.StepCount + 1;
            this.velocity = velocity;
            spin = angularVelocity;
            owner.InvalidateInputs();
        }

        public void Push(Vector3 velocityChange)
        {
            if (!Active || !Intact) return;
            velocity += velocityChange;
            owner.InvalidateInputs();
        }

        internal void ConsumeImpulse(out Vector4 velocityAndStart, out Vector4 spinAndGroup)
        {
            velocityAndStart = new Vector4(velocity.x, velocity.y, velocity.z, start);
            spinAndGroup = new Vector4(spin.x, spin.y, spin.z, Group);
            velocity = spin = Vector3.zero;
        }

        /// <summary>Ignore late GPU results after parking, release or another launch in the same slot.</summary>
        internal void ApplyPose(int step, Vector3 position, Quaternion rotation)
        {
            if (Active && step >= firstStep && piece)
                piece.SetPositionAndRotation(position, rotation);
        }

        public void Step(float elapsed) { }

        public void Stop()
        {
            if (!Active) return;
            firstStep = 0;
            velocity = spin = Vector3.zero;
            if (entity.IsValid) entity.SetParked(true);
            if (owner) owner.InvalidateInputs();
        }

        public void Dispose()
        {
            Stop();
            if (!entity.IsValid) return;
            if (owner) owner.Forget(Group);
            entity.Release();
        }
    }
}
