// Immutable during playback. The prefab's ordered children own each piece's pose, rendering and physics.
using System;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Yu5h1Lib
{
    /// <summary>Shared pre-cut geometry and the identity of the source it was prepared for.</summary>
    public sealed class FragmentData : ScriptableObject
    {
        [SerializeField, ReadOnly] private GameObject _template;
        [SerializeField, ReadOnly] private Object _sourceAsset;
        [SerializeField, ReadOnly] private int _pieceCount;
        [SerializeField, ReadOnly] private int _version;
        [SerializeField, HideInInspector] private string _sourceType;
        [SerializeField, HideInInspector] private SpriteDrawMode _drawMode;
        [SerializeField, HideInInspector] private Vector2 _spriteSize;

#if UNITY_EDITOR
        [SerializeField, HideInInspector] internal string ownerGuid;
        [SerializeField, HideInInspector] internal string prefabGuid;
        [SerializeField, HideInInspector] internal string inputFingerprint;
        [SerializeField, HideInInspector] internal Object[] generatedObjects = Array.Empty<Object>();
        [SerializeField, HideInInspector] internal string[] generatedKeys = Array.Empty<string>();
#endif

        public GameObject Template => _template;
        public int PieceCount => _pieceCount;
        public int Version => _version;
        public Object SourceAsset => _sourceAsset;

        /// <summary>Configures an in-memory template. Only asset identity is retained from the source.</summary>
        public void Configure(Component source, GameObject template)
        {
            var ops = FragmentSourceResolver.Resolve(source);
            var raw = ops?.Raw;
            _sourceType = raw ? raw.GetType().FullName : null;
            _sourceAsset = (ops as IFragmentSource)?.Asset;
            var sprite = raw as SpriteRenderer;
            _drawMode = sprite ? sprite.drawMode : SpriteDrawMode.Simple;
            _spriteSize = _drawMode == SpriteDrawMode.Simple ? default : sprite.size;
            _template = template;
            _pieceCount = template ? template.transform.childCount : 0;
            _version++;
#if UNITY_EDITOR
            inputFingerprint = null;
#endif
        }

        /// <summary>Checks the current prefab, including missing children and broken asset references.</summary>
        public bool Supports(FragmentMotion motion) => ValidateTemplate(motion, out _);

        public bool Validate(IFragmentOps source, FragmentMotion motion, out string error)
        {
            if (source == null || !source.Raw)
                return Fail("Missing fragment source or source adapter.", out error);
            if (!source.Validate(out error)) return false;

            var asset = (source as IFragmentSource)?.Asset;
            if (source.Raw.GetType().FullName != _sourceType || asset != _sourceAsset ||
                source is IFragmentSource && !asset)
                return Fail("Fragment source does not match the baked asset. Rebuild the fragment data.", out error);
            if (source.Raw is SpriteRenderer sprite &&
                (sprite.drawMode != _drawMode || _drawMode != SpriteDrawMode.Simple && sprite.size != _spriteSize))
                return Fail("Sprite draw mode or dimensions changed. Choose a matching pre-cut template.", out error);

            return ValidateTemplate(motion, out error);
        }

        private bool ValidateTemplate(FragmentMotion motion, out string error)
        {
            if (!_template || _pieceCount == 0)
                return Fail("Missing fragment template or pieces.", out error);
            if (_template.transform.childCount != _pieceCount)
                return Fail("Fragment count has changed. Rebuild the fragment data.", out error);
            for (int i = 0; i < _pieceCount; i++)
            {
                var piece = _template.transform.GetChild(i);
                if (!ValidatePiece(piece, motion, out error)) return false;
            }
            error = null;
            return true;
        }

        internal static bool ValidatePiece(Transform piece, FragmentMotion motion, out string error)
        {
            if (!piece.TryGetComponent<Renderer>(out var renderer) || !renderer.enabled || !renderer.sharedMaterial ||
                !(renderer is SpriteRenderer sprite && sprite.sprite ||
                  renderer is MeshRenderer && piece.TryGetComponent<MeshFilter>(out var filter) &&
                  filter.sharedMesh && filter.sharedMesh.vertexCount > 0))
                return Fail($"Piece '{piece.name}' needs a sprite or mesh, an enabled renderer and a material.", out error);

            switch (motion)
            {
                case FragmentMotion.Physics2D:
                    if (!piece.TryGetComponent<Rigidbody2D>(out var body2D) || body2D.bodyType != RigidbodyType2D.Dynamic ||
                        !piece.TryGetComponent<Collider2D>(out var collider2D) || !collider2D.enabled || collider2D.isTrigger)
                        return Fail($"Piece '{piece.name}' needs a dynamic Rigidbody2D and a solid Collider2D.", out error);
                    break;
                case FragmentMotion.Physics3D:
                case FragmentMotion.PhysicsParticles:
                    if (!piece.TryGetComponent<Rigidbody>(out var body) || body.isKinematic ||
                        !piece.TryGetComponent<Collider>(out var collider) || !collider.enabled || collider.isTrigger ||
                        collider is MeshCollider mesh && (!mesh.convex || !mesh.sharedMesh))
                        return Fail($"Piece '{piece.name}' needs a dynamic Rigidbody and a solid primitive or convex collider.", out error);
                    if (motion == FragmentMotion.PhysicsParticles &&
                        (renderer is not MeshRenderer || collider is not BoxCollider box ||
                         box.center != Vector3.zero || piece.localScale != Vector3.one ||
                         !HasBroadFace(box.size)))
                        return Fail($"Piece '{piece.name}' needs a mesh and a centered, flat box at unit scale for Physics Particles.", out error);
                    break;
                case FragmentMotion.Procedural:
                    break;
                default:
                    return Fail("Unknown fragment motion.", out error);
            }
            error = null;
            return true;
        }

        private static bool HasBroadFace(Vector3 size)
        {
            float thickness = Mathf.Min(size.x, Mathf.Min(size.y, size.z));
            return thickness > 0f && float.IsFinite(size.sqrMagnitude) &&
                (size.x > thickness ? 1 : 0) + (size.y > thickness ? 1 : 0) + (size.z > thickness ? 1 : 0) == 2;
        }

        /// <summary>Creates one native physics driver at pool construction time. The player owns animation.</summary>
        public static IFragmentMotion CreateMotion(FragmentMotion motion, GameObject piece)
        {
            if (!piece) throw new ArgumentNullException(nameof(piece));
            if (motion == FragmentMotion.Physics2D && piece.TryGetComponent<Rigidbody2D>(out var body2D))
                return new FragmentBody2D(body2D);
            if (motion == FragmentMotion.Physics3D && piece.TryGetComponent<Rigidbody>(out var body))
                return new FragmentBody3D(body);
            throw new ArgumentException($"Piece '{piece.name}' has no native body for {motion}.", nameof(motion));
        }

        private static bool Fail(string message, out string error)
        {
            error = message;
            return false;
        }
    }
}
