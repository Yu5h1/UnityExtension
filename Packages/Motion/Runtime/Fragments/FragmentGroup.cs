// A single generation owns the whole group, including its clock and completion events.
using System;
using UnityEngine;
using UnityEngine.Events;

namespace Yu5h1Lib
{
    /// <summary>Retains the baked pieces across borrows. Never reads the source after staging.</summary>
    internal sealed class FragmentGroup
    {
        private static int generation;
        private readonly FragmentPool pool;
        private readonly FragmentPiece[] pieces;
        private UnityEvent<int> completed;
        private UnityEvent<int, FragmentEnd> recycled;
        private AnimationCurve curve;
        private float elapsed, duration, fade;
        private bool hold;

        internal int Id { get; private set; }
        internal GameObject Root { get; }
        internal int Count => pieces.Length;
        internal bool Intact
        {
            get
            {
                if (!Root || Root.transform.childCount != Count ||
                    (pool.Motion == FragmentMotion.PhysicsParticles && (!pool.World || !pool.World.Ready))) return false;
                foreach (var piece in pieces)
                    if (!piece.Intact) return false;
                return true;
            }
        }

        internal FragmentGroup(FragmentPool pool, GameObject template)
        {
            this.pool = pool;
            Root = UnityEngine.Object.Instantiate(template, pool.Stage.Parking, false);
            Root.SetActive(false);
            try
            {
                pieces = new FragmentPiece[Root.transform.childCount];
                for (int i = 0; i < Count; i++)
                    pieces[i] = new FragmentPiece(Root.transform.GetChild(i), pool.Motion, pool.World);
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        internal bool Matches(int id) => id != 0 && id == Id;

        internal int Push(Vector3 change)
        {
            if (!Intact || !float.IsFinite(change.sqrMagnitude)) return 0;
            int count = 0;
            foreach (var piece in pieces)
                if (piece.Push(change)) ++count;
            return count;
        }

        internal void Stage(FragmentEffect effect, FragmentHit hit, FragmentSourceSnapshot snapshot)
        {
            elapsed = 0f;
            duration = effect.Duration;
            fade = Mathf.Min(duration, effect.Fade);
            curve = effect.FadeCurve;
            hold = effect.Hold;
            completed = effect.OnComplete;
            recycled = effect.OnRecycled;
            var root = Root.transform;
            root.SetParent(pool.Stage.transform, false);
            root.SetPositionAndRotation(snapshot.Position, snapshot.Rotation);
            root.localScale = snapshot.Scale;
            for (int i = 0; i < Count; i++)
                pieces[i].Stage(snapshot, effect, hit, i);
        }

        internal FragmentPlayback Begin()
        {
            Root.SetActive(true);
            foreach (var piece in pieces) piece.Begin();
            if (++generation == 0) ++generation;
            Id = generation;
            pool.Stage.Add(this);
            return new FragmentPlayback(this, Id);
        }

        internal void Tick(float delta)
        {
            if (!Intact || !Root.activeInHierarchy)
            {
                Finish(FragmentEnd.Cancelled);
                return;
            }
            if (delta <= 0f) return;
            elapsed += delta;
            float opacity = 1f;
            if (!hold && fade > 0f && elapsed > duration - fade)
            {
                float t = Mathf.Clamp01((elapsed - duration + fade) / fade);
                opacity = 1f - Mathf.Clamp01(curve == null || curve.length == 0 ? t : curve.Evaluate(t));
            }
            foreach (var piece in pieces) piece.Tick(elapsed, opacity);
            if (!hold && elapsed >= duration) Finish(FragmentEnd.Completed);
        }

        internal void Abort()
        {
            completed = null;
            recycled = null;
            curve = null;
            pool.Return(this, true);
        }

        internal bool Finish(FragmentEnd reason)
        {
            if (Id == 0) return false;
            int id = Id;
            Id = 0;
            pool.Stage.Remove(this);
            var notification = recycled;
            try
            {
                if (reason == FragmentEnd.Completed) completed.Invoke(id);
            }
            catch (Exception error) { Debug.LogException(error); }
            finally
            {
                completed = null;
                recycled = null;
                curve = null;
                bool reset = false;
                try
                {
                    if (reason != FragmentEnd.SceneUnloaded && Intact && pool.Stage.Parking)
                    {
                        foreach (var piece in pieces) piece.Stop();
                        Root.SetActive(false);
                        Root.transform.SetParent(pool.Stage.Parking, false);
                        reset = true;
                    }
                }
                finally { pool.Return(this, !reset); }
            }
            try { notification.Invoke(id, reason); }
            catch (Exception error) { Debug.LogException(error); }
            return true;
        }

        internal void Dispose()
        {
            if (pieces != null)
                foreach (var piece in pieces) piece?.Dispose();
            if (!Root) return;
            Root.SetActive(false);
            UnityEngine.Object.Destroy(Root);
        }
    }
}
