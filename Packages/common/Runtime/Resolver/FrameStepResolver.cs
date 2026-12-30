// Selects a frame from a frame count and either elapsed seconds at a frame rate or progress from 0 to 1.
using System;
using UnityEngine;

namespace Yu5h1Lib
{
    /// <summary>
    /// Turns elapsed time into a looping frame index at a fixed rate.
    /// <para>Composed in as a serialized field rather than inherited from, so an owner that needs frame
    /// stepping keeps its single base class free, and frame stepping stays usable outside the material
    /// drivers that first needed it.</para>
    /// <para>Knows only its rate and the frame count it is handed. Anything about what a frame means —
    /// a sheet cell, a texture in a list — belongs to the caller that owns that concept.</para>
    /// <para>Holds no playback position. Callers supply elapsed time to share or separate their timelines.</para>
    /// </summary>
    [System.Serializable]
    public class FrameStepResolver
    {
        [Tooltip("Frames per second for the time-driven frame index.")]
        [SerializeField, Min(0f)] private float fps = 12f;

        /// <summary>Returns the frame for progress from 0 to 1, holding the last frame at 1.</summary>
        public static int ResolveProgress(int frameCount, float progress)
        {
            if (frameCount <= 0 || !(progress > 0f))
                return 0;

            return progress >= 1f ? frameCount - 1 : Mathf.Min((int)(progress * frameCount), frameCount - 1);
        }

        /// <summary>Resolves a frame on Unity's shared scaled clock.</summary>
        public int Resolve(int frameCount)
            => Resolve(frameCount, Timer.Scaled.time);

        /// <summary>Returns the looping index for elapsed seconds, or zero for unusable timing or frame count.</summary>
        public int Resolve(int frameCount, double elapsedSeconds)
        {
            if (frameCount <= 0 || !(elapsedSeconds > 0d) || !(fps > 0f))
                return 0;

            var frame = Math.Floor(elapsedSeconds * fps);
            return double.IsInfinity(frame) ? 0 : (int)(frame % frameCount);
        }
    }
}
