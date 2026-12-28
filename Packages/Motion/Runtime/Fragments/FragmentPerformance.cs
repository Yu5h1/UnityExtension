// One reusable scene-owned performance reserves, advances and returns a set of pooled groups.
using System;
using UnityEngine;
using UnityEngine.Events;

namespace Yu5h1Lib
{
    /// <summary>Preserves slot indices throughout a play, including after early returns and optional skips.</summary>
    internal sealed class FragmentPerformance
    {
        private static int generation;
        private FragmentStage stage;
        private FragmentGroup[] groups = Array.Empty<FragmentGroup>();
        private UnityEvent<int> completed;
        private UnityEvent<int, FragmentEnd> recycled;
        private bool finishing;

        internal int Id { get; private set; }
        internal int ActiveCount { get; private set; }
        internal int PieceCount { get; private set; }
        internal bool Busy => Id != 0 || finishing;
        internal bool Unscaled { get; private set; }
        internal bool Matches(int id) => id != 0 && Id == id;

        internal FragmentGroup GroupAt(int index) => (uint)index < (uint)groups.Length ? groups[index] : null;

        internal bool Reserve(FragmentSlot[] slots, int budget, out int skipped, out int failed)
        {
            if (groups.Length != slots.Length) groups = new FragmentGroup[slots.Length];
            skipped = 0;
            failed = -1;
            for (int pass = 0; pass < 2; ++pass)
            for (int i = 0; i < slots.Length; ++i)
            {
                ref readonly var slot = ref slots[i];
                if (slot.Pool == null || slot.Optional != (pass == 1)) continue;
                var group = slot.Pool.Reserve(slot.Capacity, budget, slot.Optional);
                if (group == null)
                {
                    if (slot.Optional)
                    {
                        ++skipped;
                        continue;
                    }
                    failed = i;
                    return false;
                }
                groups[i] = group;
                ++ActiveCount;
                PieceCount += group.Count;
            }
            return true;
        }

        internal bool Stage(FragmentSlot[] slots, FragmentHit hit, FragmentSourceSnapshot snapshot,
            IFragmentSurface source, FragmentSkinPose pose, out string error)
        {
            error = null;
            stage = slots[0].Pool.Stage;
            for (int i = 0; i < groups.Length; ++i)
                if (groups[i] != null && !groups[i].Stage(slots[i].Settings, hit, snapshot, source, pose, out error))
                    return false;
            return true;
        }

        internal bool LayersAlive
        {
            get
            {
                foreach (var group in groups)
                    if (group != null && !group.Intact) return false;
                return true;
            }
        }

        internal FragmentPlayback Begin(FragmentEffect effect, bool unscaled)
        {
            Unscaled = unscaled;
            completed = effect.OnComplete;
            recycled = effect.OnRecycled;
            foreach (var group in groups) group?.Begin();
            if (++generation == 0) ++generation;
            Id = generation;
            stage.Add(this);
            return new FragmentPlayback(this, Id);
        }

        internal int Push(Vector3 change)
        {
            int count = 0;
            foreach (var group in groups)
                if (group != null) count += group.Push(change);
            return count;
        }

        internal void Tick(float delta)
        {
            int id = Id;
            for (int i = 0; i < groups.Length && Matches(id); ++i)
            {
                var group = groups[i];
                if (group == null) continue;
                if (!group.Intact || !group.Root.activeInHierarchy)
                {
                    Finish(FragmentEnd.Cancelled);
                    return;
                }
                if (!group.Tick(delta)) continue;
                if (ActiveCount == 1)
                {
                    Finish(FragmentEnd.Completed);
                    return;
                }
                Return(i, false);
            }
        }

        internal bool Finish(FragmentEnd reason)
        {
            if (Id == 0) return false;
            int id = Id;
            finishing = true;
            Id = 0;
            stage.Remove(this);
            var notification = recycled;
            try
            {
                if (reason == FragmentEnd.Completed) completed.Invoke(id);
            }
            catch (Exception error) { Debug.LogException(error); }
            finally
            {
                ReturnAll(reason == FragmentEnd.SceneUnloaded);
                finishing = false;
            }
            try { notification.Invoke(id, reason); }
            catch (Exception error) { Debug.LogException(error); }
            return true;
        }

        internal void Abort() => ReturnAll(false, true);

        private void ReturnAll(bool unloading, bool aborted = false)
        {
            completed = null;
            recycled = null;
            stage = null;
            for (int i = 0; i < groups.Length; ++i)
                if (groups[i] != null) Return(i, unloading || (aborted && groups[i].Cold));
        }

        private void Return(int index, bool discard)
        {
            var group = groups[index];
            groups[index] = null;
            --ActiveCount;
            PieceCount -= group.Count;
            try { group.Return(discard); }
            catch (Exception error) { Debug.LogException(error); }
        }
    }
}
