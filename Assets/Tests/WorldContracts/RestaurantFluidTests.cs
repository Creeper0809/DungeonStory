using System;
using System.Collections.Generic;
using System.Linq;
using DungeonStory.World.Content;
using DungeonStory.World.Environment;
using DungeonStory.World.Industry;
using DungeonStory.World.Persistence;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace DungeonStory.Tests.WorldContracts
{
    public static class RestaurantFluidTests
    {
        private const string Folder = "Assets/Settings/World/SandboxContent/";
        private const string Kitchen = "fluid-kitchen", Menu = "fluid-stew", Food = "survival:preserved_food";
        private static readonly EnvironmentStepInputs Ambient = new(20, 70);

        [TestCase(false)]
        [TestCase(true)]
        public static void PipedMealReservesAndConsumesWaterOnceAcrossReload(bool fluidOnly)
        {
            var world = Create(false, fluidOnly);
            Supply(world);
            Assert.That(world.Shops.TryAdmitDiner(new CellCoord(19, 0), 10, Kitchen, Menu), Is.True);
            AssertReserved(world, fluidOnly);
            world = Reload(world);
            AssertReserved(world, fluidOnly);
            Until(world, () => world.Shops.Customers[0].MealPrepared);
            Assert.That(Read(world).FluidUnits, Is.Zero);
            Assert.That(Read(world).Inventory.Count(Food), Is.EqualTo(fluidOnly ? 2 : 1));
            world = Reload(world);
            Until(world, () => world.Shops.CompletedSales == 1);
            Assert.That(Read(world).FluidUnits, Is.Zero);
            Assert.That(Read(world).Inventory.Count(Food), Is.EqualTo(fluidOnly ? 2 : 1));
        }

        [Test]
        public static void CancellingUnpreparedMealReleasesPipedWaterAfterReload()
        {
            var world = Create(false, false);
            Supply(world);
            Assert.That(world.Shops.TryAdmitDiner(new CellCoord(19, 0), 10, Kitchen, Menu), Is.True);
            world = Reload(world);
            AssertReserved(world, false);
            world.Shops.BeginEvacuation();
            Until(world, () => world.Shops.TotalExited == 1);
            world = Reload(world);
            Assert.That(Read(world).Inventory.Available(Food), Is.EqualTo(2));
            Assert.That(Read(world).FluidUnits, Is.EqualTo(1));
            Assert.That(world.Facilities.TryDrainFluid(Kitchen, "water", 1), Is.True);
            Assert.That(Read(world).FluidUnits, Is.Zero);
            Assert.That(world.Shops.CompletedSales, Is.Zero);
        }

        [Test]
        public static void BuffetCancellationAndResumePreservePipedWaterAcrossReload()
        {
            var world = Create(true, false);
            Supply(world);
            Assert.That(world.Shops.TrySetBuffetPlan(Kitchen, Menu, 0, 1), Is.True);
            Assert.That(world.Shops.TryAssignCook(Kitchen, ResidentNeedTests.Person), Is.True);
            Until(world, () => Read(world).Inventory.Available(Food) == 1);
            AssertReserved(world, false);
            world = Reload(world);
            AssertReserved(world, false);
            Assert.That(world.Shops.TryCancelBuffetPlan(Kitchen), Is.True);
            Assert.That(Read(world).Inventory.Available(Food), Is.EqualTo(2));
            Assert.That(world.Facilities.TryDrainFluid(Kitchen, "water", 1), Is.True);
            Assert.That(world.Facilities.TryFillFluid(Kitchen, "water", 1), Is.True);
            world = Reload(world);
            Assert.That(world.Shops.TrySetBuffetPlan(Kitchen, Menu, 0, 1), Is.True);
            Assert.That(world.Shops.TryReadCook(Kitchen, out var assigned), Is.True);
            Assert.That(assigned, Is.EqualTo(ResidentNeedTests.Person), "Cancelling a buffet plan keeps its assigned cook.");
            Until(world, () => Read(world).Inventory.Count("stew") == 1);
            Assert.That(Read(world).FluidUnits, Is.Zero);
            Assert.That(Read(world).Inventory.Count(Food), Is.EqualTo(1));
            world = Reload(world);
            for (int i = 0; i < 80; i++) world.Tick(.1, Ambient);
            Assert.That(Read(world).Inventory.Count("stew"), Is.EqualTo(1));
            Assert.That(Read(world).Inventory.Count(Food), Is.EqualTo(1));
            Assert.That(Read(world).FluidUnits, Is.Zero);
        }

        private static void AssertReserved(GridWorld world, bool fluidOnly)
        {
            Assert.That(Read(world).FluidUnits, Is.EqualTo(1));
            Assert.That(Read(world).Inventory.Available(Food), Is.EqualTo(fluidOnly ? 2 : 1));
            Assert.That(world.Facilities.TryDrainFluid(Kitchen, "water", 1), Is.False,
                "Reserved cooking water must remain owned by its meal or batch.");
        }

        private static GridWorld Create(bool buffet, bool fluidOnly)
        {
            var clones = new List<Object>();
            try
            {
                var recipe = Clone<FacilityRecipeSO>("Stew recipe");
                using (var data = new SerializedObject(recipe))
                {
                    var inputs = data.FindProperty("inputs");
                    inputs.arraySize = fluidOnly ? 0 : 1;
                    if (!fluidOnly)
                    {
                        inputs.GetArrayElementAtIndex(0).FindPropertyRelative("item").objectReferenceValue = Asset<WorldItemSO>("PreservedFood");
                        inputs.GetArrayElementAtIndex(0).FindPropertyRelative("units").intValue = 1;
                    }
                    data.FindProperty("fluid").objectReferenceValue = Asset<WorldItemSO>("Water");
                    data.FindProperty("fluidUnits").intValue = 1;
                    data.FindProperty("seconds").floatValue = 2;
                    data.ApplyModifiedPropertiesWithoutUndo();
                }
                var menu = Clone<DiningMenuSO>("Stew menu");
                using (var data = new SerializedObject(menu))
                {
                    data.FindProperty("id").stringValue = Menu;
                    data.FindProperty("recipe").objectReferenceValue = recipe;
                    data.ApplyModifiedPropertiesWithoutUndo();
                }
                var feature = Clone<FacilityKitchenSO>("Kitchen menus");
                using (var data = new SerializedObject(feature))
                {
                    data.FindProperty("menus").arraySize = buffet ? 0 : 1;
                    data.FindProperty("servingTargets").arraySize = buffet ? 1 : 0;
                    if (buffet)
                    {
                        var target = data.FindProperty("servingTargets").GetArrayElementAtIndex(0);
                        target.FindPropertyRelative("menu").objectReferenceValue = menu;
                        target.FindPropertyRelative("portions").intValue = 1;
                    }
                    else data.FindProperty("menus").GetArrayElementAtIndex(0).objectReferenceValue = menu;
                    data.ApplyModifiedPropertiesWithoutUndo();
                }
                var inventory = Clone<FacilityInventorySO>(buffet ? "Buffet pantry" : "Kitchen pantry");
                using (var data = new SerializedObject(inventory))
                {
                    data.FindProperty("fluidCapacity").intValue = 2;
                    data.FindProperty("fluidIn").intValue = 4;
                    data.ApplyModifiedPropertiesWithoutUndo();
                }
                var blueprint = Clone<FacilityBlueprintSO>(buffet ? "Buffet counter" : "Restaurant kitchen");
                using (var data = new SerializedObject(blueprint))
                {
                    var features = data.FindProperty("features");
                    for (int i = 0; i < features.arraySize; i++)
                    {
                        var row = features.GetArrayElementAtIndex(i);
                        if (row.objectReferenceValue is FacilityInventorySO) row.objectReferenceValue = inventory;
                        if (row.objectReferenceValue is FacilityKitchenSO) row.objectReferenceValue = feature;
                    }
                    data.ApplyModifiedPropertiesWithoutUndo();
                }
                int height = Math.Max(3, blueprint.LocalBounds.yMax);
                var world = ResidentNeedTests.World(routine =>
                {
                    ResidentNeedTests.HoldNeedsAtFraction(routine);
                    routine.FindProperty("workSeconds").floatValue = 120;
                    routine.FindProperty("freeSeconds").floatValue = 0;
                }, catalog =>
                {
                    var rows = catalog.FindProperty("facilities");
                    for (int i = 0; i < rows.arraySize; i++)
                        if (rows.GetArrayElementAtIndex(i).objectReferenceValue == Asset<FacilityBlueprintSO>(buffet ? "Buffet counter" : "Restaurant kitchen"))
                            rows.GetArrayElementAtIndex(i).objectReferenceValue = blueprint;
                }, height: height);
                var shell = new List<BoundaryEdit>();
                for (int x = 0; x < world.Grid.Width; x++)
                {
                    shell.Add(new BoundaryEdit(new BoundaryCoord(x, 0, BoundaryAxis.Horizontal), new CellBoundary(BoundaryKind.Floor)));
                    shell.Add(new BoundaryEdit(new BoundaryCoord(x, height, BoundaryAxis.Horizontal), new CellBoundary(BoundaryKind.Roof)));
                }
                for (int y = 0; y < height; y++)
                    foreach (int x in new[] { 0, world.Grid.Width })
                        shell.Add(new BoundaryEdit(new BoundaryCoord(x, y, BoundaryAxis.Vertical),
                            new CellBoundary(x == world.Grid.Width && y == 0 ? BoundaryKind.OpenDoor : BoundaryKind.Wall)));
                Assert.That(world.TryChangeBoundaries(shell, out _, out _), Is.True);
                Place("supply", "source-tank", 2);
                Assert.That(world.Facilities.TryGetSnapshot("supply", out var supply), Is.True);
                Assert.That(supply.TryGetPortCell(PortMedium.Pipe, 0, out var outlet), Is.True);
                var pipeCell = new CellCoord(outlet.X + 1, outlet.Y);
                Assert.That(world.Facilities.TryPlaceForSetup("water-pipe", "pipe", pipeCell, 0, out var pipeError), Is.True, pipeError);
                Place(Kitchen, buffet ? "buffet-counter" : "restaurant-kitchen", pipeCell.X + 1 - blueprint.LocalBounds.xMin);
                Assert.That(Read(world).TryGetPortCell(PortMedium.Pipe, 2, out var inlet), Is.True);
                Assert.That(inlet, Is.EqualTo(new CellCoord(pipeCell.X + 1, pipeCell.Y)), "The pipe must meet the actual kitchen inlet.");
                if (!buffet) Place("fluid-table", "table", 16);
                if (buffet) Assert.That(world.Shops.TryCancelBuffetPlan(Kitchen), Is.True);
                else Assert.That(world.Shops.TryAssignCook(Kitchen, ResidentNeedTests.Person), Is.True);
                Assert.That(world.Shops.TrySetMenuPrice(Kitchen, Menu, 3), Is.True);
                Assert.That(world.Facilities.TryDepositItem(Kitchen, Food, 2), Is.True);
                return world;

                void Place(string id, string definition, int x) =>
                    Assert.That(world.Facilities.TryPlaceForSetup(id, definition, new CellCoord(x, 0), 0, out var error), Is.True, error);
            }
            finally { foreach (var clone in clones) Object.DestroyImmediate(clone); }

            T Clone<T>(string name) where T : ScriptableObject
            {
                var result = Object.Instantiate(Asset<T>(name));
                clones.Add(result);
                return result;
            }
        }

        private static void Supply(GridWorld world)
        {
            Assert.That(world.Shops.TryAdmitDiner(new CellCoord(19, 0), 10, Kitchen, Menu), Is.False);
            Assert.That(world.Facilities.TryFillFluid("supply", "water", 1), Is.True);
            Until(world, () => Read(world).FluidUnits == 1);
            Assert.That(Read(world).Inventory.Count("drinking-water"), Is.Zero);
            Assert.That(world.Facilities.TryGetSnapshot("supply", out var supply), Is.True);
            Assert.That(supply.FluidUnits, Is.Zero);
        }
        private static T Asset<T>(string name) where T : ScriptableObject =>
            AssetDatabase.LoadAssetAtPath<T>(Folder + name + ".asset") ?? throw new InvalidOperationException(name);
        private static FacilitySnapshot Read(GridWorld world)
        {
            Assert.That(world.Facilities.TryGetSnapshot(Kitchen, out var result), Is.True);
            return result;
        }
        private static GridWorld Reload(GridWorld world)
        {
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(ResidentNeedTests.Save(world), world, out var restored, out var error), Is.True, error);
            return restored;
        }
        private static void Until(GridWorld world, Func<bool> predicate)
        {
            for (int i = 0; i < 1200 && !predicate(); i++) world.Tick(.1, Ambient);
            Assert.That(predicate(), Is.True, "Expected cooking/transport operation did not complete.");
        }
    }
}

