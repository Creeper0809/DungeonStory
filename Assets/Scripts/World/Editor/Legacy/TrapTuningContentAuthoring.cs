using System;
using DungeonStory.World.Combat;
using DungeonStory.World.Content;
using DungeonStory.World.Industry;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace DungeonStory.World.Editor
{
    public static class TrapTuningContentAuthoring
    {
        public const string Root = QuestTrapContentAuthoring.Root;
        public const string Folder = Root + "/Traps";
        public const string ImpactFacility = "trap:stone-frame", SprayFacility = "trap:thermal-spray";
        public const string StonePayload = "trap:stone-charge", RecoverPayload = "trap:recoverable-stone", ReusablePayload = "trap:stone-striker", SprayPayload = "trap:water-heat-gas";

        [MenuItem("DungeonStory/Content/Ensure Trap Tuning Content")]
        public static void EnsureContent()
        {
            if (!AssetDatabase.IsValidFolder(Folder)) AssetDatabase.CreateFolder(Root, "Traps");
            var catalog = Load<WorldContentCatalogSO>(Root + "/WorldCatalog.asset");
            var stone = Load<WorldItemSO>(Root + "/Stone.asset"); var water = Load<WorldItemSO>(Root + "/Water.asset");
            var impactTag = Asset<WorldTagSO>("Impact slot tag", data => Field(data, "id").stringValue = "#trap-impact");
            var fluidTag = Asset<WorldTagSO>("Spray slot tag", data => Field(data, "id").stringValue = "#trap-fluid");
            var any = Asset<DefenseEligibilitySO>("Explicit any person eligibility", data => Field(data, "policy").enumValueIndex = 2);
            var area = Asset<DefenseSensorSO>("Two cell trap area", data => Field(data, "rangeCells").intValue = 2);
            var presence = Asset<DefensePresenceSO>("Trap presence", _ => { });
            var entry = Asset<DefenseEntrySO>("Trap entry", _ => { });
            var nearest = Asset<DefenseNearestTargetSO>("Trap nearest target", _ => { });
            var all = Asset<DefenseAllTargetsSO>("Trap all targets", _ => { });
            var material = Asset<WeaponMaterialSO>("Shared stone material", data =>
            { Field(data, "id").stringValue = "trap:stone-material"; Field(data, "item").objectReferenceValue = stone; });
            var impact = Asset<TrapImpactEffectSO>("Stone impact", data =>
            { Field(data, "damageKind").enumValueIndex = (int)WeaponDamageKind.Blunt; Field(data, "damage").doubleValue = 2; Field(data, "penetration").doubleValue = 1; });
            var heat = Asset<TrapHeatEffectSO>("Spray heat", data => Field(data, "amountPerUnit").doubleValue = 100);
            var channel = Asset<EnvironmentChannelSO>("Trap proof gas channel", data =>
            {
                Field(data, "id").stringValue = "trap:steam"; Field(data, "registerGas").boolValue = true;
                Field(data, "displayName").stringValue = "함정 증기"; Field(data, "airQualityPenalty").floatValue = .05f;
            });
            var emission = Asset<TrapChannelEffectSO>("Spray gas emission", data =>
            { Field(data, "channel").objectReferenceValue = channel; Field(data, "amountPerUnit").doubleValue = 4; });
            var stoneCharge = Payload("Consumed stone charge", StonePayload, stone, impactTag, TrapPayloadDisposition.Consume, material, false, impact);
            var recoverCharge = Payload("Recoverable stone charge", RecoverPayload, stone, impactTag, TrapPayloadDisposition.Recover, material, false, impact);
            var reusableCharge = Payload("Reusable stone striker", ReusablePayload, stone, impactTag, TrapPayloadDisposition.Reusable, material, false, impact);
            var sprayCharge = Payload("Water heat and gas charge", SprayPayload, water, fluidTag, TrapPayloadDisposition.Consume, null, true, heat, emission);
            var impactFrame = Frame("Stone falling frame", "trap:stone-mechanism", area, presence, entry, nearest, all, any, data =>
            {
                var slots = Field(data, "slots"); slots.arraySize = 1; Slot(slots.GetArrayElementAtIndex(0), "charge", impactTag, stoneCharge, true);
                Refs(Field(data, "allowedPayloads"), stoneCharge, recoverCharge, reusableCharge, sprayCharge);
            });
            var sprayFrame = Frame("Thermal spray frame", "trap:spray-mechanism", area, presence, entry, nearest, all, any, data =>
            {
                var slots = Field(data, "slots"); slots.arraySize = 2;
                Slot(slots.GetArrayElementAtIndex(0), "fluid", fluidTag, sprayCharge, true);
                Slot(slots.GetArrayElementAtIndex(1), "striker", impactTag, null, false);
                Refs(Field(data, "allowedPayloads"), sprayCharge, reusableCharge, stoneCharge);
            });
            var inventory = Asset<FacilityInventorySO>("Trap physical stock and tank", data =>
            {
                Field(data, "capacity").intValue = 32; Field(data, "fluidCapacity").intValue = 32;
                Field(data, "offersHauling").boolValue = true; Refs(Field(data, "allowedItems"), stone);
            });
            var impactFeature = Asset<FacilityTrapSO>("Stone trap feature", data => Field(data, "frame").objectReferenceValue = impactFrame);
            var sprayFeature = Asset<FacilityTrapSO>("Spray trap feature", data => Field(data, "frame").objectReferenceValue = sprayFrame);
            var impactFacility = Blueprint("Tunable stone trap", ImpactFacility, stone, inventory, impactFeature);
            var sprayFacility = Blueprint("Tunable thermal spray", SprayFacility, stone, inventory, sprayFeature);
            Append(catalog, "tags", impactTag, fluidTag); Append(catalog, "facilities", impactFacility, sprayFacility);
            Append(catalog, "channels", channel);
            AssetDatabase.SaveAssets();
            Debug.Log("Trap tuning SO content ensured through Editor APIs; existing catalog entries preserved.");
        }
        private static TrapPayloadSO Payload(string name, string id, WorldItemSO item, WorldTagSO tag,
            TrapPayloadDisposition disposition, WeaponMaterialSO material, bool fluid, params TrapEffectSO[] effects) => Asset<TrapPayloadSO>(name, data =>
        {
            Field(data, "id").stringValue = id; Field(data, "item").objectReferenceValue = item; Field(data, "fluid").boolValue = fluid;
            Field(data, "disposition").enumValueIndex = (int)disposition; Field(data, "material").objectReferenceValue = material;
            Refs(Field(data, "compatibleFeatures"), tag); Refs(Field(data, "effects"), effects);
        });
        private static TrapFrameSO Frame(string name, string id, DefenseAreaSO area, DefenseTriggerSO presence, DefenseTriggerSO entry,
            DefenseTargetSO nearest, DefenseTargetSO all, DefenseEligibilitySO eligibility, Action<SerializedObject> slots) => Asset<TrapFrameSO>(name, data =>
        {
            Field(data, "id").stringValue = id; Field(data, "maximumMassGrams").intValue = 20000;
            Field(data, "maximumOutput").doubleValue = 32; Field(data, "rearmSeconds").doubleValue = 1;
            Field(data, "requiresPower").boolValue = false; Field(data, "area").objectReferenceValue = area;
            Field(data, "trigger").objectReferenceValue = presence; Field(data, "target").objectReferenceValue = nearest;
            Field(data, "eligibility").objectReferenceValue = eligibility; Refs(Field(data, "allowedTriggers"), entry);
            Refs(Field(data, "allowedTargets"), all); slots(data);
        });
        private static void Slot(SerializedProperty row, string id, WorldTagSO feature, TrapPayloadSO payload, bool required)
        {
            row.FindPropertyRelative("id").stringValue = id; Refs(row.FindPropertyRelative("compatibleFeatures"), feature);
            row.FindPropertyRelative("maximumUnits").intValue = 8; row.FindPropertyRelative("required").boolValue = required;
            row.FindPropertyRelative("defaultPayload").objectReferenceValue = payload; row.FindPropertyRelative("defaultUnits").intValue = 1;
        }
        private static FacilityBlueprintSO Blueprint(string name, string id, WorldItemSO stone, params FacilityFeatureSO[] features) => Asset<FacilityBlueprintSO>(name, data =>
        {
            Field(data, "id").stringValue = id; Refs(Field(data, "features"), features);
            var materials = Field(data, "materials"); materials.arraySize = 1;
            materials.GetArrayElementAtIndex(0).FindPropertyRelative("item").objectReferenceValue = stone;
            materials.GetArrayElementAtIndex(0).FindPropertyRelative("units").intValue = 1;
        });
        private static T Load<T>(string path) where T : Object => AssetDatabase.LoadAssetAtPath<T>(path) ?? throw new InvalidOperationException("Missing trap content dependency: " + path);
        private static SerializedProperty Field(SerializedObject data, string name) => data.FindProperty(name) ?? throw new InvalidOperationException("Missing authored trap field: " + name);
        private static void Refs(SerializedProperty rows, params Object[] values)
        { rows.arraySize = values.Length; for (int i = 0; i < values.Length; i++) rows.GetArrayElementAtIndex(i).objectReferenceValue = values[i]; }
        private static void Edit(Object value, Action<SerializedObject> configure)
        { using var data = new SerializedObject(value); configure(data); data.ApplyModifiedPropertiesWithoutUndo(); EditorUtility.SetDirty(value); }
        private static T Asset<T>(string name, Action<SerializedObject> configure) where T : ScriptableObject
        {
            string path = Folder + "/" + name + ".asset"; var value = AssetDatabase.LoadAssetAtPath<T>(path);
            if (!value) { value = ScriptableObject.CreateInstance<T>(); value.name = name; Edit(value, configure); AssetDatabase.CreateAsset(value, path); }
            else Edit(value, configure);
            return value;
        }
        private static void Append(Object value, string field, params Object[] entries) => Edit(value, data =>
        {
            var rows = Field(data, field);
            foreach (var entry in entries)
            {
                bool found = false; for (int i = 0; i < rows.arraySize; i++) if (rows.GetArrayElementAtIndex(i).objectReferenceValue == entry) { found = true; break; }
                if (!found) rows.GetArrayElementAtIndex(rows.arraySize++).objectReferenceValue = entry;
            }
        });
    }
}
