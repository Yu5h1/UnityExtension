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
        private string _validation;
        private bool _checkInputs = true;
        private GameObject _chooseFrom;

        private void OnEnable()
        {
            EditorApplication.projectChanged += ResetPreview;
            EditorApplication.hierarchyChanged += Invalidate;
            Undo.undoRedoPerformed += ResetPreview;
            EditorApplication.playModeStateChanged += PlayModeChanged;
        }

        protected override void OnDisable()
        {
            EditorApplication.projectChanged -= ResetPreview;
            EditorApplication.hierarchyChanged -= Invalidate;
            Undo.undoRedoPerformed -= ResetPreview;
            EditorApplication.playModeStateChanged -= PlayModeChanged;
            Restore();
            base.OnDisable();
        }

        private void PlayModeChanged(PlayModeStateChange _) => ResetPreview();

        private void ResetPreview()
        {
            Restore();
            Invalidate();
        }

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
            var groups = Field("_additionalGroups");
            EditorGUILayout.Space();
            EditorGUILayout.LabelField(groups.arraySize == 0 ? "Fragmentation" : "Primary group", EditorStyles.boldLabel);
            DrawGroup(null);
            DrawAdditionalGroups(groups);
            if (groups.arraySize != 0)
                EditorGUILayout.LabelField("All groups", EditorStyles.boldLabel);
            DrawProperty(Field("_bodyBudget"));
            if (GUILayout.Button("Add Group", EditorStyles.miniButton))
                AddGroup(groups);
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
                ResetPreview();

            if (!_issue.IsEmpty())
                EditorGUILayout.HelpBox(_issue, MessageType.Warning);
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                if (!targetObject.LastError.IsEmpty())
                    EditorGUILayout.HelpBox(targetObject.LastError, MessageType.Error);
                return;
            }

            if (_checkInputs)
            {
                _stale = FragmentRecipeCheck.Check(targetObject);
                _validation = ValidatePreview(targetObject);
                _checkInputs = false;
            }
            if (!_stale.IsEmpty())
                EditorGUILayout.HelpBox(_stale, MessageType.Warning);
            else if (!_validation.IsEmpty())
                EditorGUILayout.HelpBox(_validation, MessageType.Warning);
            if (_stale.IsEmpty() && _validation.IsEmpty())
                DrawPreview();
            else
                Restore();
        }

        internal static string ValidatePreview(FragmentEffect effect)
        {
            if (!effect.Source)
                return "Assign a source to preview the fragments.";
            var adapter = FragmentSourceResolver.Resolve(effect.Source);
            foreach (var group in FragmentRecipeCheck.Groups(effect))
            {
                if (!group.Data)
                    return $"{group.Label} — Assign baked data or select a pre-cut group to bake.";
                if (!group.Data.Validate(adapter, group.Motion, out string error))
                    return $"{group.Label} — {error}";
            }
            return null;
        }

        private void DrawAdditionalGroups(SerializedProperty groups)
        {
            EditorGUILayout.Space();
            for (int i = 0; i < groups.arraySize; i++)
            {
                var group = groups.GetArrayElementAtIndex(i);
                var name = group.FindPropertyRelative(nameof(FragmentGroupSettings.Name));
                var enabled = group.FindPropertyRelative(nameof(FragmentGroupSettings.Enabled));
                var optional = group.FindPropertyRelative(nameof(FragmentGroupSettings.Optional));
                string state = !enabled.boolValue ? " · Disabled" : optional.boolValue ? " · Optional" : "";
                using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
                {
                    group.isExpanded = EditorGUILayout.Foldout(group.isExpanded,
                        FragmentRecipeCheck.Label(i, name.stringValue) + state, true);
                    if (!group.isExpanded) continue;
                    DrawProperty(name);
                    DrawProperty(enabled);
                    using (new EditorGUI.DisabledScope(!enabled.boolValue))
                    {
                        EditorGUILayout.PropertyField(optional, new GUIContent("Optional",
                            "Skip this group if capacity runs out. Invalid settings still block playback."));
                        DrawGroup(group);
                    }
                    if (GUILayout.Button("Remove Group", EditorStyles.miniButton))
                    {
                        groups.DeleteArrayElementAtIndex(i);
                        break;
                    }
                }
            }
        }

        internal static SerializedProperty AddGroup(SerializedProperty groups)
        {
            int index = groups.arraySize++;
            var group = groups.GetArrayElementAtIndex(index);
            group.boxedValue = new FragmentGroupSettings { Name = "" };
            group.isExpanded = true;
            return group;
        }

        private void DrawGroup(SerializedProperty group)
        {
            SerializedProperty Setting(string name) => group == null
                ? Field("_" + char.ToLowerInvariant(name[0]) + name.Substring(1))
                : group.FindPropertyRelative(name);

            var root = Setting(nameof(FragmentGroupSettings.PiecesRoot));
            var data = Setting(nameof(FragmentGroupSettings.Data));
            DrawProperty(root);
            DrawProperty(data);
            DrawBakeActions(root.objectReferenceValue as GameObject, data);

            EditorGUILayout.Space();
            var motion = Setting(nameof(FragmentGroupSettings.Motion));
            DrawMotion(motion, data.objectReferenceValue as FragmentData);
            if ((FragmentMotion)motion.intValue == FragmentMotion.PhysicsParticles)
            {
                var world = Setting(nameof(FragmentGroupSettings.ParticleWorld));
                DrawProperty(world);
                if (!world.objectReferenceValue)
                    EditorGUILayout.HelpBox("Assign a fragment particle world in the same scene to play.", MessageType.Warning);
                else
                    EditorGUILayout.HelpBox("Particle pieces do not collide with Unity rigidbodies.", MessageType.Info);
            }

            if (group == null || DrawOverride(Setting(nameof(FragmentGroupSettings.OverrideLaunch))))
            {
                DrawProperty(Setting(nameof(FragmentGroupSettings.Seed)));
                DrawProperty(Setting(nameof(FragmentGroupSettings.Direction)));
                DrawProperty(Setting(nameof(FragmentGroupSettings.Speed)));
                DrawProperty(Setting(nameof(FragmentGroupSettings.Spin)));
            }
            EditorGUILayout.Space();
            if (group == null)
                EditorGUILayout.LabelField("Lifetime", EditorStyles.boldLabel);
            if (group == null || DrawOverride(Setting(nameof(FragmentGroupSettings.OverrideLifetime))))
            {
                var hold = Setting(nameof(FragmentGroupSettings.Hold));
                DrawProperty(hold);
                if (!hold.boolValue)
                {
                    var fade = Setting(nameof(FragmentGroupSettings.Fade));
                    DrawProperty(Setting(nameof(FragmentGroupSettings.Duration)));
                    DrawProperty(fade);
                    if (fade.floatValue > 0)
                        DrawProperty(Setting(nameof(FragmentGroupSettings.FadeCurve)));
                }
            }

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Pool", EditorStyles.boldLabel);
            DrawProperty(Setting(nameof(FragmentGroupSettings.Prewarm)));
            DrawProperty(Setting(nameof(FragmentGroupSettings.Retained)));
            DrawProperty(Setting(nameof(FragmentGroupSettings.Capacity)));
        }

        private static bool DrawOverride(SerializedProperty property)
        {
            EditorGUILayout.PropertyField(property, new GUIContent(property.displayName, "Inherit from the primary group when off."));
            return property.boolValue;
        }

        private void DrawBakeActions(GameObject root, SerializedProperty field)
        {
            var data = field.objectReferenceValue as FragmentData;
            var source = targetObject.Source;
            if (data)
                EditorGUILayout.LabelField($"{data.PieceCount} pieces    /    revision {data.Version}", EditorStyles.miniLabel);
            using (new EditorGUI.DisabledScope(EditorApplication.isPlayingOrWillChangePlaymode))
            using (new EditorGUILayout.HorizontalScope())
            {
                using (new EditorGUI.DisabledScope(!source || !root))
                    if (GUILayout.Button(data ? "Rebuild…" : "Bake…"))
                        Bake(field, source, root, data);
                using (new EditorGUI.DisabledScope(!data || !source || !root))
                    if (GUILayout.Button("Check"))
                        ResetPreview();
                using (new EditorGUI.DisabledScope(!data || FragmentBaker.GeneratedAssets(data).Length == 0))
                    if (GUILayout.Button("Clear…"))
                        Clear(data);
            }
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
            ResetPreview();
        }

        private void DrawMotion(SerializedProperty field, FragmentData data)
        {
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

        private void Bake(SerializedProperty field, Component source, GameObject root, FragmentData current)
        {
            string path = current ? AssetDatabase.GetAssetPath(current) : null;
            if (path.IsEmpty())
            {
                path = EditorUtility.SaveFilePanelInProject("Bake fragment data",
                    AssetDatabaseEx.RemoveInvalidFileNameChars(source.name + " " + root.name) + " Fragments", "asset", "Save the pre-cut group.");
                if (path.IsEmpty())
                    return;
            }
            var previous = AssetDatabase.LoadAssetAtPath<FragmentData>(path);
            if (previous && !EditorUtility.DisplayDialog("Rebuild shared fragment data",
                $"{path}\n{previous.PieceCount} pieces → {root.transform.childCount} pieces\n" +
                "Every group using this data will use the new template.\n" +
                string.Join("\n", OpenReferences(previous)), "Rebuild", "Cancel"))
                return;
            try
            {
                Restore();
                BakeInto(field, source, root, path);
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

        internal static void BakeInto(SerializedProperty field, Component source, GameObject root, string path)
        {
            var serialized = field.serializedObject;
            string propertyPath = field.propertyPath;
            var baked = FragmentBaker.Bake(source, root, path);
            serialized.FindProperty(propertyPath).objectReferenceValue = baked;
            serialized.ApplyModifiedProperties();
        }

        internal static IEnumerable<string> OpenReferences(FragmentData data)
        {
            foreach (var effect in ObjectUtility.FindObjects<FragmentEffect>())
            foreach (var group in FragmentRecipeCheck.Groups(effect, includeDisabled: true))
                if (group.Data == data)
                    yield return $"{effect.gameObject.scene.name} / {effect.transform.GetHierarchyPath()} " +
                        $"[{effect.transform.GetSiblingIndex()}] / {group.Label}";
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
            users.UnionWith(OpenReferences(data));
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
