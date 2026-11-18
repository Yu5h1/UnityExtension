// Uses a host-owned Input Action for shortcut dispatch, recording and binding overrides.
using System;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;
using UnityEngine.InputSystem.Utilities;

namespace Yu5h1Lib
{
    /// <summary>
    /// Connects a dedicated, initially disabled button action with a single keyboard binding.
    /// The host owns the action and delegates its activation and binding edits to the shortcut service.
    /// </summary>
    public sealed class InputSystemShortcutBinding : IShortcutBinding
    {
        private const string KeyboardPath = "<Keyboard>/";
        private readonly InputAction _action;
        private bool _enabled;

        public event Action Performed;
        public object Source => _action;
        public string DefaultPath => _action.bindings[0].path;
        public string OverridePath => _action.bindings[0].overridePath;
        public string DisplayText => _action.GetBindingDisplayString(0);

        public InputSystemShortcutBinding(InputAction action)
        {
            if (action == null) throw new ArgumentNullException(nameof(action));
            if (action.enabled || action.type != InputActionType.Button || action.wantsInitialStateCheck ||
                action.bindings.Count != 1 || action.bindings[0].isComposite || action.bindings[0].isPartOfComposite)
                throw new ArgumentException("A disabled button action with one simple binding is required.", nameof(action));
            _action = action;
            if (!string.IsNullOrEmpty(DefaultPath) && !SupportsPath(DefaultPath))
                throw new ArgumentException("The default binding must identify a key in the Keyboard layout.", nameof(action));
        }

        public bool SupportsPath(string path)
        {
            if (path == null || path.Length <= KeyboardPath.Length ||
                !path.StartsWith(KeyboardPath, StringComparison.OrdinalIgnoreCase))
                return false;
            var keyName = new InternedString(path.Substring(KeyboardPath.Length));
            var control = InputSystem.LoadLayout("Keyboard").FindControl(keyName);
            return control.HasValue && control.Value.layout == "Key";
        }

        public void SetOverride(string path)
        {
            var binding = _action.bindings[0];
            binding.overridePath = path;
            _action.ApplyBindingOverride(0, binding);
        }

        public void SetEnabled(bool enabled)
        {
            if (_enabled == enabled) return;
            if (enabled)
            {
                _action.performed += OnPerformed;
                try
                {
                    _action.Enable();
                }
                catch
                {
                    _action.performed -= OnPerformed;
                    throw;
                }
            }
            else
            {
                _action.performed -= OnPerformed;
                _action.Disable();
            }
            _enabled = enabled;
        }

        public IDisposable Record(Action<string> captured) => new Recording(captured);

        private void OnPerformed(InputAction.CallbackContext _) => Performed?.Invoke();

        /// <summary>Delivers the candidate after Unity has suppressed the event and cleaned up its native capture.</summary>
        private sealed class Recording : IDisposable
        {
            private readonly InputActionRebindingExtensions.RebindingOperation _operation;
            private readonly Action<string> _captured;
            private string _path;

            public Recording(Action<string> captured)
            {
                _captured = captured;
                _operation = new InputActionRebindingExtensions.RebindingOperation();
                try
                {
                    _operation.WithControlsHavingToMatchPath("<Keyboard>")
                        .WithExpectedControlType<KeyControl>()
                        .WithMatchingEventsBeingSuppressed()
                        .OnApplyBinding((operation, _) => _path = KeyboardPath + operation.selectedControl.name)
                        .OnComplete(_ => InputSystem.onAfterUpdate += Deliver)
                        .Start();
                }
                catch
                {
                    _operation.Dispose();
                    throw;
                }
            }

            private void Deliver()
            {
                InputSystem.onAfterUpdate -= Deliver;
                _captured(_path);
            }

            public void Dispose()
            {
                InputSystem.onAfterUpdate -= Deliver;
                if (_operation.started) _operation.Cancel();
                _operation.Dispose();
            }
        }
    }
}
