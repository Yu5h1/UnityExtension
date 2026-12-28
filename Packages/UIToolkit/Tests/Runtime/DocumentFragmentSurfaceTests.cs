// Resolve live UI Toolkit trees and exercise image lifetime without depending on the motion package.
using System.Collections;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UIElements;

namespace Yu5h1Lib.UIToolkit.Tests
{
    public sealed class DocumentFragmentSurfaceTests
    {
        private static readonly Rect[] cells = { new Rect(0, 0, 1, .5f), new Rect(0, .5f, 1, .5f) };
        private UIDocument document;
        private PanelSettings settings;
        private IFragmentSurface source;
        private IFragmentLayer layer;

        [SetUp]
        public void SetUp()
        {
            settings = ScriptableObject.CreateInstance<PanelSettings>();
            document = new GameObject("Fragments").AddComponent<UIDocument>();
            document.panelSettings = settings;
            source = FragmentSourceResolver.Resolve(document) as IFragmentSurface;
            Assert.NotNull(source);
            Assert.AreSame(document, source.Raw);
            Assert.IsTrue(source.NeedsElementName);
            Assert.IsTrue(source.Validate(out string error), error);
            layer = source.CreateLayer(cells.Length);
        }

        [TearDown]
        public void TearDown()
        {
            layer?.Dispose();
            if (document) Object.DestroyImmediate(document.gameObject);
            if (settings) Object.DestroyImmediate(settings);
        }

        private T Add<T>() where T : VisualElement, new()
        {
            var item = new T { name = "icon" };
            item.style.position = Position.Absolute;
            item.style.left = 16;
            item.style.top = 24;
            item.style.width = 160;
            item.style.height = 80;
            document.rootVisualElement.Add(item);
            return item;
        }

        [UnityTest]
        public IEnumerator MissingDuplicateEmptyAndUnresolvedImagesFailBeforeStaging()
        {
            Assert.IsFalse(source.Resolve(null, out _));
            Assert.IsFalse(source.Resolve("icon", out _));
            var empty = Add<VisualElement>();
            yield return null;
            yield return null;
            Assert.IsFalse(source.Resolve("icon", out _));
            empty.RemoveFromHierarchy();
            var valid = Add<Image>();
            valid.image = Texture2D.whiteTexture;
            valid.style.height = 0;
            yield return null;
            yield return null;
            Assert.IsFalse(source.Resolve("icon", out _));
            valid.style.height = 80;
            yield return null;
            yield return null;
            Assert.IsTrue(source.Resolve("icon", out string error), error);
            Add<Image>().image = Texture2D.blackTexture;
            Assert.IsFalse(source.Resolve("icon", out _));
            Assert.IsFalse(layer.Stage(source, cells, out error));
            Assert.IsNotEmpty(error);
            Assert.AreEqual(2, document.rootVisualElement.childCount);
            Assert.IsFalse(layer.Alive);
        }

        [UnityTest]
        public IEnumerator RebuildingTheDocumentDropsTheOldImageAndReusesTheLayerOnTheNewTree()
        {
            var first = Add<Image>();
            first.image = Texture2D.whiteTexture;
            first.scaleMode = ScaleMode.ScaleToFit;
            first.uv = new Rect(.25f, .25f, .5f, .5f);
            var tree = document.rootVisualElement;
            yield return null;
            yield return null;
            Assert.IsTrue(source.Resolve("icon", out string error), error);
            first.style.height = 100;
            yield return null;
            yield return null;
            Assert.IsTrue(layer.Stage(source, cells, out error), error);
            var overlay = tree[1];
            Assert.AreEqual(DisplayStyle.None, overlay.style.display.value);
            layer.Begin();
            yield return null;
            yield return null;
            Assert.IsTrue(layer.Alive);
            var clip = overlay[0];
            var image = (Image)clip[0];
            Assert.AreSame(first.image, image.image);
            Assert.AreEqual(new Rect(.25f, .25f, .5f, .25f), image.uv);
            Assert.AreEqual(new Rect(.25f, .5f, .5f, .25f), ((Image)overlay[1][0]).uv);
            Assert.AreEqual(30, image.layout.x, .1f);
            Assert.AreEqual(100, image.layout.width, .1f);
            Assert.AreEqual(50, image.layout.height, .1f);
            Assert.AreEqual(first.worldBound.center.y, clip.worldBound.yMin, .1f);
            Assert.AreEqual(first.worldBound.yMax, clip.worldBound.yMax, .1f);
            Assert.AreEqual(PickingMode.Ignore, overlay.pickingMode);
            Assert.AreEqual(PickingMode.Ignore, clip.pickingMode);
            Assert.AreEqual(PickingMode.Ignore, image.pickingMode);
            Assert.AreSame(first, first.panel.Pick(clip.worldBound.center));
            layer.SetPiece(0, new Vector2(4, 7), 15, .25f);
            Assert.AreEqual(-7, clip.style.translate.value.y.value);
            Assert.AreEqual(-15, clip.style.rotate.value.angle.value);
            Assert.AreEqual(.25f, clip.style.opacity.value);
            first.style.display = DisplayStyle.None;
            yield return null;
            yield return null;
            Assert.AreEqual(DisplayStyle.None, first.resolvedStyle.display);
            Assert.IsTrue(layer.Alive);
            Assert.IsTrue(clip.worldBound.IsValid());
            Assert.AreEqual(DisplayStyle.Flex, overlay.resolvedStyle.display);
            Assert.AreSame(Texture2D.whiteTexture, image.image);

            document.enabled = false;
            Assert.IsFalse(layer.Alive);
            layer.Stop();
            Assert.IsNull(image.image);
            Assert.IsNull(overlay.parent);
            document.enabled = true;
            var second = Add<VisualElement>();
            second.style.backgroundImage = Texture2D.blackTexture;
            yield return null;
            yield return null;
            Assert.IsTrue(source.Resolve("icon", out error), error);
            Assert.IsTrue(layer.Stage(source, cells, out error), error);
            layer.Begin();
            yield return null;
            yield return null;
            Assert.AreSame(document.rootVisualElement, overlay.parent);
            Assert.AreSame(Texture2D.blackTexture, image.resolvedStyle.backgroundImage.texture);
            Assert.IsNull(image.image);
            Assert.AreEqual(1, clip.style.opacity.value);
            second.RemoveFromHierarchy();
            Assert.IsFalse(layer.Alive);
            layer.Stop();
            Assert.IsNull(overlay.parent);
            Assert.IsNull(image.style.backgroundImage.value.texture);
        }

        [UnityTest]
        public IEnumerator RotatingACroppedTextureKeepsOnlyTheVisibleUVsInEachCell()
        {
            var target = Add<Image>();
            target.image = Texture2D.whiteTexture;
            target.scaleMode = ScaleMode.ScaleAndCrop;
            target.uv = new Rect(.25f, .25f, .5f, .5f);
            yield return null;
            yield return null;
            Assert.IsTrue(source.Resolve("icon", out string error), error);
            Assert.IsTrue(layer.Stage(source, cells, out error), error);
            layer.Begin();
            layer.SetPiece(0, Vector2.zero, 45, 1);
            yield return null;
            yield return null;
            var overlay = document.rootVisualElement[1];
            var bottom = (Image)overlay[0][0];
            Assert.AreEqual(new Rect(.25f, .375f, .5f, .125f), bottom.uv);
            Assert.AreEqual(new Rect(.25f, .5f, .5f, .125f), ((Image)overlay[1][0]).uv);
            Assert.AreEqual(overlay[0].layout.size, bottom.layout.size);
            Assert.AreEqual(overlay[0].worldBound.width, bottom.worldBound.width, .1f);
            Assert.AreEqual(overlay[0].worldBound.height, bottom.worldBound.height, .1f);
            layer.Stop();

            target.scaleMode = ScaleMode.StretchToFill;
            target.uv = new Rect(.75f, .25f, -.5f, .5f);
            Assert.IsTrue(layer.Stage(source, cells, out error), error);
            layer.Begin();
            Assert.AreEqual(new Rect(.75f, .25f, -.5f, .25f), bottom.uv);
        }

        [UnityTest]
        public IEnumerator ReplacingPanelSettingsInvalidatesThePlayAndReleasesTheOldBackground()
        {
            var first = Add<VisualElement>();
            first.style.backgroundImage = Texture2D.blackTexture;
            yield return null;
            yield return null;
            Assert.IsTrue(source.Resolve("icon", out string error), error);
            Assert.IsTrue(layer.Stage(source, cells, out error), error);
            layer.Begin();
            yield return null;
            yield return null;
            var overlay = document.rootVisualElement[1];
            var image = (Image)overlay[0][0];
            var old = settings;
            settings = ScriptableObject.CreateInstance<PanelSettings>();
            document.panelSettings = settings;
            Object.Destroy(old);
            yield return null;
            yield return null;
            Assert.IsFalse(layer.Alive);
            layer.Stop();
            Assert.IsNull(overlay.panel);
            Assert.IsNull(image.resolvedStyle.backgroundImage.texture);
            document.rootVisualElement.Clear();
            Add<Image>().image = Texture2D.whiteTexture;
            yield return null;
            yield return null;
            Assert.IsTrue(source.Resolve("icon", out error), error);
            Assert.IsTrue(layer.Stage(source, cells, out error), error);
            layer.Begin();
            yield return null;
            yield return null;
            Assert.IsTrue(layer.Alive);
            Assert.AreSame(document.rootVisualElement.panel, overlay.panel);
            Assert.AreSame(Texture2D.whiteTexture, image.image);
            Assert.IsNull(image.resolvedStyle.backgroundImage.texture);
        }

        [UnityTest]
        public IEnumerator TwoLayersAreIndependentAndLoseTheirHostTogether()
        {
            var target = Add<Image>();
            target.image = Texture2D.whiteTexture;
            yield return null;
            yield return null;
            Assert.IsTrue(source.Resolve("icon", out string error), error);
            using var other = source.CreateLayer(cells.Length);
            Assert.IsTrue(layer.Stage(source, cells, out error), error);
            layer.Begin();
            Assert.IsTrue(other.Stage(source, cells, out error), error);
            other.Begin();
            Assert.AreEqual(3, document.rootVisualElement.childCount);
            layer.Stop();
            Assert.IsTrue(other.Alive);
            Assert.AreEqual(2, document.rootVisualElement.childCount);
            Assert.IsTrue(layer.Stage(source, cells, out error), error);
            Object.Destroy(document.gameObject);
            yield return null;
            Assert.IsFalse(layer.Alive);
            Assert.IsFalse(other.Alive);
            Assert.DoesNotThrow(other.Stop);
            Assert.DoesNotThrow(layer.Stop);
        }
    }
}
