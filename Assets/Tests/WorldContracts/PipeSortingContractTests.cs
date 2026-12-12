using System;
using DungeonStory.World.Content;
using DungeonStory.World.Environment;
using DungeonStory.World.Industry;
using DungeonStory.World.Persistence;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace DungeonStory.Tests.WorldContracts
{
    public sealed class PipeSortingContractTests
    {
        private const string Folder = "Assets/Settings/World/SandboxContent/";

        [Test]
        public static void AuthoredPipeSorterRoutesBothRotatedExitsAndRejectsInvalidBranches()
        {
            var sorter = ScriptableObject.CreateInstance("FacilityPipeSortingSO");
            var inventory = ScriptableObject.CreateInstance<FacilityInventorySO>();
            var blueprint = ScriptableObject.CreateInstance<FacilityBlueprintSO>();
            var catalog = UnityEngine.Object.Instantiate(AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>(Folder + "WorldCatalog.asset"));
            try
            {
                Assert.That(sorter, Is.Not.Null);
                using (var edit = new SerializedObject(sorter))
                {
                    edit.FindProperty("initialFluid").objectReferenceValue = AssetDatabase.LoadAssetAtPath<WorldItemSO>(Folder + "Water.asset");
                    edit.FindProperty("matchingOutput").intValue = 3;
                    edit.FindProperty("otherOutput").intValue = 2;
                    edit.ApplyModifiedPropertiesWithoutUndo();
                }
                using (var edit = new SerializedObject(inventory))
                {
                    edit.FindProperty("transport").intValue = (int)TransportRole.Pipe;
                    edit.FindProperty("fluidCapacity").intValue = 8;
                    edit.FindProperty("fluidIn").intValue = (int)FacilityPortSides.All;
                    edit.FindProperty("fluidOut").intValue = (int)FacilityPortSides.Rear;
                    edit.ApplyModifiedPropertiesWithoutUndo();
                }
                using (var edit = new SerializedObject(blueprint))
                {
                    edit.FindProperty("id").stringValue = "authored-pipe-sorter";
                    var materials = edit.FindProperty("materials");
                    materials.arraySize = 1;
                    materials.GetArrayElementAtIndex(0).FindPropertyRelative("item").objectReferenceValue =
                        AssetDatabase.LoadAssetAtPath<WorldItemSO>(Folder + "Wood.asset");
                    materials.GetArrayElementAtIndex(0).FindPropertyRelative("units").intValue = 1;
                    edit.FindProperty("layer").intValue = (int)OccupancyLayer.FloorOverlay;
                    var features = edit.FindProperty("features");
                    features.arraySize = 2;
                    features.GetArrayElementAtIndex(0).objectReferenceValue = sorter;
                    features.GetArrayElementAtIndex(1).objectReferenceValue = inventory;
                    edit.ApplyModifiedPropertiesWithoutUndo();
                }
                using (var edit = new SerializedObject(catalog))
                {
                    var entries = edit.FindProperty("facilities");
                    int index = entries.arraySize++;
                    entries.GetArrayElementAtIndex(index).objectReferenceValue = blueprint;
                    edit.ApplyModifiedPropertiesWithoutUndo();
                }
                DungeonStory.World.Runtime.GridWorld Create() => catalog.CreateWorld(3, 2, new CellData(TerrainKind.Ground, CellArea.Interior));
                Assert.Throws<ArgumentException>(() => Create());
                using (var edit = new SerializedObject(inventory))
                {
                    edit.FindProperty("fluidOut").intValue = (int)(FacilityPortSides.Rear | FacilityPortSides.Right);
                    edit.ApplyModifiedPropertiesWithoutUndo();
                }
                using (var edit = new SerializedObject(sorter))
                {
                    edit.FindProperty("matchingOutput").intValue = 2;
                    edit.ApplyModifiedPropertiesWithoutUndo();
                    Assert.Throws<ArgumentException>(() => Create());
                    edit.FindProperty("matchingOutput").intValue = 3;
                    edit.ApplyModifiedPropertiesWithoutUndo();
                }
                var world = Create();
                for (int x = 1; x <= 2; x++)
                    Assert.That(world.TryChangeBoundary(new BoundaryCoord(x, 1, BoundaryAxis.Horizontal),
                        new CellBoundary(BoundaryKind.Floor), out _, out _), Is.True);
                var f = world.Facilities;
                Assert.That(f.TryPlaceForSetup("sorter", "authored-pipe-sorter", new CellCoord(1, 1), 1, out var reason), Is.True, reason);
                Assert.That(f.TryPlaceForSetup("matching", "pipe", new CellCoord(2, 1), 0, out reason), Is.True, reason);
                Assert.That(f.TryPlaceForSetup("other", "tank", new CellCoord(1, 0), 0, out reason), Is.True, reason);
                Assert.That(f.TryGetSnapshot("sorter", out var state), Is.True);
                Assert.That(state.Filter, Is.EqualTo("water"));
                Assert.That(state.Definition.FilteredOutputSide, Is.EqualTo(3));
                Assert.That(state.Definition.DefaultOutputSide, Is.EqualTo(2));
                Assert.That(f.TryFillFluid("sorter", "water", 2), Is.True);
                var save = GridWorldPersistence.CaptureForSceneReload(world);
                Assert.That(GridWorldPersistence.TryRestoreForSceneReload(save, world, out world, out reason), Is.True, reason);
                world.Tick(.2, new EnvironmentStepInputs(20, 70));
                f = world.Facilities;
                Assert.That(f.TryGetSnapshot("matching", out state), Is.True);
                Assert.That(state.FluidUnits, Is.EqualTo(2));
                Assert.That(f.ConfigureFilter("sorter", "wood"), Is.True);
                Assert.That(f.TryFillFluid("sorter", "water", 2), Is.True);
                world.Tick(.2, new EnvironmentStepInputs(20, 70));
                Assert.That(f.TryGetSnapshot("other", out state), Is.True);
                Assert.That(state.FluidUnits, Is.EqualTo(2), "Expected the authored default exit to deliver its nonmatching fluid.");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(catalog);
                UnityEngine.Object.DestroyImmediate(blueprint);
                UnityEngine.Object.DestroyImmediate(inventory);
                UnityEngine.Object.DestroyImmediate(sorter);
            }
        }
    }
}
