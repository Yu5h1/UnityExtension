// Applies an explicit frame to the materials supplied by the caller.
using System.Collections.Generic;
using UnityEngine;

namespace Yu5h1Lib
{
    /// <summary>Allows a material driver to display a frame without changing its time source.</summary>
    public interface IMaterialFrameDriver
    {
        void SetFrame(int index, IReadOnlyList<Material> materials);
    }
}
