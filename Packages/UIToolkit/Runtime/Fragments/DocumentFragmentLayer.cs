// Crop textures before rotating each piece. A native shape mask preserves more complex image sources.
using UnityEngine;
using UnityEngine.UIElements;

namespace Yu5h1Lib.UIToolkit
{
    /// <summary>A pooled sibling layer tied to one document tree and panel for the duration of a play.</summary>
    internal sealed class DocumentFragmentLayer : IFragmentLayer
    {
        private readonly VisualElement layer = new VisualElement { pickingMode = PickingMode.Ignore };
        private readonly Image[] images;
        private UIDocument document;
        private VisualElement root;
        private VisualElement target;
        private IPanel panel;
        private bool disposed;

        internal DocumentFragmentLayer(int count)
        {
            layer.style.position = Position.Absolute;
            images = new Image[count];
            for (int i = 0; i < count; ++i)
            {
                var clip = new VisualElement { pickingMode = PickingMode.Ignore };
                clip.style.position = Position.Absolute;
                var image = new Image { pickingMode = PickingMode.Ignore };
                image.style.position = Position.Absolute;
                images[i] = image;
                clip.Add(image);
                layer.Add(clip);
            }
        }

        public bool Alive => document && document.isActiveAndEnabled && document.rootVisualElement == root &&
                             panel != null && root.panel == panel && layer.panel == panel &&
                             target.hierarchy.parent == layer.hierarchy.parent && root.Contains(target);

        public bool Stage(IFragmentSurface source, Rect[] cells, out string error)
        {
            Stop();
            if (disposed || source is not DocumentFragmentAdapter adapter || cells == null ||
                cells.Length == 0 || cells.Length != images.Length)
            {
                error = "The document fragment layer needs a compatible UIDocument and grid.";
                return false;
            }
            if (!adapter.Find(out var element, out error)) return false;

            document = (UIDocument)adapter.Raw;
            root = document.rootVisualElement;
            panel = root.panel;
            target = element;
            var parent = element.hierarchy.parent;
            var layout = element.layout;
            var style = element.resolvedStyle;
            layer.style.display = DisplayStyle.None;
            layer.style.left = layout.x - parent.resolvedStyle.borderLeftWidth;
            layer.style.top = layout.y - parent.resolvedStyle.borderTopWidth;
            layer.style.width = layout.width;
            layer.style.height = layout.height;
            layer.style.opacity = style.opacity;
            layer.style.translate = new Translate(style.translate.x, style.translate.y);
            layer.style.rotate = style.rotate;
            layer.style.scale = style.scale;
            layer.style.transformOrigin = new TransformOrigin(style.transformOrigin.x, style.transformOrigin.y);
            for (int i = 0; i < images.Length; ++i)
            {
                Rect cell = cells[i];
                float left = layout.width * cell.xMin;
                float top = layout.height * (1f - cell.yMax);
                var image = images[i];
                var clip = image.parent;
                clip.style.left = left;
                clip.style.top = top;
                clip.style.width = layout.width * cell.width;
                clip.style.height = layout.height * cell.height;
                SetPiece(i, Vector2.zero, 0, 1);
                CopyImage(element, image, new Rect(left, top, layout.width * cell.width, layout.height * cell.height));
            }
            parent.hierarchy.Insert(parent.hierarchy.IndexOf(element) + 1, layer);
            return true;
        }

        /// <summary>
        /// A rectangular overflow clip in UI Toolkit can be screen-aligned after rotation.
        /// For backgrounds, sprites and vector images a subpixel radius selects a stencil shape mask.
        /// A texture already has exact geometry and needs no mask.
        /// </summary>
        private static void CopyImage(VisualElement element, Image copy, Rect cell)
        {
            var clip = copy.parent;
            copy.style.display = DisplayStyle.Flex;
            if (element is Image texture && texture.image)
            {
                clip.style.overflow = Overflow.Visible;
                clip.style.borderTopLeftRadius = 0;
                CropTexture(texture, copy, cell);
                return;
            }

            clip.style.overflow = Overflow.Hidden;
            clip.style.borderTopLeftRadius = .01f;
            var style = element.resolvedStyle;
            if (element is Image source && (source.sprite || source.vectorImage))
            {
                Rect content = source.contentRect;
                copy.style.left = content.x - cell.x;
                copy.style.top = content.y - cell.y;
                copy.style.width = content.width;
                copy.style.height = content.height;
                if (source.sprite) copy.sprite = source.sprite;
                else copy.vectorImage = source.vectorImage;
                copy.uv = source.uv;
                copy.scaleMode = source.scaleMode;
                copy.tintColor = source.tintColor;
                return;
            }

            copy.style.left = style.borderLeftWidth - cell.x;
            copy.style.top = style.borderTopWidth - cell.y;
            copy.style.width = element.layout.width - style.borderLeftWidth - style.borderRightWidth;
            copy.style.height = element.layout.height - style.borderTopWidth - style.borderBottomWidth;
            copy.style.backgroundImage = style.backgroundImage;
            copy.style.backgroundSize = style.backgroundSize;
            copy.style.backgroundPositionX = style.backgroundPositionX;
            copy.style.backgroundPositionY = style.backgroundPositionY;
            copy.style.backgroundRepeat = style.backgroundRepeat;
            copy.style.unityBackgroundImageTintColor = style.unityBackgroundImageTintColor;
            copy.style.unitySliceLeft = style.unitySliceLeft;
            copy.style.unitySliceRight = style.unitySliceRight;
            copy.style.unitySliceTop = style.unitySliceTop;
            copy.style.unitySliceBottom = style.unitySliceBottom;
            copy.style.unitySliceScale = style.unitySliceScale;
        }

        /// <summary>Intersects the fitted texture with the cell, converting downward layout Y to upward UV Y.</summary>
        private static void CropTexture(Image source, Image copy, Rect cell)
        {
            Rect uv = source.uv;
            Rect content = source.contentRect;
            Rect draw = content;
            if (source.scaleMode != ScaleMode.StretchToFill)
            {
                var size = new Vector2(Mathf.Abs(uv.width * source.image.width), Mathf.Abs(uv.height * source.image.height));
                Vector2 ratio = content.size / size;
                size *= source.scaleMode == ScaleMode.ScaleToFit
                    ? Mathf.Min(ratio.x, ratio.y) : Mathf.Max(ratio.x, ratio.y);
                draw = new Rect(content.center - size * .5f, size);
            }

            Vector2 min = Vector2.Max(cell.min, Vector2.Max(content.min, draw.min));
            Vector2 max = Vector2.Min(cell.max, Vector2.Min(content.max, draw.max));
            if (min.x >= max.x || min.y >= max.y || !draw.IsValid())
            {
                copy.style.display = DisplayStyle.None;
                return;
            }

            Vector2 sizeUV = uv.size / draw.size;
            var offset = new Vector2(min.x - draw.xMin, draw.yMax - max.y);
            copy.style.left = min.x - cell.x;
            copy.style.top = min.y - cell.y;
            copy.style.width = max.x - min.x;
            copy.style.height = max.y - min.y;
            copy.image = source.image;
            copy.uv = new Rect(uv.position + Vector2.Scale(offset, sizeUV), Vector2.Scale(max - min, sizeUV));
            copy.scaleMode = ScaleMode.StretchToFill;
            copy.tintColor = source.tintColor;
        }

        public void Begin()
        {
            if (Alive) layer.style.display = DisplayStyle.Flex;
        }

        public void SetPiece(int index, Vector2 offset, float angle, float opacity)
        {
            var clip = images[index].parent;
            clip.style.translate = new Translate(offset.x, -offset.y);
            clip.style.rotate = new Rotate(Angle.Degrees(-angle));
            clip.style.opacity = opacity;
        }

        public void Stop()
        {
            layer.RemoveFromHierarchy();
            document = null;
            root = target = null;
            panel = null;
            foreach (var image in images)
            {
                image.image = null;
                image.sprite = null;
                image.vectorImage = null;
                image.style.backgroundImage = StyleKeyword.Null;
            }
        }

        public void Dispose()
        {
            Stop();
            disposed = true;
        }
    }
}
