// Bind concrete uGUI image types only. Their normalised grid uses the same Canvas drawing layer.
using System;
using UnityEngine;
using UnityEngine.Scripting;
using UnityEngine.Sprites;
using UnityEngine.UI;
using Yu5h1Lib.Common;

[assembly: AlwaysLinkAssembly]

namespace Yu5h1Lib.UI
{
    /// <summary>Samples a rectangular image under a Canvas without requiring a live layout for editor binding.</summary>
    public abstract class CanvasFragmentAdapter : OpsBase<MaskableGraphic>, IFragmentSurface
    {
        private static readonly Func<int, IFragmentLayer> create = count => new CanvasFragmentLayer(count);

        private protected CanvasFragmentAdapter(MaskableGraphic source) : base(source) { }

        public bool NeedsElementName => false;
        public Func<int, IFragmentLayer> CreateLayer => create;
        public abstract bool Validate(out string error);
        public bool Resolve(string elementName, out string error) => Sample(out _, out _, out error);

        internal bool Sample(out Rect bounds, out Rect uv, out string error)
        {
            bounds = uv = default;
            if (!Validate(out error)) return false;
            if (!c.isActiveAndEnabled || !c.canvas || !c.canvas.isActiveAndEnabled ||
                !c.rectTransform.parent || c.canvas.transform == c.transform)
            {
                error = "The image must be active below a Canvas with a parent for the fragment layer.";
                return false;
            }

            bounds = c.GetPixelAdjustedRect();
            uv = GetUV(ref bounds);
            if (!bounds.IsValid() || !uv.IsFinite() || uv.width == 0 || uv.height == 0)
            {
                error = "The image needs a non-empty layout and a finite, non-empty UV rectangle.";
                return false;
            }
            return true;
        }

        internal abstract Rect GetUV(ref Rect bounds);
    }

    /// <summary>Matches the pivot, aspect fitting, padding and atlas rectangle of a Simple Image.</summary>
    [AdapterRegistration(typeof(Image), typeof(IFragmentOps))]
    public sealed class ImageFragmentAdapter : CanvasFragmentAdapter
    {
        [Preserve] public ImageFragmentAdapter(Image image) : base(image) { }

        public override bool Validate(out string error)
        {
            var image = (Image)c;
            if (!image || image.type != Image.Type.Simple || image.useSpriteMesh)
                error = "Image fragments require a Simple Image with Use Sprite Mesh disabled.";
            else if (image.overrideSprite is Sprite sprite &&
                     (!sprite.texture || sprite.associatedAlphaSplitTexture ||
                      sprite.packed && sprite.packingRotation != SpritePackingRotation.None))
                error = "The sprite needs a single texture without packing rotation or a split alpha channel.";
            else error = null;
            return error == null;
        }

        internal override Rect GetUV(ref Rect bounds)
        {
            var image = (Image)c;
            var sprite = image.overrideSprite;
            if (!sprite) return new Rect(0, 0, 1, 1);

            Vector2 size = sprite.rect.size;
            if (image.preserveAspect)
            {
                var fitted = size * Mathf.Min(bounds.width / size.x, bounds.height / size.y);
                bounds.position += Vector2.Scale(bounds.size - fitted, image.rectTransform.pivot);
                bounds.size = fitted;
            }
            Vector4 padding = DataUtility.GetPadding(sprite);
            var scale = new Vector2(bounds.width / Mathf.Round(size.x), bounds.height / Mathf.Round(size.y));
            bounds = Rect.MinMaxRect(bounds.xMin + padding.x * scale.x, bounds.yMin + padding.y * scale.y,
                bounds.xMax - padding.z * scale.x, bounds.yMax - padding.w * scale.y);
            Vector4 uv = DataUtility.GetOuterUV(sprite);
            return Rect.MinMaxRect(uv.x, uv.y, uv.z, uv.w);
        }
    }

    /// <summary>Preserves user-defined UV ranges including mirrored and repeating regions.</summary>
    [AdapterRegistration(typeof(RawImage), typeof(IFragmentOps))]
    public sealed class RawImageFragmentAdapter : CanvasFragmentAdapter
    {
        [Preserve] public RawImageFragmentAdapter(RawImage image) : base(image) { }

        public override bool Validate(out string error)
        {
            error = c && ((RawImage)c).texture ? null : "RawImage fragments require a texture.";
            return error == null;
        }

        internal override Rect GetUV(ref Rect bounds) => ((RawImage)c).uvRect;
    }
}
