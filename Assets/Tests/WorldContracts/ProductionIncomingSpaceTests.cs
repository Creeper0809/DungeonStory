using DungeonStory.World.Content;
using DungeonStory.World.Environment;
using DungeonStory.World.Industry;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace DungeonStory.Tests.WorldContracts
{
    public static class ProductionIncomingSpaceTests
    {
        private const string Folder = "Assets/Settings/World/SandboxContent/";

        [TestCase(false)]
        [TestCase(true)]
        public static void IncomingDeliveryBlocksPositiveGrowthInContinuousAndOrderedModes(bool ordered)
        {
            var catalog = Object.Instantiate(AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>(Folder + "WorldCatalog.asset"));
            var blueprint = ScriptableObject.CreateInstance<FacilityBlueprintSO>();
            var inventory = ScriptableObject.CreateInstance<FacilityInventorySO>();
            var recipe = ScriptableObject.CreateInstance<FacilityRecipeSO>();
            try
            {
                using (var data = new SerializedObject(inventory))
                {
                    data.FindProperty("capacity").intValue = 2;
                    var targets = data.FindProperty("replenishmentTargets");
                    targets.arraySize = 1;
                    Amount(targets.GetArrayElementAtIndex(0), "Ore", 2);
                    data.ApplyModifiedPropertiesWithoutUndo();
                }
                using (var data = new SerializedObject(recipe))
                {
                    data.FindProperty("seconds").floatValue = 1;
                    var inputs = data.FindProperty("inputs");
                    inputs.arraySize = 1;
                    Amount(inputs.GetArrayElementAtIndex(0), "Ore", 1);
                    var outputs = data.FindProperty("outputs");
                    outputs.arraySize = 1;
                    Amount(outputs.GetArrayElementAtIndex(0), "Ingot", 2);
                    data.ApplyModifiedPropertiesWithoutUndo();
                }
                using (var data = new SerializedObject(blueprint))
                {
                    data.FindProperty("id").stringValue = "positive-growth-processor";
                    data.FindProperty("productionStaffing").enumValueIndex = 2;
                    var materials = data.FindProperty("materials");
                    materials.arraySize = 1;
                    Amount(materials.GetArrayElementAtIndex(0), "Ore", 1);
                    var features = data.FindProperty("features");
                    features.arraySize = 2;
                    features.GetArrayElementAtIndex(0).objectReferenceValue = inventory;
                    features.GetArrayElementAtIndex(1).objectReferenceValue = recipe;
                    data.ApplyModifiedPropertiesWithoutUndo();
                }
                using (var data = new SerializedObject(catalog))
                {
                    var facilities = data.FindProperty("facilities");
                    facilities.arraySize++;
                    facilities.GetArrayElementAtIndex(facilities.arraySize - 1).objectReferenceValue = blueprint;
                    data.ApplyModifiedPropertiesWithoutUndo();
                }
                var world = catalog.CreateWorld(64, 1, new CellData(TerrainKind.Ground, CellArea.Interior));
                Assert.That(world.Facilities.TryPlaceForSetup("source", "warehouse", new CellCoord(1, 0), 0, out var error), Is.True, error);
                Assert.That(world.Facilities.TryPlaceForSetup("processor", blueprint.Id, new CellCoord(50, 0), 0, out error), Is.True, error);
                Assert.That(world.Facilities.TryDepositItem("source", "ore", 1), Is.True);
                Assert.That(world.Construction.Workforce.TryAdd("carrier", default, 4), Is.True);
                var air = new EnvironmentStepInputs(20, 70);
                for (int i = 0; i < 20 && world.Facilities.IncomingUnits("processor", "ore") == 0; i++) world.Tick(.1, air);
                Assert.That(world.Facilities.IncomingUnits("processor", "ore"), Is.EqualTo(1), "A dispatched worker owns a real incoming delivery claim.");
                Assert.That(world.Facilities.TryDepositItem("processor", "ore", 1), Is.True);
                if (ordered) Assert.That(world.Facilities.TryQueueProduction("processor", 2), Is.True);
                Assert.That(world.Facilities.TryReadProduction("processor", out var production), Is.True);
                Assert.That(production.IsContinuous, Is.EqualTo(!ordered));
                Assert.That(production.RequiresResident, Is.False);
                for (int i = 0; i < 10; i++) world.Tick(.1, air);
                Assert.That(world.Facilities.IncomingUnits("processor", "ore"), Is.EqualTo(1));
                Assert.That(world.Facilities.TryGetSnapshot("processor", out var blocked), Is.True);
                Assert.That(blocked.Inventory.Count("ore"), Is.EqualTo(1));
                Assert.That(blocked.Inventory.Count("ingot"), Is.Zero, "The last slot belongs to the incoming delivery.");
                Assert.That(blocked.Progress, Is.Zero);
                Assert.That(world.Facilities.TryReadProductionReadiness("processor", production.RecipeKey, out var readiness), Is.True);
                Assert.That(readiness.Kind, Is.EqualTo(ProductionReadinessKind.OutputFull));
                Assert.That(readiness.Shortages, Is.Empty);
                Assert.That(world.Construction.Workforce.SetPaused("carrier", true), Is.True);
                Assert.That(world.Facilities.IncomingUnits("processor", "ore"), Is.Zero);
                Assert.That(world.Facilities.TryReadProductionReadiness("processor", production.RecipeKey, out readiness), Is.True);
                Assert.That(readiness.Kind, Is.EqualTo(ProductionReadinessKind.Ready));
                for (int i = 0; i < 20; i++) world.Tick(.1, air);
                Assert.That(world.Facilities.TryGetSnapshot("processor", out var completed), Is.True);
                Assert.That(completed.Inventory.Count("ore"), Is.Zero);
                Assert.That(completed.Inventory.Count("ingot"), Is.EqualTo(2), "Releasing the claim lets either mode use the same positive-growth recipe.");
            }
            finally
            {
                Object.DestroyImmediate(catalog); Object.DestroyImmediate(blueprint);
                Object.DestroyImmediate(inventory); Object.DestroyImmediate(recipe);
            }
        }

        private static void Amount(SerializedProperty amount, string asset, int units)
        {
            amount.FindPropertyRelative("item").objectReferenceValue = AssetDatabase.LoadAssetAtPath<WorldItemSO>(Folder + asset + ".asset");
            amount.FindPropertyRelative("units").intValue = units;
        }
    }
}
