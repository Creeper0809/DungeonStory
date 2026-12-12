using System;
using System.Collections.Generic;
using System.Linq;
using DungeonStory.World.Content;
using DungeonStory.World.Industry;
using DungeonStory.World.Navigation;
using DungeonStory.World.Residents;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace DungeonStory.Tests.WorldContracts
{
    public static class FireSafetyWorldTests
    {
        public const string Cabinet = "fire-safety-cabinet", Head = "fire-safety-sprinkler", Generator = "fire-safety-generator", Tank = "fire-safety-tank";
        public static GridWorld Create(double capacity = 100, double burnRate = 1, bool bed = false, bool prison = false, bool shelf = false)
        {
            var owned = new List<Object>();
            GridWorld world;
            try
            {
                world = FireWorldTests.Create(configureCatalog: catalog =>
                {
                    var list = catalog.FindProperty("facilities");
                    for (int i = 0; i < list.arraySize; i++)
                    {
                        var original = (FacilityBlueprintSO)list.GetArrayElementAtIndex(i).objectReferenceValue;
                        bool combustible = false;
                        using (var originalData = new SerializedObject(original))
                        {
                            var sourceFeatures = originalData.FindProperty("features");
                            for (int n = 0; n < sourceFeatures.arraySize; n++)
                                combustible |= sourceFeatures.GetArrayElementAtIndex(n).objectReferenceValue is FacilityCombustibleSO;
                        }
                        bool retail = shelf && original.Id == "shop-shelf";
                        if (!combustible && !retail) continue;
                        var blueprint = Object.Instantiate(original); owned.Add(blueprint);
                        using var data = new SerializedObject(blueprint);
                        var features = data.FindProperty("features");
                        for (int n = 0; n < features.arraySize; n++)
                        {
                            var feature = (FacilityFeatureSO)features.GetArrayElementAtIndex(n).objectReferenceValue;
                            if (retail && feature is FacilityInventorySO)
                            {
                                var copy = Object.Instantiate(feature); owned.Add(copy);
                                using var settings = new SerializedObject(copy);
                                settings.FindProperty("offersHauling").boolValue = false;
                                settings.ApplyModifiedPropertiesWithoutUndo();
                                features.GetArrayElementAtIndex(n).objectReferenceValue = copy;
                            }
                            else if (feature.GetType().Name == "FacilityDurabilitySO")
                            {
                                var copy = Object.Instantiate(feature); owned.Add(copy);
                                using var settings = new SerializedObject(copy);
                                settings.FindProperty("capacity").doubleValue = capacity;
                                settings.FindProperty("fireDamagePerFuel").doubleValue = 1;
                                settings.ApplyModifiedPropertiesWithoutUndo();
                                features.GetArrayElementAtIndex(n).objectReferenceValue = copy;
                            }
                            else if (feature is FacilityCombustibleSO)
                            {
                                var copy = Object.Instantiate(feature); owned.Add(copy);
                                using var settings = new SerializedObject(copy);
                                var material = Object.Instantiate((CombustionProfileSO)settings.FindProperty("material").objectReferenceValue); owned.Add(material);
                                using (var values = new SerializedObject(material))
                                { values.FindProperty("burnPerSecond").doubleValue = burnRate; values.ApplyModifiedPropertiesWithoutUndo(); }
                                settings.FindProperty("material").objectReferenceValue = material;
                                settings.ApplyModifiedPropertiesWithoutUndo();
                                features.GetArrayElementAtIndex(n).objectReferenceValue = copy;
                            }
                        }
                        if (bed && blueprint.Id == "wooden-fire-cabinet")
                        {
                            var places = ScriptableObject.CreateInstance<FacilitySeatsSO>(); owned.Add(places);
                            using (var values = new SerializedObject(places))
                            { values.FindProperty("medicalBed").boolValue = true; values.FindProperty("count").intValue = 1; values.ApplyModifiedPropertiesWithoutUndo(); }
                            features.arraySize++; features.GetArrayElementAtIndex(features.arraySize - 1).objectReferenceValue = places;
                        }
                        if (prison && blueprint.Id == "wooden-fire-cabinet")
                        {
                            features.arraySize++;
                            features.GetArrayElementAtIndex(features.arraySize - 1).objectReferenceValue =
                                AssetDatabase.LoadAssetAtPath<FacilityFeatureSO>("Assets/Settings/World/SandboxContent/Stonecutting and custody.asset");
                        }
                        if (retail && !combustible)
                        {
                            const string folder = "Assets/Settings/World/SandboxContent/Fire/";
                            var durable = Object.Instantiate(AssetDatabase.LoadAssetAtPath<FacilityFeatureSO>(folder + "Facility durability.asset")); owned.Add(durable);
                            using (var settings = new SerializedObject(durable))
                            { settings.FindProperty("capacity").doubleValue = capacity; settings.ApplyModifiedPropertiesWithoutUndo(); }
                            int next = features.arraySize; features.arraySize += 2;
                            features.GetArrayElementAtIndex(next).objectReferenceValue = durable;
                            features.GetArrayElementAtIndex(next + 1).objectReferenceValue = AssetDatabase.LoadAssetAtPath<FacilityFeatureSO>(folder + "Combustible furniture.asset");
                        }
                        data.ApplyModifiedPropertiesWithoutUndo();
                        list.GetArrayElementAtIndex(i).objectReferenceValue = blueprint;
                    }
                });
            }
            finally { foreach (var obj in owned) Object.DestroyImmediate(obj); }
            foreach (var actor in world.Construction.Workforce.WorkerSnapshots)
                Assert.That(world.Residents.TrySetWorkPriority(actor.Id, ResidentWorkKinds.Firefighting, 0), Is.True);
            var kitchen = Read(world, FireWorldTests.Kitchen);
            Assert.That(world.TryRemove(FireWorldTests.Kitchen, out _, out _), Is.True);
            Place(world, FireWorldTests.Kitchen, kitchen.Definition.Id, 15);
            Place(world, Cabinet, "wooden-fire-cabinet", bed ? 6 : 10);
            return world;
        }
        public static void Place(GridWorld world, string id, string definition, int x)
        { Assert.That(world.Facilities.TryPlaceForSetup(id, definition, new CellCoord(x, 0), 0, out var error), Is.True, id + ": " + error); }
        public static void Pipeline(GridWorld world, int water = 8, bool powered = true)
        {
            Place(world, Tank, "source-tank", 6); Place(world, "fire-safety-pipe", "pipe", 7);
            Place(world, Head, "water-sprinkler", 8);
            if (powered) Place(world, Generator, "generator", 7);
            if (water > 0) Assert.That(world.Facilities.TryFillFluid(Tank, "water", water), Is.True);
        }
        public static FacilitySnapshot Read(GridWorld world, string id)
        { Assert.That(world.Facilities.TryGetSnapshot(id, out var value), Is.True, id); return value; }
        public static void Ignite(GridWorld world, string id = Cabinet)
        { Assert.That(world.TryIgnite(id, Read(world, id).Definition.Combustion.Material.IgnitionDose), Is.True); }
        public static void Tick(GridWorld world, int ticks)
        { for (int i = 0; i < ticks; i++) world.Tick(.1, FireWorldTests.Ambient); }
        private static int Fluid(GridWorld world) => world.Facilities.Snapshots.Sum(node => node.FluidUnits);
        private static int Wood(GridWorld world) => world.Construction.SupplySnapshots.Sum(source => source.Inventory.Count("wood")) +
            world.Construction.Workforce.WorkerSnapshots.Sum(actor => actor.Bag.Count("wood"));

        [Test]
        public static void ActualPipeWaterAndPowerSuppressOnceAcrossJsonRestore()
        {
            var world = Create(); Pipeline(world); Ignite(world);
            Tick(world, 8);
            Assert.That(Fluid(world), Is.LessThan(8));
            world = FireWorldTests.Reload(world);
            FireWorldTests.AdvanceUntil(world, () => world.Fire.TryRead(Cabinet, out var fire) && !fire.Burning, "Piped sprinkler did not extinguish.");
            Assert.That(Fluid(world), Is.EqualTo(4));
            world = FireWorldTests.Reload(world); Tick(world, 20);
            Assert.That(Fluid(world), Is.EqualTo(4), "A completed spray must not repeat after reload.");
        }
        [Test]
        public static void PowerLossAndDryTankDoNotConsumeOrBankMissedSprays()
        {
            var world = Create(); Pipeline(world, water: 0, powered: false); Ignite(world);
            Tick(world, 15); Assert.That(world.Fire.TryRead(Cabinet, out var fire) && fire.Intensity == 1, Is.True);
            Assert.That(world.Facilities.TryFillFluid(Tank, "water", 8), Is.True);
            Tick(world, 15); Assert.That(Fluid(world), Is.EqualTo(8));
            Place(world, Generator, "generator", 7);
            Tick(world, 1); Assert.That(Fluid(world), Is.EqualTo(8), "A blackout must not accumulate a catch-up burst.");
            FireWorldTests.AdvanceUntil(world, () => world.Fire.TryRead(Cabinet, out fire) && !fire.Burning, "Restored supply did not resume.");
            Assert.That(Fluid(world), Is.EqualTo(4));
        }
        [Test]
        public static void DoorKeepsRoomCoverageAndRemovingBoundaryRefreshesSprayRoom()
        {
            var world = Create(); Pipeline(world);
            Assert.That(world.TryChangeBoundaries(Enumerable.Range(0, world.Grid.Height).Select(y =>
                new BoundaryEdit(new BoundaryCoord(10, y, BoundaryAxis.Vertical),
                    new CellBoundary(y < 2 ? BoundaryKind.ClosedDoor : BoundaryKind.Wall))).ToArray(), out _, out _), Is.True);
            Ignite(world); Tick(world, 20);
            Assert.That(Fluid(world), Is.EqualTo(8));
            Assert.That(world.TryChangeBoundaries(Enumerable.Range(0, 2).Select(y =>
                new BoundaryEdit(new BoundaryCoord(10, y, BoundaryAxis.Vertical), new CellBoundary(BoundaryKind.OpenDoor))).ToArray(), out _, out _), Is.True);
            Tick(world, 10); Assert.That(Fluid(world), Is.EqualTo(8), "An open door preserves the two room identities.");
            Assert.That(world.TryChangeBoundaries(Enumerable.Range(0, 2).Select(y =>
                new BoundaryEdit(new BoundaryCoord(10, y, BoundaryAxis.Vertical), new CellBoundary(BoundaryKind.Open))).ToArray(), out _, out _), Is.True);
            FireWorldTests.AdvanceUntil(world, () => world.Fire.TryRead(Cabinet, out var fire) && !fire.Burning, "Merged room did not accept spray.");
            Assert.That(Fluid(world), Is.EqualTo(4));
        }
        [Test]
        public static void RuinPreservesStockRejectsIncomingAndClearsOnlyWhenColdAndEmpty()
        {
            var world = Create(.1, burnRate: 10); Assert.That(world.Facilities.TryDepositItem(Cabinet, "wood", 3), Is.True);
            Ignite(world); Tick(world, 2);
            Assert.That(Read(world, Cabinet).Ruined, Is.True);
            Assert.That(Read(world, Cabinet).Inventory.Count("wood"), Is.EqualTo(3));
            Assert.That(world.Facilities.TryDepositItem(Cabinet, "wood", 1), Is.False);
            world = FireWorldTests.Reload(world);
            Assert.That(Read(world, Cabinet).Ruined, Is.True);
            Assert.That(Read(world, Cabinet).Inventory.Count("wood"), Is.EqualTo(3));
            Assert.That(world.TryRemove(Cabinet, out _, out _), Is.False);
            FireWorldTests.AdvanceUntil(world, () => world.Fire.TryRead(Cabinet, out var fire) && !fire.Burning, "Fuel did not burn out.");
            Assert.That(world.TryRemove(Cabinet, out _, out _), Is.False, "Stock must not be deleted by demolition.");
            Assert.That(world.Facilities.TryWithdrawItem(Cabinet, "wood", 3), Is.True);
            Assert.That(world.TryRemove(Cabinet, out _, out _), Is.False, "Rubble is removed by a resident demolition order.");
            Assert.That(world.Construction.TryRequestDemolition(Cabinet, out var reason), Is.True, reason);
            foreach (var actor in world.Construction.Workforce.WorkerSnapshots)
                Assert.That(world.Residents.TrySetWorkPriority(actor.Id, ResidentWorkKinds.Construction, 1), Is.True);
            FireWorldTests.AdvanceUntil(world, () => !world.Facilities.Contains(Cabinet), "Resident did not clear the empty rubble.");
            Assert.That(world.Fire.TryRead(Cabinet, out _), Is.False);
        }
        [Test]
        public static void RuinCancelsOnlyItsDeliveryAndKeepsCarriedMaterialAcrossReload()
        {
            var world = Create(.1);
            Assert.That(world.Construction.TryDepositSupply(FireWorldTests.Stock, "wood", 8), Is.True);
            Assert.That(world.Facilities.TryRequestStock(Cabinet, "wood", 4), Is.True);
            foreach (var actor in world.Construction.Workforce.WorkerSnapshots)
                Assert.That(world.Residents.TrySetWorkPriority(actor.Id, ResidentWorkKinds.Hauling, 1), Is.True);
            FireWorldTests.AdvanceUntil(world, () => world.Construction.Workforce.WorkerSnapshots.Any(w => w.Bag.Count("wood") > 0), "No real delivery pickup.");
            int before = Wood(world); Ignite(world); Tick(world, 1);
            Assert.That(Read(world, Cabinet).Ruined, Is.True);
            Assert.That(Wood(world), Is.EqualTo(before));
            world = FireWorldTests.Reload(world); Tick(world, 20);
            Assert.That(Wood(world), Is.EqualTo(before));
            Assert.That(Read(world, Cabinet).Inventory.Count("wood"), Is.Zero);
        }
        [Test]
        public static void RuinedKitchenCancelsCookingAndReturnsHeldIngredientsBeforeReload()
        {
            var world = Create(.1);
            foreach (var actor in world.Construction.Workforce.WorkerSnapshots)
                Assert.That(world.Residents.TrySetWorkPriority(actor.Id, ResidentWorkKinds.Cooking, 1), Is.True);
            Assert.That(world.Facilities.TryDepositItem(FireWorldTests.Kitchen, "survival:preserved_food", 4), Is.True);
            Assert.That(world.Facilities.TryDepositItem(FireWorldTests.Kitchen, "drinking-water", 4), Is.True);
            Assert.That(world.Shops.TrySetBuffetPlan(FireWorldTests.Kitchen, "buffet-stew", 0, 1), Is.True);
            FireWorldTests.AdvanceUntil(world, () => world.Shops.TryReadBuffetPlan(FireWorldTests.Kitchen, "buffet-stew", out var plan) && plan.InProgress > 0, "Cooking did not reserve inputs.");
            Ignite(world, FireWorldTests.Kitchen); Tick(world, 1);
            var node = Read(world, FireWorldTests.Kitchen);
            Assert.That(node.Ruined, Is.True);
            Assert.That(node.Inventory.Available("survival:preserved_food"), Is.EqualTo(node.Inventory.Count("survival:preserved_food")));
            world = FireWorldTests.Reload(world);
            Assert.That(Read(world, FireWorldTests.Kitchen).Ruined, Is.True);
        }
        [Test]
        public static void DestroyedOccupiedBedReleasesPatientAndDoesNotReplayDischargeOnReload()
        {
            var world = Create(.1, bed: true);
            Assert.That(world.Bodies.TryInjure(ResidentNeedTests.Person, "leg:left", 100), Is.True);
            Assert.That(world.Bodies.TryInjure(ResidentNeedTests.Person, "leg:right", 100), Is.True);
            FireWorldTests.AdvanceUntil(world, () => world.Medicine.TryReadRescue(ResidentNeedTests.Person, out var rescue) && rescue.Phase == RescuePhase.InBed, "Patient was not admitted.");
            Ignite(world); Tick(world, 1);
            Assert.That(Read(world, Cabinet).Ruined, Is.True);
            Assert.That(Read(world, Cabinet).OccupiedSeats, Is.Zero);
            Assert.That(world.Medicine.TryReadRescue(ResidentNeedTests.Person, out var waiting) && waiting.BedId == null, Is.True);
            int Records(GridWorld w) => w.Residents.GetRecentActivity(ResidentNeedTests.Person).Where(e => e.Description.Contains("병상 사용 중단 · 시설 파괴")).Sum(e => e.Count);
            Assert.That(Records(world), Is.EqualTo(1));
            world = FireWorldTests.Reload(world); Tick(world, 1);
            Assert.That(Records(world), Is.EqualTo(1));
        }
        [TestCase(false)]
        [TestCase(true)]
        public static void DestroyedCustomerBedReleasesSleepAndPreservesOnlyUnconsumedSupply(bool arrived)
        {
            const string folder = "Assets/Settings/World/SandboxContent/Fire/", bed = "fire-guest-bed";
            var durability = Object.Instantiate(AssetDatabase.LoadAssetAtPath<FacilityFeatureSO>(folder + "Facility durability.asset"));
            var combustible = AssetDatabase.LoadAssetAtPath<FacilityCombustibleSO>(folder + "Combustible furniture.asset");
            GridWorld world;
            try
            {
                using (var settings = new SerializedObject(durability))
                { settings.FindProperty("capacity").doubleValue = .001; settings.ApplyModifiedPropertiesWithoutUndo(); }
                world = CustomerRestContractTests.Create(true, settings =>
                {
                    var features = settings.FindProperty("features"); int i = features.arraySize; features.arraySize += 2;
                    features.GetArrayElementAtIndex(i).objectReferenceValue = durability;
                    features.GetArrayElementAtIndex(i + 1).objectReferenceValue = combustible;
                });
            }
            finally { Object.DestroyImmediate(durability); }
            Assert.That(world.Facilities.TryPlaceForSetup(bed, "supply-bed-type", new CellCoord(8, 0), 0, out var error), Is.True, error);
            Assert.That(world.Facilities.TryDepositItem(bed, "drinking-water", 1), Is.True);
            Assert.That(world.Shops.TryAdmit(new CellCoord(0, 0), 10, 1), Is.True);
            FireWorldTests.AdvanceUntil(world, () => world.Shops.Customers.Single().RestServiceId == bed &&
                (!arrived || world.Shops.Customers.Single().IsResting), "Customer did not book/reach the actual bed.");
            Assert.That(Read(world, bed).Inventory.Count("drinking-water"), Is.EqualTo(arrived ? 0 : 1));
            Ignite(world, bed); Tick(world, 1);
            Assert.That(Read(world, bed).Ruined, Is.True);
            Assert.That(Read(world, bed).OccupiedSeats, Is.Zero);
            Assert.That(world.Shops.Customers.Single().RestServiceId, Is.Null);
            world = FireWorldTests.Reload(world);
            Assert.That(Read(world, bed).Inventory.Count("drinking-water"), Is.EqualTo(arrived ? 0 : 1));
            if (!arrived) Assert.That(world.Facilities.TryWithdrawItem(bed, "drinking-water", 1), Is.True);
        }
        [TestCase(false)]
        [TestCase(true)]
        public static void DestroyedPrisonRejectsNewCaptivesPreservesCustodyAndStopsEscort(bool travelling)
        {
            var world = Create(.001, prison: true);
            Assert.That(world.TryChangeBoundaries(Enumerable.Range(0, 2).Select(y =>
                new BoundaryEdit(new BoundaryCoord(0, y, BoundaryAxis.Vertical), new CellBoundary(BoundaryKind.OpenDoor))).ToArray(), out _, out _), Is.True);
            var goal = new CellCoord(14, 0);
            var traversal = new TraversalPolicy(standingHeightCells: 2);
            Assert.That(world.Navigation.CanOccupy(goal, traversal), Is.True);
            Assert.That(world.Navigation.FindPath(new CellCoord(0, 0), goal, traversal).Status, Is.EqualTo(PathStatus.Success));
            Assert.That(world.Defense.TryEnter("invader:scout", new CellCoord(0, 0), goal), Is.True);
            string captive = world.Defense.ReadInvader(0).CharacterId;
            if (travelling)
            {
                Assert.That(world.Bodies.TryInjure(captive, "leg:left", 100), Is.True);
                Assert.That(world.Bodies.TryInjure(captive, "leg:right", 100), Is.True);
            }
            else
                FireWorldTests.AdvanceUntil(world, () => world.TryReadActorCell(captive, out var cell) && cell == Read(world, Cabinet).Cell,
                    "The invader did not reach the actual prison footprint before capture.");
            Assert.That(world.TryCaptureInvader(captive, Cabinet, out var reason), Is.True, reason);
            Ignite(world); Tick(world, 1);
            Assert.That(Read(world, Cabinet).Ruined, Is.True);
            Assert.That(world.Captivity.HasVacancy(Cabinet), Is.False);
            Assert.That(world.Captivity.TryRead(captive, out var held), Is.True);
            if (travelling)
            {
                Assert.That(held.AwaitingManualEscort, Is.True);
                Assert.That(held.EscortResidentId, Is.Null);
                Assert.That(world.Captivity.TryResumeEscortDispatch(captive, out _), Is.False);
            }
            world = FireWorldTests.Reload(world);
            Assert.That(world.Captivity.TryRead(captive, out var loaded), Is.True);
            Assert.That(loaded.PrisonId, Is.EqualTo(Cabinet));
            Assert.That(loaded.InTransit, Is.EqualTo(travelling));
            Tick(world, 2);
            Assert.That(world.Captivity.TryRead(captive, out var later), Is.True);
            Assert.That(later.Cell, Is.EqualTo(loaded.Cell));
            Assert.That(later.CompletedWork, Is.EqualTo(loaded.CompletedWork));
        }
        [Test]
        public static void RuinedRetailShelfRestoresItsStockAndRejectsAnUnrelatedRestockPolicy()
        {
            const string shelf = "ruined-retail-shelf";
            var world = Create(.001, shelf: true); Place(world, shelf, "shop-shelf", 6);
            Assert.That(world.Facilities.TryConfigureShelf(shelf, "wood", 2, out var reason), Is.True, reason);
            Assert.That(world.Facilities.TryDepositItem(shelf, "wood", 1), Is.True);
            Ignite(world, shelf); Tick(world, 1);
            Assert.That(Read(world, shelf).Ruined, Is.True);
            world = FireWorldTests.Reload(world);
            Assert.That(Read(world, shelf).Inventory.Count("wood"), Is.EqualTo(1));
            Assert.That(world.Facilities.TryReadShelfOffer(shelf, out var item, out int target), Is.True);
            Assert.That(item, Is.EqualTo("wood")); Assert.That(target, Is.EqualTo(2));
            var invalid = ResidentNeedTests.Save(world);
            invalid.industry.facilities.Single(row => row.id == shelf).stockTargets = new[]
                { new DungeonStory.World.Persistence.SavedFacilityStack { item = "stone", count = 1 } };
            Assert.That(DungeonStory.World.Persistence.GridWorldPersistence.TryRestoreForSceneReload(invalid, world, out _, out reason), Is.False);
            Assert.That(Read(world, shelf).Inventory.Count("wood"), Is.EqualTo(1));
        }
    }
}
