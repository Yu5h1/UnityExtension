using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace Yu5h1Lib.UI
{
    /// <summary>
    /// Draws the line of the <see cref="LineRenderer"/> on the same GameObject as a uGUI graphic, using
    /// <see cref="LineRenderer.BakeMesh(Mesh, bool)"/>. While enabled the renderer itself is hidden with
    /// <see cref="Renderer.forceRenderingOff"/>, the only property written to it. Widths follow
    /// the UI scale, View alignment is drawn as TransformZ, world-space points stay at their world positions,
    /// and the renderer's materials are replaced by this graphic's material and texture.
    /// </summary>
    [RequireComponent(typeof(CanvasRenderer), typeof(LineRenderer))]
    [AddComponentMenu("UI/Yu5h1Lib/Line Renderer Graphic")]
    public class LineRendererGraphic : MaskableGraphic
    {
        private const int VertexLimit = 65000;

        private static readonly Rect EverywhereRect = new Rect(-1e7f, -1e7f, 2e7f, 2e7f);
        private static byte[] s_LinearToGamma;
        private static Camera s_BakeCamera;
        private static LineRenderer s_Proxy;
        private static Vector3[] s_ProxyPositions = new Vector3[0];
        private static int s_BakeHelperUsers;

        [SerializeField] private Texture _texture;

        private readonly LineMesh _drawn = new LineMesh();
        private readonly LineMesh _current = new LineMesh();
        private readonly LineMesh _proxied = new LineMesh();
        private Mesh _bakeMesh;
        private LineRenderer _lineRenderer;
        private bool _wasForceRenderingOff;
        private bool _warnedVertexLimit;

        /// <summary>The renderer whose line is drawn.</summary>
        public LineRenderer lineRenderer => _lineRenderer ? _lineRenderer : _lineRenderer = GetComponent<LineRenderer>();

        /// <summary>Texture drawn along the line. Tiling texture modes need its wrap mode set to Repeat.</summary>
        public Texture texture
        {
            get => _texture;
            set
            {
                if (_texture == value)
                    return;
                _texture = value;
                SetMaterialDirty();
            }
        }

        public override Texture mainTexture
        {
            get
            {
                if (_texture != null)
                    return _texture;
                if (material != null && material.mainTexture != null)
                    return material.mainTexture;
                return s_WhiteTexture;
            }
        }

        private bool HasDrawableRect
        {
            get
            {
                var rect = rectTransform.rect;
                return rect.width >= 0 && rect.height >= 0;
            }
        }

        protected override void OnEnable()
        {
            s_BakeHelperUsers++;
            _wasForceRenderingOff = lineRenderer.forceRenderingOff;
            SetForceRenderingOff(true);
            Canvas.preWillRenderCanvases += CheckForChanges;
            base.OnEnable();
        }

        protected override void OnDisable()
        {
            Canvas.preWillRenderCanvases -= CheckForChanges;
            if (lineRenderer)
                SetForceRenderingOff(_wasForceRenderingOff);
            if (--s_BakeHelperUsers == 0 && s_BakeCamera)
            {
                Release(s_BakeCamera.gameObject);
                s_BakeCamera = null;
                s_Proxy = null;
            }
            base.OnDisable();
        }

        protected override void OnDestroy()
        {
            if (_bakeMesh)
                Release(_bakeMesh);
            base.OnDestroy();
        }

        /// <summary>The line may reach outside the RectTransform, so only an invalid mask rect culls it.</summary>
        public override void Cull(Rect clipRect, bool validRect) => base.Cull(EverywhereRect, validRect);

        protected override void OnPopulateMesh(VertexHelper vh)
        {
            vh.Clear();
            Capture(_drawn);

            var mesh = _drawn;
            if (_drawn.positions.Count > 0 && lineRenderer.alignment != LineAlignment.TransformZ)
            {
                Bake(CopyToProxy(lineRenderer), _proxied);
                mesh = _proxied;
            }

            var count = mesh.positions.Count;
            if (count >= VertexLimit)
            {
                if (!_warnedVertexLimit)
                    Debug.LogWarning($"{name}: the line has {count} vertices; a uGUI graphic holds fewer than {VertexLimit}, so it is not drawn.", this);
                _warnedVertexLimit = true;
                return;
            }
            _warnedVertexLimit = false;

            Color32 tint = color;
            var gamma = QualitySettings.activeColorSpace == ColorSpace.Linear ? LinearToGamma() : null;
            for (var i = 0; i < count; i++)
            {
                var vertexColor = mesh.colors[i];
                if (gamma != null)
                {
                    vertexColor.r = gamma[vertexColor.r];
                    vertexColor.g = gamma[vertexColor.g];
                    vertexColor.b = gamma[vertexColor.b];
                }
                vh.AddVert(mesh.positions[i], Multiply(vertexColor, tint), mesh.uvs[i]);
            }

            var triangles = mesh.triangles;
            for (var i = 0; i + 2 < triangles.Count; i += 3)
                vh.AddTriangle(triangles[i], triangles[i + 1], triangles[i + 2]);
        }

        private void CheckForChanges()
        {
            if (canvasRenderer.cull || !HasDrawableRect)
                return;
            Capture(_current);
            if (!_current.Matches(_drawn))
                SetVerticesDirty();
        }

        /// <summary>
        /// The line as the renderer is set up, read without writing to it: the change check compares this, and
        /// it is the drawn mesh for a TransformZ line.
        /// </summary>
        private void Capture(LineMesh target)
        {
            target.Clear();

            var line = lineRenderer;
            if (line && line.enabled && line.positionCount >= 2)
                Bake(line, target);
        }

        /// <summary>
        /// Bakes <paramref name="line"/> into <paramref name="target"/> in RectTransform space. A local-space
        /// line bakes without the transform; a world-space line bakes with it, which applies the transform scale
        /// to the width as the renderer does, and is then converted to local space.
        /// </summary>
        private void Bake(LineRenderer line, LineMesh target)
        {
            if (!_bakeMesh)
                _bakeMesh = new Mesh { name = nameof(LineRendererGraphic), hideFlags = HideFlags.HideAndDontSave };
            else
                _bakeMesh.Clear();

            var worldSpace = line.useWorldSpace;
            line.BakeMesh(_bakeMesh, BakeCamera(), worldSpace);

            _bakeMesh.GetVertices(target.positions);
            _bakeMesh.GetColors(target.colors);
            _bakeMesh.GetUVs(0, target.uvs);
            _bakeMesh.GetTriangles(target.triangles, 0);

            if (!worldSpace)
                return;

            var toLocal = rectTransform.worldToLocalMatrix;
            for (var i = 0; i < target.positions.Count; i++)
                target.positions[i] = toLocal.MultiplyPoint3x4(target.positions[i]);
        }

        /// <summary>
        /// BakeMesh needs a camera, and the overload without one takes Camera.main and throws in a scene that
        /// has none. The enabled graphics share this inactive hidden object, which also carries the proxy line;
        /// it is placed on this transform, so the camera faces the way TransformZ does.
        /// </summary>
        private Camera BakeCamera()
        {
            if (!s_BakeCamera)
            {
                var holder = new GameObject(nameof(LineRendererGraphic)) { hideFlags = HideFlags.HideAndDontSave };
                holder.SetActive(false);
                s_BakeCamera = holder.AddComponent<Camera>();
                s_BakeCamera.orthographic = true;
                s_Proxy = holder.AddComponent<LineRenderer>();
                s_Proxy.alignment = LineAlignment.TransformZ;
            }

            var helper = s_BakeCamera.transform;
            helper.SetPositionAndRotation(rectTransform.position, rectTransform.rotation);
            helper.localScale = rectTransform.lossyScale;
            return s_BakeCamera;
        }

        /// <summary>
        /// Copies what shapes the mesh to the TransformZ proxy, so a View line is drawn flat without its
        /// alignment being written, which would dirty the object in the editor. The widthCurve and colorGradient
        /// getters allocate, so this runs only when the mesh is rebuilt.
        /// </summary>
        private static LineRenderer CopyToProxy(LineRenderer source)
        {
            var count = source.positionCount;
            if (s_ProxyPositions.Length < count)
                s_ProxyPositions = new Vector3[count];
            source.GetPositions(s_ProxyPositions);

            s_Proxy.positionCount = count;
            s_Proxy.SetPositions(s_ProxyPositions);
            s_Proxy.useWorldSpace = source.useWorldSpace;
            s_Proxy.loop = source.loop;
            s_Proxy.widthCurve = source.widthCurve;
            s_Proxy.widthMultiplier = source.widthMultiplier;
            s_Proxy.colorGradient = source.colorGradient;
            s_Proxy.numCornerVertices = source.numCornerVertices;
            s_Proxy.numCapVertices = source.numCapVertices;
            s_Proxy.textureMode = source.textureMode;
            s_Proxy.textureScale = source.textureScale;
            s_Proxy.applyActiveColorSpace = source.applyActiveColorSpace;
            s_Proxy.generateLightingData = source.generateLightingData;
            s_Proxy.shadowBias = source.shadowBias;
            return s_Proxy;
        }

        /// <summary>
        /// The property is not serialized, but writing it still flags the renderer dirty in the editor, so a
        /// renderer that was clean is flagged clean again.
        /// </summary>
        private void SetForceRenderingOff(bool value)
        {
#if UNITY_EDITOR
            var wasClean = !UnityEditor.EditorUtility.IsDirty(lineRenderer);
#endif
            lineRenderer.forceRenderingOff = value;
#if UNITY_EDITOR
            if (wasClean)
                UnityEditor.EditorUtility.ClearDirty(lineRenderer);
#endif
        }

        private static void Release(Object value)
        {
            if (Application.isPlaying)
                Destroy(value);
            else
                DestroyImmediate(value);
        }

        private static byte[] LinearToGamma()
        {
            if (s_LinearToGamma != null)
                return s_LinearToGamma;

            s_LinearToGamma = new byte[256];
            for (var i = 0; i < s_LinearToGamma.Length; i++)
                s_LinearToGamma[i] = (byte)Mathf.RoundToInt(Mathf.LinearToGammaSpace(i / 255f) * 255f);
            return s_LinearToGamma;
        }

        private static Color32 Multiply(Color32 a, Color32 b) => new Color32(
            (byte)((a.r * b.r + 127) / 255),
            (byte)((a.g * b.g + 127) / 255),
            (byte)((a.b * b.b + 127) / 255),
            (byte)((a.a * b.a + 127) / 255));

        private sealed class LineMesh
        {
            private const float PositionTolerance = 0.001f;
            private const float UvTolerance = 0.0001f;

            public readonly List<Vector3> positions = new List<Vector3>();
            public readonly List<Color32> colors = new List<Color32>();
            public readonly List<Vector2> uvs = new List<Vector2>();
            public readonly List<int> triangles = new List<int>();

            public void Clear()
            {
                positions.Clear();
                colors.Clear();
                uvs.Clear();
                triangles.Clear();
            }

            public bool Matches(LineMesh other)
            {
                if (positions.Count != other.positions.Count || triangles.Count != other.triangles.Count)
                    return false;

                for (var i = 0; i < positions.Count; i++)
                {
                    if ((positions[i] - other.positions[i]).sqrMagnitude > PositionTolerance * PositionTolerance)
                        return false;
                    if ((uvs[i] - other.uvs[i]).sqrMagnitude > UvTolerance * UvTolerance)
                        return false;
                    var a = colors[i];
                    var b = other.colors[i];
                    if (a.r != b.r || a.g != b.g || a.b != b.b || a.a != b.a)
                        return false;
                }

                for (var i = 0; i < triangles.Count; i++)
                    if (triangles[i] != other.triangles[i])
                        return false;

                return true;
            }
        }
    }
}
