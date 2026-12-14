using System;
using System.Collections.Generic;
using System.IO;
using DungeonStory.World.Content;
using DungeonStory.World.Presentation;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace DungeonStory.World.Editor
{
    public static class UnifiedUnderwearAuthoring
    {
        private const string Root = "Assets/Settings/World/";
        private const string Gear = Root + "SandboxContent/Equipment/";
        private const string Tailor = Root + "SandboxContent/Outfitting/";
        private static readonly string[] LayerFields = { "rgba", "data", "occlusion", "effects", "occlusionGroup", "wetSurface",
            "occlusionAlpha", "stage", "requiredSlot", "keepShapeWhenOtherPartsMissing" };
        private static readonly string[] PieceFields = { "slot", "sprite", "offset", "scale", "band", "selectedMountOnly", "mountIndex" };

        [MenuItem("DungeonStory/Art/Unify Underwear Item")]
        public static void Install()
        {
            var underwear = Load<EquipmentDefinitionSO>(Gear + "Underwear.asset");
            var bra = Load<EquipmentDefinitionSO>(Gear + "Bra.asset");
            var braItem = Load<WorldItemSO>(Gear + "Bra item.asset");
            var underwearItem = Load<WorldItemSO>(Gear + "Underwear item.asset");
            var edits = new Dictionary<Object, SerializedObject>();
            SerializedObject Edit(Object asset)
            {
                if (!edits.TryGetValue(asset, out var edit)) edits.Add(asset, edit = new SerializedObject(asset));
                return edit;
            }
            try
            {
                // Prepare every SerializedObject before committing any change to an asset.
                RequireId(Edit(underwear), "gear:underwear");
                RequireId(Edit(bra), "gear:bra");
                RequireId(Edit(underwearItem), "equipment-item:clothing:underwear");
                RequireId(Edit(braItem), "equipment-item:clothing:bra");
                if (Field(Edit(underwear), "item").objectReferenceValue != underwearItem ||
                    Field(Edit(bra), "item").objectReferenceValue != braItem)
                    throw new InvalidDataException("Underwear equipment/item relationships do not match the authored inputs.");
                Field(Edit(underwear), "label").stringValue = "속옷";
                Field(Edit(underwearItem), "displayName").stringValue = "속옷";
                RemoveReferences(Field(Edit(Load<EquipmentCatalogSO>(Gear + "Equipment catalog.asset")), "definitions"), bra);
                foreach (string path in new[] { "SandboxContent/WorldCatalog.asset", "Demo/DemoCatalog.asset" })
                    RemoveReferences(Field(Edit(Load<WorldContentCatalogSO>(Root + path)), "items"), braItem);
                var scenario = Edit(Load<Object>(Root + "Demo/DemoScenario.asset"));
                RemoveReferences(Field(scenario, "personalEquipment"), braItem);
                var loadouts = Field(scenario, "speciesLoadouts");
                for (int i = 0; i < loadouts.arraySize; i++)
                    RemoveReferences(Relative(loadouts.GetArrayElementAtIndex(i), "items"), braItem);

                foreach (string species in new[] { "human", "beastfolk" })
                    foreach (string sex in new[] { "female", "male" })
                        MergeStyle(Edit(Load<CharacterVisualStyleSO>(Root + "CharacterAppearance/" + species + "_" + sex + "_legacy128 style.asset")), underwear, bra, includeUpper: sex == "female");
                foreach (string sex in new[] { "female", "male" })
                    MergeStyle(Edit(Load<CharacterVisualStyleSO>(Root + "Slime/Style slime_adult-" + sex + ".asset")), underwear, bra, includeUpper: sex == "female");

                var catalog = Edit(Load<CharacterAppearanceCatalogSO>("Assets/Scripts/World/Presentation/Resources/EquipmentAppearanceCatalog.asset"));
                var appearances = Field(catalog, "appearances");
                var byRig = new Dictionary<Object, (Object underwear, Object bra)>();
                for (int i = 0; i < appearances.arraySize; i++)
                {
                    var appearance = appearances.GetArrayElementAtIndex(i).objectReferenceValue;
                    if (!appearance) throw new InvalidDataException("Missing registered equipment appearance.");
                    var data = Edit(appearance);
                    var definition = Field(data, "equipment").objectReferenceValue;
                    if (!definition) throw new InvalidDataException("Missing equipment definition on " + appearance.name);
                    if (definition != underwear && definition != bra) continue;
                    var rig = Field(data, "rig").objectReferenceValue;
                    if (!rig) throw new InvalidDataException("Missing underwear appearance rig on " + appearance.name);
                    byRig.TryGetValue(rig, out var pair);
                    if (definition == underwear)
                    {
                        if (pair.underwear && pair.underwear != appearance) throw new InvalidDataException("Duplicate underwear rig appearance.");
                        pair.underwear = appearance;
                    }
                    else
                    {
                        if (pair.bra && pair.bra != appearance) throw new InvalidDataException("Duplicate bra rig appearance.");
                        pair.bra = appearance;
                    }
                    byRig[rig] = pair;
                }
                if (byRig.Count == 0) throw new InvalidDataException("No registered underwear appearances.");
                foreach (var pair in byRig.Values)
                {
                    if (!pair.underwear) throw new InvalidDataException("Bra appearance has no matching underwear rig.");
                    if (!pair.bra)
                    {
                        if (Field(Edit(pair.underwear), "pieces").arraySize < 2)
                            throw new InvalidDataException("No bra source or merged upper appearance for " + pair.underwear.name);
                        continue;
                    }
                    MergeRecords(Field(Edit(pair.underwear), "pieces"), Field(Edit(pair.bra), "pieces"), PieceFields);
                    RemoveReferences(appearances, pair.bra);
                }
                DeduplicateReferences(appearances);
                RemoveReferences(Field(Edit(Load<FacilityBlueprintSO>(Tailor + "Tailoring workbench.asset")), "features"),
                    Load<FacilityRecipeSO>(Tailor + "Sew bra.asset"));
                RemoveReferences(Field(Edit(Load<FacilityInventorySO>(Tailor + "Tailoring stock.asset")), "allowedItems"), braItem);
                // Old EquipmentCare authoring attached a separate bra recycling rule. It must leave
                // every published facility, rather than resurrecting the retired item in a catalog.
                var facilities = new HashSet<FacilityBlueprintSO>();
                foreach (string path in new[] { "SandboxContent/WorldCatalog.asset", "Demo/DemoCatalog.asset" })
                {
                    var definitions = Field(Edit(Load<WorldContentCatalogSO>(Root + path)), "facilities");
                    for (int i = 0; i < definitions.arraySize; i++)
                    {
                        if (definitions.GetArrayElementAtIndex(i).objectReferenceValue is not FacilityBlueprintSO facility)
                            throw new InvalidDataException("Missing published facility at " + path + "[" + i + "].");
                        facilities.Add(facility);
                    }
                }
                foreach (var facility in facilities)
                {
                    var features = Field(Edit(facility), "features");
                    for (int i = features.arraySize - 1; i >= 0; i--)
                    {
                        var feature = features.GetArrayElementAtIndex(i).objectReferenceValue;
                        if (!feature) throw new InvalidDataException("Missing feature on " + facility.name);
                        if (feature is not FacilityItemServiceSO service) continue;
                        var item = Field(Edit(service), "item").objectReferenceValue;
                        if (!item) throw new InvalidDataException("Missing serviced item on " + service.name);
                        if (item == braItem) DeleteReference(features, i);
                    }
                }
                foreach (var edit in edits.Values) edit.ApplyModifiedPropertiesWithoutUndo();
                AssetDatabase.SaveAssets();
            }
            finally { foreach (var edit in edits.Values) edit.Dispose(); }
        }

        private static void MergeStyle(SerializedObject style, Object underwear, Object bra, bool includeUpper)
        {
            var outfits = Field(style, "outfits");
            int lower = -1, upper = -1;
            for (int i = 0; i < outfits.arraySize; i++)
            {
                var equipment = Relative(outfits.GetArrayElementAtIndex(i), "equipment").objectReferenceValue;
                if (!equipment) throw new InvalidDataException("Missing outfit equipment on " + style.targetObject.name);
                if (equipment == underwear) { if (lower >= 0) throw new InvalidDataException("Duplicate underwear outfit."); lower = i; }
                if (equipment == bra) { if (upper >= 0) throw new InvalidDataException("Duplicate bra outfit."); upper = i; }
            }
            if (lower < 0) throw new InvalidDataException("Missing underwear outfit on " + style.targetObject.name);
            var target = Relative(outfits.GetArrayElementAtIndex(lower), "layers");
            if (target.arraySize == 0) throw new InvalidDataException("Missing underwear layers.");
            for (int i = target.arraySize - 1; i >= 0; i--)
            {
                var key = Relative(target.GetArrayElementAtIndex(i), "wetSurface");
                if (!includeUpper && key.stringValue == "upper")
                {
                    target.DeleteArrayElementAtIndex(i);
                    continue;
                }
                if (string.IsNullOrEmpty(key.stringValue)) key.stringValue = "lower";
                else if (key.stringValue != "lower" && key.stringValue != "upper")
                    throw new InvalidDataException("Conflicting authored underwear wet surface: " + key.stringValue);
            }
            if (upper >= 0)
            {
                if (includeUpper)
                {
                    var source = Relative(outfits.GetArrayElementAtIndex(upper), "layers");
                    if (source.arraySize == 0) throw new InvalidDataException("Missing bra layers.");
                    var records = ReadRecords(source, LayerFields);
                    foreach (var record in records) record["wetSurface"] = "upper";
                    AppendRecords(target, records, LayerFields);
                }
                outfits.DeleteArrayElementAtIndex(upper);
            }
            else if (includeUpper)
            {
                bool foundUpper = false;
                for (int i = 0; i < target.arraySize; i++) foundUpper |= Relative(target.GetArrayElementAtIndex(i), "wetSurface").stringValue == "upper";
                if (!foundUpper) throw new InvalidDataException("No bra source or already merged upper surface on " + style.targetObject.name);
            }
        }

        private static void MergeRecords(SerializedProperty target, SerializedProperty source, string[] fields) =>
            AppendRecords(target, ReadRecords(source, fields), fields);
        private static List<Dictionary<string, object>> ReadRecords(SerializedProperty array, string[] fields)
        {
            if (!array.isArray || array.arraySize == 0) throw new InvalidDataException("Missing appearance/layer records: " + array.propertyPath);
            var result = new List<Dictionary<string, object>>();
            for (int i = 0; i < array.arraySize; i++)
            {
                var record = new Dictionary<string, object>();
                foreach (string field in fields) record.Add(field, Read(Relative(array.GetArrayElementAtIndex(i), field)));
                foreach (string required in fields == LayerFields ? new[] { "rgba", "data" } : new[] { "sprite" })
                    if (!(record[required] is Object value) || !value) throw new InvalidDataException("Missing " + required + " at " + array.propertyPath);
                result.Add(record);
            }
            return result;
        }
        private static void AppendRecords(SerializedProperty target, List<Dictionary<string, object>> records, string[] fields)
        {
            var existing = ReadRecords(target, fields);
            foreach (var record in records)
            {
                bool duplicate = false;
                foreach (var prior in existing)
                {
                    bool same = true;
                    foreach (string field in fields) same &= Equals(prior[field], record[field]);
                    duplicate |= same;
                }
                if (duplicate) continue;
                int index = target.arraySize++;
                foreach (string field in fields) Write(Relative(target.GetArrayElementAtIndex(index), field), record[field]);
                existing.Add(record);
            }
        }
        private static object Read(SerializedProperty field) => field.propertyType switch
        {
            SerializedPropertyType.ObjectReference => field.objectReferenceValue,
            SerializedPropertyType.String => field.stringValue,
            SerializedPropertyType.Integer => field.intValue,
            SerializedPropertyType.Boolean => field.boolValue,
            SerializedPropertyType.Vector2 => field.vector2Value,
            _ => throw new InvalidDataException("Unsupported authored field: " + field.propertyPath)
        };
        private static void Write(SerializedProperty field, object value)
        {
            switch (field.propertyType)
            {
                case SerializedPropertyType.ObjectReference: field.objectReferenceValue = (Object)value; break;
                case SerializedPropertyType.String: field.stringValue = (string)value; break;
                case SerializedPropertyType.Integer: field.intValue = (int)value; break;
                case SerializedPropertyType.Boolean: field.boolValue = (bool)value; break;
                case SerializedPropertyType.Vector2: field.vector2Value = (Vector2)value; break;
                default: throw new InvalidDataException("Unsupported authored field: " + field.propertyPath);
            }
        }
        private static void RemoveReferences(SerializedProperty array, Object value)
        {
            if (!array.isArray || !value) throw new InvalidDataException("Invalid reference removal at " + array.propertyPath);
            for (int i = array.arraySize - 1; i >= 0; i--)
            {
                var row = array.GetArrayElementAtIndex(i);
                if (!row.objectReferenceValue) throw new InvalidDataException("Missing reference at " + row.propertyPath);
                if (row.objectReferenceValue == value) DeleteReference(array, i);
            }
        }
        private static void DeduplicateReferences(SerializedProperty array)
        {
            var seen = new HashSet<Object>();
            for (int i = 0; i < array.arraySize; i++)
                if (!seen.Add(array.GetArrayElementAtIndex(i).objectReferenceValue)) { DeleteReference(array, i); i--; }
        }
        private static void DeleteReference(SerializedProperty array, int index)
        {
            int before = array.arraySize;
            array.DeleteArrayElementAtIndex(index);
            if (array.arraySize == before) array.DeleteArrayElementAtIndex(index);
        }
        private static SerializedProperty Field(SerializedObject value, string name) => value.FindProperty(name) ??
            throw new InvalidDataException("Missing field " + name + " on " + value.targetObject.name);
        private static SerializedProperty Relative(SerializedProperty value, string name) => value.FindPropertyRelative(name) ??
            throw new InvalidDataException("Missing field " + name + " at " + value.propertyPath);
        private static void RequireId(SerializedObject asset, string id)
        {
            if (Field(asset, "id").stringValue != id) throw new InvalidDataException("Unexpected stable identity on " + asset.targetObject.name);
        }
        private static T Load<T>(string path) where T : Object => AssetDatabase.LoadAssetAtPath<T>(path) ?? throw new InvalidDataException(path);
    }
}
