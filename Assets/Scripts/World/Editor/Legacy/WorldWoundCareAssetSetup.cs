using DungeonStory.World.Content;
using UnityEditor;
using static DungeonStory.World.Editor.WorldPassageAssetSetup;

namespace DungeonStory.World.Editor
{
    public static class WorldWoundCareAssetSetup
    {
        private const string Folder = "Assets/Settings/World/SandboxContent/";
        public static void Install()
        {
            var catalog = Require<WorldContentCatalogSO>(Folder + "WorldCatalog.asset");
            var human = Require<BodyPlanSO>(Folder + "Human body.asset");
            var rule = Create<BodyWoundMendingSO>("Human wound recovery", data =>
            {
                data.FindProperty("patientRecovery").objectReferenceValue =
                    Require<CharacterPerformanceSO>(Folder + "Performance/performance_medical_wound-recovery.asset");
                data.FindProperty("healthPerSecond").doubleValue = .4;
            });
            using (var body = new SerializedObject(human))
            {
                var recovery = body.FindProperty("woundMending");
                if (!recovery.objectReferenceValue) recovery.objectReferenceValue = rule;
                if (body.ApplyModifiedPropertiesWithoutUndo()) AssetDatabase.SaveAssetIfDirty(human);
            }
            var item = Create<WorldItemSO>("Wound dressing", data =>
            {
                data.FindProperty("id").stringValue = "item:wound-dressing";
                data.FindProperty("unitMassGrams").intValue = 50;
            });
            var effect = Create<DressWoundEffectSO>("Apply dressing", data =>
            {
                data.FindProperty("dressing").objectReferenceValue = item;
                data.FindProperty("bloodLossRelief").doubleValue = .08;
            });
            var procedure = Create<SurgerySO>("Dress wound", data =>
            {
                data.FindProperty("id").stringValue = "treatment:wound-dressing";
                data.FindProperty("displayName").stringValue = "상처 응급 처치";
                data.FindProperty("workSeconds").doubleValue = 1;
                data.FindProperty("baseSuccess").doubleValue = 1;
                data.FindProperty("isFieldAid").boolValue = true;
                data.FindProperty("operatorSpeed").objectReferenceValue =
                    Require<CharacterPerformanceSO>(Folder + "Performance/performance_medical_treatment-speed.asset");
                data.FindProperty("effect").objectReferenceValue = effect;
            });
            using var settings = new SerializedObject(catalog);
            Append(settings.FindProperty("items"), item);
            Append(settings.FindProperty("surgeries"), procedure);
            InstallMedicalBed(settings);
            if (settings.ApplyModifiedPropertiesWithoutUndo()) AssetDatabase.SaveAssetIfDirty(catalog);
        }

        public static void InstallRescueContent()
        {
            Install();
            // Upgrade the two procedures that shipped before rescue roles were authored.
            SetRole("Dress wound", "isFieldAid");
            SetRole("Wound repair operation", "bedsideCare");
        }

        private static void SetRole(string file, string field)
        {
            var procedure = Require<SurgerySO>(Folder + file + ".asset");
            using var data = new SerializedObject(procedure);
            data.FindProperty(field).boolValue = true;
            if (data.ApplyModifiedPropertiesWithoutUndo()) AssetDatabase.SaveAssetIfDirty(procedure);
        }

        private static void InstallMedicalBed(SerializedObject settings)
        {
            var tag = Create<WorldTagSO>("Medical bed service", data =>
                data.FindProperty("id").stringValue = "#medical-bed");
            var seats = Create<FacilitySeatsSO>("Medical bed places", data =>
            {
                data.FindProperty("medicalBed").boolValue = true;
                data.FindProperty("serviceTag").objectReferenceValue = tag;
            });
            var bed = Create<FacilityBlueprintSO>("Medical bed", data =>
            {
                data.FindProperty("id").stringValue = "medical-bed";
                WorldContentAssetSetup.Amounts(data, "materials", (Require<WorldItemSO>(Folder + "Wood.asset"), 2));
                var features = data.FindProperty("features");
                Append(features, seats);
                Append(features, Require<FacilityInteractionSO>(Folder + "Bed sleeping position.asset"));
            });
            Append(settings.FindProperty("tags"), tag);
            Append(settings.FindProperty("facilities"), bed);
        }
    }
}
