// Playable host for the generated crate scene. Owns damage and reset while FragmentEffect owns playback.
using System;
using UnityEngine;

namespace Yu5h1Lib
{
    /// <summary>Applies the crate's damage threshold and offers an identical strike with either movement mode.</summary>
    [DisallowMultipleComponent]
    public sealed class FragmentCrateDemo : MonoBehaviour
    {
        public const float Integrity = 40f;
        public const float Threshold = 8f;

        [SerializeField] private Material _arcMaterial;
        public Material ArcMaterial { get => _arcMaterial; set => _arcMaterial = value; }
        public FragmentEffect Effect { get; private set; }
        public FragmentPlayback Playback { get; private set; }
        public int DamageCount { get; private set; }
        public int BreakCount { get; private set; }
        public bool IsBroken => Health <= 0;
        public float Health { get; private set; } = Integrity;
        public event Action<float> Damaged;
        public event Action Broken;

        private Collider _shell;
        private MeshRenderer _intact;
        private string _status;
        private bool _applying;
        private float _fadeAt = float.PositiveInfinity;

        private void Awake()
        {
            Effect = GetComponent<FragmentEffect>();
            _shell = GetComponent<Collider>();
            _intact = GetComponent<MeshRenderer>();
        }

        /// <summary>Strikes the upper left of the front panel. A strength of one deals forty damage.</summary>
        public bool Strike(float strength = 1f)
            => Impact(strength, transform.TransformPoint(new Vector3(-0.65f, 0.4f, -0.78f)),
                transform.TransformDirection(new Vector3(0.6f, 0.7f, 1f).normalized));

        private void OnCollisionEnter(Collision collision)
        {
            if (collision.contactCount == 0 || !collision.rigidbody)
                return;
            var contact = collision.GetContact(0);
            Impact(collision.relativeVelocity.magnitude / 5f, contact.point, contact.normal);
        }

        private bool Impact(float strength, Vector3 point, Vector3 normal)
        {
            if (IsBroken || _applying || !float.IsFinite(strength))
                return false;
            float damage = strength * Integrity;
            if (damage < Threshold)
            {
                _status = $"Absorbed {damage:0} / minimum {Threshold:0}";
                return false;
            }

            _applying = true;
            try
            {
                if (damage < Health)
                {
                    ApplyDamage(damage);
                    Damaged?.Invoke(damage);
                    return true;
                }

                var origin = Vector3.Lerp(transform.position, point, 0.16f);
                var hit = new FragmentHit(origin, normal, strength)
                {
                    velocity = normal.normalized * (0.52f * strength)
                };
                if (!Effect.TryPlay(hit, out var playback, () =>
                {
                    _shell.enabled = false;
                    _intact.enabled = false;
                    ApplyDamage(damage);
                }))
                {
                    _status = Effect.LastError;
                    return false;
                }

                Playback = playback;
                if (playback.IsActive && Effect.Motion == FragmentMotion.Physics3D)
                {
                    foreach (Transform piece in playback.Root.transform)
                        piece.GetComponent<Collider>().contactOffset = 0.0015f;
                }
                else if (playback.IsActive && _arcMaterial && !Effect.Hold)
                    _fadeAt = Time.time + Mathf.Max(0f, Effect.Duration - Effect.Fade);
                BreakCount++;
                _status = $"{playback.PieceCount} boards released";
                Damaged?.Invoke(damage);
                Broken?.Invoke();
                return true;
            }
            finally
            {
                _applying = false;
            }
        }

        /// <summary>Keep depth writes on while boards overlap, then switch the separated boards to alpha blending.</summary>
        private void LateUpdate()
        {
            if (Time.time < _fadeAt)
                return;
            _fadeAt = float.PositiveInfinity;
            if (!Playback.IsActive || !_arcMaterial)
                return;
            foreach (Transform piece in Playback.Root.transform)
                piece.GetComponent<Renderer>().sharedMaterial = _arcMaterial;
        }

        private void ApplyDamage(float damage)
        {
            Health = Mathf.Max(0f, Health - damage);
            DamageCount++;
            _status = $"Impact   {damage:0} damage";
        }

        /// <summary>Wakes only this play's physical boards and pushes them back towards the camera.</summary>
        public int Push()
        {
            if (!Playback.IsActive || Effect.Motion != FragmentMotion.Physics3D)
                return 0;
            int count = 0;
            foreach (var body in Playback.Root.GetComponentsInChildren<Rigidbody>())
            {
                if (body.isKinematic)
                    continue;
                body.AddForce(new Vector3(-1.5f, 3.5f, -1.9f), ForceMode.VelocityChange);
                count++;
            }
            _status = $"Second impulse   {count} boards";
            return count;
        }

        /// <summary>Returns the active lease before revealing the intact renderer and collider.</summary>
        public void ResetCrate()
        {
            if (_applying)
                return;
            if (Playback.IsActive)
                Playback.Cancel();
            Playback = default;
            _fadeAt = float.PositiveInfinity;
            _shell.enabled = _intact.enabled = true;
            Health = Integrity;
            DamageCount = BreakCount = 0;
            _status = null;
        }

        /// <summary>Replays the same hit on the same asset, keeping physical pieces available for a second push.</summary>
        public bool Replay(FragmentMotion motion)
        {
            if (_applying || (motion != FragmentMotion.Physics3D && motion != FragmentMotion.Procedural))
                return false;
            ResetCrate();
            Effect.Motion = motion;
            Effect.Hold = motion == FragmentMotion.Physics3D;
            return Strike();
        }

        private void OnGUI()
        {
            const float width = 508f;
            float scale = Mathf.Min(1.2f, Screen.width / (width + 24f), Screen.height / 360f);
            if (scale <= 0f)
                return;
            var matrix = GUI.matrix;
            var color = GUI.color;
            bool enabled = GUI.enabled;
            GUI.matrix = Matrix4x4.Scale(new Vector3(scale, scale, 1));
            try
            {
                float x = (Screen.width / scale - width) * 0.5f;
                float y = Screen.height / scale - 90f;
                Panel(new Rect(x, y, width, 78), new Color(0.045f, 0.075f, 0.11f, 0.96f));
                Panel(new Rect(x, y, width * Health / Integrity, 3), new Color(0.98f, 0.65f, 0.24f));
                GUI.color = Color.white;
                string mode = Effect.Motion == FragmentMotion.Physics3D ? "RIGIDBODY" : "PROCEDURAL";
                GUI.Label(new Rect(x + 12, y + 9, width - 24, 24),
                    $"<b>CRATE</b>   /   {mode}      {Health:0} HP      {_status ?? "Hit the crate or replay a mode"}");
                GUI.enabled = !IsBroken;
                if (GUI.Button(new Rect(x + 10, y + 36, 66, 31), "Tap  4"))
                    Strike(0.1f);
                if (GUI.Button(new Rect(x + 80, y + 36, 78, 31), "Hit  40"))
                    Strike();
                GUI.enabled = Playback.IsActive && Effect.Motion == FragmentMotion.Physics3D;
                if (GUI.Button(new Rect(x + 162, y + 36, 65, 31), "Push"))
                    Push();
                GUI.enabled = true;
                if (GUI.Button(new Rect(x + 231, y + 36, 65, 31), "Reset"))
                    ResetCrate();
                if (GUI.Button(new Rect(x + 305, y + 36, 89, 31), "Replay  3D"))
                    Replay(FragmentMotion.Physics3D);
                if (GUI.Button(new Rect(x + 398, y + 36, 100, 31), "Replay  Arc"))
                    Replay(FragmentMotion.Procedural);
            }
            finally
            {
                GUI.enabled = enabled;
                GUI.color = color;
                GUI.matrix = matrix;
            }
        }

        private static void Panel(Rect rect, Color color)
        {
            GUI.color = color;
            GUI.DrawTexture(rect, Texture2D.whiteTexture);
        }
    }
}
