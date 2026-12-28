// Render-only copies live in a private preview scene. They cannot call game events or enter a physics world.
using System;
using System.Runtime.CompilerServices;
using UnityEditor;
using UnityEngine;

[assembly: InternalsVisibleTo("Yu5h1Lib.Motion.Fragments.Editor.Tests")]

namespace Yu5h1Lib.EditorExtension
{
    /// <summary>Scrubs launch trajectories without enabling any of the original behaviours.</summary>
    internal sealed class FragmentPreview : IDisposable
    {
        private readonly PreviewRenderUtility _view;
        private readonly Vector3[] _positions;
        private readonly Quaternion[] _rotations;
        private readonly Vector3[] _velocities;
        private readonly Vector3[] _spins;
        private readonly Vector3 _gravity;
        private readonly bool _planar;
        private readonly FragmentEffect _effect;
        private readonly int _seed;
        private Bounds _bounds;
        private double _start;

        internal Transform Root { get; }
        internal bool Playing { get; private set; }

        public FragmentPreview(FragmentEffect effect, int seed)
        {
            _effect = effect;
            _seed = seed;
            var snapshot = FragmentSourceSnapshot.Capture(FragmentSourceResolver.Resolve(effect.Source));
            var template = effect.Data.Template.transform;
            _planar = effect.Motion == FragmentMotion.Physics2D ||
                effect.Motion == FragmentMotion.Procedural && template.GetChild(0).TryGetComponent<Rigidbody2D>(out _);
            _gravity = _planar ? (Vector3)Physics2D.gravity : Physics.gravity;
            _positions = new Vector3[template.childCount];
            _rotations = new Quaternion[template.childCount];
            _velocities = new Vector3[template.childCount];
            _spins = new Vector3[template.childCount];
            _view = new PreviewRenderUtility();
            try
            {
                Root = new GameObject("Fragment preview") { hideFlags = HideFlags.HideAndDontSave }.transform;
                _view.AddSingleGO(Root.gameObject);
                Root.rotation = snapshot.Rotation;
                Root.localScale = snapshot.Scale;
                for (int i = 0; i < template.childCount; i++)
                {
                    var original = template.GetChild(i);
                    var visual = CopyVisual(original, Root, snapshot);
                    var copy = visual.transform;
                    copy.localPosition = original.localPosition;
                    copy.localRotation = original.localRotation;
                    copy.localScale = original.localScale;
                    _positions[i] = copy.position;
                    _rotations[i] = copy.rotation;
                    if (i == 0)
                        _bounds = visual.bounds;
                    else
                        _bounds.Encapsulate(visual.bounds);
                }
                Frame();
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        private static Renderer CopyVisual(Transform original, Transform parent, FragmentSourceSnapshot snapshot)
        {
            Renderer result;
            if (original.TryGetComponent<SpriteRenderer>(out var sprite))
            {
                var copy = GameObjectUtility.Create<SpriteRenderer>(parent);
                copy.sprite = sprite.sprite;
                copy.drawMode = sprite.drawMode;
                copy.size = sprite.size;
                copy.flipX = sprite.flipX;
                copy.flipY = sprite.flipY;
                copy.color = sprite.color * snapshot.Color;
                result = copy;
            }
            else
            {
                result = GameObjectUtility.Create<MeshRenderer>(parent);
                result.gameObject.AddComponent<MeshFilter>().sharedMesh = original.GetComponent<MeshFilter>().sharedMesh;
            }

            var source = original.GetComponent<Renderer>();
            result.name = original.name;
            result.sharedMaterials = source.sharedMaterials;
            result.sortingLayerID = snapshot.SortingLayerID;
            result.sortingOrder = snapshot.SortingOrder + source.sortingOrder;
            if (result is MeshRenderer && snapshot.Color != Color.white && result.sharedMaterial)
            {
                var material = result.sharedMaterial;
                string property = material.HasProperty("_BaseColor") ? "_BaseColor" : "_Color";
                if (material.HasProperty(property))
                {
                    var tint = new MaterialPropertyBlock();
                    tint.SetColor(property, material.GetColor(property) * snapshot.Color);
                    result.SetPropertyBlock(tint);
                }
            }
            return result;
        }

        private void Frame()
        {
            float radius = Mathf.Max(0.05f, _bounds.extents.magnitude);
            var camera = _view.camera;
            camera.orthographic = true;
            camera.orthographicSize = radius * 1.15f;
            camera.nearClipPlane = radius * 0.01f;
            camera.farClipPlane = radius * 20f;
            camera.transform.rotation = _planar ? Quaternion.identity : Quaternion.Euler(20, -24, 0);
            camera.transform.position = _bounds.center - camera.transform.forward * (radius * 6f);
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(0.1f, 0.135f, 0.17f);
            _view.ambientColor = Color.gray;
            _view.lights[0].intensity = 1.35f;
            _view.lights[0].transform.rotation = Quaternion.Euler(40f, 25f, 0f);
            _view.lights[1].intensity = 0.65f;
            _view.lights[1].transform.rotation = Quaternion.Euler(20f, -110f, 0f);
        }

        public void Play() => PlayFrom(_bounds.center + Vector3.Scale(_bounds.extents, new Vector3(-0.6f, 0.5f, -1)));

        private void PlayFrom(Vector3 point)
        {
            var hit = new FragmentHit(point, Vector3.up);
            for (int i = 0; i < _positions.Length; i++)
            {
                FragmentLaunch.Calculate(hit, _positions[i], _seed, i, _effect.Speed, _effect.Spin,
                    _effect.Direction, out _velocities[i], out _spins[i]);
                if (_planar)
                {
                    _velocities[i].z = 0;
                    _spins[i].x = _spins[i].y = 0;
                }
            }
            _start = EditorApplication.timeSinceStartup;
            Playing = true;
        }

        internal void Sample(float time)
        {
            for (int i = 0; i < _positions.Length; i++)
            {
                var position = _positions[i] + _velocities[i] * time + _gravity * (0.5f * time * time);
                var rotation = Quaternion.AngleAxis(_spins[i].magnitude * Mathf.Rad2Deg * time, _spins[i]);
                Root.GetChild(i).SetPositionAndRotation(position, rotation * _rotations[i]);
            }
        }

        public void Draw(Rect rect)
        {
            if (rect.width < 1 || rect.height < 1)
                return;
            var e = Event.current;
            if (e.type == EventType.MouseDown && e.button == 0 && rect.Contains(e.mousePosition))
            {
                var uv = Rect.PointToNormalized(rect, e.mousePosition);
                var ray = _view.camera.ViewportPointToRay(new Vector3(uv.x, 1f - uv.y, 0));
                if (_bounds.IntersectRay(ray, out float distance))
                    PlayFrom(ray.GetPoint(distance));
                e.Use();
            }
            if (e.type != EventType.Repaint)
                return;
            if (Playing)
            {
                float t = (float)(EditorApplication.timeSinceStartup - _start);
                float duration = Mathf.Min(1.5f, Mathf.Max(0.25f, _effect.Duration));
                if (t >= duration)
                    Playing = false;
                Sample(Playing ? t : 0f);
            }
            _view.BeginPreview(rect, GUIStyle.none);
            _view.Render(true);
            _view.EndAndDrawPreview(rect);
        }

        public void Dispose()
        {
            Playing = false;
            _view.Cleanup();
        }
    }
}
