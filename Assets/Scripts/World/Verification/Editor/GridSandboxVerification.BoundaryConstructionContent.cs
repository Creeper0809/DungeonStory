using System;
using DungeonStory.World.Content;
using DungeonStory.World.Spatial;
using UnityEditor;
using UnityEngine;

namespace DungeonStory.World.Editor
{
    public static partial class GridSandboxVerification
    {
        public static void EnsureBoundaryConstructionContent()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidOperationException("Leave Play before authoring boundary construction.");
            EnsureBoundaryCatalog("Assets/Settings/World/Demo/DemoCatalog.asset", "Assets/Settings/World/Demo");
            EnsureBoundaryCatalog("Assets/Settings/World/SandboxContent/WorldCatalog.asset", "Assets/Settings/World/SandboxContent");
            AssetDatabase.SaveAssets();
            Legacy.LegacyBoundaryPhysicsAuthoring.Apply();
            Legacy.LegacyBoundaryDurabilityAuthoring.Apply();
        }

        private static void EnsureBoundaryCatalog(string path, string parent)
        {
            var catalog = AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>(path);
            if (!catalog) throw new InvalidOperationException("Missing world catalog: " + path);
            using var edit = new SerializedObject(catalog);
            var entries = edit.FindProperty("boundaryConstruction") ??
                throw new InvalidOperationException("Missing boundary construction catalog field: " + path);
            var items = edit.FindProperty("items");
            WorldItemSO FindItem(string id)
            {
                WorldItemSO found = null;
                for (int i = 0; i < items.arraySize; i++)
                    if (items.GetArrayElementAtIndex(i).objectReferenceValue is WorldItemSO item && item.Id == id)
                    {
                        if (found) throw new InvalidOperationException("Duplicate registered material: " + id + " in " + path);
                        found = item;
                    }
                return found ? found : throw new InvalidOperationException("Missing registered material: " + id + " in " + path);
            }
            var stone = FindItem("stone"); var wood = FindItem("wood");
            string folder = parent + "/BoundaryConstruction";
            if (!AssetDatabase.IsValidFolder(folder)) AssetDatabase.CreateFolder(parent, "BoundaryConstruction");
            AddBoundaryContent(entries, folder, "stone-wall", "돌벽", BoundaryKind.Wall, stone, 1);
            AddBoundaryContent(entries, folder, "stone-floor", "돌바닥", BoundaryKind.Floor, stone, 1);
            AddBoundaryContent(entries, folder, "wood-roof", "나무 지붕", BoundaryKind.Roof, wood, 1);
            AddBoundaryContent(entries, folder, "wood-door", "나무 문", BoundaryKind.ClosedDoor, wood, 2);
            edit.ApplyModifiedPropertiesWithoutUndo();
        }

        private static void AddBoundaryContent(SerializedProperty entries, string folder, string id,
            string label, BoundaryKind kind, WorldItemSO material, int units)
        {
            for (int i = 0; i < entries.arraySize; i++)
                if (entries.GetArrayElementAtIndex(i).objectReferenceValue is BoundaryConstructionSO registered)
                {
                    using var existing = new SerializedObject(registered);
                    if (existing.FindProperty("id").stringValue == "boundary:" + id) return;
                }
            string stagePath = folder + "/" + id + " stage.asset";
            var stage = AssetDatabase.LoadAssetAtPath<ConstructionStageSO>(stagePath);
            if (!stage)
            {
                stage = ScriptableObject.CreateInstance<ConstructionStageSO>();
                AssetDatabase.CreateAsset(stage, stagePath);
                using var stageEdit = new SerializedObject(stage);
                stageEdit.FindProperty("id").stringValue = "boundary-stage:" + id;
                stageEdit.FindProperty("seconds").floatValue = 1.5f;
                var materials = stageEdit.FindProperty("materials"); materials.arraySize = 1;
                materials.GetArrayElementAtIndex(0).FindPropertyRelative("item").objectReferenceValue = material;
                materials.GetArrayElementAtIndex(0).FindPropertyRelative("units").intValue = units;
                stageEdit.FindProperty("requiredSkills").arraySize = 0;
                stageEdit.ApplyModifiedPropertiesWithoutUndo();
            }
            string definitionPath = folder + "/" + id + ".asset";
            var definition = AssetDatabase.LoadAssetAtPath<BoundaryConstructionSO>(definitionPath);
            if (!definition)
            {
                definition = ScriptableObject.CreateInstance<BoundaryConstructionSO>();
                AssetDatabase.CreateAsset(definition, definitionPath);
                using var definitionEdit = new SerializedObject(definition);
                definitionEdit.FindProperty("id").stringValue = "boundary:" + id;
                definitionEdit.FindProperty("displayName").stringValue = label;
                definitionEdit.FindProperty("kind").intValue = (int)kind;
                var stages = definitionEdit.FindProperty("stages"); stages.arraySize = 1;
                stages.GetArrayElementAtIndex(0).objectReferenceValue = stage;
                definitionEdit.ApplyModifiedPropertiesWithoutUndo();
            }
            for (int i = 0; i < entries.arraySize; i++)
                if (entries.GetArrayElementAtIndex(i).objectReferenceValue == definition) return;
            entries.GetArrayElementAtIndex(entries.arraySize++).objectReferenceValue = definition;
        }
    }
}
