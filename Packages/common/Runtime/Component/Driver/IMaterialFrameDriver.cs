// Applies an explicit frame or progress to the materials supplied by the caller.
using System.Collections.Generic;
using UnityEngine;

namespace Yu5h1Lib
{
    /// <summary>Allows a material driver to display a frame without changing its time source.</summary>
    public interface IMaterialFrameDriver
    {
        void SetFrame(int index, IReadOnlyList<Material> materials);

        /// <summary>Displays the frame for progress from 0 to 1.</summary>
        void SetProgress(float progress, IReadOnlyList<Material> materials);
    }
}
