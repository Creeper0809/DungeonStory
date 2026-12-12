using DungeonStory.World.Content;
using DungeonStory.World.Residents;
using UnityEditor;
using UnityEngine;
using static DungeonStory.World.Editor.WorldPassageAssetSetup;

namespace DungeonStory.World.Editor
{
    public static class WorldHealthAssetSetup
    {
        private const string Folder = "Assets/Settings/World/SandboxContent/";
        private static T Load<T>(string name) where T : ScriptableObject => Require<T>(Folder + name + ".asset");



        [MenuItem("DungeonStory/World/Install Health Content")]
        public static void Install()
        {
            var human = Load<BodyPlanSO>("Human body");
            var walking = Load<BodyCapacitySO>("Walking");
            var pregnancy = Create<BodyPregnancySO>("Human pregnancy", data =>
                data.FindProperty("compatibilityGroup").stringValue = "human");
            var aging = Create<BodyAgingSO>("Human aging", data =>
            {
                data.FindProperty("startingYears").doubleValue = 18;
                data.FindProperty("secondsPerYear").doubleValue = 180 * 120;
                var stages = data.FindProperty("stages");
                stages.arraySize = 5;
                SetStage(stages.GetArrayElementAtIndex(0), 0, "영아", ResidentAutonomy.All);
                SetStage(stages.GetArrayElementAtIndex(1), 3, "유아", ResidentAutonomy.Sleep | ResidentAutonomy.Work);
                SetStage(stages.GetArrayElementAtIndex(2), 7, "아동", ResidentAutonomy.Work);
                SetStage(stages.GetArrayElementAtIndex(3), 18, "성년");
                var elder = stages.GetArrayElementAtIndex(4);
                SetStage(elder, 55, "노년");
                var modifiers = elder.FindPropertyRelative("modifiers");
                modifiers.arraySize = 1;
                var modifier = modifiers.GetArrayElementAtIndex(0);
                modifier.FindPropertyRelative("capacity").objectReferenceValue = walking;
                modifier.FindPropertyRelative("factor").doubleValue = .95;
            });

            var woundTrigger = Create<WoundTriggerSO>("Deep wound trigger", data =>
            {
                data.FindProperty("woundFraction").doubleValue = .5;
                data.FindProperty("incubationSeconds").doubleValue = 60;
                data.FindProperty("recoveryWork").doubleValue = 120;
            });
            var fumeTrigger = Create<GasExposureTriggerSO>("Toxic gas exposure trigger", data =>
            {
                data.FindProperty("gasChannel").objectReferenceValue = Load<EnvironmentChannelSO>("Toxic gas");
                data.FindProperty("doseThreshold").doubleValue = 40;
                data.FindProperty("clearancePerSecond").doubleValue = 1;
            });
            var wound = Create<WoundIllnessSO>("Dungeon wound fever", data =>
            {
                data.FindProperty("id").stringValue = "illness:dungeon-wound-fever";
                data.FindProperty("label").stringValue = "던전 상처열";
                data.FindProperty("affectedCapacity").objectReferenceValue = walking;
                data.FindProperty("capacityFactor").doubleValue = .85;
                data.FindProperty("recoveryPerformance").objectReferenceValue =
                    Load<CharacterPerformanceSO>("Performance/performance_medical_disease-recovery");
            });
            var fumes = Create<WoundIllnessSO>("Dungeon fume", data =>
            {
                data.FindProperty("id").stringValue = "illness:dungeon-fume";
                data.FindProperty("label").stringValue = "독기 축적";
                data.FindProperty("affectedCapacity").objectReferenceValue = Load<BodyCapacitySO>("Respiratory exchange");
                data.FindProperty("capacityFactor").doubleValue = .8;
            });
            BindDefaultTrigger(wound, woundTrigger);
            BindDefaultTrigger(fumes, fumeTrigger);
            var replacement = Implant("Workshop hand", "implant:work-hand", "작업용 의수", true, .85);
            var assist = Implant("Grip assist", "implant:grip-assist", "악력 보조기", false, 1.2);
            using (var data = new SerializedObject(human))
            {
                var reproductiveProfile = data.FindProperty("pregnancy");
                if (!reproductiveProfile.objectReferenceValue) reproductiveProfile.objectReferenceValue = pregnancy;
                var age = data.FindProperty("aging");
                if (!age.objectReferenceValue) age.objectReferenceValue = aging;
                var conditions = data.FindProperty("woundIllnesses");
                Append(conditions, wound);
                Append(conditions, fumes);
                var bindings = data.FindProperty("implants");
                BindHands(bindings, replacement);
                BindHands(bindings, assist);
                if (data.ApplyModifiedPropertiesWithoutUndo()) AssetDatabase.SaveAssetIfDirty(human);
            }
            WorldMedicalAssetSetup.Install(replacement, assist);
            if (AssetDatabase.LoadAssetAtPath<FacilityBlueprintSO>(Folder + "Medical bed.asset") == null)
                WorldWoundCareAssetSetup.InstallRescueContent();
            else WorldWoundCareAssetSetup.Install();
            WorldResidentAssetSetup.InstallHealthJournal();
            AssetDatabase.SaveAssets();
        }

        private static void BindDefaultTrigger(WoundIllnessSO illness, IllnessTriggerSO trigger)
        {
            using var data = new SerializedObject(illness);
            var property = data.FindProperty("trigger");
            if (property.objectReferenceValue) return;
            property.objectReferenceValue = trigger;
            data.ApplyModifiedPropertiesWithoutUndo();
            AssetDatabase.SaveAssetIfDirty(illness);
        }

        private static void SetStage(SerializedProperty stage, double years, string label,
            ResidentAutonomy restricted = ResidentAutonomy.None)
        {
            stage.FindPropertyRelative("fromYears").doubleValue = years;
            stage.FindPropertyRelative("label").stringValue = label;
            stage.FindPropertyRelative("restrictedActions").intValue = (int)restricted;
            stage.FindPropertyRelative("modifiers").arraySize = 0;
        }

        private static BodyImplantSO Implant(string name, string id, string label, bool replacesMissing, double factor)
            => Create<BodyImplantSO>(name, data =>
            {
                data.FindProperty("id").stringValue = id;
                data.FindProperty("label").stringValue = label;
                data.FindProperty("replacesMissing").boolValue = replacesMissing;
                data.FindProperty("capacity").objectReferenceValue = Load<BodyCapacitySO>("Precision manipulation");
                data.FindProperty("outputFactor").doubleValue = factor;
            });

        private static void BindHands(SerializedProperty bindings, BodyImplantSO definition)
        {
            for (int i = 0; i < bindings.arraySize; i++)
                if (bindings.GetArrayElementAtIndex(i).FindPropertyRelative("implant").objectReferenceValue == definition) return;
            var binding = bindings.GetArrayElementAtIndex(bindings.arraySize++);
            binding.FindPropertyRelative("implant").objectReferenceValue = definition;
            var slots = binding.FindPropertyRelative("slots");
            slots.arraySize = 2;
            slots.GetArrayElementAtIndex(0).objectReferenceValue = Load<BodySlotSO>("Human body slots/hand-left");
            slots.GetArrayElementAtIndex(1).objectReferenceValue = Load<BodySlotSO>("Human body slots/hand-right");
        }
    }
}
