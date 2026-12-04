using UnityEngine;
using System.CartesianCoordinate;
namespace Yu5h1Lib
{
    /// <summary>
    /// Makes a Transform follow another Transform with selective inheritance.
    ///
    /// Common use cases:
    ///   - NPC stands on a moving boat: follow position, optionally follow Y rotation (facing),
    ///     ignore X/Z rotation so the body stays world-vertical.
    ///   - Camera follows a target without inheriting roll.
    ///   - Anchor an effect to a moving point without parenting.
    /// </summary>
    [DisallowMultipleComponent]
    public class TransformFollower : MonoBehaviour
    {
        public enum UpdateMode { Update, LateUpdate, FixedUpdate }
        public enum PositionSmoothing { Lerp, SmoothDamp }

        [Header("Target")]
        [SerializeField] public Transform target;

        [SerializeField] private Optional<float> PositionX;
        [SerializeField] private Optional<float> PositionY;
        [SerializeField] private Optional<float> PositionZ;
        [Tooltip("Follow the target's X position. Off = keep this object's own world X.")]
        [SerializeField] private bool followPositionX = true;
        [Tooltip("Follow the target's Y position. Off = keep this object's own world Y.")]
        [SerializeField] private bool followPositionY = true;
        [Tooltip("Follow the target's Z position. Off = keep this object's own world Z.")]
        [SerializeField] private bool followPositionZ = true;

        [Header("Look At")]
        [Tooltip("Which face of this object points toward the look target. none = disabled.")]
        public Direction lookatDirection = Direction.none;
        [Tooltip("Offset along the axis from LookTarget toward this object. Positive = move away from LookTarget (larger on screen if LookTarget is camera).")]
        [SerializeField] private float lookatDepthOffset = 0f;
        [Tooltip("The transform to look at. Falls back to target if null.")]
        [SerializeField] private Transform lookTarget;
        public Transform LookTarget => lookTarget != null ? lookTarget : target;

        [Header("Rotation")]
        [Tooltip("Inherit yaw (Y axis) — typical for 'facing direction'.")]
        [SerializeField] private bool followYaw = false;
        [Tooltip("Inherit pitch (X axis) — uncommon; usually false to keep body vertical.")]
        [SerializeField] private bool followPitch = false;
        [Tooltip("Inherit roll (Z axis) — uncommon; usually false to keep body vertical.")]
        [SerializeField] private bool followRoll = false;

        [Header("Smoothing")]
        [Tooltip("Position lerp speed. 0 = snap. Higher = faster follow.")]
        [SerializeField, Min(0f)] private float positionLerpSpeed = 0f;
        [Tooltip("Lerp = exponential follow by Position Lerp Speed (0 = snap). SmoothDamp = Vector3.SmoothDamp with Position Smooth Time: eases in from rest and slows into the target.")]
        [SerializeField] private PositionSmoothing positionSmoothing = PositionSmoothing.Lerp;
        [Tooltip("SmoothDamp only: roughly the time to reach the target, in seconds.")]
        [SerializeField, Min(0.01f)] private float positionSmoothTime = 0.3f;
        [Tooltip("SmoothDamp only: speed cap in m/s. Infinity = no cap.")]
        [SerializeField, Min(0f)] private float positionMaxSpeed = Mathf.Infinity;
        private Vector3 _positionVelocity;
        [Tooltip("Rotation lerp speed. 0 = snap. Higher = faster follow.")]
        [SerializeField, Min(0f)] private float rotationLerpSpeed = 0f;

        [Header("Locomotor")]
        [Tooltip("Optional ILocomotor. When set, position is driven via Drive() instead of setting transform.position directly.")]
        [SerializeField] private MonoBehaviour locomotorBehaviour;
        [Tooltip("Speed (m/s) passed to ILocomotor.Drive(). Only used when Locomotor is set.")]
        [SerializeField, Min(0f)] private float locomotorSpeed = 5f;
        [Tooltip("Distance within which Drive(Vector3.zero) is sent to stop.")]
        [SerializeField, Min(0f)] private float locomotorStopDistance = 0.5f;
        private ILocomotor _locomotor;

        [Header("Update")]
        [SerializeField] private UpdateMode updateMode = UpdateMode.LateUpdate;

        public Transform Target { get => target; set => target = value; }
        public PositionSmoothing Smoothing { get => positionSmoothing; set => positionSmoothing = value; }
        public float PositionSmoothTime { get => positionSmoothTime; set => positionSmoothTime = Mathf.Max(0.01f, value); }

        private void Awake() => _locomotor = locomotorBehaviour as ILocomotor;

        private void OnEnable() => _positionVelocity = Vector3.zero;

        private void OnValidate()
        {
            if (locomotorBehaviour != null && locomotorBehaviour is not ILocomotor)
            {
                Debug.LogWarning($"{nameof(TransformFollower)}: '{locomotorBehaviour.GetType().Name}' does not implement ILocomotor.", this);
                locomotorBehaviour = null;
            }
        }

        private void Update()        { if (updateMode == UpdateMode.Update)      Tick(Time.deltaTime); }
        private void LateUpdate()    { if (updateMode == UpdateMode.LateUpdate)  Tick(Time.deltaTime); }
        private void FixedUpdate()   { if (updateMode == UpdateMode.FixedUpdate) Tick(Time.fixedDeltaTime); }

        private void Tick(float dt)
        {
            if (target == null) return;

            var offset = new Vector3(
                PositionX.enabled ? PositionX.value : 0,
                PositionY.enabled ? PositionY.value : 0,
                PositionZ.enabled ? PositionZ.value : 0);
            
            Vector3 targetPos = target.TransformPoint(offset);
            Vector3 current = transform.position;
            if (!followPositionX) targetPos.x = current.x;
            if (!followPositionY) targetPos.y = current.y;
            if (!followPositionZ) targetPos.z = current.z;

            if (_locomotor != null)
            {
                Vector3 toTarget = targetPos - current;
                float dist = toTarget.magnitude;
                _locomotor.Drive(dist > locomotorStopDistance
                    ? toTarget.normalized * locomotorSpeed
                    : Vector3.zero);
                return;
            }
            else
            {
                if (positionSmoothing == PositionSmoothing.SmoothDamp)
                    transform.position = Vector3.SmoothDamp(current, targetPos, ref _positionVelocity,
                        positionSmoothTime, positionMaxSpeed, dt);
                else
                    transform.position = positionLerpSpeed <= 0f
                        ? targetPos
                        : Vector3.Lerp(current, targetPos, 1f - Mathf.Exp(-positionLerpSpeed * dt));
            }

            // --- Rotation: follow target axes ---
            if (followYaw || followPitch || followRoll)
            {
                Vector3 targetEuler = target.rotation.eulerAngles;
                Vector3 currentEuler = transform.rotation.eulerAngles;
                Vector3 desiredEuler = new Vector3(
                    followPitch ? targetEuler.x : currentEuler.x,
                    followYaw   ? targetEuler.y : currentEuler.y,
                    followRoll  ? targetEuler.z : currentEuler.z);

                Quaternion desiredRot = Quaternion.Euler(desiredEuler);
                transform.rotation = rotationLerpSpeed <= 0f
                    ? desiredRot
                    : Quaternion.Slerp(transform.rotation, desiredRot, 1f - Mathf.Exp(-rotationLerpSpeed * dt));
            }

            // --- Rotation: look at LookTarget with specified face ---
            if (lookatDirection != Direction.none)
            {
                var lt = LookTarget;
                if (lt != null)
                {
                    Vector3 toTarget = lt.position - transform.position;
                    if (toTarget.sqrMagnitude > 0.0001f)
                    {
                        Quaternion desired = Quaternion.LookRotation(toTarget).LookAt(lookatDirection);
                        transform.rotation = rotationLerpSpeed <= 0f
                            ? desired
                            : Quaternion.Slerp(transform.rotation, desired, 1f - Mathf.Exp(-rotationLerpSpeed * dt));

                        // depth offset: move along the axis from LookTarget toward self
                        if (lookatDepthOffset != 0f)
                            transform.position += toTarget.normalized * -lookatDepthOffset;
                    }
                }
            }
        }
    }
}
