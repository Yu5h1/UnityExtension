using UnityEngine;

namespace Yu5h1Lib
{
    /// <summary>
    /// Moves a character seen from the side on a dynamic <see cref="Rigidbody2D"/>, in the time of its
    /// <see cref="LocalClock"/>. Without a clock it moves in the time of the world.
    /// <para>Velocity and gravity are those of the character's own time. They are converted only where they are handed to
    /// the body, so jump powers and speed limits keep their numbers however fast the clock runs, and a jump begun before the
    /// clock changes goes on along the same path. Collisions stay with the body and the physics of Unity.</para>
    /// <para>The body follows a changed clock from the next physics step, or as soon as <see cref="velocity"/> is used. Slow
    /// the world over several frames before speeding the clock up to make up for it: what is left of a physics step when
    /// both change in one frame is made up at the new pace, which carries the character ahead by up to that step times the
    /// scale.</para>
    /// <para>While enabled it takes over the gravity scale set on the body, and puts it back when disabled.</para>
    /// </summary>
    [DisallowMultipleComponent]
    public class CharacterMotor2D : BaseColliderDetector2D
    {
        [SerializeField]
        private LocalClock _clock;

        /// <summary>How far above the position of the character a touched point may lie and still count as ground.</summary>
        [Min(0)]
        public float footHeight = 0.5f;

        /// <summary>Least upward part of a ground normal to stand on: 1 is level ground, 0 a wall.</summary>
        [Range(0, 1)]
        public float standableNormal = 0.5f;

        private float _appliedScale = 1f;
        private Vector2 _stoppedVelocity;

        public LocalClock clock { get => _clock; set => _clock = value; }

        /// <summary>Multiplies <see cref="Physics2D.gravity"/>. Taken from the body each time this component is enabled.</summary>
        public float gravityScale { get; set; }

        /// <summary>What <see cref="DetectGround"/> found below the character, also when it is too steep to stand on.</summary>
        public RaycastHit2D ground { get; private set; }

        /// <summary>Whether the last <see cref="DetectGround"/> found something to stand on.</summary>
        public bool isGrounded => ground && ground.normal.y > standableNormal;

        /// <summary>Velocity per second of the character's own time. A character whose clock stands still keeps it.</summary>
        public override Vector2 velocity
        {
            get
            {
                FollowClock();
                return GetOwnVelocity();
            }
            protected set
            {
                FollowClock();
                SetOwnVelocity(value);
            }
        }

        /// <summary>Sets <see cref="velocity"/>, in world directions.</summary>
        public void SetVelocity(Vector2 value) => velocity = value;

        protected override void OnInitializing()
        {
            if (!_collider)
                _collider = GetComponent<CapsuleCollider2D>();
            if (!_collider)
                _collider = GetComponent<Collider2D>();
            if (!_clock)
                _clock = GetComponent<LocalClock>();
            base.OnInitializing();
        }

        private void OnEnable()
        {
            gravityScale = rigidbody.gravityScale;
            rigidbody.gravityScale = 0f;
        }

        private void OnDisable() => rigidbody.gravityScale = gravityScale;

        private void FixedUpdate()
        {
            if (!rigidbody.simulated)
                return;
            float step = _clock ? _clock.deltaTime : Time.deltaTime;
            velocity += Physics2D.gravity * (gravityScale * step);
        }

        /// <summary>
        /// Looks for ground below the character, within <see cref="BaseColliderDetector2D.distance"/> and through
        /// <see cref="BaseColliderDetector2D.filter"/>. Of several surfaces the farthest one decides.
        /// </summary>
        public bool DetectGround()
        {
            ground = default;
            int count = Cast(Vector2.down);
            float highest = transform.position.y + footHeight;
            for (int i = 0; i < count; i++)
                if (results[i].point.y < highest)
                    ground = results[i];
            return isGrounded;
        }

        /// <summary>Converts the velocity of the body when the clock has changed since it was last touched.</summary>
        private void FollowClock()
        {
            float scale = _clock ? _clock.Scale : 1f;
            if (scale == _appliedScale)
                return;
            Vector2 own = GetOwnVelocity();
            _appliedScale = scale;
            SetOwnVelocity(own);
        }

        private Vector2 GetOwnVelocity()
            => _appliedScale > 0f ? rigidbody.linearVelocity / _appliedScale : _stoppedVelocity;

        private void SetOwnVelocity(Vector2 value)
        {
            _stoppedVelocity = value;
            rigidbody.linearVelocity = value * _appliedScale;
        }
    }
}
