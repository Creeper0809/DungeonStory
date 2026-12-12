using System;
using System.Collections.Generic;
using DungeonStory.World.Content;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;
using static DungeonStory.World.Editor.WorldPassageAssetSetup;

namespace DungeonStory.World.Editor
{
    internal static class WorldEquipmentAssetSetup
    {
        private const string Root = WorldContentAssetSetup.Folder;
        private const string Folder = "Equipment";

        internal static void EnsureAssets()
        {
            var catalog = Require<WorldContentCatalogSO>(Root + "/WorldCatalog.asset");
            var sword = Require<WorldItemSO>(Root + "/Longsword.asset");
            using (var swordData = new SerializedObject(sword))
            {
                if (sword.Id != "equipment-item:weapon:longsword" ||
                    swordData.FindProperty("handling").intValue != (int)WorldItemHandling.Individual)
                    throw new InvalidOperationException("Sandbox Longsword must be the existing individual longsword definition.");
            }
            if (!AssetDatabase.IsValidFolder(Root + "/" + Folder) &&
                string.IsNullOrEmpty(AssetDatabase.CreateFolder(Root, Folder)))
                throw new InvalidOperationException("Could not create sandbox equipment folder.");

            var torso = Kind("torso");
            var head = Kind("head");
            var hand = Kind("hand");
            var arm = Kind("arm");
            var leg = Kind("leg");
            var underwearLayer = Layer("underwear", 10, "속옷");
            var clothingLayer = Layer("clothing", 20, "일상복");
            var armorLayer = Layer("armor", 30, "방어구");
            var outerwearLayer = Layer("outerwear", 40, "겉옷");
            var gripLayer = Layer("grip", 50, "손 점유");
            var underwearItem = Item("Underwear item", "equipment-item:clothing:underwear", "속옷", 200);
            var shirtItem = Item("Shirt item", "equipment-item:clothing:shirt", "티셔츠", 300);
            var cuirassItem = Item("Cuirass item", "equipment-item:armor:cuirass", "흉갑", 5000);
            var coatItem = Item("Coat item", "equipment-item:clothing:coat", "외투", 1200);
            var lightWarmth = Asset<EquipmentThermalFeatureSO>("Light insulation", data =>
                data.FindProperty("warmth").floatValue = .1f);
            var coatWarmth = Asset<EquipmentThermalFeatureSO>("Coat insulation", data =>
                data.FindProperty("warmth").floatValue = .5f);
            var armor = Asset<EquipmentArmorFeatureSO>("Cuirass protection", data =>
            {
                data.FindProperty("resistance").floatValue = .5f;
                data.FindProperty("impactWear").floatValue = .1f;
            });
            var weapon = Asset<EquipmentPersonalWeaponFeatureSO>("Longsword attack", data =>
            {
                data.FindProperty("injuryFraction").floatValue = .15f;
                data.FindProperty("interval").floatValue = 1;
                data.FindProperty("range").floatValue = 1.5f;
            });
            var underwear = Definition("Underwear", "underwear", "속옷", underwearItem, underwearLayer,
                torso, 1, 0, new[] { torso }, lightWarmth);
            var shirt = Definition("Shirt", "shirt", "티셔츠", shirtItem, clothingLayer,
                torso, 1, 0, new[] { torso, arm }, lightWarmth);
            var cuirass = Definition("Cuirass", "cuirass", "흉갑", cuirassItem, armorLayer,
                torso, 1, 0, new[] { torso }, armor);
            var coat = Definition("Coat", "coat", "외투", coatItem, outerwearLayer,
                torso, 1, 0, new[] { torso, arm, leg }, coatWarmth);
            var longsword = AssetDatabase.LoadAssetAtPath<EquipmentDefinitionSO>(Root + "/Equipment/Longsword.asset");
            bool migratedWeapon = false;
            if (longsword) {
                using var data = new SerializedObject(longsword);
                var features = data.FindProperty("features");
                for (int i = 0; i < features.arraySize; i++) if (features.GetArrayElementAtIndex(i).objectReferenceValue is WeaponSpecSO) migratedWeapon = true;
            }
            if (!migratedWeapon) longsword = Definition("Longsword", "longsword", "장검", sword, gripLayer,
                hand, 2, .25f, Array.Empty<BodyAttachmentKindSO>(), weapon);
            var equipment = Asset<EquipmentCatalogSO>("Equipment catalog", data =>
                {
                    var rows = data.FindProperty("definitions");
                    foreach (var definition in new[] { underwear, shirt, cuirass, coat, longsword }) WorldPassageAssetSetup.Append(rows, definition);
                });

            InstallBodyAttachments(catalog, torso, head, hand, arm, leg);
            InstallEquipmentJournal(catalog);
            InstallEquipmentActivity(catalog);
            using var catalogData = new SerializedObject(catalog);
            var field = catalogData.FindProperty("equipment") ??
                throw new InvalidOperationException("World content catalog does not expose the equipment authoring field.");
            if (field.objectReferenceValue != null && field.objectReferenceValue != equipment)
                throw new InvalidOperationException("Sandbox catalog already uses another equipment catalog.");
            field.objectReferenceValue = equipment;
            foreach (var item in new[] { underwearItem, shirtItem, cuirassItem, coatItem, sword })
                Append(catalogData.FindProperty("items"), item);
            Save(catalog, catalogData);
            WorldEquipmentAppearanceAssetSetup.EnsureAssets();
        }

        private static void InstallEquipmentActivity(WorldContentCatalogSO catalog)
        {
            var action = Asset<ResidentEquipSO>("Equip action", _ => { });
            var activity = Asset<ResidentActivitySO>("Equip activity", data =>
            {
                data.FindProperty("id").stringValue = "activity:equip";
                data.FindProperty("action").objectReferenceValue = action;
                data.FindProperty("baseScore").floatValue = 10;
            });
            using var catalogData = new SerializedObject(catalog);
            var routine = catalogData.FindProperty("residentRoutine").objectReferenceValue as ResidentRoutineSO;
            if (routine == null) throw new InvalidOperationException("Equipment needs a resident routine.");
            using var routineData = new SerializedObject(routine);
            Append(routineData.FindProperty("activities"), activity);
            Save(routine, routineData);
        }

        private static void InstallEquipmentJournal(WorldContentCatalogSO catalog)
        {
            using var catalogData = new SerializedObject(catalog);
            var routine = catalogData.FindProperty("residentRoutine").objectReferenceValue as ResidentRoutineSO;
            if (routine == null) throw new InvalidOperationException("Sandbox equipment requires an existing resident routine.");
            using var routineData = new SerializedObject(routine);
            var journal = routineData.FindProperty("journal").objectReferenceValue as ResidentJournalCatalogSO;
            if (journal == null) throw new InvalidOperationException("Sandbox equipment requires the resident routine's journal catalog.");
            var text = Asset<ResidentJournalTextSO>("Equipment changed text", data =>
                data.FindProperty("format").stringValue = "{0}: {1}");
            var changed = Asset<ResidentJournalEventSO>("Equipment changed", data =>
            {
                data.FindProperty("id").stringValue = "journal:equipment-changed";
                data.FindProperty("important").boolValue = false;
                data.FindProperty("journalText").objectReferenceValue = text;
            });
            using var journalData = new SerializedObject(journal);
            var binding = journalData.FindProperty("equipmentChanged");
            if (binding.objectReferenceValue != null && binding.objectReferenceValue != changed)
                throw new InvalidOperationException("Resident journal already uses another equipment change event; preserve that binding explicitly before installing sandbox equipment.");
            binding.objectReferenceValue = changed;
            Save(journal, journalData);
        }

        private static void InstallBodyAttachments(WorldContentCatalogSO catalog, BodyAttachmentKindSO torso,
            BodyAttachmentKindSO head, BodyAttachmentKindSO hand, BodyAttachmentKindSO arm, BodyAttachmentKindSO leg)
        {
            var mapping = new Dictionary<BodyPartSO, BodyAttachmentKindSO>
            {
                [Part("torso")] = torso, [Part("insect-torso")] = torso,
                [Part("head")] = head, [Part("insect-head")] = head,
                [Part("hand")] = hand, [Part("arm")] = arm, [Part("leg")] = leg
            };
            var bindings = new Dictionary<BodySlotSO, BodyAttachmentKindSO>();
            using var catalogData = new SerializedObject(catalog);
            var plans = catalogData.FindProperty("bodyPlans");
            if (plans.arraySize == 0) throw new InvalidOperationException("Sandbox equipment requires authored body plans.");
            for (int i = 0; i < plans.arraySize; i++)
            {
                var plan = plans.GetArrayElementAtIndex(i).objectReferenceValue as BodyPlanSO;
                if (plan == null) throw new InvalidOperationException($"Missing sandbox body plan at index {i}.");
                using var planData = new SerializedObject(plan);
                var slots = planData.FindProperty("slots");
                bool hasTorso = false;
                for (int j = 0; j < slots.arraySize; j++)
                {
                    var slot = slots.GetArrayElementAtIndex(j).objectReferenceValue as BodySlotSO;
                    if (slot == null) throw new InvalidOperationException($"Missing body slot at {plan.name}[{j}].");
                    using var slotData = new SerializedObject(slot);
                    var part = slotData.FindProperty("part").objectReferenceValue as BodyPartSO;
                    if (part == null) throw new InvalidOperationException($"Missing body part on {slot.name} in {plan.name}.");
                    if (!mapping.TryGetValue(part, out var kind)) continue;
                    hasTorso |= kind == torso;
                    bindings[slot] = kind;
                }
                if (!hasTorso) throw new InvalidOperationException($"Body plan {plan.name} has no torso part mapped by WorldBodyAssetSetup. Author an explicit attachment mapping before installing equipment.");
            }
            foreach (var binding in bindings)
            {
                using var slotData = new SerializedObject(binding.Key);
                Append(slotData.FindProperty("attachments"), binding.Value);
                Save(binding.Key, slotData);
            }
        }

        private static BodyPartSO Part(string file) => Require<BodyPartSO>(Root + "/Body parts/" + file + ".asset");
        private static BodyAttachmentKindSO Kind(string id) => Asset<BodyAttachmentKindSO>("Attachment " + id,
            data => data.FindProperty("id").stringValue = "attachment:" + id);
        private static EquipmentWearLayerSO Layer(string id, int order, string label)
        {
            var layer = Asset<EquipmentWearLayerSO>("Layer " + id, data =>
            {
                data.FindProperty("id").stringValue = "gear-layer:" + id;
                data.FindProperty("label").stringValue = label;
                data.FindProperty("order").intValue = order;
                data.FindProperty("capacity").intValue = 1;
            });
            using var existing = new SerializedObject(layer);
            var display = existing.FindProperty("label");
            if (string.IsNullOrWhiteSpace(display.stringValue))
            {
                display.stringValue = label;
                Save(layer, existing);
            }
            return layer;
        }
        private static WorldItemSO Item(string file, string id, string label, int grams) => Asset<WorldItemSO>(file, data =>
        {
            data.FindProperty("id").stringValue = id;
            data.FindProperty("displayName").stringValue = label;
            data.FindProperty("handling").intValue = (int)WorldItemHandling.Individual;
            data.FindProperty("unitMassGrams").intValue = grams;
        });
        private static EquipmentDefinitionSO Definition(string file, string id, string label, WorldItemSO item,
            EquipmentWearLayerSO layer, BodyAttachmentKindSO mount, int count, float minimumFunction,
            BodyAttachmentKindSO[] coverage, params EquipmentFeatureSO[] features) => Asset<EquipmentDefinitionSO>(file, data =>
        {
            data.FindProperty("id").stringValue = "gear:" + id;
            data.FindProperty("label").stringValue = label;
            data.FindProperty("item").objectReferenceValue = item;
            data.FindProperty("layer").objectReferenceValue = layer;
            var mounts = data.FindProperty("mounts"); mounts.arraySize = 1;
            var entry = mounts.GetArrayElementAtIndex(0);
            entry.FindPropertyRelative("kind").objectReferenceValue = mount;
            entry.FindPropertyRelative("count").intValue = count;
            entry.FindPropertyRelative("minimumFunction").floatValue = minimumFunction;
            SetReferences(data.FindProperty("protectionKinds"), coverage);
            SetReferences(data.FindProperty("features"), features);
        });
        private static T Asset<T>(string file, Action<SerializedObject> initialize) where T : ScriptableObject =>
            WorldContentAssetSetup.Asset<T>(Folder + "/" + file, initialize);
        private static void SetReferences(SerializedProperty list, params Object[] values)
        {
            list.arraySize = values.Length;
            for (int i = 0; i < values.Length; i++) list.GetArrayElementAtIndex(i).objectReferenceValue = values[i];
        }
        private static void Save(Object asset, SerializedObject data)
        {
            if (data.ApplyModifiedPropertiesWithoutUndo()) AssetDatabase.SaveAssetIfDirty(asset);
        }
    }
}
