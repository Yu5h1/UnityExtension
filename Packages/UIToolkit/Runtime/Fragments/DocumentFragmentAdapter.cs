// A UIDocument may rebuild its element tree. Keep only the lookup key between plays.
using System;
using UnityEngine;
using UnityEngine.Scripting;
using UnityEngine.UIElements;
using Yu5h1Lib.Common;

[assembly: AlwaysLinkAssembly]

namespace Yu5h1Lib.UIToolkit
{
    /// <summary>Resolves one named Image or one element with a single image background on the live panel.</summary>
    [AdapterRegistration(typeof(UIDocument), typeof(IFragmentOps))]
    public sealed class DocumentFragmentAdapter : OpsBase<UIDocument>, IFragmentSurface
    {
        private static readonly Func<int, IFragmentLayer> create = count => new DocumentFragmentLayer(count);
        private string name;

        [Preserve] public DocumentFragmentAdapter(UIDocument document) : base(document) { }

        public bool NeedsElementName => true;
        public Func<int, IFragmentLayer> CreateLayer => create;

        public bool Validate(out string error)
        {
            error = c ? null : "The UIDocument source is missing.";
            return error == null;
        }

        public bool Resolve(string elementName, out string error)
        {
            name = elementName;
            return Find(out _, out error);
        }

        internal bool Find(out VisualElement target, out string error)
        {
            target = null;
            if (!Validate(out error)) return false;

            var root = c.rootVisualElement;
            if (string.IsNullOrWhiteSpace(name))
                error = "Specify the name of one image in the UIDocument.";
            else if (!c.isActiveAndEnabled || root?.panel == null)
                error = "The UIDocument is not attached to a panel.";
            else
            {
                var matches = root.Query<VisualElement>(name).Build();
                target = matches.First();
                if (target == null)
                    error = $"The UIDocument has no element named '{name}'.";
                else if (matches.Last() != target)
                    error = $"The name '{name}' must be unique in the UIDocument.";
                else if (target == root || target.hierarchy.parent == null || !target.layout.IsValid() ||
                         !target.worldBound.IsValid() || target.resolvedStyle.display == DisplayStyle.None)
                    error = $"The layout for '{name}' is not ready.";
                else if (!IsSingleImage(target))
                    error = $"'{name}' must be a single Image or an element with one image background.";
            }
            return error == null;
        }

        private static bool IsSingleImage(VisualElement element)
        {
            if (element.hierarchy.childCount != 0 || element is TextElement) return false;
            var background = element.resolvedStyle.backgroundImage;
            bool hasBackground = background.texture || background.sprite || background.renderTexture || background.vectorImage;
            if (element is not Image image) return hasBackground;
            bool hasImage = image.image || image.sprite || image.vectorImage;
            return hasImage != hasBackground;
        }
    }
}
