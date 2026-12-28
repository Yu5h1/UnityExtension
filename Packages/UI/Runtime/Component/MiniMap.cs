using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Serialization;
using UnityEngine.UI;
using Yu5h1Lib.Recycling;

namespace Yu5h1Lib.UI
{
    /// <summary>
    /// Draws tagged world objects as icons on this panel, as <see cref="worldCamera"/> sees them.
    /// </summary>
    /// <remarks>
    /// <see cref="Rescan"/> collects the objects carrying the tag of any entry of <see cref="Tags"/>; objects created
    /// later are not shown until the next rescan. On each fixed update an object in front of the camera and inside its
    /// view gets an icon at the matching place of this rect, drawn above the icons shown before it, and an object
    /// outside gives its icon back. The component scans by itself on start when a camera is assigned; a host that finds
    /// its camera at run time assigns it and calls <see cref="Rescan"/>.
    /// </remarks>
    [RequireComponent(typeof(RectTransform))]
    public class MiniMap : MonoBehaviour
    {
        /// <summary>How the objects of one tag are drawn.</summary>
        [Serializable]
        public class TagInfo
        {
            [DropDownTag]
            public string tag;
            [NoAlpha]
            public Color color;
            public Sprite sprite;
            /// <summary>Width and height of the icon, before the size multiplier.</summary>
            public float size = 20;
        }

        /// <summary>
        /// How many icons are created in advance and how many idle ones are kept for reuse. The number of icons on
        /// screen is not limited.
        /// </summary>
        [Serializable]
        public struct PoolConfig
        {
            public int PrepareCount;
            public int Capacity;
        }

        private class Tracked
        {
            public Transform target;
            public Image icon;
        }

        [SerializeField] private Camera _camera;

        public TagInfo[] Tags;

        [FormerlySerializedAs("polConfig")]
        public PoolConfig poolConfig = new PoolConfig { PrepareCount = 1, Capacity = 3 };

        [SerializeField] private float _SizeMultiplier = 1;

        /// <summary>When assigned, the camera follows its x and y while there are collected objects.</summary>
        public Transform target;

        private readonly List<Tracked> tracked = new List<Tracked>();
        private Recycler<Image> icons;
        private bool scanned;

        /// <summary>The camera whose view this panel maps.</summary>
        public Camera worldCamera { get => _camera; set => _camera = value; }

        /// <summary>Applied to the size of a tag entry when an icon appears.</summary>
        public float SizeMultiplier => _SizeMultiplier;

        private RectTransform view => (RectTransform)transform;

        private void Start()
        {
            if (!scanned && _camera)
                Rescan();
        }

        /// <summary>Releases every icon and collects the tagged objects again.</summary>
        public void Rescan()
        {
            Clear();
            scanned = true;
            if (icons == null)
            {
                icons = new Recycler<Image>(this, CreateIcon, DestroyIcon) { MaxAvailable = Mathf.Max(0, poolConfig.Capacity) };
                icons.Prewarm(poolConfig.PrepareCount);
            }
            if (Tags == null)
                return;
            var found = new HashSet<GameObject>();
            foreach (var info in Tags)
                foreach (var each in this.FindGameObjectsWithTag(info.tag))
                    if (found.Add(each))
                        tracked.Add(new Tracked { target = each.transform });
        }

        /// <summary>Releases every icon and forgets the collected objects.</summary>
        public void Clear()
        {
            foreach (var item in tracked)
                Release(item);
            tracked.Clear();
        }

        private void FixedUpdate()
        {
            if (!isActiveAndEnabled || !_camera || tracked.Count == 0)
                return;

            if (target)
            {
                var pos = _camera.transform.position;
                pos.x = target.position.x;
                pos.y = target.position.y;
                _camera.transform.position = pos;
            }

            for (var i = tracked.Count - 1; i >= 0; i--)
            {
                var item = tracked[i];
                if (!item.target)
                {
                    Release(item);
                    tracked.RemoveAt(i);
                    continue;
                }

                var screenPoint = _camera.WorldToScreenPoint(item.target.position);
                var position = ScreenToViewLocalPosition(screenPoint);

                if (screenPoint.z < 0 || !view.rect.Contains(position))
                {
                    Release(item);
                    continue;
                }
                if (!item.icon)
                    Show(item);
                item.icon.rectTransform.localPosition = position;
            }
        }

        private void Show(Tracked item)
        {
            Release(item);
            var icon = icons.Get();
            while (!icon)
            {
                icons.Discard(icon);
                icon = icons.Get();
            }
            icon.transform.SetAsLastSibling();

            var color = Color.white;
            var size = 20.0f;
            if (Tags.TryGet(d => d.tag == item.target.tag, out TagInfo info))
            {
                color = info.color;
                size = info.size * SizeMultiplier;
                icon.sprite = info.sprite;
            }
            icon.color = color;
            icon.rectTransform.sizeDelta = new Vector2(size, size);
            icon.gameObject.SetActive(true);
            item.icon = icon;
        }

        private void Release(Tracked item)
        {
            if (item.icon is null)
                return;
            if (item.icon)
            {
                item.icon.sprite = null;
                item.icon.gameObject.SetActive(false);
                icons.Return(item.icon);
            }
            else
                icons.Discard(item.icon);
            item.icon = null;
        }

        private Image CreateIcon()
        {
            var icon = GameObjectUtility.Create<Image>(transform);
            icon.gameObject.SetActive(false);
            return icon;
        }

        private static void DestroyIcon(Image icon)
        {
            if (!icon)
                return;
            if (Application.isPlaying)
                Destroy(icon.gameObject);
            else
                DestroyImmediate(icon.gameObject);
        }

        private Vector2 ScreenToViewLocalPosition(Vector3 screenPoint)
        {
            Rect rect = view.rect;
            float x = ((screenPoint.x / _camera.pixelWidth) - view.pivot.x) * rect.width;
            float y = ((screenPoint.y / _camera.pixelHeight) - view.pivot.y) * rect.height;
            return new Vector2(x, y);
        }
    }
}
