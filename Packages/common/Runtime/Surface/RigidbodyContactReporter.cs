using System.Collections.Generic;
using UnityEngine;

namespace Yu5h1Lib
{
    /// <summary>
    ///   Reports the collisions of the rigidbody on this object to <see cref="ContactPresenter"/>, on every physics
    ///   step of a contact and not only its first: a body that touches at one end and then slaps down never stops
    ///   touching. The engine's relative velocity is the one before the step is solved but leaves out spin, so the
    ///   spin of the body is read before each physics step and added at the contact point. The rigidbody may be added
    ///   after this component.
    /// </summary>
    [DisallowMultipleComponent]
    [DefaultExecutionOrder(-10)]
    public class RigidbodyContactReporter : MonoBehaviour
    {
        /// <summary>Contacts this soon after appearing are silent, so that a loading scene does not rattle.</summary>
        private const float SpawnMuteSeconds = 0.2f;

        [SerializeField, Min(0f), Tooltip("Approach speed a contact that was already touching needs; below it a " +
            "tumbling or dragged body reports approaches that never turn into a strike.")]
        private float _continuingMinSpeed = 1f;

        private struct Pending
        {
            public SurfaceContact Contact;
            public Collider Own;
            public Collider Other;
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
            Collect(collision, 0f);
        }

        private void OnCollisionStay(Collision collision)
        {
            Collect(collision, _continuingMinSpeed);
        }

        /// <summary>Queues the fastest approaching point of the contact, when one is faster than <paramref name="minSpeed"/>.</summary>
        private void Collect(Collision collision, float minSpeed)
        {
            if (!isActiveAndEnabled || _body == null || Time.fixedTime - _enabledAt < SpawnMuteSeconds) return;

            Rigidbody otherBody = collision.rigidbody;
            RigidbodyContactReporter otherReporter = null;
            if (otherBody != null) otherBody.TryGetComponent(out otherReporter);

            var best = new Pending();
            best.Contact.Speed = minSpeed;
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
            _pending.Add(best);
        }

        /// <summary>
        ///   Sends what was collected once every callback of the frame has run, so that a pair which something told
        ///   the physics to ignore from that very contact on stays silent.
        /// </summary>
        private void LateUpdate()
        {
            for (int i = 0; i < _pending.Count; i++)
            {
                if (IsIgnored(_pending[i].Own, _pending[i].Other)) continue;
                ContactPresenter presenter = ContactPresenter.instance;
                if (presenter != null) presenter.Report(_pending[i].Contact);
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
