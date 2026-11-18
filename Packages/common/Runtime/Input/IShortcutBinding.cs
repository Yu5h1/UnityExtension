// Connects one shortcut command to the input backend that owns its binding.
using System;

namespace Yu5h1Lib
{
    /// <summary>Provides the input backend for one command registered with <see cref="ShortcutService"/>.</summary>
    public interface IShortcutBinding
    {
        event Action Performed;

        /// <summary>The underlying input source, with stable reference identity for the life of the binding.</summary>
        object Source { get; }

        string DefaultPath { get; }
        string OverridePath { get; }
        string DisplayText { get; }

        /// <summary>Returns whether the backend supports this nonempty, device-independent path.</summary>
        bool SupportsPath(string path);

        /// <summary>Applies an override. Null restores the default and an empty string disables the binding.</summary>
        void SetOverride(string path);

        void SetEnabled(bool enabled);

        /// <summary>
        /// Captures a candidate asynchronously and returns its lifetime handle.
        /// Disposing the handle cancels capture without delivering a candidate.
        /// </summary>
        IDisposable Record(Action<string> captured);
    }
}
