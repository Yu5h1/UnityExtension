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
    public sealed partial class FragmentEffectEditor : Editor<FragmentEffect>
    {
        private FragmentPreview _preview;
        private string _issue;
        private string _stale;
        private string _validation;
        private bool _checkInputs = true;
        private GameObject _chooseFrom;
        private bool _cutExpanded;
        private FragmentPreview _cutPreview;
        private float _separation = .3f, _rotation;
        private readonly Dictionary<string, Vector2Int> _grids = new();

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
            ClearCut();
            Restore();
            base.OnDisable();
        }

        private void PlayModeChanged(PlayModeStateChange _) => ResetPreview();

        private void ResetPreview()
        {
            ClearCut();
            Restore();
            Invalidate();
        }

        private void ClearCut()
        {
            _cutPreview?.Dispose();
            _cutPreview = null;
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
            var adapter = FragmentSourceResolver.Resolve(Field("_source").objectReferenceValue);
            var surface = adapter as IFragmentSurface;
            if (surface != null)
            {
                if (surface.NeedsElementName) DrawProperty(Field("_elementName"));
                DrawProperty(Field("_unscaledUI"));
                EditorGUILayout.HelpBox("UI motion uses local units per second. Hits use normalized image coordinates.", MessageType.Info);
            }
            if (!EditorApplication.isPlayingOrWillChangePlaymode && adapter?.Raw is Renderer renderer &&
                FragmentCutAuthoring.CanCut(renderer))
                DrawGeometryCut(renderer);
            var groups = Field("_additionalGroups");
            EditorGUILayout.Space();
            EditorGUILayout.LabelField(groups.arraySize == 0 ? "Fragmentation" : "Primary group", EditorStyles.boldLabel);
            DrawGroup(null, surface);
            DrawAdditionalGroups(groups, surface);
            if (groups.arraySize != 0)
                EditorGUILayout.LabelField("All groups", EditorStyles.boldLabel);
            if (surface == null) DrawProperty(Field("_bodyBudget"));
            if (GUILayout.Button("Add Group", EditorStyles.miniButton))
            {
                var added = AddGroup(groups);
                if (surface != null || adapter?.Raw is SkinnedMeshRenderer)
                    added.FindPropertyRelative(nameof(FragmentGroupSettings.Motion)).intValue = (int)FragmentMotion.Procedural;
            }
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
            if (_stale.IsEmpty() && _validation.IsEmpty() && surface == null)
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

        private void DrawAdditionalGroups(SerializedProperty groups, IFragmentSurface surface)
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
                        DrawGroup(group, surface);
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

        private void DrawGroup(SerializedProperty group, IFragmentSurface surface)
        {
            SerializedProperty Setting(string name) => group == null
                ? Field("_" + char.ToLowerInvariant(name[0]) + name.Substring(1))
                : group.FindPropertyRelative(name);

            var root = Setting(nameof(FragmentGroupSettings.PiecesRoot));
            var data = Setting(nameof(FragmentGroupSettings.Data));
            var motion = Setting(nameof(FragmentGroupSettings.Motion));
            if (surface == null) DrawProperty(root);
            DrawProperty(data);
            if (surface == null) DrawBakeActions(root.objectReferenceValue as GameObject, data);
            else DrawGrid(data, motion);

            EditorGUILayout.Space();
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

        private void DrawGrid(SerializedProperty field, SerializedProperty motion)
        {
            var data = field.objectReferenceValue as FragmentData;
            bool baked = data && data.IsSurface;
            string key = field.propertyPath + (data ? AssetDatabase.GetAssetPath(data) : "");
            if (!_grids.TryGetValue(key, out var size)) size = baked ? data.Grid : new Vector2Int(4, 3);
            size = EditorGUILayout.Vector2IntField("Grid (columns, rows)", size);
            _grids[key] = size;
            if (size.x < 1 || size.y < 1 || (long)size.x * size.y > 1024)
            {
                EditorGUILayout.HelpBox("Use positive dimensions with up to 1024 pieces.", MessageType.Warning);
                return;
            }
            var rect = GUILayoutUtility.GetRect(1f, 72f, GUILayout.ExpandWidth(true));
            if (Event.current.type == EventType.Repaint)
            {
                EditorGUI.DrawRect(rect, new Color(0.16f, 0.18f, 0.21f));
                float w = rect.width / size.x, h = rect.height / size.y;
                for (int y = 0; y < size.y; ++y)
                for (int x = 0; x < size.x; ++x)
                    EditorGUI.DrawRect(new Rect(rect.x + x * w, rect.y + y * h, w * 0.93f, h * 0.92f),
                        new Color(0.35f, 0.66f, 0.77f, ((x + y) & 1) == 0 ? 0.8f : 0.65f));
            }
            EditorGUILayout.LabelField($"{size.x * size.y} cells · live image and mask sampled in Play Mode", EditorStyles.miniLabel);
            if (baked && size != data.Grid)
                EditorGUILayout.HelpBox("Grid changes are pending. Playback uses the saved grid.", MessageType.Warning);
            using (new EditorGUI.DisabledScope(EditorApplication.isPlayingOrWillChangePlaymode))
            {
                if (!GUILayout.Button(baked ? "Rebuild Grid…" : "Bake Grid…")) return;
                var source = Field("_source").objectReferenceValue as Component;
                string path = baked ? AssetDatabase.GetAssetPath(data) : null;
                if (path.IsEmpty())
                {
                    path = EditorUtility.SaveFilePanelInProject("Bake UI grid", "Fragment Grid", "asset", "Save a new UI grid.");
                    if (path.IsEmpty()) return;
                    if (AssetDatabase.LoadMainAssetAtPath(path))
                    {
                        _issue = "Choose a new path. Existing assets are preserved.";
                        return;
                    }
                }
                else if (!EditorUtility.DisplayDialog("Rebuild shared grid",
                    "All groups using this grid will change.\n" + string.Join("\n", OpenReferences(data)),
                    "Rebuild", "Cancel")) return;
                try
                {
                    var grid = BakeGrid(source, size, path, baked ? data : null);
                    field.objectReferenceValue = grid;
                    motion.intValue = (int)FragmentMotion.Procedural;
                    serializedObject.ApplyModifiedProperties();
                    _issue = null;
                    ResetPreview();
                }
                catch (Exception error) { _issue = error.Message; }
                GUIUtility.ExitGUI();
            }
        }

        internal static FragmentData BakeGrid(Component source, Vector2Int size, string path, FragmentData current)
        {
            if (!path.StartsWith("Assets/", StringComparison.Ordinal) || !path.EndsWith(".asset", StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("Save the grid in an asset under Assets.");
            if (current && (!current.IsSurface || AssetDatabase.GetAssetPath(current) != path) ||
                !current && AssetDatabase.LoadMainAssetAtPath(path))
                throw new InvalidOperationException("Only the assigned UI grid can be rebuilt.");
            var grid = current ? current : ScriptableObject.CreateInstance<FragmentData>();
            try
            {
                if (current) Undo.RecordObject(current, "Rebuild fragment grid");
                grid.ConfigureSurface(source, size.x, size.y);
                if (!current) AssetDatabase.CreateAsset(grid, path);
                else EditorUtility.SetDirty(grid);
                AssetDatabase.SaveAssetIfDirty(grid);
                return grid;
            }
            catch
            {
                if (!current && !EditorUtility.IsPersistent(grid)) DestroyImmediate(grid);
                throw;
            }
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

        private void DrawGeometryCut(Renderer renderer)
        {
            _cutExpanded = EditorGUILayout.Foldout(_cutExpanded, "Cut by Geometry", true);
            if (!_cutExpanded)
            {
                ClearCut();
                return;
            }
            var method = Field("_cutMethod");
            var count = Field("_cutPieces");
            var seed = Field("_cutSeed");
            var interior = Field("_cutInterior");
            EditorGUILayout.PropertyField(method, new GUIContent("Method"));
            bool voronoi = method.intValue == (int)FragmentCutMethod.Voronoi;
            EditorGUILayout.HelpBox("Use a closed, readable mesh. Separate shells can increase the final count. " +
                (voronoi ? "Cut Seed controls irregular cells independently of launch motion."
                         : "Each shell is sliced by parallel planes."), MessageType.Info);
            EditorGUILayout.PropertyField(count, new GUIContent("Target Pieces"));
            if (voronoi) EditorGUILayout.PropertyField(seed);
            EditorGUILayout.PropertyField(interior, new GUIContent("Interior Material"));
            if (voronoi) DrawDensity();
            if (targetObject.Variants.Length > 0)
                EditorGUILayout.PropertyField(Field("_variants"), new GUIContent("Baked Variants"), true);
            using var disabled = new EditorGUI.DisabledScope(!interior.objectReferenceValue || serializedObject.isEditingMultipleObjects);
            if (GUILayout.Button(_cutPreview == null ? "Preview Cut" : "Close Cut Preview"))
            {
                if (_cutPreview != null) ClearCut();
                else
                {
                    if (serializedObject.ApplyModifiedProperties()) ResetPreview();
                    try
                    {
                        _cutPreview = new FragmentPreview(renderer, (Material)interior.objectReferenceValue,
                            PreviewCount(voronoi, count.intValue), (FragmentCutMethod)method.intValue, seed.intValue,
                            PreviewDensity(voronoi));
                        _cutPreview.ArrangeCut(_separation, _rotation);
                        _issue = null;
                    }
                    catch (Exception e) { ClearCut(); _issue = e.Message; }
                }
            }
            if (_cutPreview != null)
            {
                EditorGUILayout.LabelField($"Source mesh   /   {_cutPreview.Root.childCount} pieces", EditorStyles.miniLabel);
                _cutPreview.Draw(GUILayoutUtility.GetRect(1, 200, GUILayout.ExpandWidth(true)));
                EditorGUI.BeginChangeCheck();
                _separation = EditorGUILayout.Slider("Separation", _separation, 0f, 1f);
                _rotation = EditorGUILayout.Slider("Rotation", _rotation, -180f, 180f);
                if (EditorGUI.EndChangeCheck()) _cutPreview.ArrangeCut(_separation, _rotation);
            }
            if (voronoi && DrawVariantBake(renderer)) return;
            if (!GUILayout.Button("Cut and Bake Two Groups")) return;
            serializedObject.ApplyModifiedProperties();
            if ((targetObject.Data || targetObject.PiecesRoot || targetObject.AdditionalGroups.Length != 0) &&
                !EditorUtility.DisplayDialog("Replace fragment groups?",
                    "Use two new Rigidbody groups on this effect. Existing assets will remain on disk.",
                    "Replace groups", "Cancel")) return;
            try
            {
                CutAndAssign(renderer, (Material)interior.objectReferenceValue, count.intValue, "Assets",
                    (FragmentCutMethod)method.intValue, seed.intValue, targetObject.CutDensity);
                _issue = null;
                _cutExpanded = false;
                Invalidate();
                EditorGUIUtility.PingObject(targetObject.Data);
            }
            catch (Exception e) { _issue = e.Message; }
        }

        /// <summary>Persist both groups before changing references. Preserve any explicit adapter on the source.</summary>
        internal void CutAndAssign(Renderer renderer, Material interior, int count, string folder,
            FragmentCutMethod method = FragmentCutMethod.Parallel, int seed = 1, FragmentDensity density = default)
        {
            ClearCut();
            Restore();
            var groups = FragmentCutAuthoring.Bake(renderer, interior, count, folder, method, seed, density);
            Undo.RecordObject(targetObject, "Assign geometric fragment groups");
            targetObject.SetCutRecipe(method, count, seed, interior);
            targetObject.Data = groups[0].Data;
            targetObject.Motion = groups[0].Motion;
            targetObject.PiecesRoot = groups[0].PiecesRoot;
            groups[1].ParticleWorld = targetObject.ParticleWorld;
            targetObject.AdditionalGroups = new[] { groups[1] };
            serializedObject.Update();
            var budget = Field("_bodyBudget");
            budget.intValue = Math.Max(budget.intValue, groups[0].Data.PieceCount + groups[1].Data.PieceCount);
            serializedObject.ApplyModifiedProperties();
            if (PrefabUtility.IsPartOfPrefabInstance(targetObject))
                PrefabUtility.RecordPrefabInstancePropertyModifications(targetObject);
            EditorUtility.SetDirty(targetObject);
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
            using (new EditorGUI.DisabledScope(!data || (!data.Template && !data.IsSurface)))
            {
                if (!data || (!data.Template && !data.IsSurface))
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
                if (FragmentSourceResolver.Resolve(source)?.Raw is SkinnedMeshRenderer)
                {
                    var motion = field.propertyPath == "_data" ? "_motion" :
                        field.propertyPath.Substring(0, field.propertyPath.LastIndexOf('.') + 1) + nameof(FragmentGroupSettings.Motion);
                    var baked = Field(field.propertyPath).objectReferenceValue as FragmentData;
                    var selection = Field(motion);
                    if (baked && !baked.Supports((FragmentMotion)selection.intValue))
                        selection.intValue = (int)(baked.Supports(FragmentMotion.Physics3D)
                            ? FragmentMotion.Physics3D : FragmentMotion.Procedural);
                    serializedObject.ApplyModifiedProperties();
                }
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
