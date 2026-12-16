using NUnit.Framework;
using UnityEngine;

namespace Yu5h1Lib.Tests
{
    public sealed class WindowAspectConstraintTests
    {
        private const float Aspect16By9 = 16f / 9f;

        [Test]
        public void ConstrainWindowRect_RightAndBottomEdges_LockClientAspectWithBorderChrome()
        {
            const int borderW = 16;
            const int borderH = 39;

            // Drag right edge to client width = 1600 -> expected client height = 900
            var dragRight = new WindowRect(100, 100, 100 + 1600 + borderW, 100 + 720 + borderH);
            WindowRect resRight = WindowAspectConstraint.ConstrainWindowRect(
                dragRight, WindowResizeEdge.Right, borderW, borderH, Aspect16By9, 640, 360);

            Assert.AreEqual(100, resRight.Left, "Dragging right edge must anchor Left.");
            Assert.AreEqual(100, resRight.Top, "Dragging right edge must anchor Top.");
            Assert.AreEqual(1600, resRight.Width - borderW);
            Assert.AreEqual(900, resRight.Height - borderH);

            // Drag bottom edge to client height = 540 -> expected client width = 960
            var dragBottom = new WindowRect(100, 100, 100 + 1280 + borderW, 100 + 540 + borderH);
            WindowRect resBottom = WindowAspectConstraint.ConstrainWindowRect(
                dragBottom, WindowResizeEdge.Bottom, borderW, borderH, Aspect16By9, 640, 360);

            Assert.AreEqual(100, resBottom.Left, "Dragging bottom edge must anchor Left.");
            Assert.AreEqual(100, resBottom.Top, "Dragging bottom edge must anchor Top.");
            Assert.AreEqual(960, resBottom.Width - borderW);
            Assert.AreEqual(540, resBottom.Height - borderH);
        }

        [Test]
        public void ConstrainWindowRect_TopLeftCorner_AnchorsBottomRightAndPreservesRatio()
        {
            const int borderW = 16;
            const int borderH = 39;
            int anchorRight = 1400;
            int anchorBottom = 900;

            var dragTopLeft = new WindowRect(anchorRight - (1120 + borderW), anchorBottom - (500 + borderH), anchorRight, anchorBottom);
            WindowRect res = WindowAspectConstraint.ConstrainWindowRect(
                dragTopLeft, WindowResizeEdge.TopLeft, borderW, borderH, Aspect16By9, 640, 360);

            Assert.AreEqual(anchorRight, res.Right, "Dragging TopLeft must anchor Right.");
            Assert.AreEqual(anchorBottom, res.Bottom, "Dragging TopLeft must anchor Bottom.");
            int clientW = res.Width - borderW;
            int clientH = res.Height - borderH;
            Assert.AreEqual(Aspect16By9, clientW / (float)clientH, 0.01f);
        }

        [Test]
        public void ClampClientSize_RespectsMinimumAndMaximumWithoutBreakingAspect()
        {
            Vector2Int tooSmall = WindowAspectConstraint.ClampClientSize(200, 100, true, Aspect16By9, 640, 360, 1920, 1080);
            Assert.AreEqual(640, tooSmall.x);
            Assert.AreEqual(360, tooSmall.y);

            Vector2Int tooLarge = WindowAspectConstraint.ClampClientSize(3840, 2160, true, Aspect16By9, 640, 360, 1600, 900);
            Assert.AreEqual(1600, tooLarge.x);
            Assert.AreEqual(900, tooLarge.y);
        }

        [Test]
        public void ComputeConstrainedClientSize_UsesDominantAxisOnPollingFallback()
        {
            // Width changed by +320, height unchanged -> width drives height
            Vector2Int widthDriven = WindowAspectConstraint.ComputeConstrainedClientSize(1600, 720, 1280, 720, Aspect16By9, 640, 360);
            Assert.AreEqual(1600, widthDriven.x);
            Assert.AreEqual(900, widthDriven.y);

            // Height changed by -180, width unchanged -> height drives width
            Vector2Int heightDriven = WindowAspectConstraint.ComputeConstrainedClientSize(1280, 540, 1280, 720, Aspect16By9, 640, 360);
            Assert.AreEqual(960, heightDriven.x);
            Assert.AreEqual(540, heightDriven.y);
        }

        [Test]
        public void FitDefaultWindowSize_ShrinksProportionallyForSmallerDisplays()
        {
            Vector2Int fitted = WindowAspectConstraint.FitDefaultWindowSize(1920, 1080, Aspect16By9, 1366, 768, 640, 360, 0.85f);
            Assert.LessOrEqual(fitted.x, Mathf.FloorToInt(1366 * 0.85f));
            Assert.LessOrEqual(fitted.y, Mathf.FloorToInt(768 * 0.85f));
            Assert.AreEqual(Aspect16By9, fitted.x / (float)fitted.y, 0.01f);
        }
    }
}
