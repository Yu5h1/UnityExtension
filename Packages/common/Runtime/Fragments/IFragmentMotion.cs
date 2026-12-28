// Each borrowed piece has one motion driver. Only the group owner controls recycling.
using UnityEngine;

namespace Yu5h1Lib
{
    /// <summary>Motion is chosen independently of whether a sprite or mesh supplied the source.</summary>
    public enum FragmentMotion { Physics2D, Physics3D, Procedural, PhysicsParticles }

    /// <summary>Starts with world-space linear velocity (m/s) and angular velocity (rad/s).</summary>
    public interface IFragmentMotion
    {
        void Begin(Vector3 velocity, Vector3 angularVelocity);
        void Step(float elapsed);
        void Stop();
    }

    internal sealed class FragmentBody2D : IFragmentMotion
    {
        private readonly Rigidbody2D body;
        private readonly RigidbodyType2D type;
        private readonly RigidbodyConstraints2D constraints;
        private readonly CollisionDetectionMode2D detection;
        private readonly RigidbodyInterpolation2D interpolation;
        private readonly RigidbodySleepMode2D sleep;
        private readonly LayerMask include, exclude;
        private readonly PhysicsMaterial2D material;
        private readonly float gravity, mass, linearDamping, angularDamping;
        private readonly bool autoMass, fullContacts;

        public FragmentBody2D(Rigidbody2D body)
        {
            this.body = body;
            type = body.bodyType;
            constraints = body.constraints;
            detection = body.collisionDetectionMode;
            interpolation = body.interpolation;
            sleep = body.sleepMode;
            include = body.includeLayers;
            exclude = body.excludeLayers;
            material = body.sharedMaterial;
            gravity = body.gravityScale;
            mass = body.mass;
            autoMass = body.useAutoMass;
            fullContacts = body.useFullKinematicContacts;
            linearDamping = body.linearDamping;
            angularDamping = body.angularDamping;
        }

        private void RestoreSettings()
        {
            body.bodyType = type;
            body.constraints = constraints;
            body.collisionDetectionMode = detection;
            body.interpolation = interpolation;
            body.sleepMode = sleep;
            body.includeLayers = include;
            body.excludeLayers = exclude;
            body.sharedMaterial = material;
            body.gravityScale = gravity;
            body.useAutoMass = autoMass;
            if (!autoMass) body.mass = mass;
            body.useFullKinematicContacts = fullContacts;
            body.linearDamping = linearDamping;
            body.angularDamping = angularDamping;
        }

        public void Begin(Vector3 velocity, Vector3 angularVelocity)
        {
            RestoreSettings();
            body.position = body.transform.position;
            body.rotation = body.transform.eulerAngles.z;
            body.simulated = true;
            body.linearVelocity = velocity;
            body.angularVelocity = angularVelocity.z * Mathf.Rad2Deg;
            body.WakeUp();
        }

        public void Step(float elapsed) { }

        public void Stop()
        {
            if (!body) return;
            body.simulated = false;
            RestoreSettings();
            body.linearVelocity = Vector2.zero;
            body.angularVelocity = 0f;
        }
    }

    internal sealed class FragmentBody3D : IFragmentMotion
    {
        private readonly Rigidbody body;
        private readonly CollisionDetectionMode detection;
        private readonly RigidbodyConstraints constraints;
        private readonly RigidbodyInterpolation interpolation;
        private readonly LayerMask include, exclude;
        private readonly float mass, linearDamping, angularDamping, maxAngularVelocity;
        private readonly bool gravity, detectCollisions;

        public FragmentBody3D(Rigidbody body)
        {
            this.body = body;
            detection = body.collisionDetectionMode;
            constraints = body.constraints;
            interpolation = body.interpolation;
            include = body.includeLayers;
            exclude = body.excludeLayers;
            gravity = body.useGravity;
            detectCollisions = body.detectCollisions;
            mass = body.mass;
            linearDamping = body.linearDamping;
            angularDamping = body.angularDamping;
            maxAngularVelocity = body.maxAngularVelocity;
        }

        private void RestoreSettings()
        {
            body.constraints = constraints;
            body.interpolation = interpolation;
            body.includeLayers = include;
            body.excludeLayers = exclude;
            body.useGravity = gravity;
            body.mass = mass;
            body.linearDamping = linearDamping;
            body.angularDamping = angularDamping;
            body.maxAngularVelocity = maxAngularVelocity;
        }

        public void Begin(Vector3 velocity, Vector3 angularVelocity)
        {
            body.position = body.transform.position;
            body.rotation = body.transform.rotation;
            body.isKinematic = false;
            RestoreSettings();
            body.collisionDetectionMode = detection;
            body.detectCollisions = detectCollisions;
            body.linearVelocity = velocity;
            body.angularVelocity = angularVelocity;
            body.WakeUp();
        }

        public void Step(float elapsed) { }

        public void Stop()
        {
            if (!body) return;
            RestoreSettings();
            if (!body.isKinematic)
            {
                body.linearVelocity = Vector3.zero;
                body.angularVelocity = Vector3.zero;
                if (body.gameObject.activeInHierarchy) body.Sleep();
            }
            body.detectCollisions = false;
            body.collisionDetectionMode = CollisionDetectionMode.Discrete;
            body.isKinematic = true;
        }
    }
}
