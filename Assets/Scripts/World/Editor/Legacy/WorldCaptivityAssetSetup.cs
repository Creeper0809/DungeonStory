using DungeonStory.World.Content;
using DungeonStory.World.Industry;
using DungeonStory.World.Spatial;
using UnityEditor;
using UnityEngine;
using static DungeonStory.World.Editor.WorldPassageAssetSetup;

namespace DungeonStory.World.Editor
{
    public static class WorldCaptivityAssetSetup
    {
        [MenuItem("DungeonStory/World/Install Prison Workshop")]
        public static void Install()
        {
            const string folder = "Assets/Settings/World/SandboxContent/";
            var catalog = Require<WorldContentCatalogSO>(folder + "WorldCatalog.asset");
            var stone = Require<WorldItemSO>(folder + "Stone.asset");
            var wood = Require<WorldItemSO>(folder + "Wood.asset");
            var dressed = Create<WorldItemSO>("Dressed stone", fields =>
                fields.FindProperty("id").stringValue = "dressed-stone");
            var form = Create<MonsterFormSO>("Moth warden", fields =>
            {
                fields.FindProperty("id").stringValue = "form:moth-warden";
                fields.FindProperty("tint").colorValue = new Color32(201, 115, 255, 255);
                Append(fields.FindProperty("adornments"), MothCrest(1.15f));
            });
            MigrateBundledMoth(form);
            var fins = Adornment("Swept fins",
                new MonsterAdornmentSO.Stroke { start = new Vector2(.072f, .13f), end = new Vector2(.30f, .035f), width = .075f, mirror = true, useBodyColor = true },
                new MonsterAdornmentSO.Stroke { start = new Vector2(.09f, .115f), end = new Vector2(.26f, -.10f), width = .04f, mirror = true, color = new Color32(217, 243, 105, 255) });
            var marsh = Create<MonsterFormSO>("Marsh warden", fields =>
            {
                fields.FindProperty("id").stringValue = "form:marsh-warden";
                fields.FindProperty("tint").colorValue = new Color32(64, 219, 177, 255);
                Append(fields.FindProperty("adornments"), fins);
            });
            var storage = Create<FacilityInventorySO>("Prison workshop storage", fields =>
            {
                fields.FindProperty("capacity").intValue = 24;
                fields.FindProperty("transport").intValue = (int)TransportRole.Storage;
                Append(fields.FindProperty("allowedItems"), stone);
                Append(fields.FindProperty("allowedItems"), dressed);
                WorldContentAssetSetup.Amounts(fields, "replenishmentTargets", (stone, 6));
            });
            var custody = Create<FacilityPrisonSO>("Stonecutting and custody", fields =>
            {
                fields.FindProperty("monsterForm").objectReferenceValue = form;
                WorldContentAssetSetup.Amounts(fields, "inputs", (stone, 1));
                var product = fields.FindProperty("product");
                product.FindPropertyRelative("item").objectReferenceValue = dressed;
                product.FindPropertyRelative("units").intValue = 1;
            });
            var prison = Create<FacilityBlueprintSO>("Prison workshop", fields =>
            {
                fields.FindProperty("id").stringValue = "prison-workshop";
                fields.FindProperty("layer").intValue = (int)OccupancyLayer.Structure;
                fields.FindProperty("blocksMovement").boolValue = false;
                WorldContentAssetSetup.Amounts(fields, "materials", (wood, 1), (stone, 2));
                Append(fields.FindProperty("features"), storage);
                Append(fields.FindProperty("features"), custody);
            });
            var scout = Require<InvaderBlueprintSO>(folder + "Scout invader.asset");
            using (var edit = new SerializedObject(scout))
            {
                var field = edit.FindProperty("humanTraining");
                if (!field.objectReferenceValue)
                    field.objectReferenceValue = Require<BuilderProfileSO>(folder + "Electrician.asset");
                var equipped = edit.FindProperty("equipment");
                if (equipped.arraySize == 0) Append(equipped, Require<WorldItemSO>(folder + "Longsword.asset"));
                if (edit.ApplyModifiedPropertiesWithoutUndo()) AssetDatabase.SaveAssetIfDirty(scout);
            }
            using var data = new SerializedObject(catalog);
            Append(data.FindProperty("items"), dressed);
            Append(data.FindProperty("monsterForms"), form);
            Append(data.FindProperty("monsterForms"), marsh);
            Append(data.FindProperty("facilities"), prison);
            if (data.ApplyModifiedPropertiesWithoutUndo()) AssetDatabase.SaveAssetIfDirty(catalog);
        }

        private static void MigrateBundledMoth(MonsterFormSO form)
        {
            using var fields = new SerializedObject(form);
            var scale = fields.FindProperty("legacyCrestScale");
            var parts = fields.FindProperty("adornments");
            // Keep author-edited lists and explicit removals. Compile handles unmigrated custom assets.
            if (scale.floatValue == 0 || parts.arraySize != 0 || fields.FindProperty("legacyReplacedCrest").boolValue) return;
            Append(parts, MothCrest(scale.floatValue));
            scale.floatValue = 0;
            if (fields.ApplyModifiedPropertiesWithoutUndo()) AssetDatabase.SaveAssetIfDirty(form);
        }

        private static MonsterAdornmentSO MothCrest(float scale) =>
            Adornment("Moth antennae and wings", MonsterFormSO.CreateLegacyAdornment(scale));

        private static MonsterAdornmentSO Adornment(string name, params MonsterAdornmentSO.Stroke[] strokes) =>
            Create<MonsterAdornmentSO>(name, fields =>
            {
                var list = fields.FindProperty("strokes");
                list.arraySize = strokes.Length;
                for (int i = 0; i < strokes.Length; i++)
                {
                    var entry = list.GetArrayElementAtIndex(i);
                    var s = strokes[i];
                    entry.FindPropertyRelative("start").vector2Value = s.start;
                    entry.FindPropertyRelative("end").vector2Value = s.end;
                    entry.FindPropertyRelative("width").floatValue = s.width;
                    entry.FindPropertyRelative("mirror").boolValue = s.mirror;
                    entry.FindPropertyRelative("useBodyColor").boolValue = s.useBodyColor;
                    entry.FindPropertyRelative("color").colorValue = s.color;
                }
            });
    }
}
