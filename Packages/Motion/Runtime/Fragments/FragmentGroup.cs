// Each leased group advances its own clock. Its performance owns the public events.
using UnityEngine;

namespace Yu5h1Lib
{
    /// <summary>Retains the baked pieces across borrows. Never reads the source after staging.</summary>
    internal sealed class FragmentGroup
    {
        private readonly FragmentPool pool;
        private readonly FragmentPiece[] pieces;
        private readonly FragmentSurfaceMotion surface;
        private AnimationCurve curve;
        private float elapsed, duration, fade;
        private bool hold;

        internal GameObject Root { get; }
        internal FragmentData Data => pool.Data;
        internal bool Cold { get; set; }
        internal int Count => surface?.Count ?? pieces.Length;
        internal bool Intact
        {
            get
            {
                if (surface != null) return Root && surface.Intact;
                if (!Root || Root.transform.childCount != Count ||
                    (pool.Motion == FragmentMotion.PhysicsParticles && (!pool.World || !pool.World.Ready))) return false;
                foreach (var piece in pieces)
                    if (!piece.Intact) return false;
                return true;
            }
        }

        internal FragmentGroup(FragmentPool pool, FragmentData data, System.Func<int, IFragmentLayer> createLayer)
        {
            this.pool = pool;
            if (data.IsSurface)
            {
                Root = new GameObject("UI fragment group");
                Root.transform.SetParent(pool.Stage.Parking, false);
            }
            else Root = UnityEngine.Object.Instantiate(data.Template, pool.Stage.Parking, false);
            Root.SetActive(false);
            try
            {
                if (data.IsSurface)
                {
                    pieces = System.Array.Empty<FragmentPiece>();
                    surface = new FragmentSurfaceMotion(data, createLayer);
                    return;
                }
                pieces = new FragmentPiece[Root.transform.childCount];
                for (int i = 0; i < Count; i++)
                    pieces[i] = new FragmentPiece(Root.transform.GetChild(i), pool.Motion, pool.World, data.SkinMap, i);
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        internal int Push(Vector3 change)
        {
            if (!Intact || !float.IsFinite(change.sqrMagnitude)) return 0;
            int count = 0;
            foreach (var piece in pieces)
                if (piece.Push(change)) ++count;
            return count;
        }

        internal bool Stage(in FragmentPlaybackSettings settings, FragmentHit hit, FragmentSourceSnapshot snapshot,
            IFragmentSurface source, FragmentSkinPose pose, out string error)
        {
            error = null;
            elapsed = 0f;
            duration = settings.Duration;
            fade = Mathf.Min(duration, settings.Fade);
            curve = settings.FadeCurve;
            hold = settings.Hold;
            var root = Root.transform;
            root.SetParent(pool.Stage.transform, false);
            if (surface != null) return surface.Stage(source, settings, hit, out error);
            root.SetPositionAndRotation(snapshot.Position, snapshot.Rotation);
            root.localScale = snapshot.Scale;
            for (int i = 0; i < Count; i++)
                if (!pieces[i].Stage(snapshot, settings, hit, i, pose, out error)) return false;
            return true;
        }

        internal void Begin()
        {
            Root.SetActive(true);
            surface?.Begin();
            foreach (var piece in pieces) piece.Begin();
        }

        internal bool Tick(float delta)
        {
            if (delta <= 0f) return false;
            elapsed += delta;
            float opacity = 1f;
            if (!hold && fade > 0f && elapsed > duration - fade)
            {
                float t = Mathf.Clamp01((elapsed - duration + fade) / fade);
                opacity = 1f - Mathf.Clamp01(curve == null || curve.length == 0 ? t : curve.Evaluate(t));
            }
            surface?.Tick(elapsed, opacity);
            foreach (var piece in pieces) piece.Tick(elapsed, opacity);
            return !hold && elapsed >= duration;
        }

        internal void Return(bool discard = false)
        {
            curve = null;
            bool reset = false;
            try
            {
                if (discard || !Intact || !pool.Stage.Parking) return;
                surface?.Stop();
                foreach (var piece in pieces) piece.Stop();
                Root.SetActive(false);
                Root.transform.SetParent(pool.Stage.Parking, false);
                reset = true;
            }
            finally { pool.Return(this, !reset); }
        }

        internal void Dispose()
        {
            surface?.Dispose();
            if (pieces != null)
                foreach (var piece in pieces) piece?.Dispose();
            if (!Root) return;
            Root.SetActive(false);
            UnityEngine.Object.Destroy(Root);
        }
    }
}
