using System.Collections.Generic;
using UnityEngine;

namespace Yu5h1Lib
{
    /// <summary>
    ///   Reports the collisions of the rigidbody on this object to <see cref="ContactPresenter"/>, on every physics
    ///   step of a contact and not only its first: a body that touches at one end and then slaps down never stops
    ///   touching. The engine's relative velocity is the one before the step is solved but leaves out spin, so the
    ///   spin of the body is read before each physics step and added at the contact point. The impulse the engine
    ///   applied in that step says how much of the body the strike stopped, and an approach without one is no strike.
    ///   The rigidbody may be added after this component.
    /// </summary>
    [DisallowMultipleComponent]
    [DefaultExecutionOrder(-10)]
    public class RigidbodyContactReporter : MonoBehaviour
    {
        /// <summary>Contacts this soon after appearing are silent, so that a loading scene does not rattle.</summary>
        private const float SpawnMuteSeconds = 0.2f;

        [SerializeField, Min(0f), Tooltip("Approach speed a contact that was already touching needs; below it a " +
            "pushed or rolling body keeps knocking faintly against what it moves over.")]
        private float _continuingMinSpeed = 1f;
        [SerializeField, Range(0f, 1f), Tooltip("Share of the momentum the approach speed stands for that the impulse, " +
            "beyond holding the body up, has to reach. Below it nothing was struck: a body riding a turning platform " +
            "seems to approach it and is only carried. A rod struck at one end reaches about a quarter.")]
        private float _minImpulseShare = 0.15f;

        private struct Pending
        {
            public SurfaceContact Contact;
            public Collider Own;
            public Collider Other;
            public float Impulse;
            public float Step;
            public bool Continuing;
        }

        private readonly List<Pending> _pending = new List<Pending>();
        private Rigidbody _body;
        private Vector3 _angularVelocity;
        private Vector3 _centre;
        private float _enabledAt;

        private void OnEnable()
        {
            _enabledAt = Time.fixedTime;
        }

        private void OnDisable()
        {
            _pending.Clear();
        }

        private void FixedUpdate()
        {
            if (_body == null && !TryGetComponent(out _body)) return;
            _angularVelocity = _body.angularVelocity;
            _centre = _body.worldCenterOfMass;
        }

        private Vector3 SpinVelocity(Vector3 point)
        {
            return Vector3.Cross(_angularVelocity, point - _centre);
        }

        private void OnCollisionEnter(Collision collision)
        {
            Collect(collision, false);
        }

        private void OnCollisionStay(Collision collision)
        {
            Collect(collision, true);
        }

        /// <summary>
        ///   Queues the fastest approaching point of the contact. Colliders of one body that meet the same thing in one
        ///   step share the strike, so their impulses add up.
        /// </summary>
        private void Collect(Collision collision, bool continuing)
        {
            if (!isActiveAndEnabled || _body == null || Time.fixedTime - _enabledAt < SpawnMuteSeconds) return;

            Rigidbody otherBody = collision.rigidbody;
            RigidbodyContactReporter otherReporter = null;
            if (otherBody != null) otherBody.TryGetComponent(out otherReporter);

            var best = new Pending();
            for (int i = 0; i < collision.contactCount; i++)
            {
                ContactPoint point = collision.GetContact(i);
                Vector3 spin = -SpinVelocity(point.point);
                if (otherReporter != null) spin += otherReporter.SpinVelocity(point.point);

                float speed = Vector3.Dot(collision.relativeVelocity + spin, point.normal);
                if (speed <= best.Contact.Speed) continue;

                best.Own = point.thisCollider;
                best.Other = point.otherCollider;
                best.Contact.Speed = speed;
                best.Contact.Point = point.point;
                best.Contact.Normal = point.normal;
            }
            if (best.Own == null) return;

            Surface own = Surface.Find(best.Own);
            Surface other = Surface.Find(best.Other);
            best.Contact.First = _body;
            best.Contact.FirstSurface = own != null ? own.Profile : null;
            best.Contact.FirstMass = _body.mass;
            if (otherBody != null) best.Contact.Second = otherBody;
            else if (other != null) best.Contact.Second = other;
            else best.Contact.Second = best.Other;
            best.Contact.SecondSurface = other != null ? other.Profile : null;
            best.Contact.SecondMass = otherBody != null && !otherBody.isKinematic ? otherBody.mass : 0f;
            best.Impulse = Mathf.Abs(Vector3.Dot(collision.impulse, best.Contact.Normal));
            best.Step = Time.fixedTime;
            best.Continuing = continuing;
            Add(best);
        }

        private void Add(Pending contact)
        {
            for (int i = _pending.Count - 1; i >= 0; i--)
            {
                Pending queued = _pending[i];
                if (queued.Step != contact.Step || queued.Contact.Second != contact.Contact.Second) continue;

                float impulse = queued.Impulse + contact.Impulse;
                bool touching = queued.Continuing && contact.Continuing;
                if (contact.Contact.Speed > queued.Contact.Speed) queued = contact;
                queued.Impulse = impulse;
                queued.Continuing = touching;
                _pending[i] = queued;
                return;
            }
            _pending.Add(contact);
        }

        /// <summary>
        ///   Gives the contact the mass its impulse stopped, at most the mass of the two sides together. False when the
        ///   impulse is too small for the approach to have been a strike, or when the two were already touching and the
        ///   approach is too slow to be heard over that.
        /// </summary>
        private bool Weigh(ref Pending pending)
        {
            ref SurfaceContact contact = ref pending.Contact;
            if (pending.Continuing && contact.Speed < _continuingMinSpeed) return false;

            float mass = contact.SecondMass > 0f
                ? contact.FirstMass * contact.SecondMass / (contact.FirstMass + contact.SecondMass)
                : contact.FirstMass;
            float support = _body.useGravity
                ? mass * Mathf.Abs(Vector3.Dot(Physics.gravity, contact.Normal)) * Time.fixedDeltaTime
                : 0f;
            if (pending.Impulse - support < _minImpulseShare * mass * contact.Speed) return false;

            contact.EffectiveMass = Mathf.Min(mass, pending.Impulse / contact.Speed);
            return true;
        }

        /// <summary>
        ///   Sends what was collected once every callback of the frame has run, so that a pair which something told
        ///   the physics to ignore from that very contact on stays silent.
        /// </summary>
        private void LateUpdate()
        {
            for (int i = 0; i < _pending.Count; i++)
            {
                Pending pending = _pending[i];
                if (IsIgnored(pending.Own, pending.Other) || !Weigh(ref pending)) continue;
                ContactPresenter presenter = ContactPresenter.instance;
                if (presenter != null) presenter.Report(pending.Contact);
            }
            _pending.Clear();
        }

        private static bool IsIgnored(Collider own, Collider other)
        {
            return own != null && other != null &&
                   own.enabled && own.gameObject.activeInHierarchy &&
                   other.enabled && other.gameObject.activeInHierarchy &&
                   Physics.GetIgnoreCollision(own, other);
        }
    }
}
