using DungeonStory.World.Authoring;
using DungeonStory.World.Content;
using DungeonStory.World.Industry;
using DungeonStory.World.Spatial;
using UnityEditor;
using UnityEngine;
using static DungeonStory.World.Editor.WorldPassageAssetSetup;

namespace DungeonStory.World.Editor
{
    public static class WorldConstructionAssetSetup
    {
        private const string Folder = WorldContentAssetSetup.Folder + "/";

        public static void Generate()
        {
            var wiring = Create<ConstructionSkillSO>("Electrical installation", so =>
                so.FindProperty("id").stringValue = "electrical-installation");
            var electrician = Create<BuilderProfileSO>("Electrician", so => Append(so.FindProperty("skills"), wiring));
            var foundation = Create<ConstructionStageSO>("Worklight footing", so =>
                Stage(so, "footing", Require<WorldItemSO>(Folder + "Stone.asset"), 2, 2));
            var assembly = Create<ConstructionStageSO>("Worklight wiring", so =>
            {
                Stage(so, "wiring", Require<WorldItemSO>(Folder + "Ingot.asset"), 1, 1);
                Append(so.FindProperty("requiredSkills"), wiring);
            });
            var connection = Create<ConnectedBuildConditionSO>("Power connection required", so =>
                so.FindProperty("medium").enumValueIndex = (int)PortMedium.Power);
            var fixture = Create<FacilityBlueprintSO>("Wired worklight", so =>
            {
                so.FindProperty("id").stringValue = "wired-worklight";
                Append(so.FindProperty("stages"), foundation);
                Append(so.FindProperty("stages"), assembly);
                Append(so.FindProperty("buildConditions"), connection);
                Append(so.FindProperty("features"), Require<FacilityPowerSO>(Folder + "MachinePower.asset"));
                Append(so.FindProperty("features"), Require<FacilityEmissionSO>(Folder + "PoweredAreaLight.asset"));
            });

            var catalog = Require<WorldContentCatalogSO>(Folder + "WorldCatalog.asset");
            var grid = Require<GridDefinitionSO>(WorldContentAssetSetup.GridAsset);
            using (var edit = new SerializedObject(catalog))
            {
                Append(edit.FindProperty("constructionSkills"), wiring);
                Append(edit.FindProperty("facilities"), fixture);
                edit.ApplyModifiedPropertiesWithoutUndo();
            }
            using (var edit = new SerializedObject(grid))
            {
                Append(edit.FindProperty("builderProfiles"), electrician);
                edit.ApplyModifiedPropertiesWithoutUndo();
            }
            AssetDatabase.SaveAssets();

        }

        private static void Stage(SerializedObject data, string id, WorldItemSO item, int units, float seconds)
        {
            data.FindProperty("id").stringValue = id;
            data.FindProperty("seconds").floatValue = seconds;
            var materials = data.FindProperty("materials");
            materials.arraySize = 1;
            var first = materials.GetArrayElementAtIndex(0);
            first.FindPropertyRelative("item").objectReferenceValue = item;
            first.FindPropertyRelative("units").intValue = units;
        }
    }
}
