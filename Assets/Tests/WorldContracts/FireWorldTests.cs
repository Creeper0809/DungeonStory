using System;
using System.Collections.Generic;
using System.Linq;
using DungeonStory.World.Content;
using DungeonStory.World.Environment;
using DungeonStory.World.Persistence;
using DungeonStory.World.Residents;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace DungeonStory.Tests.WorldContracts
{
    public static class FireWorldTests
    {
        public const string Kitchen = "fire-kitchen", Stock = "fire-stock", Other = "fire-helper", Water = "water";
        public static readonly EnvironmentStepInputs Ambient = new(20, 70);
        public static GridWorld Create(int water = 12, double operatingExposure = 0, Action<SerializedObject> configureCatalog = null,
            double contactDamagePerSecond = 0, double burningSeconds = 2)
        {
            var owned = new List<Object>();
            GridWorld world;
            try
            {
                world = ResidentNeedTests.World(routine =>
                {
                    ResidentNeedTests.HoldNeedsAtFraction(routine, .9f);
                    routine.FindProperty("workSeconds").floatValue = 10000;
                    routine.FindProperty("freeSeconds").floatValue = 0;
                }, catalog =>
                {
                    var facilities = catalog.FindProperty("facilities");
                    for (int i = 0; i < facilities.arraySize; i++)
                    {
                        var original = (FacilityBlueprintSO)facilities.GetArrayElementAtIndex(i).objectReferenceValue;
                        using var read = new SerializedObject(original);
                        var features = read.FindProperty("features");
                        int index = -1;
                        for (int j = 0; j < features.arraySize; j++)
                            if (features.GetArrayElementAtIndex(j).objectReferenceValue is FacilityCombustibleSO) index = j;
                        if (index < 0) continue;
                        using (var existing = new SerializedObject(features.GetArrayElementAtIndex(index).objectReferenceValue))
                            if (existing.FindProperty("operatingExposurePerSecond").doubleValue == 0) continue;
                        var copy = Object.Instantiate(original); owned.Add(copy);
                        var feature = Object.Instantiate((FacilityCombustibleSO)features.GetArrayElementAtIndex(index).objectReferenceValue); owned.Add(feature);
                        using (var settings = new SerializedObject(feature))
                        {
                            settings.FindProperty("operatingExposurePerSecond").doubleValue = operatingExposure;
                            var material = Object.Instantiate((CombustionProfileSO)settings.FindProperty("material").objectReferenceValue); owned.Add(material);
                            using (var flame = new SerializedObject(material))
                            {
                                flame.FindProperty("contactDamagePerSecond").doubleValue = contactDamagePerSecond;
                                flame.FindProperty("burningSeconds").doubleValue = burningSeconds;
                                if (operatingExposure == 0)
                                {
                                    flame.FindProperty("heatPerFuel").floatValue = 0;
                                    flame.FindProperty("smokePerFuel").floatValue = 0;
                                }
                                flame.ApplyModifiedPropertiesWithoutUndo();
                            }
                            settings.FindProperty("material").objectReferenceValue = material;
                            settings.ApplyModifiedPropertiesWithoutUndo();
                        }
                        using (var settings = new SerializedObject(copy))
                        { settings.FindProperty("features").GetArrayElementAtIndex(index).objectReferenceValue = feature; settings.ApplyModifiedPropertiesWithoutUndo(); }
                        facilities.GetArrayElementAtIndex(i).objectReferenceValue = copy;
                    }
                    configureCatalog?.Invoke(catalog);
                }, height: 3);
            }
            finally { foreach (var obj in owned) Object.DestroyImmediate(obj); }
            var boundaries = new List<BoundaryEdit>();
            for (int x = 0; x < world.Grid.Width; x++)
                boundaries.Add(new BoundaryEdit(new BoundaryCoord(x, world.Grid.Height, BoundaryAxis.Horizontal), new CellBoundary(BoundaryKind.Roof)));
            for (int y = 0; y < world.Grid.Height; y++)
            {
                boundaries.Add(new BoundaryEdit(new BoundaryCoord(0, y, BoundaryAxis.Vertical), new CellBoundary(BoundaryKind.Wall)));
                boundaries.Add(new BoundaryEdit(new BoundaryCoord(world.Grid.Width, y, BoundaryAxis.Vertical), new CellBoundary(BoundaryKind.Wall)));
            }
            Assert.That(world.TryChangeBoundaries(boundaries, out _, out var gridError), Is.True, gridError.ToString());
            var kitchen = world.Facilities.Definitions.First(d => d.Combustion != null && d.BuffetTarget > 0);
            Assert.That(world.Facilities.TryPlaceForSetup(Kitchen, kitchen.Id, new CellCoord(12, 0), 0, out var reason), Is.True, reason);
            Assert.That(world.Construction.TryAddSupply(Stock, new CellCoord(3, 0), 40, out reason), Is.True, reason);
            if (water > 0) Assert.That(world.Construction.TryDepositSupply(Stock, Water, water), Is.True);
            Assert.That(world.Construction.Workforce.TryAdd(Other, new CellCoord(5, 0), 4), Is.True);
            Assert.That(world.Residents.TryEnroll(Other), Is.True);
            foreach (var actor in new[] { ResidentNeedTests.Person, Other })
                foreach (var kind in ResidentWorkKinds.Supported)
                    Assert.That(world.Residents.TrySetWorkPriority(actor, kind, kind == ResidentWorkKinds.Firefighting ? 1 : 0), Is.True);
            return world;
        }
        public static void Ignite(GridWorld world)
        {
            Assert.That(world.Facilities.TryGetSnapshot(Kitchen, out var kitchen), Is.True);
            Assert.That(world.TryIgnite(Kitchen, kitchen.Definition.Combustion.Material.IgnitionDose), Is.True);
        }
        public static int PhysicalWater(GridWorld world) => world.Construction.SupplySnapshots.Sum(s => s.Inventory.Count(Water)) +
            world.Construction.Workforce.WorkerSnapshots.Sum(w => w.Bag.Count(Water));
        public static int CarriedWater(GridWorld world) => world.Construction.Workforce.WorkerSnapshots.Sum(w => w.Bag.Count(Water));
        private static int CompletionRecords(GridWorld world) => world.Construction.Workforce.WorkerSnapshots
            .Sum(worker => world.Residents.GetRecentActivity(worker.Id)
                .Where(entry => entry.Description.Contains("진화 · " + Kitchen)).Sum(entry => entry.Count));
        public static GridWorld Reload(GridWorld world)
        {
            var saved = JsonUtility.FromJson<GridWorldSaveData>(JsonUtility.ToJson(GridWorldPersistence.CaptureForSceneReload(world)));
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved, world, out var restored, out var reason), Is.True, reason);
            return restored;
        }
        public static void AdvanceUntil(GridWorld world, Func<bool> done, string failure)
        {
            for (int i = 0; i < 1800 && !done(); i++) world.Tick(.1, Ambient);
            Assert.That(done(), Is.True, failure);
        }
        [Test]
        public static void ResidentsCarryPhysicalWaterAndExtinguishAfterLoadedJsonRestore()
        {
            var world = Create(); Ignite(world);
            AdvanceUntil(world, () => CarriedWater(world) > 0, "No resident collected firefighting water.");
            Assert.That(PhysicalWater(world), Is.EqualTo(12));
            world = Reload(world);
            AdvanceUntil(world, () => world.Fire.TryRead(Kitchen, out var fire) && !fire.Burning, "Loaded duty did not resume and extinguish.");
            Assert.That(PhysicalWater(world), Is.EqualTo(8), "Four physical water units must be spent exactly once.");
            Assert.That(CompletionRecords(world), Is.EqualTo(1));
            world = Reload(world);
            for (int i = 0; i < 20; i++) world.Tick(.1, Ambient);
            Assert.That(PhysicalWater(world), Is.EqualTo(8));
            Assert.That(CompletionRecords(world), Is.EqualTo(1), "Reload must not duplicate the completion record.");
        }
        [Test]
        public static void CancellationBeforeAndAfterPickupKeepsWaterAndReleasesTheOriginalClaim()
        {
            foreach (bool afterPickup in new[] { false, true })
            {
                var world = Create(); Ignite(world);
                AdvanceUntil(world, () => afterPickup ? CarriedWater(world) > 0 :
                    world.Construction.SupplySnapshots.First(s => s.Id == Stock).Inventory.Available(Water) < 12, "No fire supply reservation.");
                foreach (var actor in new[] { ResidentNeedTests.Person, Other })
                    Assert.That(world.Residents.TrySetWorkPriority(actor, ResidentWorkKinds.Firefighting, 0), Is.True);
                Assert.That(PhysicalWater(world), Is.EqualTo(12));
                world = Reload(world);
                Assert.That(PhysicalWater(world), Is.EqualTo(12));
                Assert.That(GridWorldPersistence.CaptureForSceneReload(world).fireDuties, Is.Empty);
                Assert.That(CompletionRecords(world), Is.Zero, "Cancelled work must not record a completed suppression.");
            }
        }
        [Test]
        public static void TwoResidentsAndOneWaterCannotDuplicateThePickupOrSuppression()
        {
            var world = Create(1); Ignite(world);
            AdvanceUntil(world, () => PhysicalWater(world) == 0, "The one physical unit was not used.");
            world = Reload(world);
            for (int i = 0; i < 40; i++) world.Tick(.1, Ambient);
            Assert.That(world.Fire.TryRead(Kitchen, out var fire), Is.True);
            Assert.That(fire.Intensity, Is.EqualTo(.75).Within(1e-8));
            Assert.That(PhysicalWater(world), Is.Zero);
        }
        [Test]
        public static void ActualBuffetCookingTriggersItsAuthoredOperatingIgnitionAndEnvironmentOutput()
        {
            var world = Create(0, 5);
            foreach (var actor in new[] { ResidentNeedTests.Person, Other })
            {
                Assert.That(world.Residents.TrySetWorkPriority(actor, ResidentWorkKinds.Firefighting, 0), Is.True);
                Assert.That(world.Residents.TrySetWorkPriority(actor, ResidentWorkKinds.Cooking, 1), Is.True);
            }
            Assert.That(world.Facilities.TryDepositItem(Kitchen, "survival:preserved_food", 4), Is.True);
            Assert.That(world.Facilities.TryDepositItem(Kitchen, "drinking-water", 4), Is.True);
            Assert.That(world.Shops.TrySetBuffetPlan(Kitchen, "buffet-stew", 0, 1), Is.True);
            AdvanceUntil(world, () => world.Fire.TryRead(Kitchen, out var fire) && fire.Burning, "Actual cooking did not ignite.");
            for (int i = 0; i < 50; i++) world.Tick(.1, Ambient);
            Assert.That(world.Environment.Query.TryGetValue(EnvironmentChannels.Smoke, new CellCoord(12, 0), out var smoke), Is.True);
            Assert.That(smoke, Is.GreaterThan(0));
            Assert.That(world.Environment.Query.TryGetValue(EnvironmentChannels.Temperature, new CellCoord(12, 0), out var heat), Is.True);
            Assert.That(heat, Is.GreaterThan(20));
        }
    }
}
