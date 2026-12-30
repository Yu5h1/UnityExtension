using System.Collections.Generic;
using UnityEngine;

namespace Yu5h1Lib
{
    /// <summary>
    /// Animates a sprite sheet by writing UV scale and offset. One texture is treated as a
    /// <c>columns × rows</c> grid and each frame selects one cell; every material receives the same cell.
    /// <para>The offset counts rows from the bottom so that frame 0 is the top-left cell, which is how
    /// sheets are read.</para>
    /// <para>Use <see cref="TextureSequenceDriver"/> when the frames are separate textures rather than
    /// cells of one, and <see cref="TextureScrollDriver"/> when the motion should be continuous.</para>
    /// </summary>
    public class TextureSheetDriver : MaterialDriver, IMaterialFrameDriver
    {
        [Tooltip("Number of columns in the sprite sheet grid.")]
        [SerializeField, Min(1)] private int columns = 5;

        [Tooltip("Number of rows in the sprite sheet grid.")]
        [SerializeField, Min(1)] private int rows = 5;

        [SerializeField] private FrameStepResolver frameStep = new FrameStepResolver();

        public override void Drive(IReadOnlyList<Material> materials, float time)
            => SetFrame(frameStep.Resolve(columns * rows, time), materials);

        /// <summary>Selects the UV cell for progress from 0 to 1.</summary>
        public void SetProgress(float progress, IReadOnlyList<Material> materials)
            => SetFrame(FrameStepResolver.ResolveProgress(columns * rows, progress), materials);

        /// <summary>Selects the UV cell for the supplied frame, counting from the top left.</summary>
        public void SetFrame(int index, IReadOnlyList<Material> materials)
        {
            if (materials == null || columns <= 0 || rows <= 0 || index < 0 || index >= columns * rows)
                return;

            var scale = new Vector2(1f / columns, 1f / rows);
            var offset = new Vector2(index % columns * scale.x, 1f - (index / columns + 1) * scale.y);

            for (int i = 0; i < materials.Count; i++)
            {
                var material = materials[i];
                if (material == null)
                    continue;
                material.SetTextureScale(propertyId, scale);
                material.SetTextureOffset(propertyId, offset);
            }
        }
    }
}
