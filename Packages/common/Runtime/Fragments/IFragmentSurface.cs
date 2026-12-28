// UI packages own their native drawing layers. The effect only supplies the current motion and a normalized grid.
using System;
using UnityEngine;

namespace Yu5h1Lib
{
    /// <summary>Resolves live layout for a single image. The layer factory must not capture this source.</summary>
    public interface IFragmentSurface : IFragmentOps
    {
        bool NeedsElementName { get; }
        bool Resolve(string elementName, out string error);
        Func<int, IFragmentLayer> CreateLayer { get; }
    }

    /// <summary>A reusable overlay, staged before commit. Offsets are in local units, positive Y up.</summary>
    public interface IFragmentLayer : IDisposable
    {
        bool Alive { get; }
        bool Stage(IFragmentSurface source, Rect[] cells, out string error);
        void Begin();
        void SetPiece(int index, Vector2 offset, float angle, float opacity);
        void Stop();
    }
}
