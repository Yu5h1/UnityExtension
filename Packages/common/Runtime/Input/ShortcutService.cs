// Registers runtime shortcuts and coordinates scope, editing and dispatch for all UI consumers.
using System;
using System.Collections.Generic;

namespace Yu5h1Lib
{
    /// <summary>Reports the outcome of an edit or a recording session.</summary>
    public enum ShortcutEditResult
    {
        Success,
        NotFound,
        Locked,
        Conflict,
        InvalidBinding,
        RecordingInProgress,
        Cancelled
    }

    /// <summary>A snapshot of a registered command and its current binding.</summary>
    public readonly struct ShortcutState
    {
        public string Id { get; }
        public string Label { get; }
        public string Scope { get; }
        public string LockedReason { get; }
        public string DefaultPath { get; }
        /// <summary>The value a host can save by command ID. Null uses the default; empty disables the binding.</summary>
        public string OverridePath { get; }
        public string EffectivePath => OverridePath ?? DefaultPath;
        public string DisplayText { get; }

        internal ShortcutState(string id, string label, string scope, string lockedReason, IShortcutBinding binding)
        {
            Id = id;
            Label = label;
            Scope = scope;
            LockedReason = lockedReason;
            DefaultPath = binding.DefaultPath;
            OverridePath = binding.OverridePath;
            DisplayText = binding.DisplayText;
        }
    }

    /// <summary>Owns runtime shortcut dispatch and editing. Use a single instance per host on the main thread.</summary>
    public sealed class ShortcutService : IDisposable
    {
        private sealed class Command
        {
            public string Id;
            public string Label;
            public string Scope;
            public string LockedReason;
            public IShortcutBinding Binding;
            public Action Dispatch;

            public ShortcutState Read() => new ShortcutState(Id, Label, Scope, LockedReason, Binding);
        }

        private sealed class Recording
        {
            public Command Command;
            public IDisposable Capture;
            public Action<ShortcutEditResult> Completed;
        }

        private readonly Dictionary<string, Command> _commands = new Dictionary<string, Command>(StringComparer.Ordinal);
        private Recording _recording;
        private string _activeScope;
        private bool _disposed;

        /// <summary>Raised after a change to commands, scope, bindings or recording state.</summary>
        public event Action Changed;

        /// <summary>The selected named scope. Null leaves only global shortcuts active.</summary>
        public string ActiveScope
        {
            get => _activeScope;
            set
            {
                ThrowIfDisposed();
                value = NormalizeOptional(value);
                if (_activeScope == value) return;
                _activeScope = value;
                if (CancelRecording()) return;
                RefreshActivation();
                Changed?.Invoke();
            }
        }

        public string RecordingId => _recording?.Command.Id;

        public IEnumerable<ShortcutState> Commands
        {
            get
            {
                foreach (var command in _commands.Values)
                    yield return command.Read();
            }
        }

        public bool TryGet(string id, out ShortcutState state)
        {
            if (id != null && _commands.TryGetValue(id, out var command))
            {
                state = command.Read();
                return true;
            }
            state = default;
            return false;
        }

        /// <summary>
        /// Registers a unique ID and binding. Omit the scope for a global command.
        /// Pass a saved override at registration so conflict checks use the restored binding from the start.
        /// </summary>
        public void Register(string id, string label, IShortcutBinding binding, Action execute,
            string scope = null, string lockedReason = null, string initialOverridePath = null)
        {
            ThrowIfDisposed();
            if (string.IsNullOrWhiteSpace(id)) throw new ArgumentException("A shortcut ID is required.", nameof(id));
            if (string.IsNullOrWhiteSpace(label)) throw new ArgumentException("A shortcut label is required.", nameof(label));
            if (binding == null) throw new ArgumentNullException(nameof(binding));
            if (binding.Source == null) throw new ArgumentException("The binding must identify its input source.", nameof(binding));
            if (execute == null) throw new ArgumentNullException(nameof(execute));
            if (_commands.ContainsKey(id)) throw new ArgumentException($"Shortcut '{id}' is already registered.", nameof(id));

            var command = new Command
            {
                Id = id,
                Label = label,
                Scope = NormalizeOptional(scope),
                LockedReason = NormalizeOptional(lockedReason),
                Binding = binding
            };
            if (command.LockedReason != null && initialOverridePath != null)
                throw new ArgumentException("A locked shortcut cannot receive an override.", nameof(initialOverridePath));
            var previousOverride = binding.OverridePath;
            var path = initialOverridePath ?? previousOverride ?? binding.DefaultPath;
            if (!string.IsNullOrEmpty(path) && !binding.SupportsPath(path))
                throw new ArgumentException($"Shortcut '{id}' has an unsupported binding.", nameof(binding));
            foreach (var registered in _commands.Values)
                if (ReferenceEquals(registered.Binding.Source, binding.Source))
                    throw new ArgumentException("The shortcut binding is already registered.", nameof(binding));
            if (HasConflict(command, path))
                throw new ArgumentException($"Shortcut '{id}' has a binding conflict.", nameof(binding));

            command.Dispatch = () =>
            {
                if (!_disposed && _recording == null && _commands.TryGetValue(id, out var registered) &&
                    ReferenceEquals(registered, command) && IsInScope(command))
                    execute();
            };
            var applyInitialOverride = initialOverridePath != null && initialOverridePath != previousOverride;
            if (applyInitialOverride) binding.SetOverride(initialOverridePath);
            _commands.Add(id, command);
            binding.Performed += command.Dispatch;
            try
            {
                binding.SetEnabled(_recording == null && IsInScope(command));
            }
            catch
            {
                binding.Performed -= command.Dispatch;
                _commands.Remove(id);
                if (applyInitialOverride) binding.SetOverride(previousOverride);
                throw;
            }
            Changed?.Invoke();
        }

        public bool Unregister(string id)
        {
            if (id == null || !_commands.TryGetValue(id, out var command)) return false;
            _commands.Remove(id);
            Release(command);
            if (_recording?.Command == command) CancelRecording();
            else Changed?.Invoke();
            return true;
        }

        /// <summary>Sets a path, clears it with an empty string, or restores the default with null.</summary>
        public ShortcutEditResult SetOverride(string id, string path)
        {
            var result = FindEditable(id, out var command);
            if (result != ShortcutEditResult.Success) return result;
            result = ApplyOverride(command, path);
            if (result == ShortcutEditResult.Success) Changed?.Invoke();
            return result;
        }

        /// <summary>Starts recording and suspends dispatch until a candidate is evaluated or recording is cancelled.</summary>
        public ShortcutEditResult StartRecording(string id, Action<ShortcutEditResult> completed = null)
        {
            var result = FindEditable(id, out var command);
            if (result != ShortcutEditResult.Success) return result;

            var recording = new Recording { Command = command, Completed = completed };
            _recording = recording;
            try
            {
                RefreshActivation();
                var capture = command.Binding.Record(path => FinishRecording(recording, path));
                if (capture == null) throw new InvalidOperationException("The binding did not return a capture handle.");
                recording.Capture = capture;
                if (_recording != recording) capture.Dispose();
            }
            catch
            {
                _recording = null;
                RefreshActivation();
                throw;
            }
            Changed?.Invoke();
            return ShortcutEditResult.Success;
        }

        public bool CancelRecording()
        {
            var recording = _recording;
            if (recording == null) return false;
            FinishRecording(recording, null);
            return true;
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            var recording = _recording;
            _recording = null;
            try
            {
                recording?.Capture?.Dispose();
            }
            finally
            {
                foreach (var command in _commands.Values) Release(command);
                _commands.Clear();
                Changed?.Invoke();
                Changed = null;
            }
            recording?.Completed?.Invoke(ShortcutEditResult.Cancelled);
        }

        private ShortcutEditResult FindEditable(string id, out Command command)
        {
            ThrowIfDisposed();
            command = null;
            if (id == null || !_commands.TryGetValue(id, out command)) return ShortcutEditResult.NotFound;
            if (command.LockedReason != null) return ShortcutEditResult.Locked;
            return _recording == null ? ShortcutEditResult.Success : ShortcutEditResult.RecordingInProgress;
        }

        private ShortcutEditResult ApplyOverride(Command command, string path)
        {
            var effectivePath = path ?? command.Binding.DefaultPath;
            if (!string.IsNullOrEmpty(effectivePath) && !command.Binding.SupportsPath(effectivePath))
                return ShortcutEditResult.InvalidBinding;
            if (HasConflict(command, effectivePath)) return ShortcutEditResult.Conflict;
            if (!string.Equals(command.Binding.OverridePath, path, StringComparison.Ordinal))
                command.Binding.SetOverride(path);
            return ShortcutEditResult.Success;
        }

        private bool HasConflict(Command command, string path)
        {
            if (string.IsNullOrEmpty(path)) return false;
            foreach (var other in _commands.Values)
                if (command != other && (command.Scope == null || other.Scope == null || command.Scope == other.Scope)
                    && string.Equals(path, other.Binding.OverridePath ?? other.Binding.DefaultPath, StringComparison.OrdinalIgnoreCase))
                    return true;
            return false;
        }

        private bool IsInScope(Command command) => command.Scope == null || command.Scope == _activeScope;

        private void RefreshActivation()
        {
            foreach (var command in _commands.Values)
                command.Binding.SetEnabled(_recording == null && IsInScope(command));
        }

        private void FinishRecording(Recording recording, string path)
        {
            if (_recording != recording) return;
            _recording = null;
            ShortcutEditResult result;
            try
            {
                recording.Capture?.Dispose();
                result = path == null ? ShortcutEditResult.Cancelled : ApplyOverride(recording.Command, path);
            }
            finally
            {
                RefreshActivation();
            }
            Changed?.Invoke();
            recording.Completed?.Invoke(result);
        }

        private static void Release(Command command)
        {
            command.Binding.Performed -= command.Dispatch;
            command.Binding.SetEnabled(false);
        }

        private static string NormalizeOptional(string value) => string.IsNullOrWhiteSpace(value) ? null : value;

        private void ThrowIfDisposed()
        {
            if (_disposed) throw new ObjectDisposedException(nameof(ShortcutService));
        }
    }
}
