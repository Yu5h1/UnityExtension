// Common framing and controls for the fragment demos. The character panel supplies the animation strip.
using System;
using UnityEngine;

namespace Yu5h1Lib
{
    /// <summary>Manual animation and physics controls for the skinned sample only.</summary>
    [RequireComponent(typeof(FragmentSkinDemo))]
    public sealed class FragmentSkinPanel : MonoBehaviour
    {
        private FragmentSkinDemo demo;
        private string heading, subtitle;
        private FragmentLabControls controls;

        private void Awake()
        {
            demo = GetComponent<FragmentSkinDemo>();
            int bones = GetComponent<SkinnedMeshRenderer>().bones.Length;
            heading = gameObject.name.ToUpperInvariant() + "   /   Fragment lab";
            subtitle = $"SKINNED MESH     /     {bones} BONES     /     2 GROUPS";
            controls = new FragmentLabControls(demo.Select, demo.Strike, demo.Push, demo.Replay,
                demo.ResetCharacter, DrawAnimation, demo.SelectCut, demo.StrikeAtScreen);
        }

        private void LateUpdate() => controls.UpdateView(demo.IsBroken);

        private void DrawAnimation(float x, float y)
        {
            if (controls.Button(x+14, y, 75, "Run", demo.ClipName == "Run")) demo.SelectClip("Run");
            if (controls.Button(x+95, y, 80, "Strike", demo.ClipName == "Strike")) demo.SelectClip("Strike");
            if (controls.Button(x+181, y, 88, demo.Paused ? "Resume" : "Pause", false, !demo.IsBroken))
            {
                if (demo.Paused) demo.Resume();
                else demo.Freeze();
            }
            if (controls.Button(x+275, y, 65, "18%")) demo.SamplePose(.18f);
            if (controls.Button(x+346, y, 65, "68%")) demo.SamplePose(.68f);
        }

        private void OnGUI()
        {
            if (!demo || !demo.ShowControls || !demo.Effect) return;
            string state = demo.IsBroken ? "Released" : demo.Paused ? "Pinned" : "Playing";
            controls.Draw(demo.Effect, demo.Mode, demo.IsBroken, demo.HasBothGroups(), demo.LastError,
                heading, subtitle, $"{state}    {demo.Phase:P0}", demo.Phase, demo.HasVoronoi ? demo.CutMethod : null);
        }
    }

    /// <summary>Shared view and physics controls. Each sample owns its model or pose selector.</summary>
    internal sealed class FragmentLabControls
    {
        private readonly Func<FragmentCrateMode, bool> select;
        private readonly Func<FragmentCutMethod, bool> selectCut;
        private readonly Func<Vector2, bool> strikeAt;
        private readonly Func<bool> strike, replay;
        private readonly Func<int> push;
        private readonly Action reset;
        private readonly Action<float, float> drawSelector;
        private Camera view;
        private Vector3 startPosition;
        private Quaternion startRotation;
        private float overview;
        private GUIStyle small, text, command, title;
        private static readonly Color Navy = new(.038f, .076f, .119f, .96f);
        private static readonly Color Slate = new(.109f, .173f, .233f);
        private static readonly Color Mint = new(.32f, .91f, .84f);
        private static readonly Color Amber = new(1f, .71f, .22f);
        private static readonly Color Muted = new(.66f, .77f, .85f);

        internal FragmentLabControls(Func<FragmentCrateMode, bool> select, Func<bool> strike, Func<int> push,
            Func<bool> replay, Action reset, Action<float, float> drawSelector, Func<FragmentCutMethod, bool> selectCut,
            Func<Vector2, bool> strikeAt)
        {
            this.select = select;
            this.selectCut = selectCut;
            this.strikeAt = strikeAt;
            this.strike = strike;
            this.push = push;
            this.replay = replay;
            this.reset = reset;
            this.drawSelector = drawSelector;
            view = Camera.main;
            if (!view) return;
            startPosition = view.transform.position;
            startRotation = view.transform.rotation;
        }

        internal void UpdateView(bool broken)
        {
            if (!view) return;
            float dt = Time.deltaTime;
            overview = Mathf.MoveTowards(overview, broken ? 1f : 0f, dt * (broken ? .95f : 3f));
            float t = Mathf.SmoothStep(0f, 1f, overview);
            view.fieldOfView = Mathf.Lerp(view.fieldOfView, broken ? 53f : 37f, 1f - Mathf.Exp(-6f * dt));
            var high = new Vector3(3.85f, 5.35f, 3.25f);
            view.transform.SetPositionAndRotation(Vector3.Lerp(startPosition, high, t),
                Quaternion.Slerp(startRotation, Quaternion.LookRotation(new Vector3(0, .3f, 0) - high), t));
        }

        private static GUIStyle Label(int size, bool bold, TextAnchor align = TextAnchor.MiddleLeft) =>
            new GUIStyle(GUI.skin.label)
            {
                fontSize = size, fontStyle = bold ? FontStyle.Bold : FontStyle.Normal, alignment = align,
                clipping = TextClipping.Clip, padding = new RectOffset(), wordWrap = false
            };

        private static void Fill(Rect rect, Color color)
        {
            GUI.color = color;
            GUI.DrawTexture(rect, Texture2D.whiteTexture);
        }

        private static void Caption(Rect rect, string content, GUIStyle style, Color tint)
        {
            GUI.color = tint;
            GUI.Label(rect, content, style);
        }

        internal bool Button(float x, float y, float width, string label, bool selected = false, bool enabled = true, bool primary = false)
        {
            var rect = new Rect(x, y, width, 38);
            bool hover = enabled && rect.Contains(Event.current.mousePosition);
            var fill = primary ? Amber : selected ? Mint : Slate;
            Fill(rect, !enabled ? Navy : hover ? Color.Lerp(fill, Color.white, .19f) : fill);
            Caption(rect, label, command, !enabled ? new Color(.35f,.46f,.56f) : primary || selected ? Navy : Color.white);
            return enabled && GUI.Button(rect, GUIContent.none, GUIStyle.none);
        }

        /// <summary>The same scaled rectangles govern IMGUI rendering and screen-space picking.</summary>
        private readonly struct Layout
        {
            internal readonly float Scale;
            internal readonly Rect Header, Footer, Status, Cut, Impact, Warning;

            internal Layout(float scale)
            {
                Scale = scale;
                float x = (Screen.width / scale - 900f) / 2f;
                float y = Screen.height / scale - 87;
                Header = new Rect(x, 20, 900, 68);
                Footer = new Rect(x, y, 900, 67);
                Status = new Rect(x, 98, 228, 84);
                Cut = new Rect(x, 192, 228, 84);
                Impact = new Rect(x, 286, 228, 66);
                Warning = new Rect(x, y - 55, 900, 55);
            }

            internal bool Covers(Vector2 point, bool warning) =>
                Header.Contains(point) || Footer.Contains(point) || Status.Contains(point) ||
                Cut.Contains(point) || Impact.Contains(point) || warning && Warning.Contains(point);
        }

        private static float Scale => Mathf.Min(Screen.width / 952f, Screen.height / 564f);

        internal static bool TryRay(Vector2 pixel, string error, out Ray ray)
        {
            ray = default;
            var camera = Camera.main;
            float scale = Scale;
            if (scale <= 0f || !camera || !camera.pixelRect.Contains(pixel)) return false;
            var mouse = new Vector2(pixel.x, Screen.height - pixel.y) / scale;
            if (new Layout(scale).Covers(mouse, !error.IsEmpty())) return false;
            ray = camera.ScreenPointToRay(pixel);
            return true;
        }

        internal void Draw(FragmentEffect effect, FragmentCrateMode mode, bool broken, bool complete, string error,
            string heading, string subtitle, string state, float progress, FragmentCutMethod? cut)
        {
            small ??= Label(12, true);
            text ??= Label(15, false);
            command ??= Label(15, true, TextAnchor.MiddleCenter);
            title ??= Label(23, true);
            var matrix = GUI.matrix;
            Color color = GUI.color;
            float scale = Scale;
            if (scale <= 0) return;
            bool impacts = cut.HasValue && effect.Variants.Length > 0;
            var input = Event.current;
            if (impacts && complete && !broken && input.type == EventType.MouseDown &&
                input.button == 0 && GUIUtility.hotControl == 0)
            {
                var mouse = input.mousePosition;
                if (strikeAt(new Vector2(mouse.x, Screen.height - mouse.y))) input.Use();
            }
            var layout = new Layout(scale);
            int selected = broken && impacts ? effect.LastVariantIndex : -1;
            var impact = (uint)selected < (uint)effect.Variants.Length ? effect.Variants[selected] : null;
            try
            {
                GUI.matrix = Matrix4x4.Scale(new Vector3(layout.Scale, layout.Scale, 1));
                float x = layout.Header.x;
                float y = layout.Footer.y;
                Fill(layout.Header, Navy);
                Fill(new Rect(x, 20, 4, 68), Mint);
                Caption(new Rect(x + 18, 27, 360, 30), heading, title, Color.white);
                Caption(new Rect(x + 19, 57, 396, 20), subtitle, small, Muted);
                if (Button(x + 446, 35, 124, "Rigidbody", mode == FragmentCrateMode.Rigidbody))
                    select(FragmentCrateMode.Rigidbody);
                if (Button(x + 576, 35, 182, "Physics Particles", mode == FragmentCrateMode.PhysicsParticles))
                    select(FragmentCrateMode.PhysicsParticles);
                if (Button(x + 764, 35, 120, "Hybrid", mode == FragmentCrateMode.Hybrid))
                    select(FragmentCrateMode.Hybrid);
                Fill(layout.Footer, Navy);
                Fill(new Rect(x, y, 900 * progress, 3), Mint);
                drawSelector(x, y + 16);
                if (Button(x+458, y+16, 120, "Break", false, !broken, true)) strike();
                if (Button(x+584, y+16, 96, "Push", false, broken)) push();
                if (Button(x+686, y+16, 97, "Replay")) replay();
                if (Button(x+789, y+16, 97, "Reset")) reset();
                string groups = mode == FragmentCrateMode.Hybrid
                    ? effect.Motion == FragmentMotion.PhysicsParticles ? "Particles   /   Rigidbody" : "Rigidbody   /   Particles"
                    : mode == FragmentCrateMode.PhysicsParticles ? "Particles   /   Particles" : "Rigidbody   /   Rigidbody";
                Fill(layout.Status, Navy);
                Caption(new Rect(x+14, 104, 203, 22), state, command, Amber);
                Caption(new Rect(x+15, 128, 205, 21), groups, text, Color.white);
                string counts = complete
                    ? $"{(impact?.Main ?? effect.Data).PieceCount} MAIN    +    {(impact?.Detail ?? effect.AdditionalGroups[0].Data).PieceCount} DETAIL"
                    : "GROUP DATA MISSING";
                Caption(new Rect(x+15, 152, 205, 21), counts, small, Muted);
                if (cut.HasValue)
                {
                    Fill(layout.Cut, Navy);
                    Caption(new Rect(x+15, 198, 198, 21), impacts ? "BREAK METHOD" : "CUT METHOD", small, Muted);
                    if (Button(x+14, 224, 97, "Parallel", impact == null && cut == FragmentCutMethod.Parallel))
                        selectCut(FragmentCutMethod.Parallel);
                    if (Button(x+117, 224, 97, "Voronoi", impact == null && cut == FragmentCutMethod.Voronoi))
                        selectCut(FragmentCutMethod.Voronoi);
                }
                if (impacts)
                {
                    Fill(layout.Impact, Navy);
                    Caption(new Rect(x+15, 294, 198, 20), "LOCAL VORONOI", small, impact == null ? Muted : Mint);
                    Caption(new Rect(x+15, 315, 198, 25), impact != null ? $"Impact   /   {impact.Label}" :
                        broken ? "Reset to aim again" : "Click the model to break", text, Color.white);
                }
                if (!complete) error = "Rebuild the sample to restore both groups.";
                if (!string.IsNullOrEmpty(error))
                {
                    Fill(layout.Warning, Navy);
                    var warning = new GUIStyle(text) { wordWrap = true };
                    Caption(new Rect(x + 12, y - 55, 874, 55), error, warning, Amber);
                }
            }
            finally { GUI.matrix = matrix; GUI.color = color; }
        }
    }
}
