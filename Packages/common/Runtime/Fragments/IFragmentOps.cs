// Fragment sources expose the original component without adding a behaviour to a scene object.
using UnityEngine;

namespace Yu5h1Lib
{
    /// <summary>Checks the current source independently of the chosen pieces and motion.</summary>
    public interface IFragmentOps : IAdapter<Component>
    {
        bool Validate(out string error);
    }

    /// <summary>The stable geometry identity for a source backed by an asset.</summary>
    public interface IFragmentSource : IFragmentOps
    {
        Object Asset { get; }
    }

    /// <summary>World pose and appearance sampled before the hit can disable or reuse the source.</summary>
    public readonly struct FragmentSourceSnapshot
    {
        public Vector3 Position { get; }
        public Quaternion Rotation { get; }
        public Vector3 Scale { get; }
        public Color Color { get; }
        public int SortingLayerID { get; }
        public int SortingOrder { get; }
        public Object Asset { get; }

        public static FragmentSourceSnapshot Capture(IFragmentOps source) => new FragmentSourceSnapshot(source);

        private FragmentSourceSnapshot(IFragmentOps source)
        {
            var raw = source.Raw;
            var transform = raw.transform;
            var renderer = raw as Renderer;
            var sprite = raw as SpriteRenderer;
            var scale = transform.lossyScale;
            if (sprite && sprite.flipX) scale.x = -scale.x;
            if (sprite && sprite.flipY) scale.y = -scale.y;
            Position = transform.position;
            Rotation = transform.rotation;
            Scale = scale;
            Color = sprite ? sprite.color : Color.white;
            SortingLayerID = renderer ? renderer.sortingLayerID : 0;
            SortingOrder = renderer ? renderer.sortingOrder : 0;
            Asset = (source as IFragmentSource)?.Asset;
        }
    }
}
