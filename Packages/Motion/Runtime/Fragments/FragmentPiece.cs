// Pose, visibility, material overrides and motion are private to one reusable piece.
using UnityEngine;

namespace Yu5h1Lib
{
    /// <summary>Restores an authored piece while the whole group is still inactive.</summary>
    internal sealed class FragmentPiece
    {
        private static readonly int BaseColor = Shader.PropertyToID("_BaseColor");
        private static readonly int ColorId = Shader.PropertyToID("_Color");
        private readonly Transform transform;
        private readonly Vector3 position, scale;
        private readonly Quaternion rotation;
        private readonly int layer, order;
        private readonly Renderer renderer;
        private readonly SpriteRenderer sprite;
        private readonly Sprite image;
        private readonly MeshFilter filter;
        private readonly Mesh mesh;
        private readonly FragmentSkinPiece skin;
        private readonly Material[] materials;
        private readonly int[] colorIds;
        private readonly Color[] colors;
        private readonly System.Collections.Generic.List<Material> current;
        private readonly MaterialPropertyBlock block;
        private readonly IFragmentMotion motion;
        private readonly FragmentMotion mode;
        private readonly Component body;
        private readonly FragmentContact[] contacts;
        private Color tint;
        private float opacity;
        private Vector3 velocity, spin;

        internal bool Intact
        {
            get
            {
                if (!transform || !renderer || (mode != FragmentMotion.Procedural && !body)) return false;
                if (motion is FragmentParticleBody particle && !particle.Intact) return false;
                if (sprite ? !image : !filter || !mesh) return false;
                foreach (var contact in contacts)
                    if (!contact.Collider) return false;
                return true;
            }
        }

        internal FragmentPiece(Transform piece, FragmentMotion mode, FragmentParticleWorld world,
            FragmentSkinMap map, int index)
        {
            this.mode = mode;
            transform = piece;
            position = piece.localPosition;
            rotation = piece.localRotation;
            scale = piece.localScale;
            layer = piece.gameObject.layer;
            renderer = piece.GetComponent<Renderer>();
            order = renderer.sortingOrder;
            sprite = renderer as SpriteRenderer;
            materials = renderer.sharedMaterials;
            current = new System.Collections.Generic.List<Material>(materials.Length);
            if (sprite)
            {
                image = sprite.sprite;
                colors = new[] { sprite.color };
            }
            else
            {
                filter = piece.GetComponent<MeshFilter>();
                block = new MaterialPropertyBlock();
                colors = new Color[materials.Length];
                colorIds = new int[materials.Length];
                for (int i = 0; i < materials.Length; i++)
                {
                    var material = materials[i];
                    colorIds[i] = material && material.HasProperty(BaseColor) ? BaseColor : ColorId;
                    colors[i] = material && material.HasProperty(colorIds[i]) ? material.GetColor(colorIds[i]) : Color.white;
                }
            }
            if (mode == FragmentMotion.Physics3D || mode == FragmentMotion.PhysicsParticles) body = piece.GetComponent<Rigidbody>();
            if (mode == FragmentMotion.Physics2D) body = piece.GetComponent<Rigidbody2D>();
            contacts = FragmentContact.Capture(piece);
            try
            {
                motion = mode == FragmentMotion.Procedural ? new FragmentArc(piece) :
                    mode == FragmentMotion.PhysicsParticles ? world.Rent(piece) :
                    FragmentData.CreateMotion(mode, piece.gameObject);
                motion.Stop();
                if (!sprite)
                {
                    if (map != null) skin = new FragmentSkinPiece(filter, map, index);
                    mesh = filter.sharedMesh;
                }
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        internal bool Stage(FragmentSourceSnapshot snapshot, in FragmentPlaybackSettings settings, FragmentHit hit,
            int index, FragmentSkinPose pose, out string error)
        {
            error = null;
            transform.SetLocalPositionAndRotation(position, rotation);
            transform.localScale = scale;
            transform.gameObject.layer = layer;
            transform.gameObject.SetActive(true);
            renderer.enabled = true;
            renderer.sortingLayerID = snapshot.SortingLayerID;
            renderer.sortingOrder = snapshot.SortingOrder + order;
            if (sprite)
            {
                if (sprite.sprite != image) sprite.sprite = image;
            }
            else if (filter.sharedMesh != mesh) filter.sharedMesh = mesh;
            if (skin != null && !skin.TryApply(pose, mode, out error)) return false;
            if (skin != null && motion is FragmentParticleBody particle && !particle.Fit(out error)) return false;
            renderer.GetSharedMaterials(current);
            bool changed = current.Count != materials.Length;
            for (int i = 0; !changed && i < materials.Length; i++) changed = current[i] != materials[i];
            if (changed) renderer.sharedMaterials = materials;
            foreach (var contact in contacts) contact.Restore(mode == FragmentMotion.Physics2D || mode == FragmentMotion.Physics3D);
            tint = snapshot.Color;
            ApplyOpacity(1f);
            FragmentLaunch.Calculate(hit, transform.position, settings.Seed, index, settings.Speed, settings.Spin,
                settings.Direction, out velocity, out spin);
            if (!float.IsFinite(velocity.sqrMagnitude + spin.sqrMagnitude))
                throw new System.ArgumentException("The hit produces non-finite velocities.");
            return true;
        }

        internal void Begin() => motion.Begin(velocity, spin);

        internal bool Push(Vector3 change)
        {
            if (motion is FragmentParticleBody particle) particle.Push(change);
            else if (body is Rigidbody rigid && !rigid.isKinematic) rigid.AddForce(change, ForceMode.VelocityChange);
            else return false;
            return true;
        }

        internal void Dispose()
        {
            skin?.Dispose();
            (motion as System.IDisposable)?.Dispose();
        }

        internal void Tick(float elapsed, float alpha)
        {
            motion.Step(elapsed);
            if (alpha != opacity) ApplyOpacity(alpha);
        }

        private void ApplyOpacity(float alpha)
        {
            opacity = alpha;
            Color source = tint;
            source.a *= alpha;
            if (sprite) sprite.color = source * colors[0];
            else for (int i = 0; i < colors.Length; i++)
            {
                block.Clear();
                block.SetColor(colorIds[i], source * colors[i]);
                if (colors.Length == 1) renderer.SetPropertyBlock(block);
                else renderer.SetPropertyBlock(block, i);
            }
        }

        internal void Stop()
        {
            motion.Stop();
            if (sprite) sprite.color = colors[0];
            renderer.SetPropertyBlock(null);
            if (materials.Length > 1)
            {
                renderer.GetSharedMaterials(current);
                for (int i = 0; i < current.Count; i++) renderer.SetPropertyBlock(null, i);
            }
        }
    }

    /// <summary>Absolute-time visual trajectory with no live collision proxies.</summary>
    internal sealed class FragmentArc : IFragmentMotion
    {
        private readonly Transform piece;
        private readonly bool planar;
        private Vector3 position, velocity, spin, gravity;
        private Quaternion rotation;

        internal FragmentArc(Transform piece)
        {
            this.piece = piece;
            if (piece.TryGetComponent<Rigidbody>(out var body))
            {
                body.collisionDetectionMode = CollisionDetectionMode.Discrete;
                body.isKinematic = true;
                body.detectCollisions = false;
            }
            if (piece.TryGetComponent<Rigidbody2D>(out var body2D))
            {
                planar = true;
                body2D.simulated = false;
            }
        }

        public void Begin(Vector3 velocity, Vector3 angularVelocity)
        {
            piece.GetPositionAndRotation(out position, out rotation);
            this.velocity = planar ? new Vector3(velocity.x, velocity.y, 0f) : velocity;
            spin = planar ? Vector3.forward * angularVelocity.z : angularVelocity;
            gravity = planar ? (Vector3)Physics2D.gravity : Physics.gravity;
        }

        public void Step(float elapsed)
        {
            var delta = Quaternion.AngleAxis(spin.magnitude * Mathf.Rad2Deg * elapsed, spin);
            piece.SetPositionAndRotation(position + (velocity + 0.5f * elapsed * gravity) * elapsed, delta * rotation);
        }

        public void Stop() { }
    }
}
