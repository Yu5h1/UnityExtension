// Shared inspector and scene controls use the renderer's undeformed local space for both mesh types.
using System;
using UnityEditor;
using UnityEngine;

namespace Yu5h1Lib.EditorExtension
{
    public sealed partial class FragmentEffectEditor
    {
        private int _centerIndex = -1;

        private void DrawDensity()
        {
            var density = Field("_cutDensity");
            var distribution = density.FindPropertyRelative("Distribution");
            EditorGUILayout.PropertyField(distribution);
            bool radial = distribution.intValue == (int)FragmentDistribution.Radial;
            EditorGUILayout.PropertyField(density.FindPropertyRelative("MinSpacing"));
            if (!radial)
            {
                _centerIndex = -1;
                return;
            }
            EditorGUILayout.PropertyField(density.FindPropertyRelative("Radius"));
            EditorGUILayout.PropertyField(density.FindPropertyRelative("Concentration"));
            EditorGUILayout.PropertyField(density.FindPropertyRelative("Falloff"));
            EditorGUILayout.PropertyField(density.FindPropertyRelative("Center"), new GUIContent("Single Cut Center"));
            var centers = Field("_cutCenters");
            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Impact Variants", EditorStyles.boldLabel);
            EditorGUILayout.HelpBox("Add centers in source mesh space. Select a center to move it in the Scene view or preview its cut. " +
                "Single Cut uses Target Pieces. Variants use Pieces per Variant.", MessageType.Info);
            EditorGUILayout.PropertyField(Field("_variantPieces"), new GUIContent("Pieces per Variant"));
            EditorGUILayout.PropertyField(centers, new GUIContent("Impact Centers"), true);
            if (GUILayout.Button("Add Center at Single Cut Center"))
            {
                int last = centers.arraySize++;
                centers.GetArrayElementAtIndex(last).vector3Value = density.FindPropertyRelative("Center").vector3Value;
                centers.isExpanded = true;
                _centerIndex = last;
            }
            if (_centerIndex >= centers.arraySize) _centerIndex = -1;
            var choices = new string[centers.arraySize + 1];
            choices[0] = "Single Cut";
            for (int i = 1; i < choices.Length; i++) choices[i] = $"Impact {i}";
            int selection = EditorGUILayout.Popup("Edit / Preview", _centerIndex + 1, choices) - 1;
            if (_centerIndex != selection)
            {
                ClearCut();
                _centerIndex = selection;
                SceneView.RepaintAll();
            }
            if (!GUILayout.Button("Snap Selected Center to Surface")) return;
            var position = selection < 0 ? density.FindPropertyRelative("Center") : centers.GetArrayElementAtIndex(selection);
            try
            {
                var adapter = FragmentSourceResolver.Resolve(targetObject.Source) as IFragmentSource;
                position.vector3Value = FragmentEffect.ProjectCutCenter(adapter?.Asset as Mesh, position.vector3Value);
                _issue = null;
                SceneView.RepaintAll();
            }
            catch (ArgumentException error) { _issue = error.Message; }
        }

        private bool EditingCenter(bool voronoi) => voronoi &&
            targetObject.CutDensity.Distribution == FragmentDistribution.Radial &&
            (uint)_centerIndex < targetObject.CutCenters.Length;

        private int PreviewCount(bool voronoi, int count) => EditingCenter(voronoi) ? targetObject.VariantPieces : count;

        private FragmentDensity PreviewDensity(bool voronoi)
        {
            var density = targetObject.CutDensity;
            if (EditingCenter(voronoi)) density.Center = targetObject.CutCenters[_centerIndex];
            return density;
        }

        private void OnSceneGUI()
        {
            if (!_cutExpanded || EditorApplication.isPlayingOrWillChangePlaymode || serializedObject.isEditingMultipleObjects ||
                FragmentSourceResolver.Resolve(targetObject.Source)?.Raw is not Renderer source ||
                !FragmentCutAuthoring.CanCut(source)) return;
            serializedObject.Update();
            var density = Field("_cutDensity");
            if (Field("_cutMethod").intValue != (int)FragmentCutMethod.Voronoi ||
                density.FindPropertyRelative("Distribution").intValue != (int)FragmentDistribution.Radial) return;
            var point = EditingCenter(true) ? Field("_cutCenters").GetArrayElementAtIndex(_centerIndex) :
                density.FindPropertyRelative("Center");
            var radius = density.FindPropertyRelative("Radius");
            using var frame = new Handles.DrawingScope(new Color(.15f, .93f, .8f), source.transform.localToWorldMatrix);
            foreach (var p in targetObject.CutCenters)
                Handles.DrawWireDisc(p, Vector3.up, Mathf.Max(.005f, radius.floatValue * .05f));
            EditorGUI.BeginChangeCheck();
            Vector3 center = Handles.PositionHandle(point.vector3Value, Quaternion.identity);
            float range = Handles.RadiusHandle(Quaternion.identity, center, radius.floatValue);
            if (!EditorGUI.EndChangeCheck()) return;
            point.vector3Value = center;
            radius.floatValue = Mathf.Max(.00001f, range);
            if (serializedObject.ApplyModifiedProperties()) ResetPreview();
        }

        private bool DrawVariantBake(Renderer renderer)
        {
            if (Field("_cutDensity").FindPropertyRelative("Distribution").intValue != (int)FragmentDistribution.Radial ||
                Field("_cutCenters").arraySize == 0) return false;
            bool available = targetObject.Data && targetObject.AdditionalGroups.Length == 1 &&
                targetObject.AdditionalGroups[0] is { Enabled: true, Optional: false } detail && detail.Data;
            if (!available)
            {
                EditorGUILayout.HelpBox("Bake the two regular groups first. Impact variants reuse their physics settings.", MessageType.Info);
                return false;
            }
            if (!GUILayout.Button("Bake Impact Variants")) return false;
            serializedObject.ApplyModifiedProperties();
            if (targetObject.Variants.Length > 0 && !EditorUtility.DisplayDialog("Replace impact variants?",
                "Assign a new set of cuts. The regular groups and existing assets will remain.", "Replace", "Cancel")) return true;
            try
            {
                BakeImpactSet(renderer, (Material)Field("_cutInterior").objectReferenceValue, "Assets", Field("_cutSeed").intValue);
                _issue = null;
                EditorGUIUtility.PingObject(targetObject.Variants[0].Main);
            }
            catch (Exception ex) { _issue = ex.Message; }
            return true;
        }

        internal void BakeImpactSet(Renderer renderer, Material interior, string folder, int seed)
        {
            ClearCut();
            Restore();
            var variants = FragmentCutAuthoring.BakeVariants(renderer, interior, targetObject.VariantPieces, folder,
                seed, targetObject.CutDensity, targetObject.CutCenters);
            Undo.RecordObject(targetObject, "Assign impact variants");
            targetObject.Variants = variants;
            serializedObject.Update();
            var budget = Field("_bodyBudget");
            foreach (var pair in variants)
                budget.intValue = Math.Max(budget.intValue, pair.Main.PieceCount + pair.Detail.PieceCount);
            serializedObject.ApplyModifiedProperties();
            if (PrefabUtility.IsPartOfPrefabInstance(targetObject))
                PrefabUtility.RecordPrefabInstancePropertyModifications(targetObject);
            EditorUtility.SetDirty(targetObject);
            Invalidate();
        }
    }
}
