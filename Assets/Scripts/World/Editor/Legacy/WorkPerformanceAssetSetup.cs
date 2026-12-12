using DungeonStory.World.Content;
using UnityEditor;
using static DungeonStory.World.Editor.WorldBodyAssetSetup;
using static DungeonStory.World.Editor.WorldPassageAssetSetup;

namespace DungeonStory.World.Editor
{
    public static class WorkPerformanceAssetSetup
    {
        private const string Folder = "Assets/Settings/World/SandboxContent/";

        public static void GenerateForPilot()
        {
            WorldBodyAssetSetup.GenerateAndVerify();
            Generate();
        }



        [MenuItem("DungeonStory/World/Install Hauling and Construction Performance")]
        public static void Generate()
        {
            var fieldwork = Proficiency("Fieldwork", "proficiency:fieldwork");
            var construction = Proficiency("Construction engineering", "proficiency:construction-engineering");

            var haul = Formula("Hauling speed", "performance:work:haul:speed", fieldwork, null, 0,
                ("Mental maintenance", .05, Contribution | Required),
                ("Physical power", .35, Contribution | Bottleneck | Required),
                ("Walking", .25, Contribution | Required),
                ("Power circulation", .15, Contribution | Bottleneck),
                ("Respiratory exchange", .10, Contribution),
                ("Vitality response", .10, Contribution));
            var build = Formula("Construction speed", "performance:work:construct:speed", construction, fieldwork, .20,
                ("Mental maintenance", .10, Contribution | Required),
                ("Visual discernment", .10, Contribution),
                ("Precision manipulation", .25, Contribution | Bottleneck | Required),
                ("Physical power", .25, Contribution | Required),
                ("Walking", .10, Contribution),
                ("Power circulation", .10, Contribution),
                ("Vitality response", .10, Contribution));

            var catalog = Require<WorldContentCatalogSO>(Folder + "WorldCatalog.asset");
            using var edit = new SerializedObject(catalog);
            var hauling = edit.FindProperty("haulingSpeed");
            if (!hauling.objectReferenceValue) hauling.objectReferenceValue = haul;
            var constructionSlot = edit.FindProperty("constructionSpeed");
            if (!constructionSlot.objectReferenceValue) constructionSlot.objectReferenceValue = build;
            edit.ApplyModifiedPropertiesWithoutUndo();
            AssetDatabase.SaveAssets();
        }

        private static WorkProficiencySO Proficiency(string name, string id) =>
            Create<WorkProficiencySO>(name, data => data.FindProperty("id").stringValue = id);

        private static WorkPerformanceFormulaSO Formula(string name, string id, WorkProficiencySO primary,
            WorkProficiencySO secondary, double secondaryWeight, params (string capacity, double weight, int role)[] rows) =>
            Create<WorkPerformanceFormulaSO>(name, data =>
            {
                data.FindProperty("id").stringValue = id;
                data.FindProperty("domain").enumValueIndex = System.Array.IndexOf(data.FindProperty("domain").enumNames, "Work");
                data.FindProperty("resultChannel").enumValueIndex = System.Array.IndexOf(data.FindProperty("resultChannel").enumNames, "Speed");
                data.FindProperty("primaryProficiency").objectReferenceValue = primary;
                data.FindProperty("secondaryProficiency").objectReferenceValue = secondary;
                data.FindProperty("secondaryWeight").doubleValue = secondaryWeight;
                SetCapacityInputs(data, rows);
            });
    }
}
