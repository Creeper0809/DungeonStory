using System;
using System.Collections.Generic;
using DungeonStory.World.Content;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace DungeonStory.World.Editor
{
    public static class BlackSinewContentAuthoring
    {
        private const string Root = "Assets/Settings/World/BlackSinew";
        private const string Sandbox = "Assets/Settings/World/SandboxContent/";
        public static void EnsureAll() { EnsureSandbox(); EnsureDemo(); }
        public static void EnsureSandbox() => Ensure(Require<WorldContentCatalogSO>(Sandbox + "WorldCatalog.asset"));
        public static void EnsureDemo() => Ensure(Require<WorldContentCatalogSO>("Assets/Settings/World/Demo/DemoCatalog.asset"));

        public static void Ensure(WorldContentCatalogSO catalog)
        {
            if (!catalog || EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling || EditorApplication.isUpdating)
                throw new InvalidOperationException("Black Sinew authoring requires a catalog and an idle Editor outside Play mode.");
            using var world = new SerializedObject(catalog);
            var medicine = Require<WorldItemSO>("Assets/Settings/World/HealthExpansion/Withdrawal care medicine.asset");
            if (!Contains(world.FindProperty("items"), medicine)) throw new InvalidOperationException("Catalog must register the care medicine before Black Sinew authoring.");
            var power = Require<BodyCapacitySO>(Sandbox + "Physical power.asset");
            var walking = Require<BodyCapacitySO>(Sandbox + "Walking.asset");
            var precision = Require<BodyCapacitySO>(Sandbox + "Precision manipulation.asset");
            var mental = Require<BodyCapacitySO>(Sandbox + "Mental maintenance.asset");
            if (!AssetDatabase.IsValidFolder(Root)) AssetDatabase.CreateFolder("Assets/Settings/World", "BlackSinew");
            var profile = Asset<BodyExposureProfileSO>("Black Sinew exposure", data =>
            {
                Text(data, "id", "exposure:black-sinew"); Text(data, "label", "검은 힘줄 노출");
                Number(data, "recoveryPerSecond", .1); Number(data, "warning", 30); Number(data, "warningReset", 25);
                Number(data, "severe", 60); Number(data, "stop", 100); Number(data, "unlock", 20); Number(data, "maximumBoost", 2.2);
                var rows = data.FindProperty("symptoms"); rows.arraySize = 3;
                Symptom(rows.GetArrayElementAtIndex(0), precision, .85, .6);
                Symptom(rows.GetArrayElementAtIndex(1), walking, .85, .6);
                Symptom(rows.GetArrayElementAtIndex(2), mental, .95, .8);
            });
            var activation = Asset<ImplantActivationSO>("Black Sinew activation", data =>
            {
                Ref(data, "exposureProfile", profile); Number(data, "minimumHostFunction", .5); Number(data, "burdenPerSecond", 1);
                var rows = data.FindProperty("effects"); rows.arraySize = 2;
                RefRelative(rows.GetArrayElementAtIndex(0), "capacity", power);
                rows.GetArrayElementAtIndex(0).FindPropertyRelative("factor").doubleValue = 1.6;
                RefRelative(rows.GetArrayElementAtIndex(1), "capacity", walking);
                rows.GetArrayElementAtIndex(1).FindPropertyRelative("factor").doubleValue = 1.6;
            });
            var implant = Asset<BodyImplantSO>("Black Sinew", data =>
            {
                Text(data, "id", "implant:black-sinew"); Text(data, "label", "검은 힘줄");
                Ref(data, "capacity", power); Number(data, "outputFactor", 1); Ref(data, "activation", activation);
                data.FindProperty("replacesMissing").boolValue = false;
            });
            var component = Asset<WorldItemSO>("Black Sinew component", data =>
            { Text(data, "id", "item:black-sinew"); Text(data, "displayName", "검은 힘줄"); data.FindProperty("unitMassGrams").intValue = 100; });
            var fit = Asset<FitImplantEffectSO>("Install Black Sinew", data => { Ref(data, "implant", implant); Ref(data, "component", component); });
            var relieve = Asset<RelieveImplantExposureEffectSO>("Relieve Black Sinew exposure", data =>
            { Ref(data, "implant", implant); Ref(data, "medicine", medicine); Number(data, "minimum", 20); Number(data, "amount", 20); });
            var remove = Asset<RemoveImplantEffectSO>("Remove Black Sinew", data => { Ref(data, "implant", implant); Ref(data, "medicalSupply", medicine); });
            var bodies = world.FindProperty("bodyPlans");
            bool bound = false;
            for (int i = 0; i < bodies.arraySize; i++)
            {
                var body = bodies.GetArrayElementAtIndex(i).objectReferenceValue as BodyPlanSO;
                if (!body) throw new InvalidOperationException("Catalog contains a missing body plan.");
                using var data = new SerializedObject(body);
                var slots = data.FindProperty("slots"); var arms = new List<BodySlotSO>();
                for (int j = 0; j < slots.arraySize; j++)
                    if (slots.GetArrayElementAtIndex(j).objectReferenceValue is BodySlotSO slot && (slot.Id == "arm:left" || slot.Id == "arm:right")) arms.Add(slot);
                if (arms.Count == 0) continue;
                var bindings = data.FindProperty("implants");
                bool exists = false;
                for (int j = 0; j < bindings.arraySize; j++)
                    if (bindings.GetArrayElementAtIndex(j).FindPropertyRelative("implant").objectReferenceValue == implant) exists = true;
                if (!exists)
                {
                    var binding = bindings.GetArrayElementAtIndex(bindings.arraySize++);
                    RefRelative(binding, "implant", implant); var targets = binding.FindPropertyRelative("slots"); targets.arraySize = arms.Count;
                    for (int j = 0; j < arms.Count; j++) targets.GetArrayElementAtIndex(j).objectReferenceValue = arms[j];
                    if (data.ApplyModifiedPropertiesWithoutUndo()) AssetDatabase.SaveAssetIfDirty(body);
                }
                bound = true;
            }
            if (!bound) throw new InvalidOperationException("Catalog has no arm slots for Black Sinew.");
            Append(world.FindProperty("items"), component);
            EnsureCaravanOffer(world, component);
            // Empty allowedItems means all items; preserve that policy on general storage.
            var cabinet = Require<FacilityInventorySO>("Assets/Settings/World/HealthExpansion/Medicine cabinet inventory.asset");
            using (var stock = new SerializedObject(cabinet))
            {
                var allowed = stock.FindProperty("allowedItems");
                if (allowed.arraySize > 0) { Append(allowed, component); Append(allowed, medicine); }
                if (stock.ApplyModifiedPropertiesWithoutUndo()) AssetDatabase.SaveAssetIfDirty(cabinet);
            }
            var surgeries = world.FindProperty("surgeries");
            Append(surgeries, Operation("Black Sinew installation", "surgery:fit-black-sinew", "검은 힘줄 이식", fit, false));
            Append(surgeries, Operation("Black Sinew exposure care", "treatment:black-sinew-exposure", "검은 힘줄 노출 완화", relieve, true));
            Append(surgeries, Operation("Black Sinew removal", "surgery:remove-black-sinew", "검은 힘줄 제거", remove, false));
            if (world.ApplyModifiedPropertiesWithoutUndo()) AssetDatabase.SaveAssetIfDirty(catalog);
            Debug.Log("Authored Black Sinew definitions, arm bindings and three registered medical procedures for " + catalog.name);
        }

        private static void EnsureCaravanOffer(SerializedObject catalog, WorldItemSO component)
        {
            var caravans = catalog.FindProperty("caravans");
            TradeCaravanSO trader = null;
            for (int i = 0; i < caravans.arraySize; i++)
                if (caravans.GetArrayElementAtIndex(i).objectReferenceValue is TradeCaravanSO candidate && candidate.Id == "caravan:ore-traders") trader = candidate;
            if (!trader) throw new InvalidOperationException("Catalog must register the existing ore traders before Black Sinew authoring.");
            using var data = new SerializedObject(trader);
            var offers = data.FindProperty("offers");
            for (int i = 0; i < offers.arraySize; i++)
            {
                var existing = offers.GetArrayElementAtIndex(i);
                if (existing.FindPropertyRelative("item").objectReferenceValue == component && existing.FindPropertyRelative("direction").intValue == 0) return;
            }
            var row = offers.GetArrayElementAtIndex(offers.arraySize++);
            RefRelative(row, "item", component); row.FindPropertyRelative("direction").intValue = 0;
            row.FindPropertyRelative("units").intValue = 1; row.FindPropertyRelative("unitPrice").intValue = 100;
            if (data.ApplyModifiedPropertiesWithoutUndo()) AssetDatabase.SaveAssetIfDirty(trader);
        }

        private static SurgerySO Operation(string file, string id, string label, SurgeryEffectSO effect, bool bedside) => Asset<SurgerySO>(file, data =>
        {
            Text(data, "id", id); Text(data, "displayName", label); Ref(data, "effect", effect);
            Number(data, "workSeconds", 6); Number(data, "baseSuccess", .9); data.FindProperty("requiredItemCount").intValue = 1;
            data.FindProperty("bedsideCare").boolValue = bedside;
            Ref(data, "operatorSpeed", Require<CharacterPerformanceSO>(Sandbox + "Performance/performance_medical_surgery-speed.asset"));
            Ref(data, "operatorSuccess", Require<CharacterPerformanceSO>(Sandbox + "Performance/performance_medical_surgery-success.asset"));
        });
        private static void Symptom(SerializedProperty row, BodyCapacitySO capacity, double severe, double stop)
        { RefRelative(row, "capacity", capacity); row.FindPropertyRelative("severeFactor").doubleValue = severe; row.FindPropertyRelative("stopFactor").doubleValue = stop; }
        private static T Require<T>(string path) where T : ScriptableObject => AssetDatabase.LoadAssetAtPath<T>(path) ?? throw new InvalidOperationException("Missing Black Sinew dependency: " + path);
        private static T Asset<T>(string file, Action<SerializedObject> configure) where T : ScriptableObject
        {
            string path = Root + "/" + file + ".asset";
            var existing = AssetDatabase.LoadMainAssetAtPath(path);
            if (existing) return existing as T ?? throw new InvalidOperationException("Unexpected asset type at " + path);
            var asset = ScriptableObject.CreateInstance<T>(); asset.name = file;
            using var data = new SerializedObject(asset); configure(data); data.ApplyModifiedPropertiesWithoutUndo(); AssetDatabase.CreateAsset(asset, path); return asset;
        }
        private static void Text(SerializedObject data, string field, string value) => data.FindProperty(field).stringValue = value;
        private static void Number(SerializedObject data, string field, double value) => data.FindProperty(field).doubleValue = value;
        private static void Ref(SerializedObject data, string field, Object value) => data.FindProperty(field).objectReferenceValue = value;
        private static void RefRelative(SerializedProperty data, string field, Object value) => data.FindPropertyRelative(field).objectReferenceValue = value;
        private static bool Contains(SerializedProperty list, Object value)
        { for (int i = 0; i < list.arraySize; i++) if (list.GetArrayElementAtIndex(i).objectReferenceValue == value) return true; return false; }
        private static void Append(SerializedProperty list, Object value)
        { if (Contains(list, value)) return; list.GetArrayElementAtIndex(list.arraySize++).objectReferenceValue = value; }
    }
}
