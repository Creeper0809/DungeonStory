using System;
using System.Linq;
using DungeonStory.World.Content;
using DungeonStory.World.Persistence;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using static DungeonStory.Tests.WorldContracts.ProductionOrderTests;

namespace DungeonStory.Tests.WorldContracts
{
    public sealed class ReviewProductionRestoreTests
    {
        [Test]
        public void CapturedAutomaticPlansRestoreWithTheirConfiguredTarget()
        {
            var world = AutomaticProductionWorldTests.CreateSharedScene();
            var saved = ResidentNeedTests.Save(world);
            Assert.That(saved.industry.facilities.Single(row => row.id == "kiln").usesProductionOrders, Is.True);
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved, world, out var restored, out var error), Is.True, error);
            Assert.That(AutomaticProductionWorldTests.Plan(restored).Target, Is.EqualTo(3));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void DisabledProductionFlagRejectsSavedPlansOrAutomaticRecipe(bool activeRecipeOnly)
        {
            var world = AutomaticProductionWorldTests.CreateSharedScene();
            var saved = ResidentNeedTests.Save(world);
            var kiln = saved.industry.facilities.Single(row => row.id == "kiln");
            kiln.usesProductionOrders = false;
            if (activeRecipeOnly)
            {
                kiln.production.plans = Array.Empty<SavedProductionPlan>();
                kiln.production.automaticRecipe = "ingot";
            }
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved, world, out var rejected, out var error), Is.False);
            Assert.That(rejected, Is.Null);
            Assert.That(error, Does.Contain("kiln"));
            Assert.That(AutomaticProductionWorldTests.Plan(world).Target, Is.EqualTo(3));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void AuthoredDefaultPlanRequiresProductionFlagEvenWithoutSavedPlanRows(bool nullQueue)
        {
            const string folder = "Assets/Settings/World/SandboxContent/";
            var catalog = UnityEngine.Object.Instantiate(AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>(folder + "WorldCatalog.asset"));
            var blueprint = UnityEngine.Object.Instantiate(AssetDatabase.LoadAssetAtPath<FacilityBlueprintSO>(folder + "SmeltingKiln.asset"));
            var feature = ScriptableObject.CreateInstance<FacilityProductionPlanSO>();
            try
            {
                using (var data = new SerializedObject(feature))
                {
                    data.FindProperty("recipe").objectReferenceValue = AssetDatabase.LoadAssetAtPath<FacilityRecipeSO>(folder + "SmeltingRecipe.asset");
                    data.FindProperty("target").intValue = 2;
                    data.ApplyModifiedPropertiesWithoutUndo();
                }
                using (var data = new SerializedObject(blueprint))
                {
                    var rows = data.FindProperty("features");
                    rows.arraySize++;
                    rows.GetArrayElementAtIndex(rows.arraySize - 1).objectReferenceValue = feature;
                    data.ApplyModifiedPropertiesWithoutUndo();
                }
                using (var data = new SerializedObject(catalog))
                {
                    var rows = data.FindProperty("facilities");
                    bool replaced = false;
                    for (int i = 0; i < rows.arraySize; i++)
                        if ((rows.GetArrayElementAtIndex(i).objectReferenceValue as FacilityBlueprintSO)?.Id == blueprint.Id)
                        {
                            rows.GetArrayElementAtIndex(i).objectReferenceValue = blueprint;
                            replaced = true;
                            break;
                        }
                    Assert.That(replaced, Is.True);
                    data.ApplyModifiedPropertiesWithoutUndo();
                }
                var world = catalog.CreateWorld(20, 1, new CellData(TerrainKind.Ground, CellArea.Interior));
                Place(world, "kiln", blueprint.Id, 8);
                var saved = ResidentNeedTests.Save(world);
                Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved, world, out var restored, out var error), Is.True, error);
                Assert.That(AutomaticProductionWorldTests.Plan(restored).Target, Is.EqualTo(2));
                var kiln = saved.industry.facilities.Single(row => row.id == "kiln");
                kiln.usesProductionOrders = false;
                kiln.production = nullQueue ? null : new SavedProductionQueue();
                Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved, world, out var rejected, out error), Is.False);
                Assert.That(rejected, Is.Null);
                Assert.That(error, Does.Contain("kiln"));
                Assert.That(AutomaticProductionWorldTests.Plan(world).Target, Is.EqualTo(2));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(feature);
                UnityEngine.Object.DestroyImmediate(blueprint);
                UnityEngine.Object.DestroyImmediate(catalog);
            }
        }
    }
}
