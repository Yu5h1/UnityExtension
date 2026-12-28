// Author a single effect without preparing a pool, modifying the source or dispatching game events.
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Yu5h1Lib.EditorExtension
{
    /// <summary>Combines source selection, baking and preview in the same Inspector.</summary>
    [CustomEditor(typeof(FragmentEffect))]
    public sealed class FragmentEffectEditor : Editor<FragmentEffect>
    {
        private FragmentPreview _preview;
        private string _issue;
        private string _stale;
        private bool _checkInputs = true;
        private GameObject _chooseFrom;

        private void OnEnable()
        {
            EditorApplication.projectChanged += Invalidate;
            EditorApplication.hierarchyChanged += Invalidate;
            Undo.undoRedoPerformed += Invalidate;
            EditorApplication.playModeStateChanged += PlayModeChanged;
        }

        protected override void OnDisable()
        {
            EditorApplication.projectChanged -= Invalidate;
            EditorApplication.hierarchyChanged -= Invalidate;
            Undo.undoRedoPerformed -= Invalidate;
            EditorApplication.playModeStateChanged -= PlayModeChanged;
            Restore();
            base.OnDisable();
        }

        private void PlayModeChanged(PlayModeStateChange _) => Restore();

        private void Restore()
        {
            _preview?.Dispose();
            _preview = null;
        }

        private void Invalidate()
        {
            _checkInputs = true;
            Repaint();
        }

        private SerializedProperty Field(string name) => serializedObject.FindProperty(name);

        public override void OnInspectorGUI()
        {
            serializedObject.Update();
            DrawMonoScript();
            DrawSource();
            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Fragmentation", EditorStyles.boldLabel);
            DrawProperty(Field("_piecesRoot"));
            DrawProperty(Field("_data"));
            DrawProperty(Field("_seed"));
            if (serializedObject.ApplyModifiedProperties())
            {
                Restore();
                Invalidate();
            }

            var data = targetObject.Data;
            var source = targetObject.Source;
            var root = targetObject.PiecesRoot;
            if (data)
                EditorGUILayout.LabelField($"{data.PieceCount} pieces    /    revision {data.Version}", EditorStyles.miniLabel);
            using (new EditorGUI.DisabledScope(EditorApplication.isPlayingOrWillChangePlaymode))
            using (new EditorGUILayout.HorizontalScope())
            {
                using (new EditorGUI.DisabledScope(!source || !root))
                    if (GUILayout.Button(data ? "Rebuild…" : "Bake…"))
                        Bake(source, root, data);
                using (new EditorGUI.DisabledScope(!data || !source || !root))
                    if (GUILayout.Button("Check"))
                        Invalidate();
                using (new EditorGUI.DisabledScope(!data || FragmentBaker.GeneratedAssets(data).Length == 0))
                    if (GUILayout.Button("Clear…"))
                        Clear(data);
            }

            if (_checkInputs)
            {
                _stale = FragmentRecipeCheck.Check(targetObject);
                _checkInputs = false;
            }
            if (!_stale.IsEmpty())
                EditorGUILayout.HelpBox(_stale, MessageType.Warning);
            if (!_issue.IsEmpty())
                EditorGUILayout.HelpBox(_issue, MessageType.Warning);
            if (!source || !data)
                EditorGUILayout.HelpBox("Assign a source and baked data, or select a pre-cut group to bake.", MessageType.Info);

            EditorGUILayout.Space();
            DrawMotion(data);
            if ((FragmentMotion)Field("_motion").intValue == FragmentMotion.PhysicsParticles)
            {
                DrawProperty(Field("_particleWorld"));
                EditorGUILayout.HelpBox("Four samples per box. Assign a persistent fragment particle world. " +
                    "The preview shows initial trajectories only. These pieces do not collide with Unity rigidbodies.",
                    MessageType.Info);
            }
            DrawProperty(Field("_direction"));
            DrawProperty(Field("_speed"));
            DrawProperty(Field("_spin"));
            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Lifetime", EditorStyles.boldLabel);
            DrawProperty(Field("_hold"));
            if (!Field("_hold").boolValue)
            {
                DrawProperty(Field("_duration"));
                DrawProperty(Field("_fade"));
                if (Field("_fade").floatValue > 0)
                    DrawProperty(Field("_fadeCurve"));
            }
            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Pool", EditorStyles.boldLabel);
            DrawProperty(Field("_prewarm"));
            DrawProperty(Field("_retained"));
            DrawProperty(Field("_capacity"));
            DrawProperty(Field("_bodyBudget"));
            var events = Field("_onPrepared");
            events.isExpanded = EditorGUILayout.Foldout(events.isExpanded, "Events", true);
            if (events.isExpanded)
            {
                DrawProperty(events);
                DrawProperty(Field("_onPlay"));
                DrawProperty(Field("_onComplete"));
                DrawProperty(Field("_onRecycled"));
            }
            if (serializedObject.ApplyModifiedProperties())
                Restore();

            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                if (!targetObject.LastError.IsEmpty())
                    EditorGUILayout.HelpBox(targetObject.LastError, MessageType.Error);
                return;
            }

            if (!data || !source || !_stale.IsEmpty())
            {
                Restore();
                return;
            }
            if (!data.Validate(FragmentSourceResolver.Resolve(source), targetObject.Motion, out string error))
            {
                EditorGUILayout.HelpBox(error, MessageType.Error);
                Restore();
                return;
            }
            DrawPreview();
        }

        private void DrawSource()
        {
            var source = Field(FragmentBindingUtility.SourceField);
            var row = EditorGUILayout.GetControlRect();
            var label = EditorGUI.BeginProperty(row, new GUIContent("Source"), source);
            EditorGUI.BeginChangeCheck();
            var candidate = EditorGUI.ObjectField(row, label, source.objectReferenceValue, typeof(Object),
                !EditorUtility.IsPersistent(targetObject));
            if (EditorGUI.EndChangeCheck())
            {
                _chooseFrom = null;
                _issue = null;
                var filter = TypeRestrictionDrawer.Filter.Find(typeof(FragmentSourceResolver));
                var resolved = candidate ? filter.Validate(candidate, source) : null;
                if (!candidate || resolved)
                    source.objectReferenceValue = resolved;
                else
                {
                    _issue = filter.RejectMessage(candidate);
                    _chooseFrom = candidate as GameObject;
                }
            }
            EditorGUI.EndProperty();

            var go = _chooseFrom ? _chooseFrom : targetObject.gameObject;
            var choices = FragmentSourceResolver.Candidates(go);
            if (choices.Count == 0 || (!_chooseFrom && source.objectReferenceValue && choices.Count == 1))
                return;

            if (GUILayout.Button($"Choose from {go.name}…", EditorStyles.miniButton))
            {
                var menu = new GenericMenu();
                for (int i = 0; i < choices.Count; i++)
                {
                    var choice = choices[i];
                    menu.AddItem(new GUIContent($"{i + 1}   {choice.GetType().Name}"),
                        choice == source.objectReferenceValue, () => Assign(choice));
                }
                menu.ShowAsContext();
            }
        }

        private void Assign(Component choice)
        {
            if (!this || !targetObject || !FragmentBindingUtility.ResolveBindableComponent(choice, out _issue))
                return;
            _chooseFrom = null;
            serializedObject.Update();
            Field(FragmentBindingUtility.SourceField).objectReferenceValue = choice;
            serializedObject.ApplyModifiedProperties();
            Restore();
            Invalidate();
        }

        private void DrawMotion(FragmentData data)
        {
            var field = Field("_motion");
            using (new EditorGUI.DisabledScope(!data || !data.Template))
            {
                if (!data || !data.Template)
                {
                    DrawProperty(field);
                    return;
                }
                var choices = ((FragmentMotion[])Enum.GetValues(typeof(FragmentMotion))).Where(data.Supports).ToArray();
                if (choices.Length == 0)
                {
                    EditorGUILayout.LabelField("Motion", "No compatible motion");
                    return;
                }
                var labels = choices.Select(value => value == FragmentMotion.Physics2D ? "Rigidbody 2D" :
                    value == FragmentMotion.Physics3D ? "Rigidbody 3D" :
                    value == FragmentMotion.PhysicsParticles ? "Physics Particles" : "Procedural").ToArray();
                var row = EditorGUILayout.GetControlRect();
                var label = EditorGUI.BeginProperty(row, new GUIContent("Motion"), field);
                int index = Array.IndexOf(choices, (FragmentMotion)field.intValue);
                int selected = EditorGUI.Popup(row, label.text, index, labels);
                if (selected >= 0 && selected != index)
                    field.intValue = (int)choices[selected];
                EditorGUI.EndProperty();
            }
        }

        private void Bake(Component source, GameObject root, FragmentData current)
        {
            string path = current ? AssetDatabase.GetAssetPath(current) : null;
            if (path.IsEmpty())
            {
                path = EditorUtility.SaveFilePanelInProject("Bake fragment data",
                    AssetDatabaseEx.RemoveInvalidFileNameChars(source.name) + " Fragments", "asset", "Save the pre-cut group.");
                if (path.IsEmpty())
                    return;
            }
            var previous = AssetDatabase.LoadAssetAtPath<FragmentData>(path);
            if (previous && !EditorUtility.DisplayDialog("Rebuild shared fragment data",
                $"{path}\n{previous.PieceCount} pieces → {root.transform.childCount} pieces\n" +
                "Every effect using this data will use the new template.", "Rebuild", "Cancel"))
                return;
            try
            {
                Restore();
                var baked = FragmentBaker.Bake(source, root, path);
                Field("_data").objectReferenceValue = baked;
                serializedObject.ApplyModifiedProperties();
                _issue = null;
                Invalidate();
            }
            catch (Exception ex)
            {
                _issue = ex.Message;
                return;
            }
            GUIUtility.ExitGUI();
        }

        private void Clear(FragmentData data)
        {
            var paths = FragmentBaker.GeneratedAssets(data);
            var users = new HashSet<string>();
            var assets = AssetDatabase.FindAssets("t:Scene t:Prefab t:ScriptableObject", new[] { "Assets" });
            try
            {
                for (int i = 0; i < assets.Length; i++)
                {
                    string path = AssetDatabase.GUIDToAssetPath(assets[i]);
                    if (i % 50 == 0 && EditorUtility.DisplayCancelableProgressBar(
                        "Checking fragment references", path, (float)i / assets.Length))
                        return;
                    if (!paths.Contains(path) && AssetDatabase.GetDependencies(path, false).Any(paths.Contains))
                        users.Add(path);
                }
            }
            finally { EditorUtility.ClearProgressBar(); }
            foreach (var effect in ObjectUtility.FindObjects<FragmentEffect>())
                if (effect.Data == data)
                    users.Add($"{effect.gameObject.scene.name} / {effect.transform.GetHierarchyPath()} [{effect.transform.GetSiblingIndex()}]");
            string warning = "Empty the data asset and remove its generated content. This cannot be undone.\n" +
                string.Join("\n", paths) + "\n\nDirect references in Assets and open scenes\n" +
                (users.Count == 0 ? "None found." : string.Join("\n", users));
            if (!EditorUtility.DisplayDialog("Clear generated fragments", warning, "Clear", "Cancel"))
                return;
            try
            {
                Restore();
                FragmentBaker.Clear(data);
                _issue = null;
                Invalidate();
            }
            catch (Exception ex)
            {
                _issue = ex.Message;
                return;
            }
            GUIUtility.ExitGUI();
        }

        private void DrawPreview()
        {
            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Preview", EditorStyles.boldLabel);
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("Assembled"))
                {
                    Restore();
                    _preview = new FragmentPreview(targetObject, Field("_seed").intValue);
                }
                if (GUILayout.Button("Play"))
                {
                    _preview ??= new FragmentPreview(targetObject, Field("_seed").intValue);
                    _preview.Play();
                }
                using (new EditorGUI.DisabledScope(_preview == null))
                    if (GUILayout.Button("Restore"))
                        Restore();
            }
            if (_preview == null)
                return;
            _preview.Draw(GUILayoutUtility.GetRect(1, 200, GUILayout.ExpandWidth(true)));
            EditorGUILayout.HelpBox("Click a point to strike. Preview shows launch and gravity without contacts.", MessageType.Info);
            if (_preview.Playing)
                Repaint();
        }
    }
}
