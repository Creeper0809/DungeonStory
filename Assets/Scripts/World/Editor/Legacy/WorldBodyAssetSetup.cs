using System;
using DungeonStory.World.Authoring;
using DungeonStory.World.Content;
using UnityEditor;
using UnityEngine;
using static DungeonStory.World.Editor.WorldPassageAssetSetup;

namespace DungeonStory.World.Editor
{
    public static class WorldBodyAssetSetup
    {
        private const string Folder = WorldContentAssetSetup.Folder + "/";
        private const string Parts = "Body parts";
        internal const int Contribution = 1, Bottleneck = 2, Required = 4;

        [MenuItem("DungeonStory/World/Install Resident Bodies")]
        public static void GenerateAndVerify()
        {
            var catalog = Require<WorldContentCatalogSO>(Folder + "WorldCatalog.asset");
            EnsureFolder(Parts);
            var walking = Create<BodyCapacitySO>("Walking", so => so.FindProperty("id").stringValue = "capacity:walking");
            var leg = Part("leg", 100, walking);
            var human = Plan("Human body", "body:human", walking, 2, slots =>
            {
                var head = slots.Add("head", "머리", Part("head", 18));
                slots.Add("brain", "뇌", Part("brain", 12), head);
                slots.Pair("eye", "눈", Part("eye", 6), head);
                var torso = slots.Add("torso", "몸통", Part("torso", 45));
                slots.Add("heart", "심장", Part("heart", 14), torso);
                slots.Pair("lung", "폐", Part("lung", 12), torso);
                slots.Add("liver", "간", Part("liver", 16), torso);
                slots.Pair("kidney", "신장", Part("kidney", 10), torso);
                slots.Add("stomach", "위", Part("stomach", 14), torso);
                var arm = Part("arm", 22);
                var hand = Part("hand", 12);
                var leftArm = slots.Add("arm:left", "왼팔", arm, torso);
                slots.Add("hand:left", "왼손", hand, leftArm);
                var rightArm = slots.Add("arm:right", "오른팔", arm, torso);
                slots.Add("hand:right", "오른손", hand, rightArm);
                slots.Pair("leg", "다리", leg, torso);
            });
            var insect = Plan("Insect body", "body:insect", walking, 4, slots =>
            {
                var head = slots.Add("head", "머리", Part("insect-head", 12));
                slots.Add("brain", "신경절", Part("ganglion", 8), head);
                slots.Pair("eye", "겹눈", Part("compound-eye", 4), head);
                var thorax = slots.Add("torso", "몸통", Part("insect-torso", 32));
                slots.Pair("leg:front", "앞다리", leg, thorax);
                slots.Pair("leg:middle", "가운뎃다리", leg, thorax);
                slots.Pair("leg:rear", "뒷다리", leg, thorax);
            });

            var hunger = Burden("Hunger burden", "burden:hunger", Require<ResidentNeedSO>(Folder + "Hunger.asset"),
                .04, 4, .12, 90, .01, 4, treatAcute: false, treatLasting: false);
            var thirst = Burden("Thirst burden", "burden:thirst", Require<ResidentNeedSO>(Folder + "Thirst.asset"),
                .02, 2, .08, 120, .005, 2, treatAcute: true, treatLasting: true);
            InstallBurdens(human, ("stomach", hunger), ("kidney:left", thirst), ("kidney:right", thirst));
            InstallBurdens(insect, ("torso", hunger), ("torso", thirst));

            InstallPhysiology(human, insect);
            var nutrition = Create<BodyCapacityFactorSO>("Nutrition efficiency", data =>
            {
                data.FindProperty("id").stringValue = "performance:survival:nutrition-efficiency";
                SetCapacityInputs(data, ("Intake processing", .55, Contribution | Bottleneck),
                    ("Purification processing", .20, Contribution), ("Power circulation", .15, Contribution),
                    ("Vitality response", .10, Contribution));
            });

            using (var data = new SerializedObject(catalog))
            {
                Append(data.FindProperty("bodyPlans"), human);
                Append(data.FindProperty("bodyPlans"), insect);
                SetDefaultIfEmpty(data.FindProperty("defaultBody"), human);
                SetDefaultIfEmpty(data.FindProperty("walkingCapacity"), walking);
                var nutritionField = data.FindProperty("nutritionEfficiency");
                if (!nutritionField.objectReferenceValue)
                {
                    var meal = Require<ResidentMealSO>(Folder + "Eat stocked food.asset");
                    using var mealSettings = new SerializedObject(meal);
                    mealSettings.FindProperty("providesNutrition").boolValue = true;
                    if (mealSettings.ApplyModifiedPropertiesWithoutUndo()) AssetDatabase.SaveAssetIfDirty(meal);
                    nutritionField.objectReferenceValue = nutrition;
                }
                if (data.ApplyModifiedPropertiesWithoutUndo()) AssetDatabase.SaveAssetIfDirty(catalog);
            }
            Require<GridDefinitionSO>(WorldContentAssetSetup.GridAsset).CreateWorld();
            Debug.Log("Compiled the sandbox resident body plans, slot hierarchies, capacities and need burdens.");
        }

        private static void InstallPhysiology(BodyPlanSO human, BodyPlanSO insect)
        {
            var mental = Capacity("Mental maintenance", "mental-maintenance");
            var sight = Capacity("Visual discernment", "visual-discernment");
            var breathing = Capacity("Respiratory exchange", "respiratory-exchange");
            var circulation = Capacity("Power circulation", "power-circulation");
            var vitality = Capacity("Vitality response", "vitality-response");
            var power = Capacity("Physical power", "physical-power");
            var precision = Capacity("Precision manipulation", "precision-manipulation");
            var intake = Capacity("Intake processing", "intake-processing");
            var purification = Capacity("Purification processing", "purification-processing");
            var hearing = Capacity("Auditory sensing", "auditory-sensing");
            var communication = Capacity("Communication", "communication");
            var arcane = Capacity("Arcane conduction", "arcane-conduction");
            var immunity = Capacity("Immune defense", "immune-defense");

            Contribute("head", (hearing, .35), (communication, .35));
            Contribute("brain", (mental, 1), (hearing, .65), (communication, .65));
            Contribute("eye", (sight, 1));
            Contribute("lung", (breathing, 1));
            Contribute("torso", (arcane, 1), (immunity, 1));
            Contribute("heart", (circulation, 1), (arcane, 1));
            Contribute("liver", (vitality, 1), (intake, .6), (purification, .6));
            Contribute("kidney", (purification, .5));
            Contribute("stomach", (intake, .4));
            Contribute("arm", (power, .5));
            Contribute("leg", (power, .5));
            Contribute("hand", (precision, 1));
            Contribute("ganglion", (mental, 1), (hearing, .65), (communication, .65));
            Contribute("compound-eye", (sight, 1));
            Contribute("insect-torso", (breathing, 1), (circulation, 1), (vitality, 1),
                (intake, 1), (purification, 1), (arcane, 1), (immunity, 1));
            Contribute("insect-head", (precision, 1), (hearing, .35), (communication, .35));

            var humanRule = Physiology("Human physiology", .16, .005, mental, breathing, circulation);
            var insectRule = Physiology("Insect physiology", .10, .007, mental, breathing, circulation);
            Install(human, humanRule, (mental, 1), (sight, 2), (breathing, 2), (circulation, 1),
                (vitality, 1), (power, 2), (precision, 2), (intake, 1), (purification, 1.6),
                (hearing, 1), (communication, 1), (arcane, 2), (immunity, 1));
            Install(insect, insectRule, (mental, 1), (sight, 2), (breathing, 1), (circulation, 1),
                (vitality, 1), (power, 2), (precision, 1), (intake, 1), (purification, 1),
                (hearing, 1), (communication, 1), (arcane, 1), (immunity, 1));
        }

        internal static void SetCapacityInputs(SerializedObject data, params (string capacity, double weight, int role)[] rows)
        {
            var inputs = data.FindProperty("inputs");
            inputs.arraySize = rows.Length;
            for (int i = 0; i < rows.Length; i++)
            {
                var row = inputs.GetArrayElementAtIndex(i);
                row.FindPropertyRelative("capacity").objectReferenceValue = Require<BodyCapacitySO>(Folder + rows[i].capacity + ".asset");
                row.FindPropertyRelative("weight").doubleValue = rows[i].weight;
                row.FindPropertyRelative("role").intValue = rows[i].role;
                row.FindPropertyRelative("requiredThreshold").doubleValue = .1;
            }
        }

        private static BodyCapacitySO Capacity(string name, string key) =>
            Create<BodyCapacitySO>(name, so => so.FindProperty("id").stringValue = "capacity:" + key);

        private static BodyPhysiologySO Physiology(string name, double blood, double recovery,
            params BodyCapacitySO[] vital) => Create<BodyPhysiologySO>(name, so =>
        {
            so.FindProperty("bloodPerWound").doubleValue = blood;
            so.FindProperty("bloodRecoveryPerSecond").doubleValue = recovery;
            foreach (var capacity in vital) Append(so.FindProperty("vitalCapacities"), capacity);
        });

        private static void Contribute(string name, params (BodyCapacitySO, double)[] values)
        {
            var part = Require<BodyPartSO>(Folder + Parts + "/" + name + ".asset");
            using var data = new SerializedObject(part);
            AddCapacityValues(data.FindProperty("contributions"), "amount", values);
            if (data.ApplyModifiedPropertiesWithoutUndo()) AssetDatabase.SaveAssetIfDirty(part);
        }

        private static void Install(BodyPlanSO plan, BodyPhysiologySO rule, params (BodyCapacitySO, double)[] values)
        {
            using var data = new SerializedObject(plan);
            SetDefaultIfEmpty(data.FindProperty("physiology"), rule);
            AddCapacityValues(data.FindProperty("capacities"), "baseline", values);
            if (data.ApplyModifiedPropertiesWithoutUndo()) AssetDatabase.SaveAssetIfDirty(plan);
        }

        private static void AddCapacityValues(SerializedProperty list, string field, (BodyCapacitySO capacity, double amount)[] values)
        {
            foreach (var (capacity, amount) in values)
            {
                int i = 0;
                while (i < list.arraySize && list.GetArrayElementAtIndex(i).FindPropertyRelative("capacity").objectReferenceValue != capacity) i++;
                if (i < list.arraySize) continue;
                var entry = list.GetArrayElementAtIndex(list.arraySize++);
                entry.FindPropertyRelative("capacity").objectReferenceValue = capacity;
                entry.FindPropertyRelative(field).doubleValue = amount;
                var optional = entry.FindPropertyRelative("optionalForOtherPlans");
                if (optional != null) optional.boolValue = true;
            }
        }

        private static NeedBurdenSO Burden(string name, string id, ResidentNeedSO need, double acutePerSecond,
            double acuteLimit, double recoveryPerSecond, double permanentAfterSeconds, double permanentPerSecond,
            double permanentLimit, bool treatAcute, bool treatLasting) =>
            Create<NeedBurdenSO>(name, data =>
            {
                data.FindProperty("id").stringValue = id;
                data.FindProperty("need").objectReferenceValue = need;
                data.FindProperty("satisfactionBelow").doubleValue = .2;
                data.FindProperty("acutePerSecond").doubleValue = acutePerSecond;
                data.FindProperty("acuteLimit").doubleValue = acuteLimit;
                data.FindProperty("recoveryPerSecond").doubleValue = recoveryPerSecond;
                data.FindProperty("permanentAfterSeconds").doubleValue = permanentAfterSeconds;
                data.FindProperty("permanentPerSecond").doubleValue = permanentPerSecond;
                data.FindProperty("permanentLimit").doubleValue = permanentLimit;
                data.FindProperty("treatAcute").boolValue = treatAcute;
                data.FindProperty("treatLasting").boolValue = treatLasting;
            });

        private static void InstallBurdens(BodyPlanSO plan, params (string slot, NeedBurdenSO rule)[] bindings)
        {
            using var data = new SerializedObject(plan);
            var slots = data.FindProperty("slots");
            var burdens = data.FindProperty("burdens");
            foreach (var binding in bindings)
            {
                var target = FindSlot(slots, binding.slot, plan);
                bool exists = false;
                for (int i = 0; i < burdens.arraySize; i++)
                {
                    var entry = burdens.GetArrayElementAtIndex(i);
                    if (entry.FindPropertyRelative("slot").objectReferenceValue == target &&
                        entry.FindPropertyRelative("rule").objectReferenceValue == binding.rule)
                    {
                        exists = true;
                        break;
                    }
                }
                if (exists) continue;
                var added = burdens.GetArrayElementAtIndex(burdens.arraySize++);
                added.FindPropertyRelative("slot").objectReferenceValue = target;
                added.FindPropertyRelative("rule").objectReferenceValue = binding.rule;
            }
            if (data.ApplyModifiedPropertiesWithoutUndo()) AssetDatabase.SaveAssetIfDirty(plan);
        }

        private static BodySlotSO FindSlot(SerializedProperty slots, string id, BodyPlanSO plan)
        {
            for (int i = 0; i < slots.arraySize; i++)
            {
                var slot = (BodySlotSO)slots.GetArrayElementAtIndex(i).objectReferenceValue;
                if (!slot) continue;
                using var data = new SerializedObject(slot);
                if (data.FindProperty("id").stringValue == id) return slot;
            }
            throw new InvalidOperationException($"Missing body slot {id} on {plan.name}.");
        }

        private static BodyPartSO Part(string key, double health, BodyCapacitySO capacity = null) =>
            Create<BodyPartSO>(Parts + "/" + key, so =>
            {
                so.FindProperty("id").stringValue = "part:" + key;
                so.FindProperty("maxHealth").doubleValue = health;
                if (!capacity) return;
                var contributions = so.FindProperty("contributions");
                contributions.arraySize = 1;
                var entry = contributions.GetArrayElementAtIndex(0);
                entry.FindPropertyRelative("capacity").objectReferenceValue = capacity;
                entry.FindPropertyRelative("amount").doubleValue = 1;
            });

        private static BodyPlanSO Plan(string name, string id, BodyCapacitySO capacity, double baseline,
            Action<SlotAssets> populate) =>
            Create<BodyPlanSO>(name, data =>
            {
                data.FindProperty("id").stringValue = id;
                var rules = data.FindProperty("capacities");
                rules.arraySize = 1;
                var rule = rules.GetArrayElementAtIndex(0);
                rule.FindPropertyRelative("capacity").objectReferenceValue = capacity;
                rule.FindPropertyRelative("baseline").doubleValue = baseline;
                var slots = new SlotAssets(name + " slots", data.FindProperty("slots"));
                populate(slots);
            });

        private sealed class SlotAssets
        {
            private readonly string folder;
            private readonly SerializedProperty entries;

            internal SlotAssets(string folder, SerializedProperty entries)
            {
                this.folder = folder;
                this.entries = entries;
                EnsureFolder(folder);
            }

            internal BodySlotSO Add(string id, string label, BodyPartSO part, BodySlotSO parent = null)
            {
                var slot = Create<BodySlotSO>(folder + "/" + id.Replace(':', '-'), data =>
                {
                    data.FindProperty("id").stringValue = id;
                    data.FindProperty("displayName").stringValue = label;
                    data.FindProperty("part").objectReferenceValue = part;
                    data.FindProperty("parent").objectReferenceValue = parent;
                });
                Append(entries, slot);
                return slot;
            }

            internal void Pair(string id, string label, BodyPartSO part, BodySlotSO parent)
            {
                Add(id + ":left", "왼쪽 " + label, part, parent);
                Add(id + ":right", "오른쪽 " + label, part, parent);
            }
        }

        private static void EnsureFolder(string name)
        {
            if (!AssetDatabase.IsValidFolder(Folder + name) && string.IsNullOrEmpty(AssetDatabase.CreateFolder(WorldContentAssetSetup.Folder, name)))
                throw new InvalidOperationException("Could not create body content folder " + Folder + name);
        }

        private static void SetDefaultIfEmpty(SerializedProperty property, ScriptableObject definition)
        {
            if (!property.objectReferenceValue) property.objectReferenceValue = definition;
        }
    }
}
