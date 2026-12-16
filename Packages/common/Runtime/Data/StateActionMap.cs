// Generic serializable state-by-action lookup container with per-state unmapped fallback policy,
// explicit per-action disables, layered overlays, and O(1) lazy-rebuilt runtime dictionaries.
using System;
using System.Collections.Generic;
using UnityEngine;

namespace Yu5h1Lib
{
    /// <summary>
    /// Determines how <see cref="StateActionMap{TState, TAction, TBinding}"/> handles an action
    /// that has no explicit per-state override.
    /// </summary>
    public enum UnmappedActionPolicy
    {
        UseCommon = 0,
        Ignore = 1
    }

    /// <summary>
    /// Identifies which layer or fallback rule produced the result of <see cref="StateActionMap{TState, TAction, TBinding}.TryResolve"/>.
    /// </summary>
    public enum StateActionResolutionSource
    {
        None = 0,
        CommonFallback = 1,
        StateOverride = 2,
        LayerOverride = 3,
        LayerCommonFallback = 4,
        IgnoredByStatePolicy = 5,
        ExplicitlyBlocked = 6
    }

    /// <summary>
    /// Serializable common action binding shared by all states configured with <see cref="UnmappedActionPolicy.UseCommon"/>.
    /// </summary>
    [Serializable]
    public sealed class CommonActionBindingEntry<TAction, TBinding>
    {
        public TAction Action;
        public TBinding Binding;

        public CommonActionBindingEntry() { }

        public CommonActionBindingEntry(TAction action, TBinding binding)
        {
            Action = action;
            Binding = binding;
        }
    }

    /// <summary>
    /// Serializable per-state override or explicit disable entry (<see cref="Enabled"/> = false) for a single action.
    /// </summary>
    [Serializable]
    public sealed class StateActionOverride<TAction, TBinding>
    {
        public TAction Action;
        public bool Enabled = true;
        public TBinding Binding;

        public StateActionOverride() { }

        public StateActionOverride(TAction action, bool enabled, TBinding binding)
        {
            Action = action;
            Enabled = enabled;
            Binding = binding;
        }
    }

    /// <summary>
    /// Groups all per-action overrides and the <see cref="UnmappedActionPolicy"/> toggle for one state key.
    /// </summary>
    [Serializable]
    public sealed class StateActionGroup<TState, TAction, TBinding>
    {
        public TState State;
        public UnmappedActionPolicy UnmappedPolicy = UnmappedActionPolicy.UseCommon;
        [SerializeField] private bool _overrideUnmappedPolicy;
        [SerializeField] private List<StateActionOverride<TAction, TBinding>> _overrides =
            new List<StateActionOverride<TAction, TBinding>>();

        public bool OverrideUnmappedPolicy
        {
            get => _overrideUnmappedPolicy;
            set => _overrideUnmappedPolicy = value;
        }

        public List<StateActionOverride<TAction, TBinding>> Overrides => _overrides;

        public StateActionGroup() { }

        public StateActionGroup(TState state, UnmappedActionPolicy unmappedPolicy, bool overrideUnmappedPolicy = false)
        {
            State = state;
            UnmappedPolicy = unmappedPolicy;
            _overrideUnmappedPolicy = overrideUnmappedPolicy;
        }
    }

    /// <summary>
    /// Reusable state-by-action lookup table supporting common fallback bindings, per-state
    /// <see cref="UnmappedActionPolicy"/> toggles, explicit per-action blocks, and priority-ordered overlay layers.
    /// </summary>
    [Serializable]
    public class StateActionMap<TState, TAction, TBinding> : ISerializationCallbackReceiver
    {
        private sealed class StateCache
        {
            public UnmappedActionPolicy UnmappedPolicy;
            public readonly Dictionary<TAction, (StateActionOverride<TAction, TBinding> Entry, bool Layer)> Overrides =
                new Dictionary<TAction, (StateActionOverride<TAction, TBinding>, bool)>();
        }

        private sealed class Index
        {
            public bool Dirty = true;
            public readonly Dictionary<TAction, (TBinding Binding, bool Layer)> Common =
                new Dictionary<TAction, (TBinding, bool)>();
            public readonly Dictionary<TState, StateCache> States = new Dictionary<TState, StateCache>();
        }

        [SerializeField] private List<CommonActionBindingEntry<TAction, TBinding>> _commonBindings =
            new List<CommonActionBindingEntry<TAction, TBinding>>();
        [SerializeField] private List<StateActionGroup<TState, TAction, TBinding>> _states =
            new List<StateActionGroup<TState, TAction, TBinding>>();

        [NonSerialized] private readonly List<StateActionMap<TState, TAction, TBinding>> _overlays =
            new List<StateActionMap<TState, TAction, TBinding>>();
        [NonSerialized] private StateActionMap<TState, TAction, TBinding> _template;
        [NonSerialized] private readonly Index _index = new Index();
        [NonSerialized] private List<WeakReference<Index>> _readers;

        /// <summary>
        /// Creates a live runtime view with independent overrides. Changes to this template and
        /// its layers remain visible, while the view never writes back to the shared data.
        /// </summary>
        public StateActionMap<TState, TAction, TBinding> CreateRuntimeView()
        {
            return new StateActionMap<TState, TAction, TBinding> { _template = this };
        }

        public IReadOnlyList<CommonActionBindingEntry<TAction, TBinding>> CommonBindings => _commonBindings;
        public IReadOnlyList<StateActionGroup<TState, TAction, TBinding>> States => _states;
        public IReadOnlyList<StateActionMap<TState, TAction, TBinding>> Overlays => _overlays;
        public int OverlayCount => _overlays.Count;

        public void OnBeforeSerialize() { }

        public void OnAfterDeserialize()
        {
            InvalidateCache();
        }

        /// <summary>
        /// Marks runtime lookup dictionaries dirty so they rebuild lazily on the next query.
        /// </summary>
        public void InvalidateCache()
        {
            _index.Dirty = true;
            if (_readers == null) return;
            foreach (var reader in _readers)
            {
                if (reader.TryGetTarget(out Index index)) index.Dirty = true;
            }
            _readers.Clear();
        }

        /// <summary>
        /// Assigns or updates a common fallback binding shared by states using <see cref="UnmappedActionPolicy.UseCommon"/>.
        /// </summary>
        public StateActionMap<TState, TAction, TBinding> SetCommon(TAction action, TBinding binding)
        {
            if (IsNullKey(action))
            {
                throw new ArgumentNullException(nameof(action));
            }

            EqualityComparer<TAction> comparer = EqualityComparer<TAction>.Default;
            for (int i = 0; i < _commonBindings.Count; i++)
            {
                CommonActionBindingEntry<TAction, TBinding> entry = _commonBindings[i];
                if (entry != null && comparer.Equals(entry.Action, action))
                {
                    entry.Binding = binding;
                    InvalidateCache();
                    return this;
                }
            }

            _commonBindings.Add(new CommonActionBindingEntry<TAction, TBinding>(action, binding));
            InvalidateCache();
            return this;
        }

        /// <summary>
        /// Removes an action from <see cref="CommonBindings"/>.
        /// </summary>
        public StateActionMap<TState, TAction, TBinding> RemoveCommon(TAction action)
        {
            if (IsNullKey(action))
            {
                return this;
            }

            EqualityComparer<TAction> comparer = EqualityComparer<TAction>.Default;
            for (int i = _commonBindings.Count - 1; i >= 0; i--)
            {
                CommonActionBindingEntry<TAction, TBinding> entry = _commonBindings[i];
                if (entry != null && comparer.Equals(entry.Action, action))
                {
                    _commonBindings.RemoveAt(i);
                    InvalidateCache();
                }
            }
            return this;
        }

        /// <summary>
        /// Sets the <see cref="UnmappedActionPolicy"/> toggle for <paramref name="state"/> and marks this map
        /// as explicitly overriding the state's policy when used as an overlay layer.
        /// </summary>
        public StateActionMap<TState, TAction, TBinding> SetStatePolicy(TState state, UnmappedActionPolicy policy)
        {
            if (IsNullKey(state))
            {
                throw new ArgumentNullException(nameof(state));
            }

            StateActionGroup<TState, TAction, TBinding> group = GetOrCreateGroup(state, policy, overridePolicy: true);
            group.UnmappedPolicy = policy;
            group.OverrideUnmappedPolicy = true;
            InvalidateCache();
            return this;
        }

        /// <summary>
        /// Returns the base <see cref="UnmappedActionPolicy"/> configured for <paramref name="state"/>,
        /// defaulting to <see cref="UnmappedActionPolicy.UseCommon"/> when unconfigured.
        /// </summary>
        public UnmappedActionPolicy GetStatePolicy(TState state)
        {
            if (IsNullKey(state))
            {
                return UnmappedActionPolicy.UseCommon;
            }

            return FindGroup(state)?.UnmappedPolicy ?? _template?.GetStatePolicy(state) ?? UnmappedActionPolicy.UseCommon;
        }

        /// <summary>
        /// Assigns or replaces an enabled action binding specific to <paramref name="state"/>.
        /// </summary>
        public StateActionMap<TState, TAction, TBinding> SetStateAction(TState state, TAction action, TBinding binding)
        {
            return SetStateOverrideInternal(state, action, enabled: true, binding);
        }

        /// <summary>
        /// Explicitly disables <paramref name="action"/> in <paramref name="state"/> even when the state uses
        /// <see cref="UnmappedActionPolicy.UseCommon"/> or overrides a lower-priority layer.
        /// </summary>
        public StateActionMap<TState, TAction, TBinding> BlockStateAction(TState state, TAction action)
        {
            return SetStateOverrideInternal(state, action, enabled: false, default);
        }

        /// <summary>
        /// Removes any explicit per-state override or block for <paramref name="action"/> in <paramref name="state"/>.
        /// </summary>
        public StateActionMap<TState, TAction, TBinding> RemoveStateAction(TState state, TAction action)
        {
            if (IsNullKey(state) || IsNullKey(action))
            {
                return this;
            }

            StateActionGroup<TState, TAction, TBinding> group = FindGroup(state);
            if (group == null)
            {
                return this;
            }

            EqualityComparer<TAction> comparer = EqualityComparer<TAction>.Default;
            bool removed = false;
            for (int i = group.Overrides.Count - 1; i >= 0; i--)
            {
                StateActionOverride<TAction, TBinding> entry = group.Overrides[i];
                if (entry != null && comparer.Equals(entry.Action, action))
                {
                    group.Overrides.RemoveAt(i);
                    removed = true;
                }
            }

            if (removed)
            {
                InvalidateCache();
            }
            return this;
        }

        /// <summary>
        /// Pushes an overlay layer at highest evaluation priority (or promotes it to top if already present).
        /// </summary>
        public void PushOverlay(StateActionMap<TState, TAction, TBinding> overlay)
        {
            if (overlay == null || ReferenceEquals(overlay, this))
            {
                return;
            }

            _overlays.Remove(overlay);
            _overlays.Add(overlay);
            InvalidateCache();
        }

        /// <summary>
        /// Removes an active overlay layer, restoring lower-priority or base map resolution.
        /// </summary>
        public bool RemoveOverlay(StateActionMap<TState, TAction, TBinding> overlay)
        {
            if (overlay == null || !_overlays.Remove(overlay)) return false;
            InvalidateCache();
            return true;
        }

        /// <summary>
        /// Checks whether <paramref name="overlay"/> is currently active on this map.
        /// </summary>
        public bool ContainsOverlay(StateActionMap<TState, TAction, TBinding> overlay)
        {
            return overlay != null && _overlays.Contains(overlay);
        }

        /// <summary>
        /// Removes all active overlay layers without mutating base map entries.
        /// </summary>
        public void ClearOverlays()
        {
            _overlays.Clear();
            InvalidateCache();
        }

        /// <summary>
        /// Clears all common bindings, state groups, and active overlays.
        /// </summary>
        public void Clear()
        {
            _commonBindings.Clear();
            _states.Clear();
            _overlays.Clear();
            InvalidateCache();
        }

        /// <summary>
        /// Replaces this map's serialized common bindings and state groups with a structural copy from <paramref name="source"/>.
        /// </summary>
        public void CopyFrom(StateActionMap<TState, TAction, TBinding> source)
        {
            if (ReferenceEquals(source, this)) return;
            _commonBindings.Clear();
            _states.Clear();

            if (source != null)
            {
                for (int i = 0; i < source._commonBindings.Count; i++)
                {
                    CommonActionBindingEntry<TAction, TBinding> entry = source._commonBindings[i];
                    if (entry != null)
                    {
                        _commonBindings.Add(new CommonActionBindingEntry<TAction, TBinding>(entry.Action, entry.Binding));
                    }
                }

                for (int i = 0; i < source._states.Count; i++)
                {
                    StateActionGroup<TState, TAction, TBinding> group = source._states[i];
                    if (group == null)
                    {
                        continue;
                    }

                    var copyGroup = new StateActionGroup<TState, TAction, TBinding>(
                        group.State,
                        group.UnmappedPolicy,
                        group.OverrideUnmappedPolicy);

                    for (int j = 0; j < group.Overrides.Count; j++)
                    {
                        StateActionOverride<TAction, TBinding> ov = group.Overrides[j];
                        if (ov != null)
                        {
                            copyGroup.Overrides.Add(new StateActionOverride<TAction, TBinding>(ov.Action, ov.Enabled, ov.Binding));
                        }
                    }

                    _states.Add(copyGroup);
                }
            }

            InvalidateCache();
        }

        /// <summary>
        /// Resolves the active binding for (<paramref name="state"/>, <paramref name="action"/>) in O(1) time.
        /// </summary>
        public bool TryResolve(TState state, TAction action, out TBinding binding)
        {
            return TryResolve(state, action, out binding, out _);
        }

        /// <summary>
        /// Resolves the active binding and <see cref="StateActionResolutionSource"/> for (<paramref name="state"/>, <paramref name="action"/>).
        /// </summary>
        public bool TryResolve(
            TState state,
            TAction action,
            out TBinding binding,
            out StateActionResolutionSource source)
        {
            if (IsNullKey(state) || IsNullKey(action))
            {
                binding = default;
                source = StateActionResolutionSource.None;
                return false;
            }

            EnsureCache();
            if (_index.States.TryGetValue(state, out StateCache group))
            {
                if (group.Overrides.TryGetValue(action, out var match))
                {
                    if (!match.Entry.Enabled)
                    {
                        binding = default;
                        source = StateActionResolutionSource.ExplicitlyBlocked;
                        return false;
                    }
                    binding = match.Entry.Binding;
                    source = match.Layer ? StateActionResolutionSource.LayerOverride : StateActionResolutionSource.StateOverride;
                    return true;
                }

                if (group.UnmappedPolicy == UnmappedActionPolicy.Ignore)
                {
                    binding = default;
                    source = StateActionResolutionSource.IgnoredByStatePolicy;
                    return false;
                }
            }

            if (_index.Common.TryGetValue(action, out var common))
            {
                binding = common.Binding;
                source = common.Layer ? StateActionResolutionSource.LayerCommonFallback : StateActionResolutionSource.CommonFallback;
                return true;
            }

            binding = default;
            source = StateActionResolutionSource.None;
            return false;
        }

        private StateActionMap<TState, TAction, TBinding> SetStateOverrideInternal(
            TState state,
            TAction action,
            bool enabled,
            TBinding binding)
        {
            if (IsNullKey(state))
            {
                throw new ArgumentNullException(nameof(state));
            }
            if (IsNullKey(action))
            {
                throw new ArgumentNullException(nameof(action));
            }

            StateActionGroup<TState, TAction, TBinding> group = GetOrCreateGroup(
                state,
                UnmappedActionPolicy.UseCommon,
                overridePolicy: false);

            EqualityComparer<TAction> comparer = EqualityComparer<TAction>.Default;
            for (int i = 0; i < group.Overrides.Count; i++)
            {
                StateActionOverride<TAction, TBinding> entry = group.Overrides[i];
                if (entry != null && comparer.Equals(entry.Action, action))
                {
                    entry.Enabled = enabled;
                    entry.Binding = binding;
                    InvalidateCache();
                    return this;
                }
            }

            group.Overrides.Add(new StateActionOverride<TAction, TBinding>(action, enabled, binding));
            InvalidateCache();
            return this;
        }

        private StateActionGroup<TState, TAction, TBinding> FindGroup(TState state)
        {
            EqualityComparer<TState> comparer = EqualityComparer<TState>.Default;
            for (int i = 0; i < _states.Count; i++)
            {
                StateActionGroup<TState, TAction, TBinding> group = _states[i];
                if (group != null && comparer.Equals(group.State, state))
                {
                    return group;
                }
            }
            return null;
        }

        private StateActionGroup<TState, TAction, TBinding> GetOrCreateGroup(
            TState state,
            UnmappedActionPolicy defaultPolicy,
            bool overridePolicy)
        {
            StateActionGroup<TState, TAction, TBinding> existing = FindGroup(state);
            if (existing != null)
            {
                return existing;
            }

            var created = new StateActionGroup<TState, TAction, TBinding>(state, defaultPolicy, overridePolicy);
            _states.Add(created);
            return created;
        }

        private void EnsureCache()
        {
            if (!_index.Dirty) return;

            _index.Common.Clear();
            _index.States.Clear();
            AppendTo(_index);
            _index.Dirty = false;
        }

        /// <summary>
        /// Flattens explicit entries and common fallbacks separately, from lowest to highest
        /// priority. A state override always wins over a common binding, even in a higher layer.
        /// </summary>
        private void AppendTo(Index target)
        {
            _template?.AppendTo(target);
            AddEntries(target, _template != null);
            foreach (var layer in _overlays)
            {
                layer.AddEntries(target, true);
            }
        }

        private void AddEntries(Index target, bool layer)
        {
            if (!ReferenceEquals(target, _index)) TrackReader(target);

            foreach (var entry in _commonBindings)
            {
                if (entry != null && !IsNullKey(entry.Action))
                    target.Common[entry.Action] = (entry.Binding, layer);
            }

            foreach (var group in _states)
            {
                if (group == null || IsNullKey(group.State)) continue;
                if (!target.States.TryGetValue(group.State, out StateCache cache))
                {
                    cache = new StateCache();
                    target.States.Add(group.State, cache);
                }

                if (!layer || group.OverrideUnmappedPolicy)
                    cache.UnmappedPolicy = group.UnmappedPolicy;

                foreach (var entry in group.Overrides)
                {
                    if (entry != null && !IsNullKey(entry.Action))
                        cache.Overrides[entry.Action] = (entry, layer);
                }
            }
        }

        /// <summary>
        /// A shared asset can outlive its consumers. Only retain weak references to indexes
        /// that need invalidation when the asset or a mounted layer changes.
        /// </summary>
        private void TrackReader(Index target)
        {
            _readers ??= new List<WeakReference<Index>>();
            for (int i = _readers.Count - 1; i >= 0; i--)
            {
                if (!_readers[i].TryGetTarget(out Index reader))
                    _readers.RemoveAt(i);
                else if (ReferenceEquals(target, reader))
                    return;
            }
            _readers.Add(new WeakReference<Index>(target));
        }

        private static bool IsNullKey<T>(T key)
        {
            return !typeof(T).IsValueType && ReferenceEquals(key, null);
        }
    }
}
