using System;
using System.Collections.Generic;
using DungeonStory.World.Content;
using UnityEditor;
using UnityEngine;

namespace DungeonStory.World.Editor
{
    public static class GuerillaContainerContentAuthoring
    {
        private const string Root = "Assets/Settings/World/SandboxContent/";
        public static void Run() { Ensure(); AssetDatabase.SaveAssets(); }
        public static void Ensure()
        {
            Configure(Root + "East watch fortress.asset");
            Configure(Root + "WorldMap/Human capital.asset");
        }

        private static void Configure(string path)
        {
            var site = AssetDatabase.LoadAssetAtPath<FortressSiteSO>(path)
                ?? throw new InvalidOperationException("Missing fortress: " + path);
            using var settings = new SerializedObject(site);
            var containers = Field(settings, "containers");
            if (containers.arraySize != 0) return; // Preserve authored containers on subsequent runs.
            var ration = Field(settings, "rationItem").objectReferenceValue as WorldItemSO;
            if (!ration) throw new InvalidOperationException("Missing fortress ration: " + path);
            var equipment = new List<WorldItemSO>();
            AddRecruitment(Field(settings, "recruitmentProfile").objectReferenceValue, equipment, ration);
            var profiles = Field(settings, "recruitmentProfiles");
            for (int i = 0; i < profiles.arraySize; i++) AddRecruitment(profiles.GetArrayElementAtIndex(i).objectReferenceValue, equipment, ration);
            var economy = Field(settings, "economyProfile").objectReferenceValue;
            if (economy)
            {
                using var production = new SerializedObject(economy);
                var rows = Field(production, "production");
                for (int i = 0; i < rows.arraySize; i++)
                {
                    var outputs = rows.GetArrayElementAtIndex(i).FindPropertyRelative("outputs");
                    for (int j = 0; j < outputs.arraySize; j++)
                        Add(outputs.GetArrayElementAtIndex(j).FindPropertyRelative("item").objectReferenceValue as WorldItemSO, equipment, ration);
                }
            }
            if (equipment.Count == 0) throw new InvalidOperationException("Missing physical fortress supplies: " + path);
            CheckChest(site, 1, new Vector2Int(4, 0)); CheckChest(site, 2, new Vector2Int(5, 0));
            containers.arraySize = 2;
            Write(containers.GetArrayElementAtIndex(0), "pantry", "식량 상자", new Vector2Int(4, 0), 1, new[] { ration });
            Write(containers.GetArrayElementAtIndex(1), "armory", "군수품 상자", new Vector2Int(5, 0), 2, equipment);
            if (settings.ApplyModifiedPropertiesWithoutUndo()) EditorUtility.SetDirty(site);
        }

        private static void CheckChest(FortressSiteSO site, int index, Vector2Int cell)
        {
            if (site.Decorations.Length <= index) throw new InvalidOperationException("Missing chest decoration: " + site.name);
            var decoration = site.Decorations[index];
            if (!decoration.Sprite || decoration.Sprite.name != "Tilesetv3_561" ||
                Mathf.FloorToInt(decoration.Foot.x) != cell.x || Mathf.FloorToInt(decoration.Foot.y) != cell.y)
                throw new InvalidOperationException("Chest decoration moved; review container authoring: " + site.name);
        }
        private static void AddRecruitment(UnityEngine.Object profile, List<WorldItemSO> items, WorldItemSO ration)
        {
            if (!profile) return;
            using var settings = new SerializedObject(profile);
            Add(Field(settings, "weapon").objectReferenceValue as WorldItemSO, items, ration);
        }
        private static void Add(WorldItemSO item, List<WorldItemSO> items, WorldItemSO ration)
        {
            if (!item) throw new InvalidOperationException("Missing physical supply item.");
            if (item != ration && !items.Contains(item)) items.Add(item);
        }
        private static void Write(SerializedProperty row, string id, string label, Vector2Int cell, int decoration, IReadOnlyList<WorldItemSO> items)
        {
            row.FindPropertyRelative("id").stringValue = id;
            row.FindPropertyRelative("label").stringValue = label;
            row.FindPropertyRelative("cell").vector2IntValue = cell;
            row.FindPropertyRelative("openSeconds").floatValue = 3;
            row.FindPropertyRelative("decorationIndex").intValue = decoration;
            var refs = row.FindPropertyRelative("items"); refs.arraySize = items.Count;
            for (int i = 0; i < items.Count; i++) refs.GetArrayElementAtIndex(i).objectReferenceValue = items[i];
        }
        private static SerializedProperty Field(SerializedObject settings, string name) => settings.FindProperty(name)
            ?? throw new InvalidOperationException("Missing field: " + settings.targetObject.name + "." + name);
    }
}
