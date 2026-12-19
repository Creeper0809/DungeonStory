using System;
using System.Collections.Generic;
using System.Linq;
using DungeonStory.World.Content;
using DungeonStory.World.Environment;
using DungeonStory.World.Industry;
using DungeonStory.World.Persistence;
using DungeonStory.World.Production;
using DungeonStory.World.Residents;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace DungeonStory.Tests.WorldContracts
{
    public sealed class MultiFluidRecipeContractTests
    {
        private const string Machine = "fluid-processor", Recipe = "fluid-batch", Oil = "contract:oil", Solution = "contract:solution";
        private static readonly EnvironmentStepInputs Air = new(20, 70);
        private static FacilitySnapshot Read(GridWorld world, string id = Machine)
        { Assert.That(world.Facilities.TryGetSnapshot(id, out var result), Is.True, id); return result; }
        private static FluidReservoirView Tank(GridWorld world, string key, string id = Machine) => Read(world, id).Reservoirs.Single(row => row.Key == key);
        private static void Tick(GridWorld world, int count) { for (int i = 0; i < count; i++) world.Tick(.1, Air); }
        private static void Until(GridWorld world, Func<bool> done)
        { for (int i = 0; i < 1200 && !done(); i++) world.Tick(.1, Air); Assert.That(done(), Is.True); }
        private static GridWorldSaveData Save(GridWorld world) => JsonUtility.FromJson<GridWorldSaveData>(JsonUtility.ToJson(GridWorldPersistence.CaptureForSceneReload(world)));
        private static GridWorld Restore(GridWorld world, GridWorldSaveData saved)
        { Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved, world, out var result, out var error), Is.True, error); return result; }
        private static double Mass(GridWorld world) => Read(world).Reservoirs.Sum(row => Enumerable.Range(0, row.Lots.Count).Sum(i => row.Lots[i].PollutionMass));
        private static int Records(GridWorld world) => world.Residents.GetRecentActivity(ResidentNeedTests.Person)
            .Where(row => row.KindId == "journal:facility-use" && row.Description.Contains(Machine + " / ")).Sum(row => row.Count);

        [Test]
        public static void ProductionReadinessReportsNamedFluidShortages()
        {
            using var content = new Content(); var world = content.World(); content.Place(world);
            Assert.That(world.Facilities.TryDepositItem(Machine, "wood", 1), Is.True);
            Assert.That(world.Facilities.TryReadProductionReadiness(Machine, Recipe, out var blocked), Is.True);
            Assert.That(blocked.Kind, Is.EqualTo(ProductionReadinessKind.MissingFluid));
            var water = blocked.Shortages.Single(row => row.Reservoir == "feed-water");
            var oil = blocked.Shortages.Single(row => row.Reservoir == "feed-oil");
            Assert.That((water.Item, water.Required, water.Available, water.Missing), Is.EqualTo(("water", 2, 0, 2)));
            Assert.That((oil.Item, oil.Required, oil.Available, oil.Missing), Is.EqualTo((Oil, 1, 0, 1)));
            Assert.That(world.Facilities.TryFillReservoir(Machine, "feed-water", "water", 1), Is.True);
            Assert.That(world.Facilities.TryReadProductionReadiness(Machine, Recipe, out var partial), Is.True);
            Assert.That(partial.Shortages.Single(row => row.Reservoir == "feed-water").Missing, Is.EqualTo(1));
            Assert.That(Tank(world, "feed-water").Units, Is.EqualTo(1), "Reading must not consume or reserve fluid.");
            Assert.That(blocked.Shortages.Single(row => row.Reservoir == "feed-water").Available, Is.Zero);
        }

        [Test]
        public void ActualWorkerConsumesTwoFluidsAndSolidAndCreatesAllOutputsOnceAfterJson()
        {
            using var content = new Content(); var world = content.World(); content.Place(world);
            Assert.That(world.Facilities.TryDepositItem(Machine, "wood", 2), Is.True);
            Assert.That(world.Facilities.TryFillReservoir(Machine, "feed-water", "water", 6, "spring", "raw", 12), Is.True);
            Assert.That(world.Facilities.TryFillReservoir(Machine, "feed-oil", Oil, 3, "well", "raw", 9), Is.True);
            Assert.That(world.Facilities.TryQueueProduction(Machine, Recipe, 1), Is.True);
            Until(world, () => Read(world).Progress > .15);
            Assert.That(Read(world).Inventory.Count("wood"), Is.EqualTo(2));
            Assert.That(Read(world).Inventory.Available("wood"), Is.EqualTo(1));
            Assert.That(world.Facilities.TryDrainReservoir(Machine, "feed-water", "water", 5), Is.False);
            Assert.That(world.Facilities.TryDrainReservoir(Machine, "feed-oil", Oil, 3), Is.False);
            Assert.That(Records(world), Is.Zero);
            var saved = Save(world);
            var cancelled = Restore(world, saved);
            Assert.That(cancelled.Facilities.TryCancelProduction(Machine), Is.True);
            Assert.That(cancelled.Facilities.TryDrainReservoir(Machine, "feed-water", "water", 6), Is.True);
            Assert.That(cancelled.Facilities.TryDrainReservoir(Machine, "feed-oil", Oil, 3), Is.True);
            Assert.That(Tank(cancelled, "out-water").Units + Tank(cancelled, "out-oil").Units, Is.Zero);
            Assert.That(Read(cancelled).Inventory.Available("wood"), Is.EqualTo(2));
            Assert.That(Records(cancelled), Is.Zero);

            content.ReverseFeatures();
            world = Restore(content.World(), saved);
            Until(world, () => Read(world).Inventory.Count("ingot") == 1);
            Assert.That(Tank(world, "feed-water").Units, Is.EqualTo(4));
            Assert.That(Tank(world, "feed-oil").Units, Is.EqualTo(2));
            Assert.That(Tank(world, "out-water").Units, Is.EqualTo(1));
            Assert.That(Tank(world, "out-oil").Units, Is.EqualTo(2));
            Assert.That(Read(world).Inventory.Count("wood"), Is.EqualTo(1));
            Assert.That(Mass(world), Is.EqualTo(21).Within(1e-9));
            Assert.That(Records(world), Is.EqualTo(1));
            world = Restore(world, Save(world)); Tick(world, 40);
            Assert.That(Read(world).Inventory.Count("ingot"), Is.EqualTo(1));
            Assert.That(Tank(world, "out-water").Units, Is.EqualTo(1));
            Assert.That(Tank(world, "out-oil").Units, Is.EqualTo(2));
            Assert.That(Records(world), Is.EqualTo(1));
        }

        [TestCase(0)] [TestCase(1)] [TestCase(2)] [TestCase(3)]
        public void IndependentTankOutletsUseTheExistingRotatedPipeGraphAndConserveEachKind(int rotation)
        {
            using var content = new Content(); var world = content.World();
            var origin = new CellCoord(8, 1);
            Assert.That(world.Facilities.TryPlaceForSetup(Machine, content.Blueprint.Id, origin, rotation, out var reason), Is.True, reason);
            var directions = new[] { new CellCoord(1, 0), new CellCoord(0, 1), new CellCoord(-1, 0), new CellCoord(0, -1) };
            var water = directions[rotation]; var oil = directions[(rotation + 2) & 3];
            Assert.That(world.Facilities.TryPlaceForSetup("water-receiver", content.Receiver.Id, new CellCoord(origin.X + water.X, origin.Y + water.Y), 0, out reason), Is.True, reason);
            Assert.That(world.Facilities.TryPlaceForSetup("oil-receiver", content.Receiver.Id, new CellCoord(origin.X + oil.X, origin.Y + oil.Y), 0, out reason), Is.True, reason);
            Assert.That(world.Facilities.TryFillReservoir(Machine, "out-water", "water", 5), Is.True);
            Assert.That(world.Facilities.TryFillReservoir(Machine, "out-oil", Oil, 5), Is.True);
            world = Restore(world, Save(world));
            Until(world, () => Tank(world, "received", "water-receiver").Units > 0 && Tank(world, "received", "oil-receiver").Units > 0);
            Assert.That(Tank(world, "received", "water-receiver").Kind, Is.EqualTo("water"));
            Assert.That(Tank(world, "received", "oil-receiver").Kind, Is.EqualTo(Oil));
            Assert.That(Tank(world, "out-water").Units + Tank(world, "received", "water-receiver").Units, Is.EqualTo(5));
            Assert.That(Tank(world, "out-oil").Units + Tank(world, "received", "oil-receiver").Units, Is.EqualTo(5));
            Assert.That(Read(world).FluidUnitsTransferred, Is.EqualTo(Tank(world, "received", "water-receiver").Units + Tank(world, "received", "oil-receiver").Units));
        }

        [Test]
        public void FluidOnlyRecipeUsesExplicitBatchProductAndAutomaticRefillAcrossJson()
        {
            using var content = new Content(fluidOnly: true); var world = content.World(); content.Place(world);
            Assert.That(Read(world).Definition.ProductionOptions.Single().Product, Is.EqualTo(Solution));
            Assert.That(Read(world).Definition.ProductionOptions.Single().UnitsPerBatch, Is.EqualTo(2));
            Assert.That(world.Facilities.TryFillReservoir(Machine, "feed-water", "water", 6), Is.True);
            Assert.That(world.Facilities.TryFillReservoir(Machine, "feed-oil", Oil, 3), Is.True);
            Assert.That(world.Facilities.TrySetProductionPlan(Machine, Recipe, 0, 4, ProductionStockScope.Facility), Is.True);
            Until(world, () => Read(world).Progress > .1);
            world = Restore(world, Save(world));
            Until(world, () => Tank(world, "out-water").Units == 4);
            Tick(world, 60);
            Assert.That(Tank(world, "out-water").Units, Is.EqualTo(4));
            Assert.That(Tank(world, "out-oil").Units, Is.EqualTo(2));
            Assert.That(Tank(world, "feed-water").Units, Is.EqualTo(2));
            Assert.That(Tank(world, "feed-oil").Units, Is.EqualTo(1));
            Assert.That(Read(world).Inventory.Total, Is.Zero);
            Assert.That(world.Facilities.TryReadProductionPlan(Machine, Recipe, out var plan), Is.True);
            Assert.That(plan.Ready + plan.Committed, Is.EqualTo(4));
        }

        [Test]
        public void ConnectedOutletsShareOneFluidRateWithoutLosingBudgetToUnusedSides()
        {
            using var content = new Content(); var world = content.World(); content.Place(world);
            foreach (int x in new[] { 7, 9 })
                Assert.That(world.Facilities.TryPlaceForSetup("receiver-" + x, content.Receiver.Id, new CellCoord(x, 0), 0, out var reason), Is.True, reason);
            Assert.That(world.Facilities.TryFillReservoir(Machine, "out-water", "water", 10), Is.True);
            Assert.That(world.Facilities.TryFillReservoir(Machine, "out-oil", Oil, 10), Is.True);
            world.Tick(2, Air);
            Assert.That(Read(world).FluidUnitsTransferred, Is.EqualTo(4), "The existing facility rate is two units per second, shared by connected tanks.");
            Assert.That(Tank(world, "received", "receiver-7").Units + Tank(world, "received", "receiver-9").Units, Is.EqualTo(4));
        }

        [Test]
        public void MissingTypedReservoirDuplicatePortsAndInvalidFluidProductRejectDuringCompilation()
        {
            using var content = new Content();
            using var other = new Content();
            Edit(content.RecipeAsset, data => data.FindProperty("fluidInputs").GetArrayElementAtIndex(0).FindPropertyRelative("reservoir").objectReferenceValue = other.WaterInput);
            Assert.Throws<ArgumentException>(() => content.World());
            Edit(content.RecipeAsset, data => data.FindProperty("fluidInputs").GetArrayElementAtIndex(0).FindPropertyRelative("reservoir").objectReferenceValue = content.WaterInput);
            Edit(content.OilInput, data => data.FindProperty("fluidOut").intValue = 1);
            Assert.Throws<ArgumentException>(() => content.World());
            Edit(content.OilInput, data => data.FindProperty("fluidOut").intValue = 0);
            Assert.That(content.World(), Is.Not.Null);
            using var fluid = new Content(fluidOnly: true);
            Edit(fluid.RecipeAsset, data => data.FindProperty("representativeProduct").objectReferenceValue = null);
            Assert.Throws<ArgumentException>(() => fluid.World());
        }

        [Test]
        public void BadReservoirSaveCannotLoseOrDuplicateFluidOrReplaceTheRunningWorld()
        {
            using var content = new Content(); var world = content.World(); content.Place(world);
            Assert.That(world.Facilities.TryFillReservoir(Machine, "feed-water", "water", 4), Is.True);
            foreach (string fault in new[] { "missing", "duplicate", "unknown", "overflow" })
            {
                var bad = Save(world); var saved = bad.industry.facilities.Single(row => row.id == Machine);
                if (fault == "missing") saved.reservoirs = null;
                if (fault == "duplicate") saved.reservoirs[1].key = saved.reservoirs[0].key;
                if (fault == "unknown") saved.reservoirs[0].key = "absent";
                if (fault == "overflow") saved.reservoirs.Single(row => row.key == "feed-water").lots[0].units = 1001;
                Assert.That(GridWorldPersistence.TryRestoreForSceneReload(bad, world, out var rejected, out var reason), Is.False, fault);
                Assert.That(rejected, Is.Null); Assert.That(reason, Is.Not.Empty);
                Assert.That(Tank(world, "feed-water").Units, Is.EqualTo(4));
            }
            world = Restore(world, Save(world));
            Assert.That(Tank(world, "feed-water").Units, Is.EqualTo(4), "Ungraded single lots must retain their real volume.");
            Assert.That(world.TryRemove(Machine, out _, out _), Is.False, "Named fluid contents must block removal.");
        }

        private static void Edit(Object target, Action<SerializedObject> edit)
        { using var data = new SerializedObject(target); edit(data); data.ApplyModifiedPropertiesWithoutUndo(); }
        private sealed class Content : IDisposable
        {
            private readonly List<Object> owned = new();
            private readonly WorldItemSO water, oil, wood, ingot, solution;
            internal readonly FacilityBlueprintSO Blueprint, Receiver;
            internal readonly FacilityReservoirSO WaterInput, OilInput;
            internal readonly FacilityRecipeSO RecipeAsset;
            private T New<T>(string name) where T : ScriptableObject
            { var value = ScriptableObject.CreateInstance<T>(); value.name = name; owned.Add(value); return value; }
            internal Content(bool fluidOnly = false)
            {
                const string folder = "Assets/Settings/World/SandboxContent/";
                water = AssetDatabase.LoadAssetAtPath<WorldItemSO>(folder + "Water.asset");
                wood = AssetDatabase.LoadAssetAtPath<WorldItemSO>(folder + "Wood.asset");
                using (var catalog = new SerializedObject(AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>(folder + "WorldCatalog.asset")))
                {
                    var rows = catalog.FindProperty("items");
                    ingot = Enumerable.Range(0, rows.arraySize).Select(i => (WorldItemSO)rows.GetArrayElementAtIndex(i).objectReferenceValue).Single(item => item.Id == "ingot");
                }
                oil = Object.Instantiate(water); owned.Add(oil); Edit(oil, data => data.FindProperty("id").stringValue = Oil);
                solution = Object.Instantiate(water); owned.Add(solution); Edit(solution, data => data.FindProperty("id").stringValue = Solution);
                WaterInput = Reservoir("feed-water", "원수", 0, 0, water);
                OilInput = Reservoir("feed-oil", "기름", 0, 0, oil);
                var waterOut = Reservoir("out-water", "주 산출액", 0, 1, fluidOnly ? solution : water);
                var oilOut = Reservoir("out-oil", "부산물", 0, 4, oil);
                var inventory = New<FacilityInventorySO>("작업 재고");
                Edit(inventory, data => { data.FindProperty("transport").intValue = 0; data.FindProperty("capacity").intValue = 10; });
                RecipeAsset = New<FacilityRecipeSO>("다중 액체 가공");
                Edit(RecipeAsset, data =>
                {
                    data.FindProperty("recipeKey").stringValue = Recipe; data.FindProperty("seconds").floatValue = 4;
                    Amounts(data.FindProperty("inputs"), fluidOnly ? Array.Empty<(WorldItemSO, int)>() : new[] { (wood, 1) });
                    Amounts(data.FindProperty("outputs"), fluidOnly ? Array.Empty<(WorldItemSO, int)>() : new[] { (ingot, 1) });
                    Fluid(data.FindProperty("fluidInputs"), (WaterInput, water, 2), (OilInput, oil, 1));
                    Fluid(data.FindProperty("fluidOutputs"), (waterOut, fluidOnly ? solution : water, fluidOnly ? 2 : 1), (oilOut, oil, fluidOnly ? 1 : 2));
                    data.FindProperty("representativeProduct").objectReferenceValue = fluidOnly ? solution : ingot;
                });
                Blueprint = New<FacilityBlueprintSO>("다중 액체 가공대");
                FacilityCompositionTests.Configure(Blueprint, "contract:fluid-processor", new FacilityFeatureSO[] { inventory, WaterInput, OilInput, waterOut, oilOut, RecipeAsset });
                Edit(Blueprint, data => { Amounts(data.FindProperty("materials"), (wood, 1)); data.FindProperty("support").intValue = (int)SupportRequirement.None; data.FindProperty("productionStaffing").intValue = fluidOnly ? 2 : 1; });
                Receiver = New<FacilityBlueprintSO>("수신 탱크");
                FacilityCompositionTests.Configure(Receiver, "contract:fluid-receiver", new FacilityFeatureSO[] { Reservoir("received", "수신액", 15, 0, null) });
                Edit(Receiver, data => { Amounts(data.FindProperty("materials"), (wood, 1)); data.FindProperty("support").intValue = (int)SupportRequirement.None; });
            }
            internal void ReverseFeatures() => FacilityCompositionTests.Configure(Blueprint, Blueprint.Id, FacilityCompositionTests.Features(Blueprint).Reverse().ToArray());
            private FacilityReservoirSO Reservoir(string key, string name, int input, int output, WorldItemSO kind)
            {
                var value = New<FacilityReservoirSO>(name);
                Edit(value, data =>
                {
                    data.FindProperty("reservoirKey").stringValue = key; data.FindProperty("displayName").stringValue = name;
                    data.FindProperty("capacity").intValue = 30; data.FindProperty("fluidIn").intValue = input; data.FindProperty("fluidOut").intValue = output;
                    var kinds = data.FindProperty("fluids"); kinds.arraySize = kind ? 1 : 0;
                    if (kind) kinds.GetArrayElementAtIndex(0).objectReferenceValue = kind;
                }); return value;
            }
            internal GridWorld World()
            {
                var world = FacilityCompositionTests.World(Blueprint, data =>
                {
                    var items = data.FindProperty("items");
                    foreach (var item in new[] { oil, solution }) { int at = items.arraySize++; items.GetArrayElementAtIndex(at).objectReferenceValue = item; }
                    var facilities = data.FindProperty("facilities"); int index = facilities.arraySize++;
                    facilities.GetArrayElementAtIndex(index).objectReferenceValue = Receiver;
                });
                foreach (var kind in ResidentWorkKinds.Supported)
                    Assert.That(world.Residents.TrySetWorkPriority(ResidentNeedTests.Person, kind, kind == ResidentWorkKinds.Production ? 1 : 0), Is.True);
                return world;
            }
            internal void Place(GridWorld world) => FacilityCompositionTests.Place(world, Machine, Blueprint.Id, 8);
            private static void Amounts(SerializedProperty list, params (WorldItemSO item, int units)[] rows)
            {
                list.arraySize = rows.Length;
                for (int i = 0; i < rows.Length; i++)
                { var row = list.GetArrayElementAtIndex(i); row.FindPropertyRelative("item").objectReferenceValue = rows[i].item; row.FindPropertyRelative("units").intValue = rows[i].units; }
            }
            private static void Fluid(SerializedProperty list, params (FacilityReservoirSO reservoir, WorldItemSO fluid, int units)[] rows)
            {
                list.arraySize = rows.Length;
                for (int i = 0; i < rows.Length; i++)
                { var row = list.GetArrayElementAtIndex(i); row.FindPropertyRelative("reservoir").objectReferenceValue = rows[i].reservoir; row.FindPropertyRelative("fluid").objectReferenceValue = rows[i].fluid; row.FindPropertyRelative("units").intValue = rows[i].units; }
            }
            public void Dispose() { for (int i = owned.Count - 1; i >= 0; i--) Object.DestroyImmediate(owned[i]); }
        }
    }
}
