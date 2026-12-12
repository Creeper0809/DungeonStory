using System;
using DungeonStory.World.Content;
using DungeonStory.World.Environment;
using DungeonStory.World.Liquids;
using DungeonStory.World.Persistence;
using DungeonStory.World.ResourceSites;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace DungeonStory.Tests.WorldContracts
{
    public static class FacilityWaterPlacementContractTests
    {
        public static void Verify()
        {
            PreviewAndConstructionShareWaterPermission(49, false, true);
            PreviewAndConstructionShareWaterPermission(50, false, false);
            PreviewAndConstructionShareWaterPermission(500, false, false);
            PreviewAndConstructionShareWaterPermission(500, true, true);
            WaterBelowDrySupportedFloorDoesNotBlockPlacement();
            ExistingFloodedFacilitySurvivesRestore();
        }

        [TestCase(49, false, true)]
        [TestCase(50, false, false)]
        [TestCase(500, false, false)]
        [TestCase(500, true, true)]
        public static void PreviewAndConstructionShareWaterPermission(int units, bool allowsWater, bool expected)
        {
            WithBlueprint(allowsWater, (catalog, blueprint) =>
            {
                var world = catalog.CreateWorld(8, 1, new CellData(TerrainKind.Ground, CellArea.Interior),
                    naturalEnvironment: Setup(new[] { new LiquidCellVolume(new CellCoord(2, 0), "water", units) }));
                // The origin is dry: every cell of the authored footprint must be checked.
                var origin = new CellCoord(1, 0);
                Assert.That(world.Construction.CanStart("water-site", blueprint.Id, origin, 0, out var error), Is.EqualTo(expected), error);
                Assert.That(world.Construction.TryStart("water-site", blueprint.Id, origin, 0, out error), Is.EqualTo(expected), error);
                if (!expected)
                {
                    Assert.That(error, Is.EqualTo(GridFailure.NotBuildable.ToString()));
                    Assert.That(world.Grid.TryGetPlacement("water-site", out _), Is.False);
                    Assert.That(world.Construction.SiteSnapshots.Count, Is.Zero);
                }
            });
        }

        [Test]
        public static void WaterBelowDrySupportedFloorDoesNotBlockPlacement()
        {
            WithBlueprint(false, (catalog, blueprint) =>
            {
                var world = catalog.CreateWorld(8, 2, new CellData(TerrainKind.Ground, CellArea.Interior),
                    naturalEnvironment: Setup(new[] { new LiquidCellVolume(new CellCoord(1, 0), "water", 1000), new LiquidCellVolume(new CellCoord(2, 0), "water", 1000) }));
                for (int x = 1; x <= 2; x++)
                    Assert.That(world.TryChangeBoundary(new BoundaryCoord(x, 1, BoundaryAxis.Horizontal), new CellBoundary(BoundaryKind.Floor), out _, out var failure), Is.True, failure.ToString());
                Assert.That(world.Construction.CanStart("bridge-site", blueprint.Id, new CellCoord(1, 1), 0, out var error), Is.True, error);
                Assert.That(world.Construction.TryStart("bridge-site", blueprint.Id, new CellCoord(1, 1), 0, out error), Is.True, error);
            });
        }

        [Test]
        public static void ExistingFloodedFacilitySurvivesRestore()
        {
            WithBlueprint(false, (catalog, blueprint) =>
            {
                var origin = new CellCoord(1, 0);
                var setup = new NaturalEnvironmentSetup(new LiquidDefinition("water", 1000, 1, 1), Array.Empty<LiquidCellVolume>(),
                    new[] { new ResourceSiteDefinition("placement-flood", "water", 10000, true) },
                    new[] { new ResourceSitePlacement("source", "placement-flood", origin) });
                var world = catalog.CreateWorld(8, 1, new CellData(TerrainKind.Ground, CellArea.Interior), naturalEnvironment: setup);
                Assert.That(world.Facilities.TryPlaceForSetup("existing", blueprint.Id, origin, 0, out var error), Is.True, error);
                for (int i = 0; i < 30; i++) world.Tick(.1, new EnvironmentStepInputs(20, 70));
                Assert.That(world.Liquids.DepthAt(origin), Is.GreaterThanOrEqualTo(.05f));
                Assert.That(world.Facilities.TryGetSnapshot("existing", out _), Is.True);
                var saved = GridWorldPersistence.CaptureForSceneReload(world);
                Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved, world, out var restored, out error), Is.True, error);
                Assert.That(restored.Facilities.TryGetSnapshot("existing", out _), Is.True);
                Assert.That(restored.Liquids.DepthAt(origin), Is.EqualTo(world.Liquids.DepthAt(origin)));
            });
        }

        private static NaturalEnvironmentSetup Setup(LiquidCellVolume[] water) => new(new LiquidDefinition("water", 1000, 1, 1), water, null, null);

        private static void WithBlueprint(bool allowsWater, Action<WorldContentCatalogSO, FacilityBlueprintSO> test)
        {
            var blueprint = ScriptableObject.CreateInstance<FacilityBlueprintSO>();
            var catalog = Object.Instantiate(AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>("Assets/Settings/World/SandboxContent/WorldCatalog.asset"));
            try
            {
                using (var values = new SerializedObject(blueprint))
                {
                    values.FindProperty("id").stringValue = "contract:water-placement";
                    values.FindProperty("allowsWaterPlacement").boolValue = allowsWater;
                    var materials = values.FindProperty("materials"); materials.arraySize = 1;
                    materials.GetArrayElementAtIndex(0).FindPropertyRelative("item").objectReferenceValue =
                        AssetDatabase.LoadAssetAtPath<WorldItemSO>("Assets/Settings/World/SandboxContent/Wood.asset");
                    materials.GetArrayElementAtIndex(0).FindPropertyRelative("units").intValue = 1;
                    var cells = values.FindProperty("cells"); cells.arraySize = 2;
                    cells.GetArrayElementAtIndex(0).vector2IntValue = Vector2Int.zero;
                    cells.GetArrayElementAtIndex(1).vector2IntValue = Vector2Int.right;
                    values.ApplyModifiedPropertiesWithoutUndo();
                }
                using (var values = new SerializedObject(catalog))
                {
                    var facilities = values.FindProperty("facilities"); int at = facilities.arraySize++;
                    facilities.GetArrayElementAtIndex(at).objectReferenceValue = blueprint;
                    values.ApplyModifiedPropertiesWithoutUndo();
                }
                test(catalog, blueprint);
            }
            finally { Object.DestroyImmediate(catalog); Object.DestroyImmediate(blueprint); }
        }
    }
}
