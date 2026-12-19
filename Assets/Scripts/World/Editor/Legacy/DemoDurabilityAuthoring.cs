using System;
using System.Collections.Generic;
using DungeonStory.World.Content;
using DungeonStory.World.Industry;
using UnityEditor;
using UnityEngine;

namespace DungeonStory.World.Editor
{
    public static class DemoDurabilityAuthoring
    {
        [MenuItem("DungeonStory/Demo/Install Frame Materials")]
        public static void InstallFrames()
        {
            var catalog = AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>("Assets/Settings/World/Demo/DemoCatalog.asset");
            if (!catalog || EditorUtility.IsDirty(catalog)) throw new InvalidOperationException("Missing or unsaved demo catalog.");
            using var data = new SerializedObject(catalog);
            var defaults = data.FindProperty("facilityDurability");
            var groups = defaults.FindPropertyRelative("frames");
            if (groups.arraySize != 0) return;
            var materials = defaults.FindPropertyRelative("materials");
            var items = new Dictionary<string, WorldItemSO>();
            for (int i = 0; i < materials.arraySize; i++)
            {
                var entry = materials.GetArrayElementAtIndex(i);
                var item = (WorldItemSO)entry.FindPropertyRelative("item").objectReferenceValue;
                var (finish, work) = item.Id switch
                {
                    "wood" => (FacilityFrameStyle.Timber, 1d),
                    "stone" => (FacilityFrameStyle.Masonry, 1.5d),
                    "ingot" => (FacilityFrameStyle.Metal, 2d),
                    _ => throw new InvalidOperationException("Unknown frame material: " + item.Id)
                };
                items.Add(item.Id, item);
                entry.FindPropertyRelative("finish").intValue = (int)finish;
                entry.FindPropertyRelative("workFactor").doubleValue = work;
            }
            var facilities = data.FindProperty("facilities");
            var targets = new Dictionary<string, FacilityBlueprintSO>();
            for (int i = 0; i < facilities.arraySize; i++)
            {
                var blueprint = (FacilityBlueprintSO)facilities.GetArrayElementAtIndex(i).objectReferenceValue;
                targets.Add(blueprint.Id, blueprint);
            }
            groups.arraySize = 3;
            // All non-frame costs, including pre-existing stone and metal parts, stay intact.
            Group(0, "wood", 0, "commons-table", "smelting-kiln", "wood-generator", "watch-turret", "burst-turret",
                "room-guard", "entry-trap", "shock-plate", "room-discharge-trap", "bed", "double-bed", "toilet",
                "shop-shelf", "shop-checkout", "prison-workshop", "medical-bed", "staffed-smelting-kiln",
                "unattended-buffet", "research-bench", "burst-entry-trap", "blacksmith-workbench", "tailoring-workbench",
                "mushroom-bed", "soil-planter", "quest:dining-table", "quest:furnishing-bench", "demo-start-storage",
                "demo-commons-table", "medicine-cabinet", "generator", "lamp", "heater", "smoke-emitter", "source-tank",
                "tank", "warehouse", "ejector", "processor", "table", "banquet-table", "equipment-rack", "wash-tub",
                "sealed-waste-bin", "compost-bin", "stonecutter", "fishing-stand");
            // These devices have only one item in the original bill. Reserve one unit for the mechanism.
            Group(1, "wood", 1, "irrigated-planter", "room-cooler", "food-disposal", "demo-terrain-pump",
                "demo-site-extractor", "shore-water-collector", "water-boiling-stove", "water-purifier",
                "drainage-pump", "drainage-outlet", "sewage-treatment", "treated-water-outlet", "groundwater-pump");
            Group(2, "stone", 0, "drinking-tank", "washbasin", "flush-toilet", "shower");
            data.ApplyModifiedPropertiesWithoutUndo();
            AssetDatabase.SaveAssetIfDirty(catalog);

            void Group(int index, string source, int fixedUnits, params string[] ids)
            {
                var group = groups.GetArrayElementAtIndex(index);
                group.FindPropertyRelative("source").objectReferenceValue = items[source];
                group.FindPropertyRelative("fixedUnits").intValue = fixedUnits;
                var choices = group.FindPropertyRelative("choices");
                choices.arraySize = 3;
                choices.GetArrayElementAtIndex(0).objectReferenceValue = items["wood"];
                choices.GetArrayElementAtIndex(1).objectReferenceValue = items["stone"];
                choices.GetArrayElementAtIndex(2).objectReferenceValue = items["ingot"];
                var members = group.FindPropertyRelative("facilities");
                members.arraySize = ids.Length;
                for (int i = 0; i < ids.Length; i++)
                    members.GetArrayElementAtIndex(i).objectReferenceValue = targets[ids[i]];
            }
        }

        [MenuItem("DungeonStory/Demo/Install Facility Durability")]
        public static void Install()
        {
            const string root = "Assets/Settings/World/";
            var catalog = AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>(root + "Demo/DemoCatalog.asset");
            if (!catalog || EditorUtility.IsDirty(catalog)) throw new InvalidOperationException("Missing or unsaved demo catalog.");
            using var data = new SerializedObject(catalog);
            var defaults = data.FindProperty("facilityDurability");
            var enabled = defaults.FindPropertyRelative("enabled");
            if (enabled.boolValue) return;
            var materials = defaults.FindPropertyRelative("materials");
            if (materials.arraySize != 0) throw new InvalidOperationException("Existing building materials need review.");
            var wood = AssetDatabase.LoadAssetAtPath<ScriptableObject>(root + "SandboxContent/Fire/Wood combustion.asset");
            if (!wood) throw new InvalidOperationException("Missing wood combustion profile.");
            materials.arraySize = 3;
            Set(0, "Wood", 10, wood);
            Set(1, "Stone", 20, null);
            Set(2, "Ingot", 30, null);
            enabled.boolValue = true;
            data.ApplyModifiedPropertiesWithoutUndo();
            AssetDatabase.SaveAssetIfDirty(catalog);

            void Set(int index, string asset, int points, ScriptableObject combustion)
            {
                var item = AssetDatabase.LoadAssetAtPath<WorldItemSO>(root + "SandboxContent/" + asset + ".asset");
                if (!item) throw new InvalidOperationException("Missing building material: " + asset);
                var row = materials.GetArrayElementAtIndex(index);
                row.FindPropertyRelative("item").objectReferenceValue = item;
                row.FindPropertyRelative("pointsPerUnit").intValue = points;
                row.FindPropertyRelative("combustion").objectReferenceValue = combustion;
            }
        }
    }
}
