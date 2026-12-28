// Reuse one non-interactive RawImage per piece so parent masks can cull moving pieces independently.
using UnityEngine;
using UnityEngine.UI;

namespace Yu5h1Lib.UI
{
    /// <summary>A sibling of the source inherits its Canvas, clipping ancestors and draw order.</summary>
    internal sealed class CanvasFragmentLayer : IFragmentLayer
    {
        private readonly RawImage[] pieces;
        private readonly Vector2[] centers;
        private RectTransform root;
        private Canvas canvas;
        private Color tint;
        private bool disposed;

        internal CanvasFragmentLayer(int count)
        {
            pieces = new RawImage[count];
            centers = new Vector2[count];
            Build();
        }

        private void Build()
        {
            var host = new GameObject("Canvas Fragments", typeof(RectTransform), typeof(LayoutElement));
            host.SetActive(false);
            host.GetComponent<LayoutElement>().ignoreLayout = true;
            root = (RectTransform)host.transform;
            for (int i = 0; i < pieces.Length; ++i)
            {
                var item = new GameObject("Fragment", typeof(RectTransform), typeof(RawImage));
                item.transform.SetParent(root, false);
                var piece = item.GetComponent<RawImage>();
                piece.raycastTarget = false;
                pieces[i] = piece;
            }
        }

        public bool Alive => canvas && canvas.isActiveAndEnabled && root && root.parent &&
                             root.parent.gameObject.activeInHierarchy && root.childCount == pieces.Length &&
                             (!root.gameObject.activeSelf || pieces[0] && pieces[0].canvas == canvas);

        public bool Stage(IFragmentSurface source, Rect[] cells, out string error)
        {
            Stop();
            if (disposed || source is not CanvasFragmentAdapter adapter || cells == null ||
                cells.Length == 0 || cells.Length != pieces.Length)
            {
                error = "The Canvas fragment layer needs a compatible image and grid.";
                return false;
            }
            if (!adapter.Sample(out Rect bounds, out Rect uv, out error)) return false;

            var graphic = (MaskableGraphic)adapter.Raw;
            RectTransform target = graphic.rectTransform;
            if (!root) Build();
            canvas = graphic.canvas;
            root.gameObject.layer = graphic.gameObject.layer;
            root.SetParent(target.parent, false);
            root.SetSiblingIndex(target.GetSiblingIndex() + 1);
            root.pivot = target.pivot;
            root.sizeDelta = target.rect.size;
            root.localPosition = target.localPosition;
            root.localScale = target.localScale;
            root.localRotation = target.localRotation;
            tint = graphic.color * graphic.canvasRenderer.GetColor();

            for (int i = 0; i < pieces.Length; ++i)
            {
                var piece = pieces[i];
                piece.gameObject.layer = graphic.gameObject.layer;
                piece.texture = graphic.mainTexture;
                piece.material = graphic.material;
                piece.maskable = graphic.maskable;
                Rect cell = cells[i];
                piece.uvRect = new Rect(uv.position + Vector2.Scale(uv.size, cell.position),
                    Vector2.Scale(uv.size, cell.size));
                piece.rectTransform.sizeDelta = Vector2.Scale(bounds.size, cell.size);
                centers[i] = bounds.position + Vector2.Scale(bounds.size, cell.center);
                SetPiece(i, Vector2.zero, 0, 1);
            }
            return true;
        }

        public void Begin()
        {
            if (Alive) root.gameObject.SetActive(true);
        }

        public void SetPiece(int index, Vector2 offset, float angle, float opacity)
        {
            var piece = pieces[index];
            piece.rectTransform.localPosition = centers[index] + offset;
            piece.rectTransform.localRotation = Quaternion.Euler(0, 0, angle);
            Color color = tint;
            color.a *= opacity;
            piece.color = color;
        }

        public void Stop()
        {
            canvas = null;
            if (!root) return;
            root.gameObject.SetActive(false);
            if (root.parent) root.SetParent(null, false);
            foreach (var piece in pieces)
            {
                if (!piece) continue;
                piece.texture = null;
                piece.material = null;
            }
        }

        public void Dispose()
        {
            Stop();
            disposed = true;
            if (!root) return;
            if (Application.isPlaying) Object.Destroy(root.gameObject);
            else Object.DestroyImmediate(root.gameObject);
            root = null;
        }
    }
}
