using System.Collections;
using UnityEngine;

namespace Yu5h1Lib
{
    /// <summary>Shows a sprite beside this object for a while, blinking as it appears.</summary>
    [DisallowMultipleComponent]
    public class EmojiController : MonoBehaviour
    {
        private SpriteRenderer _spriteRenderer;
        public SpriteRenderer spriteRenderer => _spriteRenderer;

        /// <summary>
        /// from center
        /// </summary>
        [SerializeField]
        private Vector2 offset = new Vector3(0.5f,0.5f);

        Coroutine showEmojiProcCoroutine;

        void Start()
        {
            if (_spriteRenderer == null)
            {
                _spriteRenderer = new GameObject("emoji").AddComponent<SpriteRenderer>();
                spriteRenderer.sortingOrder = 2;
                spriteRenderer.transform.SetParent(transform);
                spriteRenderer.transform.localRotation = Quaternion.identity;
                spriteRenderer.transform.localPosition = offset;
                spriteRenderer.transform.localScale = Vector3.one;
            }
            spriteRenderer.enabled = false;
        }
        public void ShowEmoji(Sprite sprite, float lifeTime)
        {
            this.StartCoroutine(ref showEmojiProcCoroutine, ShowEmojiProc(sprite, lifeTime));
        }
        public void HideEmoji()
        {
            if (showEmojiProcCoroutine != null)
                StopCoroutine(showEmojiProcCoroutine);
            spriteRenderer.enabled = false;
        }
        private IEnumerator ShowEmojiProc(Sprite sprite ,float lifeTime)
        {
            spriteRenderer.sprite = sprite;
            spriteRenderer.enabled = true;
            yield return new WaitForSeconds(0.05f);
            spriteRenderer.enabled = false;
            yield return new WaitForSeconds(0.06f);
            spriteRenderer.enabled = true;
            yield return new WaitForSeconds(0.07f);
            spriteRenderer.enabled = false;
            yield return new WaitForSeconds(0.08f);
            spriteRenderer.enabled = true;
            yield return new WaitForSeconds(0.09f);
            spriteRenderer.enabled = false;
            yield return new WaitForSeconds(0.1f);
            spriteRenderer.enabled = true;
            yield return new WaitForSeconds(lifeTime > 0.45f ? lifeTime - 0.45f : lifeTime);
            spriteRenderer.enabled = false;
        }
    }
}
