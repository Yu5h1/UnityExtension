// Plays a list of sprite frames and supports direct frame selection through UnityEvents.
using UnityEngine;
using UnityEngine.UI;

namespace Yu5h1Lib
{
    /// <summary>Plays a sprite sequence on the Image or SpriteRenderer on this object.</summary>
    [DisallowMultipleComponent]
    [AddComponentMenu("Yu5h1Lib/Animation/Sprite Frame Player")]
    public sealed class SpriteFramePlayer : MonoBehaviour
    {
        [SerializeField] private Sprite[] sprites;
        [SerializeField] private FrameStepResolver frameStep = new FrameStepResolver();
        [SerializeField] private bool playOnEnable = true;
        [SerializeField] private bool useUnscaledTime;
        [Tooltip("Remaps the received progress before it picks a frame. The straight line gives every frame the same share of a round.")]
        [SerializeField] private AnimationCurve progressCurve = AnimationCurve.Linear(0f, 0f, 1f, 1f);

        private Image image;
        private SpriteRenderer spriteRenderer;
        private double elapsedSeconds;

        public bool IsPlaying { get; private set; }

        private void OnEnable()
        {
            if (playOnEnable)
                Play();
        }

        private void OnDisable() => Stop();

        private void Update()
        {
            if (!IsPlaying)
                return;

            var clock = useUnscaledTime ? Timer.Unscaled : Timer.Scaled;
            var deltaTime = clock.deltaTime;
            if (deltaTime <= 0f)
                return;

            elapsedSeconds += deltaTime;
            DisplayCurrentFrame();
        }

        /// <summary>Starts playback from the first frame or resumes a paused timeline.</summary>
        public void Play()
        {
            if (!isActiveAndEnabled || IsPlaying || sprites == null || sprites.Length == 0)
                return;

            IsPlaying = true;
            DisplayCurrentFrame();
        }

        /// <summary>Suspends playback at the current timeline position.</summary>
        public void Pause() => IsPlaying = false;

        /// <summary>Stops playback and resets the timeline so the next play starts at frame zero.</summary>
        public void Stop()
        {
            IsPlaying = false;
            elapsedSeconds = 0d;
        }

        /// <summary>Displays a frame without changing playback state or timeline position.</summary>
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

        /// <summary>Displays the frame for progress from 0 to 1, remapped by the progress curve, and leaves timing to the caller.</summary>
        public void SetProgress(float progress)
        {
            IsPlaying = false;
            SetFrame(FrameStepResolver.ResolveProgress(sprites?.Length ?? 0, progressCurve.Evaluate(Mathf.Clamp01(progress))));
        }

        /// <summary>Preserves the Sprite selection entry point used by scene events.</summary>
        public void SetSprite(int index) => SetFrame(index);

        private void DisplayCurrentFrame() => SetFrame(frameStep.Resolve(sprites?.Length ?? 0, elapsedSeconds));
    }
}
