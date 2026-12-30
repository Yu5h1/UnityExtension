// Shows a frame of a sprite list from a progress value or a direct frame selection.
using UnityEngine;
using UnityEngine.UI;

namespace Yu5h1Lib
{
    /// <summary>Shows one frame of a sprite list on the Image or SpriteRenderer on this object. Timing belongs to the caller.</summary>
    [DisallowMultipleComponent]
    [AddComponentMenu("Yu5h1Lib/Animation/Sprite Frame Player")]
    public sealed class SpriteFramePlayer : MonoBehaviour
    {
        [SerializeField] private Sprite[] sprites;
        [Tooltip("Remaps the received progress before it picks a frame. The straight line gives every frame the same share of a round.")]
        [SerializeField] private AnimationCurve progressCurve = AnimationCurve.Linear(0f, 0f, 1f, 1f);

        private Image image;
        private SpriteRenderer spriteRenderer;

        /// <summary>Displays a frame. An index outside the list changes nothing.</summary>
        public void SetFrame(int index)
        {
            if (sprites == null || index < 0 || index >= sprites.Length)
                return;

            if (!image && !spriteRenderer && !TryGetComponent(out image))
                TryGetComponent(out spriteRenderer);

            if (image)
                image.sprite = sprites[index];
            else if (spriteRenderer)
                spriteRenderer.sprite = sprites[index];
        }

        /// <summary>Displays the frame for progress from 0 to 1, remapped by the progress curve.</summary>
        public void SetProgress(float progress)
            => SetFrame(FrameStepResolver.ResolveProgress(sprites?.Length ?? 0, progressCurve.Evaluate(Mathf.Clamp01(progress))));

        /// <summary>Preserves the Sprite selection entry point used by scene events.</summary>
        public void SetSprite(int index) => SetFrame(index);
    }
}
