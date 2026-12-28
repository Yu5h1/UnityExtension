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
        private readonly ParticleEntity entity;
        private readonly int start;
        private Vector3 velocity, spin;
        private int firstStep;

        internal int Group { get; }
        internal bool Intact => owner && owner.Ready && entity.IsValid;
        internal bool Active => firstStep != 0;

        internal FragmentParticleBody(FragmentParticleWorld owner, ParticleWorld world, Transform piece)
        {
            this.owner = owner;
            this.piece = piece;
            if (!piece.TryGetComponent<BoxCollider>(out var box) || box.center != Vector3.zero ||
                piece.localScale != Vector3.one || !piece.TryGetComponent<Rigidbody>(out var body))
                throw new ArgumentException("Particle fragments need a Rigidbody and a centred BoxCollider at unit scale.");
            var request = Layout(box.size, body.mass);
            if (!world.TryAllocate(request, out entity, out string error))
                throw new InvalidOperationException(error);
            Group = entity.RigidGroups.start;
            start = entity.Particles.start;
            entity.SetParked(true);
            body.collisionDetectionMode = CollisionDetectionMode.Discrete;
            body.interpolation = RigidbodyInterpolation.None;
            body.isKinematic = true;
            body.detectCollisions = false;
        }

        private static ParticleEntityRequest Layout(Vector3 size, float mass)
        {
            int normal = size.x < size.y ? 0 : 1;
            if (size.z < size[normal]) normal = 2;
            int a = (normal + 1) % 3, b = (normal + 2) % 3;
            float radius = size[normal] * 0.5f;
            float x = size[a] * 0.5f - radius, y = size[b] * 0.5f - radius;
            if (!(radius > 0f && x > 0f && y > 0f))
                throw new ArgumentException("A four-point fragment needs one thickness smaller than both face dimensions.");
            var request = new ParticleEntityRequest { groupMode = ParticleGroupMode.NewGroup };
            for (int i = 0; i < Members; i++)
            {
                Vector3 corner = Vector3.zero;
                corner[a] = (i & 1) == 0 ? -x : x;
                corner[b] = (i & 2) == 0 ? -y : y;
                request.particles.Add(new ParticleSpawn { position = corner, radius = radius, invMass = Members / mass });
            }
            request.rigidGroups.Add(new[] { 0, 1, 2, 3 });
            return request;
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
