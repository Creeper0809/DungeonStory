using DungeonStory.World.Content;
using UnityEditor;
using static DungeonStory.World.Editor.WorldPassageAssetSetup;

namespace DungeonStory.World.Editor
{
    internal static class WorldMedicalAssetSetup
    {
        private const string Folder = "Assets/Settings/World/SandboxContent/";

        internal static void Install(BodyImplantSO workHand, BodyImplantSO gripAssist)
        {
            var catalog = Require<WorldContentCatalogSO>(Folder + "WorldCatalog.asset");
            using var world = new SerializedObject(catalog);
            var procedures = world.FindProperty("surgeries");
            var items = world.FindProperty("items");
            var speed = Require<CharacterPerformanceSO>(Folder + "Performance/performance_medical_surgery-speed.asset");
            var success = Require<CharacterPerformanceSO>(Folder + "Performance/performance_medical_surgery-success.asset");
            void Operation(string file, string id, string label, SurgeryEffectSO effect, bool bedsideCare = false)
            {
                var rule = Create<SurgerySO>(file, data =>
                {
                    data.FindProperty("id").stringValue = id;
                    data.FindProperty("displayName").stringValue = label;
                    data.FindProperty("effect").objectReferenceValue = effect;
                    data.FindProperty("bedsideCare").boolValue = bedsideCare;
                    data.FindProperty("operatorSpeed").objectReferenceValue = speed;
                    data.FindProperty("operatorSuccess").objectReferenceValue = success;
                });
                Append(procedures, rule);
            }
            void Implant(string key, string file, string label, BodyImplantSO bodyPart)
            {
                var component = Create<WorldItemSO>(file + " component", data => data.FindProperty("id").stringValue = "item:" + key);
                Append(items, component);
                var effect = Create<FitImplantEffectSO>("Fit " + file, data =>
                {
                    data.FindProperty("component").objectReferenceValue = component;
                    data.FindProperty("implant").objectReferenceValue = bodyPart;
                });
                Operation(file + " operation", "surgery:fit-" + key, label, effect);
            }
            var repair = Create<WoundRepairEffectSO>("Repair damaged tissue", _ => { });
            Operation("Wound repair operation", "surgery:wound-repair", "상처 봉합", repair, bedsideCare: true);
            Implant("work-hand", "Work hand", "작업용 의수 장착", workHand);
            Implant("grip-assist", "Grip assist", "손 보강 장치 이식", gripAssist);
            Operation("Contraception operation", "surgery:contraception", "피임 수술",
                Create<ContraceptionEffectSO>("Contraception effect", _ => { }));
            Operation("Delivery operation", "surgery:delivery", "분만 수술",
                Create<DeliveryEffectSO>("Delivery effect", _ => { }));
            if (world.ApplyModifiedPropertiesWithoutUndo()) AssetDatabase.SaveAssetIfDirty(catalog);
        }
    }
}
