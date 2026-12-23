using UnityEngine;

namespace Yu5h1Lib
{
    /// <summary>
    ///   Watches a loose object for sliding or rolling over what it lies on and keeps the
    ///   <see cref="ContactPresenter"/> playing that sound while it does. It reads what is drawn and looks down for
    ///   the ground, so it serves a body moved by physics and one placed from another machine alike; whoever places a
    ///   body from another machine has to give it its mass. Under water it stays quiet. Disable it while the object
    ///   is carried.
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(Rigidbody))]
    public class SlideReporter : MonoBehaviour
    {
        [SerializeField] private SlideDetector _slide = new SlideDetector();
        [SerializeField, Min(0f), Tooltip("Height of the lowest point above the ground up to which it still touches.")]
        private float _contactGap = 0.05f;

        private static readonly RaycastHit[] s_Hits = new RaycastHit[16];

        private Renderer[] _renderers;
        private Rigidbody _body;
        private ContactPresenter _presenter;

        private void OnEnable()
        {
            _body = GetComponent<Rigidbody>();
            _renderers = GetComponentsInChildren<Renderer>();
            _slide.Clear();
        }

        private void OnDisable()
        {
            _slide.Clear();
            Silence();
        }

        private void LateUpdate()
        {
            if (!RendererBounds.TryGet(_renderers, out Bounds bounds))
            {
                _slide.Clear();
                Silence();
                return;
            }

            bool touching = TryFindGround(bounds, out RaycastHit ground);
            Vector3 normal = touching ? ground.normal : Vector3.up;
            if (_slide.Sample(bounds.center, touching, normal, Time.deltaTime, out float speed)) Silence();
            if (!_slide.IsSliding || !touching) return;

            ContactPresenter presenter = ContactPresenter.instance;
            if (presenter == null) return;
            _presenter = presenter;

            Surface own = GetComponentInChildren<Surface>();
            Surface other = Surface.Find(ground.collider);
            presenter.Slide(new SurfaceContact
            {
                First = transform,
                Second = other != null ? other : (Object)ground.collider,
                FirstSurface = own != null ? own.Profile : null,
                SecondSurface = other != null ? other.Profile : null,
                FirstMass = _body.mass,
                Point = new Vector3(bounds.center.x, ground.point.y, bounds.center.z),
                Normal = normal,
                Speed = speed,
                EffectiveMass = _body.mass
            });
        }

        /// <summary>
        ///   The nearest thing under the middle of the object that it lies on. The ray starts a little above that
        ///   middle, since one starting inside the ground would not find it. Characters are nothing to lie on, and
        ///   ground under water is not heard.
        /// </summary>
        private bool TryFindGround(Bounds bounds, out RaycastHit ground)
        {
            ground = default;
            float nearest = float.MaxValue;
            int count = Physics.RaycastNonAlloc(bounds.center + Vector3.up * _contactGap, Vector3.down, s_Hits,
                bounds.extents.y + 2f * _contactGap, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < count; i++)
            {
                Collider hit = s_Hits[i].collider;
                if (s_Hits[i].distance >= nearest || hit is CharacterController ||
                    hit.attachedRigidbody == _body || hit.transform.IsChildOf(transform)) continue;
                nearest = s_Hits[i].distance;
                ground = s_Hits[i];
            }
            return nearest < float.MaxValue &&
                   !(WaterArea.TryFind(bounds.center, out WaterArea water) && ground.point.y < water.Height);
        }

        private void Silence()
        {
            if (_presenter != null) _presenter.StopSlide(transform);
        }
    }
}
