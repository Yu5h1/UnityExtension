// A project can use the shared fragment player without installing this sprite source.
using UnityEngine;
using UnityEngine.Scripting;
using Yu5h1Lib.Common;

[assembly: AlwaysLinkAssembly]

namespace Yu5h1Lib
{
    /// <summary>Identifies the source sprite even when its pre-cut pieces use mesh renderers.</summary>
    [AdapterRegistration(typeof(SpriteRenderer), typeof(IFragmentOps))]
    public sealed class SpriteFragmentAdapter : OpsBase<SpriteRenderer>, IFragmentSource
    {
        [Preserve] public SpriteFragmentAdapter(SpriteRenderer renderer) : base(renderer) { }

        public Object Asset => c ? c.sprite : null;

        public bool Validate(out string error)
        {
            error = Asset ? null : "The SpriteRenderer source needs a sprite.";
            return error == null;
        }
    }
}
