using System;
using DungeonStory.World.Content;
using UnityEditor;

namespace DungeonStory.World.Editor
{
    // Explicit upgrade for the legacy items still registered in the demo, including two shared weapon inputs.
    internal static class StockDisplayNameAuthoring
    {
        internal static void Apply()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) throw new InvalidOperationException("Leave Play before authoring.");
            var edits = new[]
            {
                (id: "meal", before: "", after: "식사"),
                (id: "crate", before: "", after: "상자"),
                (id: "material:lumber", before: "목재", after: "무기용 목재"),
                (id: "material:iron-ingot", before: "철괴", after: "무기용 철괴")
            };
            var catalog = AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>("Assets/Settings/World/Demo/DemoCatalog.asset");
            using var definition = new SerializedObject(catalog);
            var items = definition.FindProperty("items");
            var targets = new WorldItemSO[edits.Length];
            for (int i = 0; i < edits.Length; ++i)
            {
                var edit = edits[i];
                for (int j = 0; j < items.arraySize; ++j)
                {
                    var item = items.GetArrayElementAtIndex(j).objectReferenceValue as WorldItemSO;
                    if (!item || item.Id != edit.id) continue;
                    if (targets[i] || EditorUtility.IsDirty(item)) throw new InvalidOperationException("Duplicate or modified " + edit.id);
                    using var data = new SerializedObject(item);
                    string current = data.FindProperty("displayName").stringValue;
                    if (current != edit.before && current != edit.after) throw new InvalidOperationException("Unexpected label for " + edit.id);
                    targets[i] = item;
                }
                if (!targets[i]) throw new InvalidOperationException("Missing item " + edit.id);
            }
            for (int i = 0; i < targets.Length; i++)
            {
                using var data = new SerializedObject(targets[i]);
                data.FindProperty("displayName").stringValue = edits[i].after;
                if (data.ApplyModifiedPropertiesWithoutUndo()) AssetDatabase.SaveAssetIfDirty(targets[i]);
            }
        }
    }
}
