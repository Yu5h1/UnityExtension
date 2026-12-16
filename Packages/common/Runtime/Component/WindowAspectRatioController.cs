using System;
using System.Runtime.InteropServices;
using UnityEngine;

namespace Yu5h1Lib
{
    /// <summary>
    /// Desktop standalone window controller that supports windowed/fullscreen toggling (<c>Alt+Enter</c> / <c>F11</c>)
    /// and aspect-ratio-locked window resizing. On Windows Standalone, hooks <c>WM_SIZING</c> for smooth, flicker-free
    /// proportional dragging; on other platforms or programmatic resizes, falls back to Unity <see cref="Screen.SetResolution"/>.
    /// </summary>
    [DisallowMultipleComponent]
    [AddComponentMenu("Yu5h1Lib/Window Aspect Ratio Controller")]
    public class WindowAspectRatioController : MonoBehaviour
    {
        [Header("Window Mode & Aspect Ratio")]
        [SerializeField] private bool _startWindowed = true;
        [SerializeField] private bool _useInitialAspectRatio = false;
        [Min(0.1f)]
        [SerializeField] private float _targetAspectRatio = WindowAspectConstraint.DefaultAspectRatio;
        [Min(160)]
        [SerializeField] private int _defaultWindowedWidth = 1280;
        [Min(90)]
        [SerializeField] private int _defaultWindowedHeight = 720;

        [Header("Resize Bounds")]
        [Min(160)]
        [SerializeField] private int _minClientWidth = 640;
        [Min(90)]
        [SerializeField] private int _minClientHeight = 360;
        [SerializeField] private bool _persistAcrossScenes = true;

        [Header("Shortcuts")]
        [SerializeField] private bool _allowFullscreenToggle = true;

        private int _lastWindowedWidth;
        private int _lastWindowedHeight;
        private int _lastObservedWidth;
        private int _lastObservedHeight;
        private float _activeAspectRatio = WindowAspectConstraint.DefaultAspectRatio;

        public float TargetAspectRatio => _activeAspectRatio;
        public bool IsFullscreen => Screen.fullScreenMode != FullScreenMode.Windowed;

        /// <summary>
        /// Ensures a single active <see cref="WindowAspectRatioController"/> exists in the scene.
        /// Safe no-op inside the Unity Editor so EditMode/PlayMode editor workflows are undisturbed.
        /// </summary>
        public static WindowAspectRatioController EnsureActive(
            float targetAspect = WindowAspectConstraint.DefaultAspectRatio,
            int defaultWidth = 1280,
            int defaultHeight = 720,
            bool startWindowed = true)
        {
#if UNITY_EDITOR
            return null;
#else
            WindowAspectRatioController existing = ObjectUtility.FindObject<WindowAspectRatioController>(true);
            if (existing != null)
            {
                return existing;
            }

            var host = new GameObject(nameof(WindowAspectRatioController));
            host.SetActive(false);
            var controller = host.AddComponent<WindowAspectRatioController>();
            controller._targetAspectRatio = targetAspect > 0.01f ? targetAspect : WindowAspectConstraint.DefaultAspectRatio;
            controller._defaultWindowedWidth = Mathf.Max(160, defaultWidth);
            controller._defaultWindowedHeight = Mathf.Max(90, defaultHeight);
            controller._startWindowed = startWindowed;
            host.SetActive(true);
            return controller;
#endif
        }

        private void Awake()
        {
            if (_persistAcrossScenes)
            {
                DontDestroyOnLoad(gameObject);
            }
            InitializeWindowState();
        }

        private void OnEnable()
        {
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
            InstallWin32Hook();
#endif
        }

        private void OnDisable()
        {
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
            UninstallWin32Hook();
#endif
        }

        private void OnDestroy()
        {
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
            UninstallWin32Hook();
#endif
        }

        private void OnApplicationQuit()
        {
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
            UninstallWin32Hook();
#endif
        }

        private void Update()
        {
#if !UNITY_EDITOR
            if (_allowFullscreenToggle)
            {
                bool f11 = InputHandler.GetKeyDown(KeyCode.F11);
                bool altHeld = InputHandler.GetKey(KeyCode.LeftAlt) || InputHandler.GetKey(KeyCode.RightAlt);
                bool altEnter = altHeld && (InputHandler.GetKeyDown(KeyCode.Return) || InputHandler.GetKeyDown(KeyCode.KeypadEnter));
                if (f11 || altEnter)
                {
                    ToggleFullscreen();
                }
            }
#endif
        }

        private void LateUpdate()
        {
#if !UNITY_EDITOR
            if (Screen.fullScreenMode != FullScreenMode.Windowed)
            {
                return;
            }

            int w = Screen.width;
            int h = Screen.height;
            if (w <= 0 || h <= 0)
            {
                return;
            }

            if (w != _lastObservedWidth || h != _lastObservedHeight)
            {
                int expectedHeight = Mathf.RoundToInt(w / _activeAspectRatio);
                if (Mathf.Abs(h - expectedHeight) > 2)
                {
                    Vector2Int snapped = WindowAspectConstraint.ComputeConstrainedClientSize(
                        w,
                        h,
                        _lastObservedWidth > 0 ? _lastObservedWidth : w,
                        _lastObservedHeight > 0 ? _lastObservedHeight : h,
                        _activeAspectRatio,
                        _minClientWidth,
                        _minClientHeight,
                        Screen.currentResolution.width > 0 ? Screen.currentResolution.width : int.MaxValue,
                        Screen.currentResolution.height > 0 ? Screen.currentResolution.height : int.MaxValue);

                    if (snapped.x != w || snapped.y != h)
                    {
                        Screen.SetResolution(snapped.x, snapped.y, FullScreenMode.Windowed);
                        w = snapped.x;
                        h = snapped.y;
                    }
                }

                _lastObservedWidth = w;
                _lastObservedHeight = h;
                _lastWindowedWidth = w;
                _lastWindowedHeight = h;
            }
#endif
        }

        /// <summary>
        /// Updates the target aspect ratio and re-applies the constraint if currently windowed.
        /// </summary>
        public void SetTargetAspectRatio(float aspect)
        {
            if (aspect <= 0.01f) return;
            _activeAspectRatio = aspect;
            _targetAspectRatio = aspect;
#if !UNITY_EDITOR
            if (Screen.fullScreenMode == FullScreenMode.Windowed)
            {
                Vector2Int snapped = WindowAspectConstraint.ClampClientSize(
                    Screen.width,
                    Screen.height,
                    true,
                    _activeAspectRatio,
                    _minClientWidth,
                    _minClientHeight);
                SetWindowed(snapped.x, snapped.y);
            }
#endif
        }

        /// <summary>
        /// Switches to resizable windowed mode using the supplied or previously remembered client size.
        /// </summary>
        public void SetWindowed(int width = -1, int height = -1)
        {
            int targetW = width > 0 ? width : (_lastWindowedWidth > 0 ? _lastWindowedWidth : _defaultWindowedWidth);
            int targetH = height > 0 ? height : (_lastWindowedHeight > 0 ? _lastWindowedHeight : _defaultWindowedHeight);

            Vector2Int fitted = WindowAspectConstraint.FitDefaultWindowSize(
                targetW,
                targetH,
                _activeAspectRatio,
                Display.main != null ? Display.main.systemWidth : Screen.currentResolution.width,
                Display.main != null ? Display.main.systemHeight : Screen.currentResolution.height,
                _minClientWidth,
                _minClientHeight,
                0.95f);

            _lastWindowedWidth = fitted.x;
            _lastWindowedHeight = fitted.y;
            _lastObservedWidth = fitted.x;
            _lastObservedHeight = fitted.y;

#if !UNITY_EDITOR
            Screen.SetResolution(fitted.x, fitted.y, FullScreenMode.Windowed);
#endif
        }

        /// <summary>
        /// Switches to borderless fullscreen window mode while preserving the previous windowed size for restoration.
        /// </summary>
        public void SetFullscreen()
        {
#if !UNITY_EDITOR
            if (Screen.fullScreenMode == FullScreenMode.Windowed && Screen.width > 0 && Screen.height > 0)
            {
                _lastWindowedWidth = Screen.width;
                _lastWindowedHeight = Screen.height;
            }

            int fsW = Display.main != null && Display.main.systemWidth > 0 ? Display.main.systemWidth : Screen.currentResolution.width;
            int fsH = Display.main != null && Display.main.systemHeight > 0 ? Display.main.systemHeight : Screen.currentResolution.height;
            Screen.SetResolution(fsW, fsH, FullScreenMode.FullScreenWindow);
#endif
        }

        /// <summary>
        /// Toggles between fullscreen window and aspect-locked windowed mode.
        /// </summary>
        public void ToggleFullscreen()
        {
            if (IsFullscreen)
            {
                SetWindowed();
            }
            else
            {
                SetFullscreen();
            }
        }

        private void InitializeWindowState()
        {
            if (_useInitialAspectRatio && Screen.width > 0 && Screen.height > 0)
            {
                _activeAspectRatio = Screen.width / (float)Screen.height;
            }
            else
            {
                _activeAspectRatio = _targetAspectRatio > 0.01f
                    ? _targetAspectRatio
                    : WindowAspectConstraint.DefaultAspectRatio;
            }

            int sysW = Display.main != null && Display.main.systemWidth > 0 ? Display.main.systemWidth : Screen.currentResolution.width;
            int sysH = Display.main != null && Display.main.systemHeight > 0 ? Display.main.systemHeight : Screen.currentResolution.height;

            Vector2Int initialSize = WindowAspectConstraint.FitDefaultWindowSize(
                _defaultWindowedWidth,
                _defaultWindowedHeight,
                _activeAspectRatio,
                sysW,
                sysH,
                _minClientWidth,
                _minClientHeight,
                0.85f);

            _lastWindowedWidth = initialSize.x;
            _lastWindowedHeight = initialSize.y;
            _lastObservedWidth = initialSize.x;
            _lastObservedHeight = initialSize.y;

#if !UNITY_EDITOR
            if (_startWindowed)
            {
                Screen.SetResolution(initialSize.x, initialSize.y, FullScreenMode.Windowed);
            }
#endif
        }

#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
        private const int GWLP_WNDPROC = -4;
        private const int GWL_STYLE = -16;
        private const uint WM_SIZING = 0x0214;
        private const long WS_THICKFRAME = 0x00040000L;
        private const long WS_MAXIMIZEBOX = 0x00010000L;

        [StructLayout(LayoutKind.Sequential)]
        private struct Win32Rect
        {
            public int Left;
            public int Top;
            public int Right;
            public int Bottom;
        }

        private delegate IntPtr WndProcDelegate(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

        private static readonly WndProcDelegate s_StaticWndProc = CustomWndProc;
        private static WindowAspectRatioController s_ActiveInstance;
        private static IntPtr s_HookedWindow = IntPtr.Zero;
        private static IntPtr s_PreviousWndProc = IntPtr.Zero;

        [DllImport("user32.dll")]
        private static extern IntPtr GetActiveWindow();

        [DllImport("user32.dll")]
        private static extern bool GetWindowRect(IntPtr hWnd, out Win32Rect lpRect);

        [DllImport("user32.dll")]
        private static extern bool GetClientRect(IntPtr hWnd, out Win32Rect lpRect);

        [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
        private static extern IntPtr GetWindowLongPtr64(IntPtr hWnd, int nIndex);

        [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
        private static extern IntPtr SetWindowLongPtr64(IntPtr hWnd, int nIndex, IntPtr dwNewLong);

        [DllImport("user32.dll", EntryPoint = "GetWindowLongW")]
        private static extern IntPtr GetWindowLong32(IntPtr hWnd, int nIndex);

        [DllImport("user32.dll", EntryPoint = "SetWindowLongW")]
        private static extern IntPtr SetWindowLong32(IntPtr hWnd, int nIndex, IntPtr dwNewLong);

        [DllImport("user32.dll", EntryPoint = "CallWindowProcW")]
        private static extern IntPtr CallWindowProc(IntPtr lpPrevWndFunc, IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

        private static IntPtr GetWindowLongPtr(IntPtr hWnd, int nIndex) =>
            IntPtr.Size == 8 ? GetWindowLongPtr64(hWnd, nIndex) : GetWindowLong32(hWnd, nIndex);

        private static IntPtr SetWindowLongPtr(IntPtr hWnd, int nIndex, IntPtr dwNewLong) =>
            IntPtr.Size == 8 ? SetWindowLongPtr64(hWnd, nIndex, dwNewLong) : SetWindowLong32(hWnd, nIndex, dwNewLong);

        private void InstallWin32Hook()
        {
            if (s_HookedWindow != IntPtr.Zero)
            {
                s_ActiveInstance = this;
                return;
            }

            IntPtr hWnd = GetActiveWindow();
            if (hWnd == IntPtr.Zero)
            {
                return;
            }

            // Ensure the window carries resizable border style
            long style = GetWindowLongPtr(hWnd, GWL_STYLE).ToInt64();
            long desiredStyle = style | WS_THICKFRAME | WS_MAXIMIZEBOX;
            if (desiredStyle != style)
            {
                SetWindowLongPtr(hWnd, GWL_STYLE, new IntPtr(desiredStyle));
            }

            s_ActiveInstance = this;
            s_HookedWindow = hWnd;
            IntPtr callbackPtr = Marshal.GetFunctionPointerForDelegate(s_StaticWndProc);
            s_PreviousWndProc = SetWindowLongPtr(hWnd, GWLP_WNDPROC, callbackPtr);
        }

        private void UninstallWin32Hook()
        {
            if (s_ActiveInstance == this)
            {
                s_ActiveInstance = null;
            }

            if (s_HookedWindow != IntPtr.Zero && s_PreviousWndProc != IntPtr.Zero)
            {
                SetWindowLongPtr(s_HookedWindow, GWLP_WNDPROC, s_PreviousWndProc);
            }

            s_HookedWindow = IntPtr.Zero;
            s_PreviousWndProc = IntPtr.Zero;
        }

        [AOT.MonoPInvokeCallback(typeof(WndProcDelegate))]
        private static IntPtr CustomWndProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam)
        {
            WindowAspectRatioController inst = s_ActiveInstance;
            if (msg == WM_SIZING && inst != null && Screen.fullScreenMode == FullScreenMode.Windowed && lParam != IntPtr.Zero)
            {
                try
                {
                    Win32Rect raw = Marshal.PtrToStructure<Win32Rect>(lParam);

                    int borderW = 0;
                    int borderH = 0;
                    if (GetWindowRect(hWnd, out Win32Rect winRect) && GetClientRect(hWnd, out Win32Rect clientRect))
                    {
                        borderW = Mathf.Max(0, (winRect.Right - winRect.Left) - (clientRect.Right - clientRect.Left));
                        borderH = Mathf.Max(0, (winRect.Bottom - winRect.Top) - (clientRect.Bottom - clientRect.Top));
                    }

                    var edge = (WindowResizeEdge)wParam.ToInt32();
                    var input = new WindowRect(raw.Left, raw.Top, raw.Right, raw.Bottom);
                    WindowRect constrained = WindowAspectConstraint.ConstrainWindowRect(
                        input,
                        edge,
                        borderW,
                        borderH,
                        inst._activeAspectRatio,
                        inst._minClientWidth,
                        inst._minClientHeight);

                    raw.Left = constrained.Left;
                    raw.Top = constrained.Top;
                    raw.Right = constrained.Right;
                    raw.Bottom = constrained.Bottom;
                    Marshal.StructureToPtr(raw, lParam, false);
                    return new IntPtr(1);
                }
                catch
                {
                    // Fall through safely to previous WndProc if marshaling fails
                }
            }

            return s_PreviousWndProc != IntPtr.Zero
                ? CallWindowProc(s_PreviousWndProc, hWnd, msg, wParam, lParam)
                : IntPtr.Zero;
        }
#endif
    }
}
