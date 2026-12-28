// Exercise registered image sources on a live scaled canvas, independently of the motion package.
using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.TestTools;
using UnityEngine.UI;

namespace Yu5h1Lib.UI.Tests
{
    public sealed class CanvasFragmentSurfaceTests
    {
        private static readonly Rect[] cells = { new Rect(0, 0, .5f, 1), new Rect(.5f, 0, .5f, 1) };
        private Canvas canvas;
        private RectTransform mask;
        private Texture2D texture;
        private Sprite sprite;
        private IFragmentLayer layer;

        [SetUp]
        public void SetUp()
        {
            var host = new GameObject("Fragments", typeof(Canvas), typeof(GraphicRaycaster));
            canvas = host.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.scaleFactor = 2;
            mask = (RectTransform)new GameObject("Clip", typeof(RectTransform), typeof(RectMask2D)).transform;
            mask.SetParent(host.transform, false);
            mask.sizeDelta = new Vector2(240, 200);
            texture = new Texture2D(64, 32);
        }

        [TearDown]
        public void TearDown()
        {
            layer?.Dispose();
            if (canvas) Object.DestroyImmediate(canvas.gameObject);
            if (sprite) Object.DestroyImmediate(sprite);
            if (texture) Object.DestroyImmediate(texture);
        }

        private T Add<T>() where T : MaskableGraphic
        {
            var item = new GameObject(typeof(T).Name, typeof(RectTransform), typeof(T));
            item.transform.SetParent(mask, false);
            return item.GetComponent<T>();
        }

        private IFragmentSurface Bind(MaskableGraphic source)
        {
            var adapter = FragmentSourceResolver.Resolve(source) as IFragmentSurface;
            Assert.NotNull(adapter);
            Assert.AreSame(source, adapter.Raw);
            Assert.IsTrue(adapter.Validate(out string error), error);
            Assert.IsFalse(adapter.NeedsElementName);
            Assert.IsTrue(adapter.Resolve(null, out error), error);
            layer = adapter.CreateLayer(cells.Length);
            return adapter;
        }

        [UnityTest]
        public IEnumerator SimpleImageSamplesLivePivotSizeAndAtlasWithoutChangingInputOrSiblingOrder()
        {
            var source = Add<Image>();
            sprite = Sprite.Create(texture, new Rect(16, 0, 32, 16), Vector2.one * .5f, 100, 0, SpriteMeshType.FullRect);
            source.sprite = sprite;
            source.preserveAspect = true;
            var target = source.rectTransform;
            target.pivot = new Vector2(.25f, .75f);
            target.localRotation = Quaternion.Euler(0, 0, 12);
            target.localScale = new Vector3(1.2f, .8f, 1);
            var above = Add<Image>();
            above.raycastTarget = false;
            var adapter = Bind(source);
            target.sizeDelta = new Vector2(120, 90);
            yield return null;
            Assert.IsTrue(layer.Stage(adapter, cells, out string error), error);
            var overlay = mask.GetChild(target.GetSiblingIndex() + 1);
            Assert.IsFalse(overlay.gameObject.activeSelf);
            Assert.AreEqual(above.transform.GetSiblingIndex() - 1, overlay.GetSiblingIndex());
            Assert.IsTrue(overlay.GetComponent<LayoutElement>().ignoreLayout);
            layer.Begin();
            yield return null;
            var piece = overlay.GetChild(0).GetComponent<RawImage>();
            Assert.IsFalse(piece.raycastTarget);
            Assert.AreSame(texture, piece.texture);
            Assert.AreEqual(new Rect(.25f, 0, .25f, .5f), piece.uvRect);
            Assert.AreEqual(new Vector2(60, 60), piece.rectTransform.rect.size);
            Vector3 expected = target.TransformPoint(new Vector3(0, -15, 0));
            Assert.Less(Vector3.Distance(expected, piece.rectTransform.position), .001f);
            Assert.IsFalse(piece.canvasRenderer.cull);
            var pointer = new PointerEventData(EventSystem.current)
            {
                position = RectTransformUtility.WorldToScreenPoint(null, expected)
            };
            var hits = new List<RaycastResult>();
            canvas.GetComponent<GraphicRaycaster>().Raycast(pointer, hits);
            Assert.IsTrue(hits.Exists(hit => hit.gameObject == source.gameObject));
            Assert.IsFalse(hits.Exists(hit => hit.gameObject == piece.gameObject));
            source.gameObject.SetActive(false);
            layer.SetPiece(0, Vector2.right * 500, 90, .25f);
            yield return null;
            Assert.IsTrue(layer.Alive);
            Assert.IsTrue(piece.canvasRenderer.cull);
            Assert.AreEqual(.25f, piece.color.a, .001f);
            layer.Stop();
            Assert.IsFalse(layer.Alive);
            Assert.IsNull(piece.texture);
            Assert.AreEqual(2, mask.childCount);
        }

        [UnityTest]
        public IEnumerator RawImageReusesTheLayerAcrossSourcesAndResetsMirroredUVs()
        {
            var first = Add<RawImage>();
            first.texture = texture;
            first.uvRect = new Rect(.75f, .25f, -.5f, .5f);
            var adapter = Bind(first);
            Assert.IsTrue(layer.Stage(adapter, cells, out string error), error);
            layer.Begin();
            var piece = mask.GetChild(1).GetChild(0).GetComponent<RawImage>();
            Assert.AreEqual(new Rect(.75f, .25f, -.25f, .5f), piece.uvRect);
            layer.SetPiece(0, new Vector2(100, 200), 90, .3f);
            layer.Stop();
            layer.Stop();

            var second = Add<RawImage>();
            second.texture = Texture2D.whiteTexture;
            second.uvRect = new Rect(0, 0, 2, 1);
            var fresh = (IFragmentSurface)FragmentSourceResolver.Resolve(second);
            Assert.IsTrue(fresh.Resolve(null, out error), error);
            Assert.IsTrue(layer.Stage(fresh, cells, out error), error);
            layer.Begin();
            Assert.AreSame(piece.transform, mask.GetChild(2).GetChild(0));
            Assert.AreSame(second.texture, piece.texture);
            Assert.AreEqual(new Rect(0, 0, 1, 1), piece.uvRect);
            Assert.AreEqual(0, piece.transform.localEulerAngles.z);
            Assert.AreEqual(1, piece.color.a);
            Object.Destroy(mask.gameObject);
            yield return null;
            Assert.IsFalse(layer.Alive);
            Assert.DoesNotThrow(layer.Stop);
        }

        [UnityTest]
        public IEnumerator ChangingTheNearestCanvasInvalidatesOnlyTheCurrentPlay()
        {
            var source = Add<RawImage>();
            source.texture = texture;
            var adapter = Bind(source);
            Assert.IsTrue(layer.Stage(adapter, cells, out string error), error);
            layer.Begin();
            var piece = mask.GetChild(1).GetChild(0).GetComponent<RawImage>();
            Assert.AreSame(canvas, piece.canvas);
            var nested = mask.gameObject.AddComponent<Canvas>();
            yield return null;
            Assert.AreSame(nested, piece.canvas);
            Assert.IsFalse(layer.Alive);
            layer.Stop();
            Assert.IsNull(piece.texture);
            Assert.IsNull(piece.canvas);

            source.texture = Texture2D.whiteTexture;
            Assert.IsTrue(layer.Stage(adapter, cells, out error), error);
            layer.Begin();
            Assert.IsTrue(layer.Alive);
            Assert.AreSame(source.texture, piece.texture);
            Object.Destroy(nested);
            yield return null;
            Assert.IsFalse(layer.Alive);
            layer.Stop();
            Assert.IsTrue(layer.Stage(adapter, cells, out error), error);
            layer.Begin();
            Assert.IsTrue(layer.Alive);
            Assert.AreSame(canvas, piece.canvas);
        }

        [Test]
        public void SlicedOrUnlaidOutImagesFailBeforeShowingAnyLayer()
        {
            var source = Add<Image>();
            var adapter = Bind(source);
            source.type = Image.Type.Sliced;
            Assert.IsFalse(adapter.Validate(out _));
            source.type = Image.Type.Simple;
            source.rectTransform.sizeDelta = Vector2.zero;
            Assert.IsFalse(layer.Stage(adapter, cells, out string error));
            Assert.IsNotEmpty(error);
            Assert.AreEqual(1, mask.childCount);
        }
    }
}
