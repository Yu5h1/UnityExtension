using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Yu5h1Lib.EditorExtension
{
    // A particle Trigger list takes colliders one at a time. Dropping a
    // Transform into it and choosing "Add Trigger Colliders" expands that
    // Transform into the colliders under it, so a group of kill volumes can be
    // wired in one step instead of dragging each box.
    public static class ParticleSystemMenu
    {
        private const string TriggerCollidersPath = "TriggerModule.primitives";
        private const string TriggerElementPrefix = TriggerCollidersPath + ".Array.data[";
        private const string UndoName = "Add Trigger Colliders";

        [InitializeOnLoadMethod]
        private static void Register()
        {
            EditorApplication.contextualPropertyMenu -= OnPropertyContextMenu;
            EditorApplication.contextualPropertyMenu += OnPropertyContextMenu;
        }

        private static void OnPropertyContextMenu(GenericMenu menu, SerializedProperty property)
        {
            if (property.propertyType != SerializedPropertyType.ObjectReference)
                return;

            var serializedObject = property.serializedObject;
            if (serializedObject.isEditingMultipleObjects ||
                !(serializedObject.targetObject is ParticleSystem system))
                return;

            if (!TryGetTriggerIndex(property.propertyPath, out int index))
                return;

            if (!(property.objectReferenceValue is Transform root))
                return;

            // The property is a drawing iterator that will have moved on by the
            // time the item runs, so only plain values are captured.
            menu.AddItem(new GUIContent(UndoName), false,
                () => AddTriggerColliders(system, index, root));
        }

        private static bool TryGetTriggerIndex(string path, out int index)
        {
            index = -1;
            if (!path.StartsWith(TriggerElementPrefix, StringComparison.Ordinal) ||
                !path.EndsWith("]", StringComparison.Ordinal))
                return false;

            int start = TriggerElementPrefix.Length;
            return int.TryParse(path.Substring(start, path.Length - start - 1), out index);
        }

        private static void AddTriggerColliders(ParticleSystem system, int index, Transform root)
        {
            if (system == null || root == null)
                return;

            using var serializedObject = new SerializedObject(system);
            var list = serializedObject.FindProperty(TriggerCollidersPath);

            // The list may have changed between opening the menu and choosing
            // the item; acting on a different slot would drop someone's entry.
            if (list == null || index >= list.arraySize ||
                list.GetArrayElementAtIndex(index).objectReferenceValue != root)
            {
                Debug.LogWarning(
                    $"{UndoName}: element {index} of '{system.name}' no longer holds '{root.name}'.",
                    system);
                return;
            }

            var present = new HashSet<Object>();
            for (int i = 0; i < list.arraySize; i++)
            {
                var value = list.GetArrayElementAtIndex(i).objectReferenceValue;
                if (i != index && value != null)
                    present.Add(value);
            }

            // The Transform's own colliders take its slot; its children's are
            // inserted right after. Without any own collider the slot goes away.
            var replacements = new List<Object>();
            foreach (var own in root.GetComponents<Collider>())
            {
                if (present.Add(own))
                    replacements.Add(own);
            }
            foreach (var child in root.GetComponentsInChildren<Collider>(true))
            {
                if (child.transform != root && present.Add(child))
                    replacements.Add(child);
            }

            // Clearing first matters: on an object reference, deleting a
            // non-null element only nulls it in some Unity versions.
            list.GetArrayElementAtIndex(index).objectReferenceValue = null;
            list.DeleteArrayElementAtIndex(index);

            for (int k = 0; k < replacements.Count; k++)
            {
                list.InsertArrayElementAtIndex(index + k);
                list.GetArrayElementAtIndex(index + k).objectReferenceValue = replacements[k];
            }

            int expected = list.arraySize;
            Undo.SetCurrentGroupName(UndoName);
            serializedObject.ApplyModifiedProperties();

            // If the ParticleSystem refuses an entry on write, the count read
            // back differs from what was written.
            serializedObject.Update();
            list = serializedObject.FindProperty(TriggerCollidersPath);
            if (list.arraySize != expected)
                Debug.LogWarning(
                    $"{UndoName}: wrote {expected} entries but '{system.name}' kept {list.arraySize}.",
                    system);
            else
            {
                for (int k = 0; k < replacements.Count; k++)
                {
                    var kept = list.GetArrayElementAtIndex(index + k).objectReferenceValue;
                    if (kept != replacements[k])
                        Debug.LogWarning(
                            $"{UndoName}: element {index + k} should be '{replacements[k].name}' " +
                            $"but holds '{(kept != null ? kept.name : "None")}'.",
                            system);
                }
            }

            if (replacements.Count == 0)
                Debug.LogWarning(
                    $"{UndoName}: '{root.name}' has no colliders that are not already listed; its slot was removed.",
                    system);
        }
    }
}
