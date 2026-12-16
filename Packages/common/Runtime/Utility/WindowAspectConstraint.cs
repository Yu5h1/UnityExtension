using System;
using UnityEngine;

namespace Yu5h1Lib
{
    /// <summary>
    /// Window resize edge matching Win32 <c>WM_SIZING</c> <c>wParam</c> values (1..8).
    /// </summary>
    public enum WindowResizeEdge
    {
        None = 0,
        Left = 1,
        Right = 2,
        Top = 3,
        TopLeft = 4,
        TopRight = 5,
        Bottom = 6,
        BottomLeft = 7,
        BottomRight = 8
    }

    /// <summary>
    /// Integer screen-space rectangle matching Win32 <c>RECT</c> layout.
    /// </summary>
    [Serializable]
    public struct WindowRect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;

        public int Width => Right - Left;
        public int Height => Bottom - Top;

        public WindowRect(int left, int top, int right, int bottom)
        {
            Left = left;
            Top = top;
            Right = right;
            Bottom = bottom;
        }
    }

    /// <summary>
    /// Pure C# aspect-ratio calculation and edge-anchored rectangle constraint helpers for resizable desktop windows.
    /// Keeps the client viewport strictly proportional while anchoring the opposite edge/corner during dragging.
    /// </summary>
    public static class WindowAspectConstraint
    {
        public const float DefaultAspectRatio = 16f / 9f;

        /// <summary>
        /// Clamps a desired client size to <paramref name="targetAspect"/> (<c>width / height</c>) within the
        /// supplied min/max bounds while keeping the aspect ratio intact.
        /// </summary>
        public static Vector2Int ClampClientSize(
            int desiredWidth,
            int desiredHeight,
            bool driveFromWidth,
            float targetAspect,
            int minWidth,
            int minHeight,
            int maxWidth = int.MaxValue,
            int maxHeight = int.MaxValue)
        {
            float aspect = targetAspect > 0.01f ? targetAspect : DefaultAspectRatio;

            int effectiveMinWidth = Mathf.Max(1, minWidth);
            int effectiveMinHeight = Mathf.Max(1, minHeight);
            int effectiveMaxWidth = Mathf.Max(effectiveMinWidth, maxWidth);
            int effectiveMaxHeight = Mathf.Max(effectiveMinHeight, maxHeight);

            // Harmonize min/max bounds with targetAspect so clamping never breaks the ratio
            int minWidthFromHeight = Mathf.CeilToInt(effectiveMinHeight * aspect);
            int resolvedMinWidth = Mathf.Max(effectiveMinWidth, minWidthFromHeight);

            int maxWidthFromHeight = effectiveMaxHeight == int.MaxValue
                ? int.MaxValue
                : Mathf.FloorToInt(effectiveMaxHeight * aspect);
            int resolvedMaxWidth = Mathf.Max(resolvedMinWidth, Mathf.Min(effectiveMaxWidth, maxWidthFromHeight));

            int width = driveFromWidth
                ? desiredWidth
                : Mathf.RoundToInt(Mathf.Max(1, desiredHeight) * aspect);

            width = Mathf.Clamp(width, resolvedMinWidth, resolvedMaxWidth);
            int height = Mathf.Max(1, Mathf.RoundToInt(width / aspect));

            if (height > effectiveMaxHeight)
            {
                height = effectiveMaxHeight;
                width = Mathf.Max(1, Mathf.RoundToInt(height * aspect));
            }
            else if (height < effectiveMinHeight)
            {
                height = effectiveMinHeight;
                width = Mathf.Max(1, Mathf.RoundToInt(height * aspect));
            }

            return new Vector2Int(width, height);
        }

        /// <summary>
        /// Computes a proportional client size from a polling resize observation by choosing whichever axis changed more.
        /// </summary>
        public static Vector2Int ComputeConstrainedClientSize(
            int currentWidth,
            int currentHeight,
            int previousWidth,
            int previousHeight,
            float targetAspect,
            int minWidth,
            int minHeight,
            int maxWidth = int.MaxValue,
            int maxHeight = int.MaxValue)
        {
            int deltaW = Mathf.Abs(currentWidth - previousWidth);
            int deltaH = Mathf.Abs(currentHeight - previousHeight);
            bool driveFromWidth = deltaW >= deltaH;
            return ClampClientSize(currentWidth, currentHeight, driveFromWidth, targetAspect, minWidth, minHeight, maxWidth, maxHeight);
        }

        /// <summary>
        /// Constrains a Win32 outer window rectangle during a live drag (<c>WM_SIZING</c>) so the inner client area
        /// preserves <paramref name="targetAspect"/> and the opposite edge/corner stays anchored on screen.
        /// </summary>
        public static WindowRect ConstrainWindowRect(
            WindowRect rect,
            WindowResizeEdge edge,
            int borderWidth,
            int borderHeight,
            float targetAspect,
            int minClientWidth,
            int minClientHeight,
            int maxClientWidth = int.MaxValue,
            int maxClientHeight = int.MaxValue)
        {
            float aspect = targetAspect > 0.01f ? targetAspect : DefaultAspectRatio;
            int safeBorderW = Mathf.Max(0, borderWidth);
            int safeBorderH = Mathf.Max(0, borderHeight);

            int clientW = Mathf.Max(1, rect.Width - safeBorderW);
            int clientH = Mathf.Max(1, rect.Height - safeBorderH);

            bool driveFromWidth;
            switch (edge)
            {
                case WindowResizeEdge.Left:
                case WindowResizeEdge.Right:
                    driveFromWidth = true;
                    break;
                case WindowResizeEdge.Top:
                case WindowResizeEdge.Bottom:
                    driveFromWidth = false;
                    break;
                default:
                    // Corner drag: let the dimension that produces the larger proportional frame lead
                    driveFromWidth = (clientW / aspect) >= clientH;
                    break;
            }

            Vector2Int constrainedClient = ClampClientSize(
                clientW,
                clientH,
                driveFromWidth,
                aspect,
                minClientWidth,
                minClientHeight,
                maxClientWidth,
                maxClientHeight);

            int outerW = constrainedClient.x + safeBorderW;
            int outerH = constrainedClient.y + safeBorderH;

            int left = rect.Left;
            int top = rect.Top;
            int right = rect.Right;
            int bottom = rect.Bottom;

            switch (edge)
            {
                case WindowResizeEdge.Left:
                    left = right - outerW;
                    bottom = top + outerH;
                    break;
                case WindowResizeEdge.Right:
                    right = left + outerW;
                    bottom = top + outerH;
                    break;
                case WindowResizeEdge.Top:
                    top = bottom - outerH;
                    right = left + outerW;
                    break;
                case WindowResizeEdge.Bottom:
                    bottom = top + outerH;
                    right = left + outerW;
                    break;
                case WindowResizeEdge.TopLeft:
                    left = right - outerW;
                    top = bottom - outerH;
                    break;
                case WindowResizeEdge.TopRight:
                    right = left + outerW;
                    top = bottom - outerH;
                    break;
                case WindowResizeEdge.BottomLeft:
                    left = right - outerW;
                    bottom = top + outerH;
                    break;
                case WindowResizeEdge.BottomRight:
                default:
                    right = left + outerW;
                    bottom = top + outerH;
                    break;
            }

            return new WindowRect(left, top, right, bottom);
        }

        /// <summary>
        /// Computes an aspect-locked default windowed client size that fits comfortably inside the given display size.
        /// </summary>
        public static Vector2Int FitDefaultWindowSize(
            int preferredWidth,
            int preferredHeight,
            float targetAspect,
            int displayWidth,
            int displayHeight,
            int minWidth,
            int minHeight,
            float maxDisplayFraction = 0.85f)
        {
            float frac = Mathf.Clamp(maxDisplayFraction, 0.25f, 1f);
            int maxW = displayWidth > 0 ? Mathf.Max(minWidth, Mathf.FloorToInt(displayWidth * frac)) : int.MaxValue;
            int maxH = displayHeight > 0 ? Mathf.Max(minHeight, Mathf.FloorToInt(displayHeight * frac)) : int.MaxValue;
            return ClampClientSize(preferredWidth, preferredHeight, true, targetAspect, minWidth, minHeight, maxW, maxH);
        }
    }
}
