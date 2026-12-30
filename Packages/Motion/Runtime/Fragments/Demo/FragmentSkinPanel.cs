using UnityEngine;

namespace Yu5h1Lib
{
    /// <summary>Manual animation and physics controls for the skinned sample only.</summary>
    [RequireComponent(typeof(FragmentSkinDemo))]
    public sealed class FragmentSkinPanel : MonoBehaviour
    {
        private FragmentSkinDemo demo;
        private string heading, subtitle;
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

        private void Awake()
        {
            demo = GetComponent<FragmentSkinDemo>();
            int bones = GetComponent<SkinnedMeshRenderer>().bones.Length;
            heading = gameObject.name.ToUpperInvariant() + "   /   Fragment lab";
            subtitle = $"SKINNED MESH     /     {bones} BONES     /     2 GROUPS";
            view = Camera.main;
            if (!view) return;
            startPosition = view.transform.position;
            startRotation = view.transform.rotation;
        }

        private void LateUpdate()
        {
            if (!view) return;
            float dt = Time.deltaTime;
            overview = Mathf.MoveTowards(overview, demo.IsBroken ? 1f : 0f, dt * (demo.IsBroken ? .95f : 3f));
            float t = Mathf.SmoothStep(0f, 1f, overview);
            view.fieldOfView = Mathf.Lerp(view.fieldOfView, demo.IsBroken ? 53f : 37f, 1f - Mathf.Exp(-6f * dt));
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

        private bool Button(float x, float y, float width, string label, bool selected = false, bool enabled = true, bool primary = false)
        {
            var rect = new Rect(x, y, width, 38);
            bool hover = enabled && rect.Contains(Event.current.mousePosition);
            var fill = primary ? Amber : selected ? Mint : Slate;
            Fill(rect, !enabled ? Navy : hover ? Color.Lerp(fill, Color.white, .19f) : fill);
            Caption(rect, label, command, !enabled ? new Color(.35f,.46f,.56f) : primary || selected ? Navy : Color.white);
            return enabled && GUI.Button(rect, GUIContent.none, GUIStyle.none);
        }

        private void OnGUI()
        {
            if (!demo || !demo.ShowControls || !demo.Effect) return;
            small ??= Label(12, true);
            text ??= Label(15, false);
            command ??= Label(15, true, TextAnchor.MiddleCenter);
            title ??= Label(23, true);
            var matrix = GUI.matrix;
            Color color = GUI.color;
            float scale = Mathf.Min(Screen.width / 952f, Screen.height / 564f);
            if (scale <= 0) return;
            try
            {
                GUI.matrix = Matrix4x4.Scale(new Vector3(scale, scale, 1));
                float width = Screen.width / scale;
                float h = Screen.height / scale;
                float x = (width - 900f) / 2f;
                float y = h - 87;
                Fill(new Rect(x, 20, 900, 68), Navy);
                Fill(new Rect(x, 20, 4, 68), Mint);
                Caption(new Rect(x + 18, 27, 360, 30), heading, title, Color.white);
                Caption(new Rect(x + 19, 57, 396, 20), subtitle, small, Muted);
                if (Button(x + 446, 35, 124, "Rigidbody", demo.Mode == FragmentCrateMode.Rigidbody))
                    demo.Select(FragmentCrateMode.Rigidbody);
                if (Button(x + 576, 35, 182, "Physics Particles", demo.Mode == FragmentCrateMode.PhysicsParticles))
                    demo.Select(FragmentCrateMode.PhysicsParticles);
                if (Button(x + 764, 35, 120, "Hybrid", demo.Mode == FragmentCrateMode.Hybrid))
                    demo.Select(FragmentCrateMode.Hybrid);
                Fill(new Rect(x, y, 900, 67), Navy);
                Fill(new Rect(x, y, 900 * demo.Phase, 3), Mint);
                if (Button(x+14, y+16, 75, "Run", demo.ClipName == "Run")) demo.SelectClip("Run");
                if (Button(x+95, y+16, 80, "Strike", demo.ClipName == "Strike")) demo.SelectClip("Strike");
                if (Button(x+181, y+16, 88, demo.Paused ? "Resume" : "Pause", false, !demo.IsBroken))
                {
                    if (demo.Paused) demo.Resume();
                    else demo.Freeze();
                }
                if (Button(x+275, y+16, 65, "18%")) demo.SamplePose(.18f);
                if (Button(x+346, y+16, 65, "68%")) demo.SamplePose(.68f);
                if (Button(x+458, y+16, 120, "Break", false, !demo.IsBroken, true)) demo.Strike();
                if (Button(x+584, y+16, 96, "Push", false, demo.IsBroken)) demo.Push();
                if (Button(x+686, y+16, 97, "Replay")) demo.Replay();
                if (Button(x+789, y+16, 97, "Reset")) demo.ResetCharacter();
                string state = demo.IsBroken ? "Released" : demo.Paused ? "Pinned" : "Playing";
                string groups = demo.Mode == FragmentCrateMode.Hybrid
                    ? demo.Effect.Motion == FragmentMotion.PhysicsParticles ? "Particles   /   Rigidbody" : "Rigidbody   /   Particles"
                    : demo.Mode == FragmentCrateMode.PhysicsParticles ? "Particles   /   Particles" : "Rigidbody   /   Rigidbody";
                Fill(new Rect(x, 98, 228, 84), Navy);
                Caption(new Rect(x+14, 104, 203, 22), $"{state}    {demo.Phase:P0}", command, Amber);
                Caption(new Rect(x+15, 128, 205, 21), groups, text, Color.white);
                bool complete = demo.HasBothGroups();
                string counts = complete
                    ? $"{demo.Effect.Data.PieceCount} MAIN    +    {demo.Effect.AdditionalGroups[0].Data.PieceCount} DETAIL"
                    : "GROUP DATA MISSING";
                Caption(new Rect(x+15, 152, 205, 21), counts, small, Muted);
                string error = complete ? demo.LastError : "Rebuild the character sample to restore both groups.";
                if (!string.IsNullOrEmpty(error))
                {
                    Fill(new Rect(x, y - 55, 900, 55), Navy);
                    var warning = new GUIStyle(text) { wordWrap = true };
                    Caption(new Rect(x + 12, y - 55, 874, 55), error, warning, Amber);
                }
            }
            finally { GUI.matrix = matrix; GUI.color = color; }
        }
    }
}
