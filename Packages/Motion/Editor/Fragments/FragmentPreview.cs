// Render-only copies live in a private preview scene. They cannot call game events or enter a physics world.
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using UnityEditor;
using UnityEngine;

[assembly: InternalsVisibleTo("Yu5h1Lib.Motion.Fragments.Editor.Tests")]

namespace Yu5h1Lib.EditorExtension
{
    /// <summary>Scrubs launch trajectories without enabling any of the original behaviours.</summary>
    internal sealed class FragmentPreview : IDisposable
    {
        private struct Piece
        {
            internal Renderer Visual;
            internal Vector3 Position, Velocity, Spin;
            internal Quaternion Rotation;
        }

        private sealed class Group
        {
            internal FragmentPlaybackSettings Settings;
            internal int Seed;
            internal bool Planar;
            internal Vector3 Gravity;
            internal Piece[] Pieces;
        }

        private readonly PreviewRenderUtility _view;
        private readonly List<Group> _groups = new();
        private readonly List<FragmentSkinPiece> _skins = new();
        private readonly FragmentGeometry.Piece[] _cut;
        private bool _planar = true;
        private float _duration;
        private Bounds _bounds;
        private double _start;

        internal Transform Root { get; }
        internal bool Playing { get; private set; }

        /// <summary>Inspect a proposed cut in source space before creating any persistent assets.</summary>
        internal FragmentPreview(Renderer renderer, Material inside, int count, FragmentCutMethod method, int seed,
            FragmentDensity density = default)
        {
            if (FragmentSourceResolver.Resolve(renderer) is not IFragmentSource source ||
                source.Asset is not Mesh mesh || !mesh || !mesh.isReadable)
                throw new ArgumentException("Choose a readable source mesh.");
            var slots = renderer.sharedMaterials;
            if (slots.Length != mesh.subMeshCount || !inside || Array.Exists(slots, material => !material))
                throw new ArgumentException("Assign the exterior and interior materials.");
            Array.Resize(ref slots, slots.Length + 1);
            slots[^1] = inside;
            _view = new PreviewRenderUtility();
            try
            {
                _cut = FragmentCutAuthoring.Cut(mesh, count, renderer is SkinnedMeshRenderer, method, seed, density);
                Root = new GameObject("Cut preview") { hideFlags = HideFlags.HideAndDontSave }.transform;
                _view.AddSingleGO(Root.gameObject);
                _planar = false;
                foreach (var piece in _cut)
                {
                    var filter = GameObjectUtility.Create<MeshFilter>(Root);
                    filter.sharedMesh = piece.Mesh;
                    filter.gameObject.AddComponent<MeshRenderer>().sharedMaterials = slots;
                }
                ArrangeCut(.3f, 0f);
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        internal void ArrangeCut(float separation, float angle)
        {
            Root.localRotation = Quaternion.Euler(0f, angle, 0f);
            for (int i = 0; i < _cut.Length; ++i)
            {
                var item = Root.GetChild(i);
                item.localPosition = _cut[i].Center * (1f + separation);
                var bounds = item.GetComponent<MeshRenderer>().bounds;
                if (i == 0) _bounds = bounds;
                else _bounds.Encapsulate(bounds);
            }
            Frame();
        }

        public FragmentPreview(FragmentEffect effect, int seed)
        {
            var adapter = FragmentSourceResolver.Resolve(effect.Source);
            var snapshot = FragmentSourceSnapshot.Capture(adapter);
            _view = new PreviewRenderUtility();
            try
            {
                Root = new GameObject("Fragment preview") { hideFlags = HideFlags.HideAndDontSave }.transform;
                _view.AddSingleGO(Root.gameObject);
                Root.rotation = snapshot.Rotation;
                Root.localScale = snapshot.Scale;
                var skin = adapter.Raw as SkinnedMeshRenderer;
                using var pose = skin ? new FragmentSkinPose(skin) : null;
                pose?.Capture(skin);
                foreach (var recipe in FragmentRecipeCheck.Groups(effect))
                {
                    var settings = new FragmentPlaybackSettings(effect, recipe.Settings);
                    AddGroup(recipe.Data, pose, recipe.Motion, snapshot, settings,
                        recipe.Settings?.OverrideLaunch == true ? settings.Seed : seed);
                }
                Frame();
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        private void AddGroup(FragmentData data, FragmentSkinPose pose, FragmentMotion motion, FragmentSourceSnapshot snapshot,
            FragmentPlaybackSettings settings, int seed)
        {
            var template = data.Template.transform;
            bool planar = motion == FragmentMotion.Physics2D ||
                motion == FragmentMotion.Procedural && template.GetChild(0).TryGetComponent<Rigidbody2D>(out _);
            _planar &= planar;
            _duration = Mathf.Max(_duration, settings.Hold ? 1.5f : Mathf.Clamp(settings.Duration, 0.25f, 1.5f));
            var pieces = new Piece[template.childCount];
            for (int i = 0; i < pieces.Length; i++)
            {
                var original = template.GetChild(i);
                var visual = CopyVisual(original, Root, snapshot);
                var copy = visual.transform;
                copy.SetLocalPositionAndRotation(original.localPosition, original.localRotation);
                copy.localScale = original.localScale;
                if (pose != null)
                {
                    var skinPiece = new FragmentSkinPiece(copy.GetComponent<MeshFilter>(), data.SkinMap, i);
                    _skins.Add(skinPiece);
                    skinPiece.Apply(pose);
                }
                pieces[i] = new Piece { Visual = visual, Position = copy.position, Rotation = copy.rotation };
                if (_groups.Count == 0 && i == 0)
                    _bounds = visual.bounds;
                else
                    _bounds.Encapsulate(visual.bounds);
            }
            _groups.Add(new Group
            {
                Settings = settings, Seed = seed, Planar = planar,
                Gravity = planar ? (Vector3)Physics2D.gravity : Physics.gravity, Pieces = pieces
            });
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
            foreach (var group in _groups)
            {
                var settings = group.Settings;
                for (int i = 0; i < group.Pieces.Length; i++)
                {
                    ref var piece = ref group.Pieces[i];
                    FragmentLaunch.Calculate(hit, piece.Position, group.Seed, i, settings.Speed, settings.Spin,
                        settings.Direction, out piece.Velocity, out piece.Spin);
                    if (group.Planar)
                    {
                        piece.Velocity.z = 0;
                        piece.Spin.x = piece.Spin.y = 0;
                    }
                }
            }
            _start = EditorApplication.timeSinceStartup;
            Playing = true;
        }

        internal void Sample(float time)
        {
            foreach (var group in _groups)
            {
                bool visible = time == 0f || group.Settings.Hold || time < group.Settings.Duration;
                foreach (var piece in group.Pieces)
                {
                    piece.Visual.enabled = visible;
                    if (!visible) continue;
                    var position = piece.Position + piece.Velocity * time + group.Gravity * (0.5f * time * time);
                    var rotation = Quaternion.AngleAxis(piece.Spin.magnitude * Mathf.Rad2Deg * time, piece.Spin);
                    piece.Visual.transform.SetPositionAndRotation(position, rotation * piece.Rotation);
                }
            }
        }

        public void Draw(Rect rect)
        {
            if (rect.width < 1 || rect.height < 1)
                return;
            var e = Event.current;
            if (_cut == null && e.type == EventType.MouseDown && e.button == 0 && rect.Contains(e.mousePosition))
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
                if (t >= _duration)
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
            foreach (var skin in _skins) skin.Dispose();
            _skins.Clear();
            _view.Cleanup();
            if (_cut != null)
                foreach (var piece in _cut)
                    if (piece.Mesh) UnityEngine.Object.DestroyImmediate(piece.Mesh);
        }
    }
}
