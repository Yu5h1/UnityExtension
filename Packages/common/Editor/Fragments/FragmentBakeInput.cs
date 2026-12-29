// Reads only the authored parts of a pre-cut group. A scene dependency must be cloned or rejected.
using System;
using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Yu5h1Lib.EditorExtension
{
    /// <summary>Validates the entire recipe and fingerprints copied fields before changing any asset.</summary>
    internal sealed class FragmentBakeInput
    {
        private const int FormatVersion = 2;
        private readonly StringBuilder signature = new StringBuilder();
        private readonly Dictionary<Object, string> references = new Dictionary<Object, string>();
        private readonly GameObject root;

        internal readonly Dictionary<Object, string> Embedded = new Dictionary<Object, string>();
        internal readonly string Fingerprint;
        internal readonly FragmentMotion Motion;
        private readonly Mesh skinSource;

        internal FragmentSkinMap BuildSkinMap() => skinSource ? FragmentSkinMap.Create(skinSource, root) : null;

        internal bool UsesGeneratedAssets(Object[] generated) =>
            Array.Exists(generated, item => item && references.ContainsKey(item));

        internal FragmentBakeInput(Component source, GameObject root)
        {
            var ops = FragmentSourceResolver.Resolve(source);
            if (ops == null || !ops.Raw)
                throw new ArgumentException("Assign a fragment source with a registered adapter.", nameof(source));
            if (!ops.Validate(out var error))
                throw new ArgumentException(error, nameof(source));
            if (!root || root.transform.childCount == 0)
                throw new ArgumentException("Choose a pre-cut group with at least one child.", nameof(root));

            this.root = root;
            signature.Append(FormatVersion).Append('|').Append(ops.Raw.GetType().FullName);
            if (ops is IFragmentSource provider)
            {
                if (!IsAsset(provider.Asset))
                    throw new ArgumentException("Save the source mesh or sprite as an asset before baking.", nameof(source));
                RecordReference(provider.Asset);
            }
            if (ops.Raw is SpriteRenderer sprite)
            {
                signature.Append(sprite.drawMode);
                if (sprite.drawMode != SpriteDrawMode.Simple)
                    signature.Append(sprite.size.ToString("R", System.Globalization.CultureInfo.InvariantCulture));
            }

            var first = root.transform.GetChild(0);
            Motion = first.TryGetComponent<Rigidbody2D>(out _) ? FragmentMotion.Physics2D :
                first.TryGetComponent<Rigidbody>(out _) ? FragmentMotion.Physics3D : FragmentMotion.Procedural;
            if (ops.Raw is SkinnedMeshRenderer skin)
            {
                if (Motion == FragmentMotion.Physics2D)
                    throw new ArgumentException(FragmentSkinMap.MotionError, nameof(root));
                skinSource = skin.sharedMesh;
                signature.Append("|skin:1");
            }

            foreach (Transform piece in root.transform)
            {
                if (!FragmentData.ValidatePiece(piece, Motion, out error))
                    throw new ArgumentException(skinSource ? FragmentSkinMap.MotionError + " " + error : error, nameof(root));
                if (piece.childCount != 0)
                    throw new ArgumentException($"Flatten nested geometry under '{piece.name}' before baking.");
                ValidateScale(piece);
                signature.Append('|').Append(piece.name).Append('|').Append(piece.gameObject.layer);
                signature.Append(JsonUtility.ToJson(piece.localPosition))
                    .Append(JsonUtility.ToJson(piece.localRotation))
                    .Append(JsonUtility.ToJson(piece.localScale));
                foreach (var component in piece.GetComponents<Component>())
                {
                    if (!IsPieceComponent(component)) continue;
                    ValidateComponent(component);
                    RecordFields(component);
                }
            }
            Fingerprint = Hash128.Compute(signature.ToString()).ToString();
        }

        private void ValidateScale(Transform piece)
        {
            var scale = piece.localScale;
            if (scale.x == 0 || scale.y == 0 || scale.z == 0 ||
                Motion == FragmentMotion.Physics3D && (scale.x < 0 || scale.y < 0 || scale.z < 0))
                throw new ArgumentException($"Bake the unsupported scale into the geometry of '{piece.name}'.");
        }

        private void ValidateComponent(Component component)
        {
            if ((component is Rigidbody2D or Collider2D) && Motion != FragmentMotion.Physics2D ||
                (component is Rigidbody or Collider) && Motion != FragmentMotion.Physics3D)
                throw new ArgumentException($"Mixed or incomplete physics setup on '{component.name}'.");
            if (component is MeshCollider mesh && (!mesh.sharedMesh || !mesh.convex))
                throw new ArgumentException($"Dynamic piece '{component.name}' needs a convex collision mesh.");
            if (component is Renderer renderer)
            {
                var materials = renderer.sharedMaterials;
                if (materials.Length == 0 || Array.Exists(materials, material => !material || !material.shader))
                    throw new ArgumentException($"Missing material or shader on '{component.name}'.");
            }
        }

        private static bool IsPieceComponent(Component component) =>
            component is MeshFilter or MeshRenderer or SpriteRenderer or Rigidbody or Rigidbody2D or Collider or Collider2D;

        private static bool IsAsset(Object value)
        {
            if (!value || !EditorUtility.IsPersistent(value)) return false;
            string path = AssetDatabase.GetAssetPath(value);
            return !path.IsEmpty() && !path.EndsWith(".unity", StringComparison.OrdinalIgnoreCase);
        }

        private void RecordReference(Object value)
        {
            if (!value || value is GameObject or Component)
            {
                signature.Append("|null");
                return;
            }
            if (references.TryGetValue(value, out var fingerprint))
            {
                signature.Append('|').Append(fingerprint);
                return;
            }
            int start = signature.Length;
            signature.Append(value.GetType().FullName);
            if (IsAsset(value))
            {
                string path = AssetDatabase.GetAssetPath(value);
                if (AssetDatabase.TryGetGUIDAndLocalFileIdentifier(value, out string guid, out long id))
                    signature.Append(guid).Append('/').Append(id);
                else
                    signature.Append(path).Append('/').Append(value.name);
                if (path.StartsWith("Assets/", StringComparison.Ordinal) || path.StartsWith("Packages/", StringComparison.Ordinal))
                    signature.Append(AssetDatabase.GetAssetDependencyHash(path));
            }
            else
            {
                if (!(value is Mesh or Material))
                    throw new ArgumentException($"Save the embedded {value.GetType().Name} '{value.name}' as an asset before baking.");
                RecordFields(value);
                var id = GlobalObjectId.GetGlobalObjectIdSlow(value);
                string key = id.targetObjectId != 0 && id.assetGUID != default
                    ? id.ToString() : "content:" + Hash128.Compute(signature.ToString(start, signature.Length - start));
                Embedded.Add(value, key);
                signature.Append('|').Append(key);
            }
            fingerprint = Hash128.Compute(signature.ToString(start, signature.Length - start)).ToString();
            references.Add(value, fingerprint);
            signature.Length = start;
            signature.Append('|').Append(fingerprint);
        }

        private static bool IsOwnerProperty(SerializedProperty property) =>
            property.depth == 0 && property.name is "m_GameObject" or "m_PrefabAsset" or
                "m_PrefabInstance" or "m_CorrespondingSourceObject" or "m_ObjectHideFlags";

        private void RecordFields(Object value)
        {
            signature.Append('|').Append(value.GetType().FullName);
            using var serialized = new SerializedObject(value);
            var property = serialized.GetIterator();
            bool enter = true;
            while (property.Next(enter))
            {
                enter = false;
                if (IsOwnerProperty(property)) continue;
                if (property.propertyType == SerializedPropertyType.ObjectReference)
                    RecordReference(property.objectReferenceValue);
                else if (property.propertyType == SerializedPropertyType.Generic && !(value is Mesh))
                    enter = true;
                else
                    signature.Append(property.contentHash);
            }
        }

        /// <summary>Copies a whitelist onto inactive objects, so source scripts cannot run on the copy.</summary>
        internal GameObject BuildTemplate(string name)
        {
            var template = new GameObject(name);
            template.SetActive(false);
            try
            {
                foreach (Transform piece in root.transform)
                {
                    var child = new GameObject(piece.name) { layer = piece.gameObject.layer };
                    child.transform.SetParent(template.transform, false);
                    child.transform.SetLocalPositionAndRotation(piece.localPosition, piece.localRotation);
                    child.transform.localScale = piece.localScale;
                    foreach (var component in piece.GetComponents<Component>())
                    {
                        if (!IsPieceComponent(component)) continue;
                        var target = child.AddComponent(component.GetType());
                        if (!target) throw new InvalidOperationException($"Could not copy {component.GetType().Name} on '{piece.name}'.");
                        EditorUtility.CopySerialized(component, target);
                    }
                    if (!FragmentData.ValidatePiece(child.transform, Motion, out string error))
                        throw new InvalidOperationException(error);
                }
                return template;
            }
            catch
            {
                Object.DestroyImmediate(template);
                throw;
            }
        }

        /// <summary>Replaces embedded assets and drops scene-only links such as a renderer probe anchor.</summary>
        internal static void Remap(GameObject template, Dictionary<Object, Object> embedded)
        {
            foreach (var component in template.GetComponentsInChildren<Component>(true))
            {
                if (!IsPieceComponent(component)) continue;
                using var serialized = new SerializedObject(component);
                var property = serialized.GetIterator();
                bool enter = true;
                while (property.Next(enter))
                {
                    enter = false;
                    if (IsOwnerProperty(property)) continue;
                    if (property.propertyType == SerializedPropertyType.Generic)
                        enter = true;
                    else if (property.propertyType == SerializedPropertyType.ObjectReference)
                    {
                        var value = property.objectReferenceValue;
                        if (value is GameObject or Component) property.objectReferenceValue = null;
                        else if (value && embedded.TryGetValue(value, out var asset)) property.objectReferenceValue = asset;
                    }
                }
                serialized.ApplyModifiedPropertiesWithoutUndo();
            }
        }
    }
}
