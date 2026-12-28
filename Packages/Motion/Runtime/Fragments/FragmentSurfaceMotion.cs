// One grid follows one borrowed overlay. Rendering and layout stay inside the source package.
using System;
using UnityEngine;

namespace Yu5h1Lib
{
    /// <summary>Advances each UI piece in local units, with normalized hit coordinates and unscaled or game time.</summary>
    internal sealed class FragmentSurfaceMotion : IDisposable
    {
        private readonly IFragmentLayer layer;
        private readonly Rect[] cells;
        private readonly Vector3[] velocities;
        private readonly float[] spins;
        private bool staged;

        internal bool Intact => !staged || layer.Alive;
        internal int Count => cells.Length;

        internal FragmentSurfaceMotion(FragmentData data, Func<int, IFragmentLayer> create)
        {
            cells = new Rect[data.PieceCount];
            velocities = new Vector3[cells.Length];
            spins = new float[cells.Length];
            for (int i = 0; i < Count; ++i) cells[i] = data.GetCell(i);
            layer = create(Count);
        }

        internal bool Stage(IFragmentSurface source, in FragmentPlaybackSettings settings, FragmentHit hit,
            out string error)
        {
            if (!layer.Stage(source, cells, out error)) return false;
            staged = true;
            for (int i = 0; i < Count; ++i)
            {
                FragmentLaunch.Calculate(hit, cells[i].center, settings.Seed, i, settings.Speed, settings.Spin,
                    settings.Direction, out velocities[i], out var angular);
                spins[i] = angular.z * Mathf.Rad2Deg;
                if (!float.IsFinite(velocities[i].sqrMagnitude + spins[i] * spins[i]))
                {
                    error = "Invalid UI fragment velocity.";
                    return false;
                }
                layer.SetPiece(i, Vector2.zero, 0f, 1f);
            }
            return true;
        }

        internal void Begin() => layer.Begin();

        internal void Tick(float elapsed, float opacity)
        {
            for (int i = 0; i < Count; ++i)
                layer.SetPiece(i, (Vector2)velocities[i] * elapsed, spins[i] * elapsed, opacity);
        }

        internal void Stop()
        {
            staged = false;
            layer.Stop();
        }

        public void Dispose() => layer.Dispose();
    }
}
