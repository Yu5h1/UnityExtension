using UnityEngine;

namespace Yu5h1Lib
{
    /// <summary>
    ///   Watches the lowest point of a loose object against the water it is over and reports each crossing to the
    ///   <see cref="ContactPresenter"/>. It reads what is drawn, so it serves a body moved by physics and one placed
    ///   from another machine alike. How loud and how low a crossing sounds comes from the speed and from the mass of
    ///   the body, so whoever places a body from another machine has to give it that mass. Disable it while the
    ///   object is carried.
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(Rigidbody))]
    public class WaterCrossingReporter : MonoBehaviour
    {
        [SerializeField] private WaterCrossingDetector _crossing = new WaterCrossingDetector();
        [SerializeField, Range(0f, 1f), Tooltip("Share of that weight heard when the object leaves the water.")]
        private float _leavingShare = 0.25f;
        [SerializeField, Min(0f), Tooltip("Farthest the object travels from one frame to the next, in meters. Seen farther off it was put there, which is no crossing.")]
        private float _maximumMove = 1.2f;

        private Renderer[] _renderers;
        private Rigidbody _body;
        private Vector3 _seen;

        private void OnEnable()
        {
            _body = GetComponent<Rigidbody>();
            _crossing.Clear();
            _renderers = GetComponentsInChildren<Renderer>();
        }

        private void LateUpdate()
        {
            if (!TryBounds(out Bounds bounds) || !WaterArea.TryFind(bounds.center, out WaterArea water))
            {
                _crossing.Clear();
                return;
            }
            if ((bounds.center - _seen).sqrMagnitude > _maximumMove * _maximumMove) _crossing.Clear();
            _seen = bounds.center;
            if (!_crossing.Sample(bounds.min.y - water.Height, Time.deltaTime, out float speed, out bool entering)) return;

            ContactPresenter presenter = ContactPresenter.instance;
            if (presenter == null) return;

            float mass = _body.mass * (entering ? 1f : _leavingShare);
            presenter.Report(new SurfaceContact
            {
                First = transform,
                Second = water.transform,
                FirstSurface = water.Profile,
                SecondSurface = water.Profile,
                FirstMass = mass,
                SecondMass = mass,
                Point = new Vector3(bounds.center.x, water.Height, bounds.center.z),
                Normal = Vector3.up,
                Speed = speed,
                EffectiveMass = mass
            });
        }

        private bool TryBounds(out Bounds bounds)
        {
            bounds = default;
            bool found = false;
            foreach (Renderer part in _renderers)
            {
                if (part == null || !part.enabled || part is ParticleSystemRenderer) continue;
                if (found) bounds.Encapsulate(part.bounds);
                else bounds = part.bounds;
                found = true;
            }
            return found;
        }
    }
}
