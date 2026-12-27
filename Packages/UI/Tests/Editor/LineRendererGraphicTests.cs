using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text.RegularExpressions;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.TestTools;
using UnityEngine.TestTools.Constraints;
using UnityEngine.UI;
using Is = UnityEngine.TestTools.Constraints.Is;
using Object = UnityEngine.Object;

namespace Yu5h1Lib.UI.Tests
{
    /// <summary>
    /// Geometry, update and rendering checks of <see cref="LineRendererGraphic"/>. The canvases are 400x300
    /// units on an 800x600 target, so one canvas unit is two pixels. Rendered images are written to
    /// &lt;project&gt;-Build/line-renderer-graphic.
    /// </summary>
    public class LineRendererGraphicTests
    {
        const int Width = 800;
        const int Height = 600;
        const int Layer = 5;

        readonly List<Object> created = new List<Object>();
        string temporaryFolder;

        sealed class Stage
        {
            public Canvas canvas;
            public RectTransform root;
            public Camera camera;
            public RenderTexture target;
        }

        [TearDown]
        public void TearDown()
        {
            for (var i = created.Count - 1; i >= 0; i--)
                if (created[i])
                    Object.DestroyImmediate(created[i]);
            created.Clear();
            RenderTexture.active = null;

            if (temporaryFolder == null)
                return;
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            AssetDatabase.DeleteAsset(temporaryFolder);
            temporaryFolder = null;
        }

        string CreateTemporaryFolder()
        {
            var name = "LineRendererGraphicTemp-" + Guid.NewGuid().ToString("N");
            AssetDatabase.CreateFolder("Assets", name);
            return temporaryFolder = "Assets/" + name;
        }

        static IEnumerator RunEditorUpdates()
        {
            for (var i = 0; i < 5; i++)
            {
                Canvas.ForceUpdateCanvases();
                EditorApplication.QueuePlayerLoopUpdate();
                yield return null;
            }
        }

        T Track<T>(T value) where T : Object
        {
            created.Add(value);
            return value;
        }

        Stage CreateStage(RenderMode mode)
        {
            var stage = new Stage();
            var canvasObject = Track(new GameObject("Canvas", typeof(RectTransform), typeof(Canvas)));
            canvasObject.layer = Layer;
            stage.canvas = canvasObject.GetComponent<Canvas>();
            stage.root = (RectTransform)canvasObject.transform;
            stage.canvas.renderMode = mode;

            if (mode != RenderMode.ScreenSpaceOverlay)
            {
                stage.target = Track(new RenderTexture(Width, Height, 24));
                var cameraObject = Track(new GameObject("Camera", typeof(Camera)));
                stage.camera = cameraObject.GetComponent<Camera>();
                stage.camera.clearFlags = CameraClearFlags.SolidColor;
                stage.camera.backgroundColor = Color.black;
                stage.camera.cullingMask = 1 << Layer;
                stage.camera.targetTexture = stage.target;
                cameraObject.transform.position = new Vector3(0, 0, -10);
            }

            switch (mode)
            {
                case RenderMode.ScreenSpaceOverlay:
                    stage.canvas.scaleFactor = 2;
                    break;
                case RenderMode.ScreenSpaceCamera:
                    stage.canvas.worldCamera = stage.camera;
                    stage.canvas.planeDistance = 10;
                    var scaler = canvasObject.AddComponent<CanvasScaler>();
                    scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
                    scaler.referenceResolution = new Vector2(400, 300);
                    scaler.matchWidthOrHeight = .5f;
                    scaler.enabled = false;
                    scaler.enabled = true;
                    break;
                case RenderMode.WorldSpace:
                    stage.canvas.worldCamera = stage.camera;
                    stage.camera.orthographic = true;
                    stage.camera.orthographicSize = 1.5f;
                    stage.root.sizeDelta = new Vector2(400, 300);
                    stage.root.localScale = Vector3.one * .01f;
                    stage.root.position = Vector3.zero;
                    break;
            }
            Canvas.ForceUpdateCanvases();
            return stage;
        }

        RectTransform CreateRect(Transform parent, string name, Vector2 position, Vector2 size)
        {
            var child = new GameObject(name, typeof(RectTransform)) { layer = Layer };
            var rect = (RectTransform)child.transform;
            rect.SetParent(parent, false);
            rect.anchoredPosition = position;
            rect.sizeDelta = size;
            return rect;
        }

        Image CreateImage(Transform parent, Vector2 position, Vector2 size, Color color)
        {
            var image = CreateRect(parent, "Image", position, size).gameObject.AddComponent<Image>();
            image.color = color;
            return image;
        }

        LineRendererGraphic CreateLine(Transform parent, float width, params Vector3[] points)
        {
            var rect = CreateRect(parent, "Line", Vector2.zero, new Vector2(100, 100));
            var graphic = rect.gameObject.AddComponent<LineRendererGraphic>();
            var line = graphic.lineRenderer;
            line.useWorldSpace = false;
            line.alignment = LineAlignment.TransformZ;
            line.positionCount = points.Length;
            line.SetPositions(points);
            line.widthMultiplier = width;
            return graphic;
        }

        static Vector3[] Segment => new[] { Vector3.zero, new Vector3(100, 0, 0) };

        static Mesh DrawnMesh(LineRendererGraphic graphic)
        {
            Canvas.ForceUpdateCanvases();
            return graphic.canvasRenderer.GetMesh();
        }

        static Rect Bounds(IReadOnlyList<Vector3> points)
        {
            var min = (Vector2)points[0];
            var max = min;
            for (var i = 1; i < points.Count; i++)
            {
                min = Vector2.Min(min, points[i]);
                max = Vector2.Max(max, points[i]);
            }
            return Rect.MinMaxRect(min.x, min.y, max.x, max.y);
        }

        static void AssertRect(Rect actual, float xMin, float yMin, float xMax, float yMax, float tolerance = .01f)
        {
            var message = $"actual bounds {actual.xMin}, {actual.yMin}, {actual.xMax}, {actual.yMax}";
            Assert.AreEqual(xMin, actual.xMin, tolerance, message);
            Assert.AreEqual(yMin, actual.yMin, tolerance, message);
            Assert.AreEqual(xMax, actual.xMax, tolerance, message);
            Assert.AreEqual(yMax, actual.yMax, tolerance, message);
        }

        static void AssertMeshBounds(LineRendererGraphic graphic, float xMin, float yMin, float xMax, float yMax) =>
            AssertRect(Bounds(DrawnMesh(graphic).vertices), xMin, yMin, xMax, yMax);

        static Func<int> CountDirtyVertices(Graphic graphic)
        {
            var count = 0;
            graphic.RegisterDirtyVerticesCallback(() => count++);
            return () => count;
        }

        static Action ChangeCheck(LineRendererGraphic graphic) => (Action)Delegate.CreateDelegate(typeof(Action), graphic,
            typeof(LineRendererGraphic).GetMethod("CheckForChanges", BindingFlags.Instance | BindingFlags.NonPublic));

        Texture2D Render(Stage stage, string fileName = null)
        {
            if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null)
                Assert.Ignore("No graphics device: nothing can be rendered.");

            Canvas.ForceUpdateCanvases();
            var request = new RenderPipeline.StandardRequest();
            if (RenderPipeline.SupportsRenderRequest(stage.camera, request))
            {
                request.destination = stage.target;
                RenderPipeline.SubmitRenderRequest(stage.camera, request);
            }
            else
                stage.camera.Render();

            var shot = Track(new Texture2D(Width, Height, TextureFormat.RGBA32, false));
            RenderTexture.active = stage.target;
            shot.ReadPixels(new Rect(0, 0, Width, Height), 0, 0);
            shot.Apply();
            RenderTexture.active = null;

            if (fileName != null)
            {
                var project = Path.GetDirectoryName(Application.dataPath);
                var folder = Path.Combine(project + "-Build", "line-renderer-graphic");
                Directory.CreateDirectory(folder);
                File.WriteAllBytes(Path.Combine(folder, fileName + ".png"), shot.EncodeToPNG());
            }
            return shot;
        }

        static Color32 Pixel(Texture2D shot, float canvasX, float canvasY) =>
            shot.GetPixel(Mathf.FloorToInt(Width / 2 + canvasX * 2), Mathf.FloorToInt(Height / 2 + canvasY * 2));

        static RectInt LitBounds(Texture2D shot)
        {
            var pixels = shot.GetPixels32();
            int xMin = Width, yMin = Height, xMax = -1, yMax = -1;
            for (var y = 0; y < Height; y++)
                for (var x = 0; x < Width; x++)
                    if (pixels[y * Width + x].r > 127)
                    {
                        xMin = Mathf.Min(xMin, x);
                        yMin = Mathf.Min(yMin, y);
                        xMax = Mathf.Max(xMax, x);
                        yMax = Mathf.Max(yMax, y);
                    }
            return new RectInt(xMin, yMin, xMax - xMin + 1, yMax - yMin + 1);
        }

        static void AssertColor(Color32 expected, Color32 actual, int tolerance = 2)
        {
            var message = $"expected {expected}, actual {actual}";
            Assert.That(actual.r, NUnit.Framework.Is.EqualTo(expected.r).Within(tolerance), message);
            Assert.That(actual.g, NUnit.Framework.Is.EqualTo(expected.g).Within(tolerance), message);
            Assert.That(actual.b, NUnit.Framework.Is.EqualTo(expected.b).Within(tolerance), message);
        }

        [Test]
        public void DrawsTheLineMeshInRectSpaceAndHidesTheRenderer()
        {
            var stage = CreateStage(RenderMode.ScreenSpaceOverlay);
            var graphic = CreateLine(stage.root, 10, Segment);

            var mesh = DrawnMesh(graphic);

            Assert.AreEqual(4, mesh.vertexCount);
            AssertMeshBounds(graphic, 0, -5, 100, 5);
            Assert.IsTrue(graphic.lineRenderer.forceRenderingOff);
            Assert.IsTrue(graphic.lineRenderer.enabled);
        }

        [Test]
        public void MultipliesTheGradientByTheGraphicColor()
        {
            var stage = CreateStage(RenderMode.ScreenSpaceOverlay);
            var graphic = CreateLine(stage.root, 10, Segment);
            graphic.lineRenderer.startColor = graphic.lineRenderer.endColor = new Color(.5f, .25f, 1, 1);
            graphic.color = new Color(1, .5f, .5f, .5f);

            var color = DrawnMesh(graphic).colors32[0];

            AssertColor(new Color32(128, 32, 128, 128), color);
            Assert.That(color.a, NUnit.Framework.Is.EqualTo(128).Within(1));
        }

        [Test]
        public void RebuildsWhenTheLineChanges()
        {
            var stage = CreateStage(RenderMode.ScreenSpaceOverlay);
            var graphic = CreateLine(stage.root, 10, Segment);
            var line = graphic.lineRenderer;
            AssertMeshBounds(graphic, 0, -5, 100, 5);

            line.SetPosition(1, new Vector3(150, 0, 0));
            AssertMeshBounds(graphic, 0, -5, 150, 5);

            line.widthMultiplier = 20;
            AssertMeshBounds(graphic, 0, -10, 150, 10);

            line.widthCurve = AnimationCurve.Linear(0, 1, 1, 2);
            AssertMeshBounds(graphic, 0, -20, 150, 20);

            line.endColor = Color.red;
            var colors = DrawnMesh(graphic).colors32;
            Assert.AreEqual(0, colors[colors.Length - 1].g);

            line.positionCount = 3;
            line.SetPosition(2, new Vector3(150, 80, 0));
            Assert.AreEqual(6, DrawnMesh(graphic).vertexCount);

            line.numCornerVertices = 4;
            Assert.Greater(DrawnMesh(graphic).vertexCount, 6);

            line.loop = true;
            var looped = DrawnMesh(graphic).triangles.Length;
            line.loop = false;
            Assert.Less(DrawnMesh(graphic).triangles.Length, looped);

            line.textureMode = LineTextureMode.Tile;
            var uvs = DrawnMesh(graphic).uv;
            Assert.Greater(uvs[uvs.Length - 1].x, 1);
        }

        [TestCase(LineAlignment.TransformZ, 0)]
        [TestCase(LineAlignment.View, 1)]
        public void DoesNotRebuildAnUnchangedLine(LineAlignment alignment, int rebuildsForRescaling)
        {
            var stage = CreateStage(RenderMode.ScreenSpaceOverlay);
            var holder = CreateRect(stage.root, "Holder", Vector2.zero, new Vector2(100, 100));
            holder.localScale = Vector3.one * 1.7f;
            var graphic = CreateLine(holder, 10, new Vector3(0, 0, 0), new Vector3(100.3f, 7.7f, 0), new Vector3(133.1f, 101.9f, 0));
            graphic.lineRenderer.alignment = alignment;
            Canvas.ForceUpdateCanvases();
            var rebuilds = CountDirtyVertices(graphic);

            for (var i = 0; i < 5; i++)
                Canvas.ForceUpdateCanvases();
            holder.anchoredPosition = new Vector2(123.4f, -56.7f);
            Canvas.ForceUpdateCanvases();
            Assert.AreEqual(0, rebuilds(), "unchanged and moved");

            stage.canvas.scaleFactor = 1.3f;
            Canvas.ForceUpdateCanvases();
            Canvas.ForceUpdateCanvases();
            Assert.AreEqual(rebuildsForRescaling, rebuilds(), "rescaled");

            graphic.lineRenderer.SetPosition(0, new Vector3(1, 0, 0));
            Canvas.ForceUpdateCanvases();
            Canvas.ForceUpdateCanvases();
            Assert.AreEqual(rebuildsForRescaling + 1, rebuilds(), "changed");
        }

        [TestCase(false)]
        [TestCase(true)]
        public void AViewLineFollowsEverySettingAsATransformZLineDoes(bool worldSpace)
        {
            var stage = CreateStage(RenderMode.ScreenSpaceOverlay);
            var holder = CreateRect(stage.root, "Holder", new Vector2(20, -30), new Vector2(100, 100));
            holder.localScale = Vector3.one * 1.7f;
            holder.localEulerAngles = new Vector3(0, 0, 30);
            var view = CreateLine(holder, 10, Segment);
            var flat = CreateLine(holder, 10, Segment);
            var lines = new[] { view.lineRenderer, flat.lineRenderer };
            view.lineRenderer.alignment = LineAlignment.View;
            foreach (var line in lines)
            {
                line.useWorldSpace = worldSpace;
                if (worldSpace)
                    line.SetPositions(Array.ConvertAll(Segment, view.rectTransform.TransformPoint));
            }
            Canvas.ForceUpdateCanvases();
            var rebuilds = CountDirtyVertices(view);

            var gradient = new Gradient();
            gradient.SetKeys(new[] { new GradientColorKey(Color.red, 0), new GradientColorKey(Color.blue, 1) },
                new[] { new GradientAlphaKey(1, 0), new GradientAlphaKey(.25f, 1) });
            var far = new Vector3(90, 80, 0);
            var changes = new (string name, Action<LineRenderer> apply)[]
            {
                ("nothing", line => { }),
                ("positionCount", line =>
                {
                    line.positionCount = 3;
                    line.SetPosition(2, worldSpace ? view.rectTransform.TransformPoint(far) : far);
                }),
                ("widthMultiplier", line => line.widthMultiplier = 16),
                ("widthCurve", line => line.widthCurve = AnimationCurve.EaseInOut(0, .5f, 1, 1.5f)),
                ("colorGradient", line => line.colorGradient = gradient),
                ("numCornerVertices", line => line.numCornerVertices = 5),
                ("numCapVertices", line => line.numCapVertices = 4),
                ("loop", line => line.loop = true),
                ("textureMode", line => line.textureMode = LineTextureMode.Tile),
                ("textureScale", line => line.textureScale = new Vector2(.05f, .5f)),
                ("applyActiveColorSpace", line => line.applyActiveColorSpace = false)
            };

            foreach (var (name, apply) in changes)
            {
                var before = rebuilds();
                foreach (var line in lines)
                    apply(line);
                var expected = DrawnMesh(flat);
                var actual = view.canvasRenderer.GetMesh();

                if (name != "nothing")
                    Assert.Greater(rebuilds(), before, name + " rebuilds the View line");
                Assert.AreEqual(expected.vertexCount, actual.vertexCount, name);
                CollectionAssert.AreEqual(expected.triangles, actual.triangles, name);
                CollectionAssert.AreEqual(expected.colors32, actual.colors32, name);
                var vertices = expected.vertices;
                var uvs = expected.uv;
                for (var i = 0; i < vertices.Length; i++)
                {
                    Assert.Less(Vector3.Distance(vertices[i], actual.vertices[i]), .01f, $"{name}, vertex {i}");
                    Assert.Less(Vector2.Distance(uvs[i], actual.uv[i]), .001f, $"{name}, uv {i}");
                }
                Assert.AreEqual(LineAlignment.View, view.lineRenderer.alignment, name);
            }
        }

        [TestCase(false)]
        [TestCase(true)]
        public void TheChangeCheckAllocatesNoMemory(bool worldSpace)
        {
            var stage = CreateStage(RenderMode.ScreenSpaceOverlay);
            var graphic = CreateLine(stage.root, 10, new Vector3(0, 0, 0), new Vector3(100, 0, 0), new Vector3(100, 100, 0));
            graphic.lineRenderer.useWorldSpace = worldSpace;
            graphic.lineRenderer.alignment = LineAlignment.View;
            graphic.lineRenderer.numCornerVertices = 6;
            Canvas.ForceUpdateCanvases();
            var check = ChangeCheck(graphic);
            check();
            var rebuilds = CountDirtyVertices(graphic);

            Assert.That(() => check(), Is.Not.AllocatingGCMemory());
            Assert.AreEqual(0, rebuilds());
        }

        [Test]
        public void FewerThanTwoPointsDrawNothingAndKeepTheData()
        {
            var stage = CreateStage(RenderMode.ScreenSpaceOverlay);
            var graphic = CreateLine(stage.root, 10, Segment);
            var line = graphic.lineRenderer;
            Assert.AreEqual(4, DrawnMesh(graphic).vertexCount);

            line.positionCount = 1;
            Assert.AreEqual(0, DrawnMesh(graphic).vertexCount);
            Assert.AreEqual(1, line.positionCount);
            Assert.AreEqual(Vector3.zero, line.GetPosition(0));

            line.positionCount = 0;
            Assert.AreEqual(0, DrawnMesh(graphic).vertexCount);
            Assert.AreEqual(0, line.positionCount);
        }

        [Test]
        public void ADisabledRendererDrawsNothing()
        {
            var stage = CreateStage(RenderMode.ScreenSpaceOverlay);
            var graphic = CreateLine(stage.root, 10, Segment);
            Assert.AreEqual(4, DrawnMesh(graphic).vertexCount);

            graphic.lineRenderer.enabled = false;
            Assert.AreEqual(0, DrawnMesh(graphic).vertexCount);

            graphic.lineRenderer.enabled = true;
            Assert.AreEqual(4, DrawnMesh(graphic).vertexCount);
        }

        [Test]
        public void RestoresTheRendererWhenDisabledOrRemoved()
        {
            var stage = CreateStage(RenderMode.ScreenSpaceOverlay);
            var graphic = CreateLine(stage.root, 10, Segment);
            var line = graphic.lineRenderer;

            var copy = Object.Instantiate(graphic, stage.root);
            copy.enabled = false;
            Assert.IsFalse(copy.lineRenderer.forceRenderingOff, "copy of a drawn line");

            graphic.enabled = false;
            Assert.IsFalse(line.forceRenderingOff);
            Assert.IsTrue(line.enabled);

            graphic.enabled = true;
            Assert.IsTrue(line.forceRenderingOff);

            graphic.gameObject.SetActive(false);
            Assert.IsFalse(line.forceRenderingOff);
            graphic.gameObject.SetActive(true);

            Object.DestroyImmediate(graphic);
            Assert.IsFalse(line.forceRenderingOff);
            Assert.IsTrue(line.enabled);

            line.forceRenderingOff = true;
            var again = line.gameObject.AddComponent<LineRendererGraphic>();
            Object.DestroyImmediate(again);
            Assert.IsTrue(line.forceRenderingOff, "a value set before the component was added");
        }

        [UnityTest]
        public IEnumerator RebuildsFromTheEditorLoopWithoutAForcedCanvasUpdate()
        {
            var stage = CreateStage(RenderMode.ScreenSpaceOverlay);
            var graphic = CreateLine(stage.root, 10, Segment);
            Canvas.ForceUpdateCanvases();

            graphic.lineRenderer.SetPosition(1, new Vector3(150, 0, 0));
            for (var i = 0; i < 3; i++)
            {
                EditorApplication.QueuePlayerLoopUpdate();
                yield return null;
            }

            AssertRect(Bounds(graphic.canvasRenderer.GetMesh().vertices), 0, -5, 150, 5);
        }

        [Test]
        public void ALineBeyondTheVertexLimitIsReportedAndNotDrawn()
        {
            var stage = CreateStage(RenderMode.ScreenSpaceOverlay);
            var graphic = CreateLine(stage.root, 2, Segment);
            var points = new Vector3[33000];
            for (var i = 0; i < points.Length; i++)
                points[i] = new Vector3(i * .01f, i % 2 * 5, 0);

            LogAssert.Expect(LogType.Warning, new Regex("not drawn"));
            graphic.lineRenderer.positionCount = points.Length;
            graphic.lineRenderer.SetPositions(points);
            Assert.AreEqual(0, DrawnMesh(graphic).vertexCount);
            var rebuilds = CountDirtyVertices(graphic);
            Canvas.ForceUpdateCanvases();
            Assert.AreEqual(0, rebuilds());

            graphic.lineRenderer.positionCount = 2;
            Assert.AreEqual(4, DrawnMesh(graphic).vertexCount);
        }

        [Test]
        public void KeepsViewAlignmentAndDrawsItFlat()
        {
            var stage = CreateStage(RenderMode.ScreenSpaceCamera);
            var holder = CreateRect(stage.root, "Holder", Vector2.zero, new Vector2(100, 100));
            holder.localScale = Vector3.one * 2;
            var graphic = CreateLine(holder, 10, Segment);
            graphic.lineRenderer.alignment = LineAlignment.View;
            var serialized = EditorJsonUtility.ToJson(graphic.lineRenderer);

            var vertices = DrawnMesh(graphic).vertices;

            AssertRect(Bounds(vertices), 0, -5, 100, 5);
            foreach (var vertex in vertices)
                Assert.AreEqual(0, vertex.z, .001f);
            Assert.AreEqual(LineAlignment.View, graphic.lineRenderer.alignment);
            Assert.AreEqual(serialized, EditorJsonUtility.ToJson(graphic.lineRenderer));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void DrawsInASceneWithoutACamera(bool worldSpace)
        {
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            Assert.IsNull(Camera.main);
            var bakeCameras = CountBakeCameras();
            var stage = CreateStage(RenderMode.ScreenSpaceOverlay);
            var graphic = CreateLine(stage.root, 10, Segment);
            graphic.lineRenderer.alignment = LineAlignment.View;
            graphic.lineRenderer.useWorldSpace = worldSpace;
            if (worldSpace)
                graphic.lineRenderer.SetPositions(Array.ConvertAll(Segment, graphic.rectTransform.TransformPoint));
            var other = CreateLine(stage.root, 10, Segment);

            AssertRect(Bounds(DrawnMesh(graphic).vertices), 0, -5, 100, 5);
            Assert.AreEqual(bakeCameras + 1, CountBakeCameras(), "one camera shared by the lines");

            other.enabled = false;
            Assert.AreEqual(bakeCameras + 1, CountBakeCameras());
            graphic.enabled = false;
            Assert.AreEqual(bakeCameras, CountBakeCameras(), "released with the last line");
            graphic.enabled = true;
            AssertMeshBounds(graphic, 0, -5, 100, 5);
        }

        static int CountBakeCameras() => Array.FindAll(Resources.FindObjectsOfTypeAll<Camera>(),
            camera => camera.name == nameof(LineRendererGraphic)).Length;

        [UnityTest]
        public IEnumerator DrawingAViewAlignedLineDoesNotDirtyASavedScene()
        {
            var path = CreateTemporaryFolder() + "/Lines.unity";
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var stage = CreateStage(RenderMode.ScreenSpaceOverlay);
            CreateLine(stage.root, 10, Segment).lineRenderer.alignment = LineAlignment.View;
            Assert.IsTrue(EditorSceneManager.SaveScene(scene, path));

            scene = EditorSceneManager.OpenScene(path);
            var graphic = scene.GetRootGameObjects()[0].GetComponentInChildren<LineRendererGraphic>();
            var line = graphic.lineRenderer;
            var lineDirtyCount = EditorUtility.GetDirtyCount(line);
            var graphicDirtyCount = EditorUtility.GetDirtyCount(graphic);

            void AssertClean(string step)
            {
                Assert.AreEqual(lineDirtyCount, EditorUtility.GetDirtyCount(line), "LineRenderer, " + step);
                Assert.AreEqual(graphicDirtyCount, EditorUtility.GetDirtyCount(graphic), "graphic, " + step);
                Assert.IsFalse(scene.isDirty, "scene, " + step);
                Assert.AreEqual(LineAlignment.View, line.alignment, step);
            }

            AssertClean("after loading");
            for (var updates = RunEditorUpdates(); updates.MoveNext();)
                yield return updates.Current;
            AssertClean("after unchanged updates");

            graphic.enabled = false;
            graphicDirtyCount = EditorUtility.GetDirtyCount(graphic);
            Assert.IsFalse(line.forceRenderingOff);
            for (var updates = RunEditorUpdates(); updates.MoveNext();)
                yield return updates.Current;
            AssertClean("after disabling");

            graphic.enabled = true;
            graphicDirtyCount = EditorUtility.GetDirtyCount(graphic);
            Assert.IsTrue(line.forceRenderingOff);
            for (var updates = RunEditorUpdates(); updates.MoveNext();)
                yield return updates.Current;
            AssertClean("after enabling");

            var saved = File.ReadAllText(path);
            Assert.IsTrue(EditorSceneManager.SaveScene(scene));
            Assert.AreEqual(saved, File.ReadAllText(path), "saving again writes the same scene");
            graphicDirtyCount = EditorUtility.GetDirtyCount(graphic);

            var rebuilds = CountDirtyVertices(graphic);
            line.SetPosition(1, new Vector3(150, 0, 0));
            lineDirtyCount = EditorUtility.GetDirtyCount(line);
            for (var updates = RunEditorUpdates(); updates.MoveNext();)
                yield return updates.Current;
            Assert.AreEqual(1, rebuilds(), "the change was baked and drawn");
            AssertRect(Bounds(graphic.canvasRenderer.GetMesh().vertices), 0, -5, 150, 5);
            AssertClean("after a rebuild");

            EditorUtility.SetDirty(line);
            Assert.Greater(EditorUtility.GetDirtyCount(line), lineDirtyCount, "the dirty count is observable");
            Assert.IsTrue(scene.isDirty, "the scene dirty state is observable");
            graphic.enabled = false;
            graphic.enabled = true;
            Assert.IsTrue(EditorUtility.IsDirty(line), "a change the user has not saved stays flagged");
        }

        [UnityTest]
        public IEnumerator DrawingAViewAlignedPrefabInstanceAddsNoOverride()
        {
            var folder = CreateTemporaryFolder();
            var path = folder + "/Lines.unity";
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var stage = CreateStage(RenderMode.ScreenSpaceOverlay);
            var original = CreateLine(stage.root, 10, Segment);
            original.lineRenderer.alignment = LineAlignment.View;
            var prefab = PrefabUtility.SaveAsPrefabAsset(original.gameObject, folder + "/Line.prefab");
            Object.DestroyImmediate(original.gameObject);
            PrefabUtility.InstantiatePrefab(prefab, stage.root);
            Assert.IsTrue(EditorSceneManager.SaveScene(scene, path));

            scene = EditorSceneManager.OpenScene(path);
            var graphic = scene.GetRootGameObjects()[0].GetComponentInChildren<LineRendererGraphic>();
            var line = graphic.lineRenderer;
            var instance = graphic.gameObject;
            Assert.IsTrue(PrefabUtility.IsPartOfPrefabInstance(line));
            var sourceLine = PrefabUtility.GetCorrespondingObjectFromSource(line);
            var sourceGraphic = PrefabUtility.GetCorrespondingObjectFromSource(graphic);
            var lineDirtyCount = EditorUtility.GetDirtyCount(line);

            string[] Overrides() => Array.ConvertAll(
                Array.FindAll(PrefabUtility.GetPropertyModifications(instance),
                    m => m.target == sourceLine || m.target == sourceGraphic),
                m => $"{m.target.GetType().Name}.{m.propertyPath}={m.value}");

            CollectionAssert.IsEmpty(Overrides());
            for (var updates = RunEditorUpdates(); updates.MoveNext();)
                yield return updates.Current;
            graphic.enabled = false;
            for (var updates = RunEditorUpdates(); updates.MoveNext();)
                yield return updates.Current;
            graphic.enabled = true;
            graphic.SetVerticesDirty();
            for (var updates = RunEditorUpdates(); updates.MoveNext();)
                yield return updates.Current;

            Assert.AreEqual(lineDirtyCount, EditorUtility.GetDirtyCount(line));
            Assert.IsFalse(scene.isDirty);
            PrefabUtility.RecordPrefabInstancePropertyModifications(line);
            PrefabUtility.RecordPrefabInstancePropertyModifications(graphic);
            CollectionAssert.IsEmpty(Array.FindAll(Overrides(), o => !o.StartsWith("LineRendererGraphic.m_Enabled=")),
                "only the enabled flag this test toggled may be recorded");

            line.widthMultiplier = 3;
            PrefabUtility.RecordPrefabInstancePropertyModifications(line);
            Assert.IsNotEmpty(Array.FindAll(Overrides(), o => o.StartsWith("LineRenderer.")), "an override is observable");
        }

        [Test]
        public void KeepsWorldSpacePointsAtTheirWorldPositions()
        {
            var stage = CreateStage(RenderMode.ScreenSpaceOverlay);
            var graphic = CreateLine(stage.root, 10, new Vector3(100, 200, 0), new Vector3(300, 200, 0));
            var line = graphic.lineRenderer;
            line.useWorldSpace = true;

            foreach (var offset in new[] { Vector2.zero, new Vector2(40, -25) })
            {
                graphic.rectTransform.anchoredPosition = offset;
                var toWorld = graphic.rectTransform.localToWorldMatrix;
                var world = Array.ConvertAll(DrawnMesh(graphic).vertices, v => toWorld.MultiplyPoint3x4(v));

                AssertRect(Bounds(world), 100, 190, 300, 210);
            }
            Assert.IsTrue(line.useWorldSpace);
        }

        [TestCase(RenderMode.ScreenSpaceOverlay)]
        [TestCase(RenderMode.ScreenSpaceCamera)]
        [TestCase(RenderMode.WorldSpace)]
        public void PositionAndWidthFollowTheCanvasScale(RenderMode mode)
        {
            var stage = CreateStage(mode);
            var holder = CreateRect(stage.root, "Holder", new Vector2(-100, 50), new Vector2(100, 100));
            var graphic = CreateLine(holder, 10, Segment);
            var mesh = DrawnMesh(graphic);
            var toWorld = graphic.rectTransform.localToWorldMatrix;
            var inCanvas = Array.ConvertAll(mesh.vertices, v => stage.root.InverseTransformPoint(toWorld.MultiplyPoint3x4(v)));

            AssertRect(Bounds(inCanvas), -100, 45, 0, 55, .05f);
            var unit = stage.root.TransformVector(Vector3.right).magnitude;
            var expectedUnit = mode == RenderMode.WorldSpace ? .01f : mode == RenderMode.ScreenSpaceOverlay ? 2f : 0f;
            if (expectedUnit > 0)
                Assert.AreEqual(expectedUnit, unit, expectedUnit * .001f);

            if (mode == RenderMode.ScreenSpaceOverlay)
                return;

            Assert.AreEqual(2f, RectTransformUtility.WorldToScreenPoint(stage.camera, stage.root.TransformPoint(Vector3.right)).x
                - RectTransformUtility.WorldToScreenPoint(stage.camera, stage.root.TransformPoint(Vector3.zero)).x, .01f);
            var lit = LitBounds(Render(stage, $"scale-{mode}"));
            Assert.AreEqual(new RectInt(200, 390, 200, 20), lit);

            holder.localScale = Vector3.one * 2;
            var scaled = LitBounds(Render(stage));
            Assert.AreEqual(new RectInt(200, 380, 400, 40), scaled);
        }

        [TestCase(RenderMode.ScreenSpaceCamera)]
        [TestCase(RenderMode.WorldSpace)]
        public void RendersWorldSpacePointsAsTheRendererWould(RenderMode mode)
        {
            var stage = CreateStage(mode);
            var holder = CreateRect(stage.root, "Holder", Vector2.zero, new Vector2(100, 100));
            var graphic = CreateLine(holder, 10, stage.root.TransformPoint(new Vector3(-100, 50)), stage.root.TransformPoint(new Vector3(0, 50)));
            graphic.lineRenderer.useWorldSpace = true;
            graphic.rectTransform.anchoredPosition = new Vector2(30, -20);

            var lit = LitBounds(Render(stage));

            Assert.AreEqual(new RectInt(200, 390, 200, 20), lit);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void LineColorMatchesAnImageOfTheSameColor(bool gammaSpaceVertexColors)
        {
            var stage = CreateStage(RenderMode.ScreenSpaceCamera);
            stage.canvas.vertexColorAlwaysGammaSpace = gammaSpaceVertexColors;
            var color = new Color(.5f, .25f, .75f, 1);
            var graphic = CreateLine(stage.root, 20, Segment);
            graphic.lineRenderer.startColor = graphic.lineRenderer.endColor = color;
            CreateImage(stage.root, new Vector2(50, -40), new Vector2(100, 20), color);

            var shot = Render(stage);

            AssertColor(Pixel(shot, 50, -40), Pixel(shot, 50, 0));
        }

        [TestCase(RenderMode.ScreenSpaceCamera)]
        [TestCase(RenderMode.WorldSpace)]
        public void DrawsCornersWidthCurveGradientLoopAndDashesAsTheRendererDoes(RenderMode mode)
        {
            var stage = CreateStage(mode);

            var polyline = CreateLine(stage.root, 14, new Vector3(-180, 60, 0), new Vector3(-130, 130, 0), new Vector3(-90, 60, 0), new Vector3(-40, 130, 0), new Vector3(-20, 60, 0));
            polyline.lineRenderer.numCornerVertices = 8;
            polyline.lineRenderer.numCapVertices = 8;

            var curve = CreateLine(stage.root, 30, new Vector3(20, 100, 0), new Vector3(60, 130, 0), new Vector3(100, 90, 0), new Vector3(140, 130, 0), new Vector3(180, 100, 0));
            curve.lineRenderer.widthCurve = new AnimationCurve(new Keyframe(0, .1f), new Keyframe(.5f, 1), new Keyframe(1, .1f));
            curve.lineRenderer.numCornerVertices = 6;
            var gradient = new Gradient();
            gradient.SetKeys(new[] { new GradientColorKey(Color.red, 0), new GradientColorKey(Color.green, .5f), new GradientColorKey(Color.blue, 1) },
                new[] { new GradientAlphaKey(1, 0), new GradientAlphaKey(1, 1) });
            curve.lineRenderer.colorGradient = gradient;

            var yellow = new Color(1, 1, 0);
            var shape = CreateLine(stage.root, 8, new Vector3(-150, -10, 0), new Vector3(-90, -55, 0), new Vector3(-112, -120, 0), new Vector3(-188, -120, 0), new Vector3(-190, -55, 0));
            shape.lineRenderer.loop = true;
            shape.lineRenderer.numCornerVertices = 6;
            shape.lineRenderer.startColor = shape.lineRenderer.endColor = yellow;

            var texture = Track(new Texture2D(2, 1, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Repeat, filterMode = FilterMode.Point });
            texture.SetPixels32(new[] { new Color32(255, 255, 255, 255), new Color32(255, 255, 255, 0) });
            texture.Apply();
            var mitred = CreateLine(stage.root, 8, new Vector3(-40, -30, 0), new Vector3(180, -30, 0), new Vector3(180, -120, 0), new Vector3(-40, -120, 0));
            var rounded = CreateLine(stage.root, 8, new Vector3(-40, -55, 0), new Vector3(150, -55, 0), new Vector3(150, -95, 0), new Vector3(-40, -95, 0));
            rounded.lineRenderer.numCornerVertices = 4;
            foreach (var dashed in new[] { mitred, rounded })
            {
                dashed.texture = texture;
                dashed.lineRenderer.textureMode = LineTextureMode.Tile;
                dashed.lineRenderer.textureScale = new Vector2(1f / 20, 1);
                dashed.lineRenderer.startColor = dashed.lineRenderer.endColor = Color.cyan;
            }

            Assert.AreSame(texture, mitred.mainTexture);
            var shot = Render(stage, $"shapes-{mode}");

            AssertColor(yellow, Pixel(shot, -150, -120));
            AssertColor(yellow, Pixel(shot, -170, -32));
            AssertColor(Color.cyan, Pixel(shot, -35, -30));
            AssertColor(Color.black, Pixel(shot, -25, -30));
            AssertColor(Color.cyan, Pixel(shot, -15, -30));
            AssertColor(Color.black, Pixel(shot, -5, -30));

            foreach (var graphic in stage.root.GetComponentsInChildren<LineRendererGraphic>())
            {
                var material = Track(new Material(Shader.Find("Sprites/Default")));
                if (graphic.texture != null)
                    material.mainTexture = graphic.texture;
                graphic.lineRenderer.sharedMaterial = material;
                graphic.enabled = false;
            }
            var native = Render(stage, $"shapes-{mode}-LineRenderer");

            var lit = 0;
            var different = 0;
            var drawn = shot.GetPixels32();
            var reference = native.GetPixels32();
            for (var i = 0; i < drawn.Length; i++)
            {
                if (reference[i].r + reference[i].g + reference[i].b > 0)
                    lit++;
                if (Mathf.Abs(drawn[i].r - reference[i].r) > 8 || Mathf.Abs(drawn[i].g - reference[i].g) > 8 || Mathf.Abs(drawn[i].b - reference[i].b) > 8)
                    different++;
            }
            TestContext.WriteLine($"{mode}: LineRenderer lit {lit} pixels, {different} differ from the graphic");
            Assert.Greater(lit, 20000);
            Assert.Less(different, lit / 200);
        }

        [Test]
        public void TranslucentLinesDarkenOnlyWhereTheirOwnGeometryOverlaps()
        {
            var stage = CreateStage(RenderMode.ScreenSpaceCamera);
            var half = new Color(1, 1, 1, .5f);

            var round = CreateLine(stage.root, 24, new Vector3(-180, 100, 0), new Vector3(-120, 130, 0), new Vector3(-180, 60, 0));
            round.lineRenderer.numCornerVertices = 8;
            var sharp = CreateLine(stage.root, 24, new Vector3(-80, 100, 0), new Vector3(-20, 130, 0), new Vector3(-80, 60, 0));
            var hairpin = CreateLine(stage.root, 24, new Vector3(30, 100, 0), new Vector3(160, 100, 0), new Vector3(30, 85, 0));
            hairpin.lineRenderer.numCornerVertices = 8;
            var crossing = CreateLine(stage.root, 24, new Vector3(-150, -100, 0), new Vector3(-50, -20, 0), new Vector3(-50, -100, 0), new Vector3(-150, -20, 0));
            foreach (var graphic in new[] { round, sharp, hairpin, crossing })
                graphic.color = half;

            var shot = Render(stage, "translucent-overlap");

            var oneLayer = Pixel(shot, -50, -60).r;
            var values = $"round = {Brightest(shot, -200, 40, -95, 150)}, sharp = {Brightest(shot, -95, 40, 5, 150)}, " +
                $"hairpin = {Brightest(shot, 20, 60, 190, 130)}, crossing = {Brightest(shot, -170, -120, -30, 0)}";
            TestContext.WriteLine($"one layer = {oneLayer}; brightest: {values}");
            Assert.Greater(Brightest(shot, -170, -120, -30, 0), oneLayer + 10, values);
        }

        [TestCase(RenderMode.ScreenSpaceCamera)]
        [TestCase(RenderMode.WorldSpace)]
        public void MasksCanvasGroupAndHierarchyOrderApply(RenderMode mode)
        {
            var stage = CreateStage(mode);

            var rectMask = CreateRect(stage.root, "RectMask", new Vector2(-100, 80), new Vector2(120, 80));
            rectMask.gameObject.AddComponent<RectMask2D>();
            CreateImage(rectMask, Vector2.zero, new Vector2(120, 80), new Color(.2f, .2f, .2f));
            var clipped = CreateLine(rectMask, 16, new Vector3(-90, -60, 0), new Vector3(90, 60, 0));
            var reachingIn = CreateLine(rectMask, 10, new Vector3(-200, 20, 0), new Vector3(200, 20, 0));
            reachingIn.rectTransform.anchoredPosition = new Vector2(200, 0);
            reachingIn.lineRenderer.SetPositions(new[] { new Vector3(-300, 20, 0), new Vector3(-120, 20, 0) });
            reachingIn.color = Color.green;

            var circle = Track(new Texture2D(128, 128, TextureFormat.RGBA32, false));
            var pixels = new Color32[128 * 128];
            for (var y = 0; y < 128; y++)
                for (var x = 0; x < 128; x++)
                    pixels[y * 128 + x] = new Color32(255, 255, 255, (byte)((new Vector2(x, y) - new Vector2(63.5f, 63.5f)).magnitude <= 63 ? 255 : 0));
            circle.SetPixels32(pixels);
            circle.Apply();
            var maskImage = CreateImage(stage.root, new Vector2(100, 80), new Vector2(100, 100), new Color(.2f, .2f, .2f));
            maskImage.sprite = Track(Sprite.Create(circle, new Rect(0, 0, 128, 128), Vector2.one * .5f));
            maskImage.gameObject.AddComponent<Mask>();
            foreach (var offset in new[] { -30f, 0, 30 })
                CreateLine(maskImage.transform, 14, new Vector3(-80, offset, 0), new Vector3(80, offset, 0));

            CreateImage(stage.root, new Vector2(-100, -30), new Vector2(60, 60), Color.blue);
            CreateLine(stage.root, 20, new Vector3(-170, -30, 0), new Vector3(-30, -30, 0)).color = Color.red;
            CreateImage(stage.root, new Vector2(-60, -30), new Vector2(40, 40), Color.green);

            var group = CreateRect(stage.root, "Group", new Vector2(100, -30), new Vector2(100, 100));
            group.gameObject.AddComponent<CanvasGroup>().alpha = .5f;
            CreateLine(group, 20, new Vector3(-70, 0, 0), new Vector3(70, 0, 0));

            var corners = CreateLine(stage.root, 24, new Vector3(-170, -130, 0), new Vector3(-100, -80, 0), new Vector3(-60, -130, 0), new Vector3(-50, -80, 0));
            corners.lineRenderer.numCornerVertices = 8;
            corners.color = new Color(1, 1, 1, .5f);
            var sharp = CreateLine(stage.root, 24, new Vector3(20, -130, 0), new Vector3(90, -80, 0), new Vector3(130, -130, 0), new Vector3(140, -80, 0));
            sharp.color = new Color(1, 1, 1, .5f);

            var shot = Render(stage, $"clipping-alpha-order-{mode}");

            Assert.IsFalse(clipped.canvasRenderer.cull);
            Assert.IsFalse(reachingIn.canvasRenderer.cull, "the rect is outside the mask, the line is not");
            AssertColor(Color.white, Pixel(shot, -100, 80));
            AssertColor(Color.black, Pixel(shot, -40 + 2, 80 + 40 - 2));
            AssertColor(Color.black, Pixel(shot, -170, 34));
            AssertColor(Color.green, Pixel(shot, -100, 100));

            AssertColor(Color.white, Pixel(shot, 100, 80));
            AssertColor(Color.black, Pixel(shot, 40, 80));
            AssertColor(Color.black, Pixel(shot, 160, 80));
            AssertColor(Color.black, Pixel(shot, 55, 110));

            AssertColor(Color.red, Pixel(shot, -100, -30));
            AssertColor(Color.green, Pixel(shot, -60, -30));
            AssertColor(Color.blue, Pixel(shot, -100, -5));

            var half = Pixel(shot, 100, -30);
            Assert.That(half.r, NUnit.Framework.Is.InRange(120, 200), half.ToString());
            TestContext.WriteLine($"{mode}: CanvasGroup 0.5 white on black = {half}");
            TestContext.WriteLine($"{mode}: half transparent line, straight = {Pixel(shot, -135, -105)}, " +
                $"round corners brightest = {Brightest(shot, -190, -150, -30, -60)}, sharp corners brightest = {Brightest(shot, 0, -150, 160, -60)}");
        }

        static int Brightest(Texture2D shot, float xMin, float yMin, float xMax, float yMax)
        {
            var brightest = 0;
            for (var y = yMin; y < yMax; y += .5f)
                for (var x = xMin; x < xMax; x += .5f)
                    brightest = Mathf.Max(brightest, Pixel(shot, x, y).r);
            return brightest;
        }
    }
}
