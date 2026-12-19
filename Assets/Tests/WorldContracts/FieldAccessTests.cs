using System;
using System.Linq;
using DungeonStory.World.Construction;
using DungeonStory.World.Content;
using DungeonStory.World.Environment;
using DungeonStory.World.Liquids;
using DungeonStory.World.Navigation;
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
    public static class FieldAccessTests
    {
        private const string Store = "camp", Miner = "prospector", Ore = "ore", Ration = "ration-plate", Water = "drinking-water";
        private static readonly EnvironmentStepInputs Ambient = new(20, 70);
        public static GridWorld CreateCliff(bool descent, int capacity = 8, bool supply = true, bool fieldMeals = false, bool level = false, bool remoteRest = false)
        {
            var catalog = Object.Instantiate(AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>("Assets/Settings/World/Demo/DemoCatalog.asset"));
            var settings = new SerializedObject(catalog);
            var routine = Object.Instantiate((ResidentRoutineSO)settings.FindProperty("residentRoutine").objectReferenceValue);
            try
            {
                using (var daily = new SerializedObject(routine))
                {
                    ResidentNeedTests.HoldNeedsAtFraction(daily);
                    if (fieldMeals)
                    {
                        // Keep idle time neutral so the routine's normal expansion of its work radius
                        // cannot drain the worker before a long job is assigned.
                        ResidentNeedTests.ConfigureNeed(daily, ResidentNeedTests.Hunger, .8f, 0, .0075f);
                        ResidentNeedTests.ConfigureNeed(daily, ResidentNeedTests.Thirst, .81f, 0, .0077f);
                    }
                    if (remoteRest) ResidentNeedTests.ConfigureNeed(daily, "need:sleep", .85f, 0, .0075f);
                    daily.FindProperty("workSeconds").floatValue = 180;
                    daily.FindProperty("freeSeconds").floatValue = 0;
                    daily.ApplyModifiedPropertiesWithoutUndo();
                }
                settings.FindProperty("residentRoutine").objectReferenceValue = routine;
                settings.ApplyModifiedPropertiesWithoutUndo();
                var air = new CellData(TerrainKind.Ground, CellArea.Exterior);
                int width = level ? 48 : 26;
                const int height = 12;
                var cells = Enumerable.Repeat(air, width * height).ToArray();
                int left = descent ? 5 : 1, right = descent || level ? 1 : 5;
                for (int x = 0; x < width; x++)
                    for (int y = 0; y < (x < 12 ? left : right); y++)
                        cells[x + width * y] = new CellData(TerrainKind.Ground, CellArea.Blocked, isNaturalTerrain: true);
                var target = new CellCoord(level ? 46 : 16, right);
                cells[target.X + width * target.Y] = new CellData(TerrainKind.Ground, CellArea.Blocked, isNaturalTerrain: true);
                var world = catalog.CreateWorld(width, height, air, null, Array.Empty<BuilderProfileSO>(), initialCells: cells,
                    naturalEnvironment: new NaturalEnvironmentSetup(new LiquidDefinition("water",100,20,.1),
                        Array.Empty<LiquidCellVolume>(), null, null));
                Assert.That(world.Construction.TryAddSupply(Store, new CellCoord(4, left), 64, out var why), Is.True, why);
                if (supply)
                    Assert.That(world.Construction.TryDepositSupply(Store, descent ? "field-rope" : "field-ladder", 1), Is.True);
                if (fieldMeals)
                {
                    Assert.That(world.Construction.TryDepositSupply(Store, Ration, 2), Is.True);
                    Assert.That(world.Construction.TryDepositSupply(Store, Water, 2), Is.True);
                }
                Assert.That(world.Construction.Ground.TryDefineHarvest("field:seam", Ore, 2, fieldMeals || remoteRest ? 60 : 3, true), Is.True);
                Assert.That(world.Construction.Ground.TryAddNode(target, "field:seam", 2), Is.True);
                Assert.That(world.Construction.Ground.TryOrderHarvest(target, 2), Is.True);
                Enroll(world, Miner, new CellCoord(7, left), capacity, ResidentWorkKinds.Harvesting);
                return world;
            }
            finally { settings.Dispose(); Object.DestroyImmediate(routine); Object.DestroyImmediate(catalog); }
        }

        private static void Enroll(GridWorld world, string id, CellCoord cell, int capacity, string kind)
        {
            Assert.That(world.Construction.Workforce.TryAdd(id, cell, capacity), Is.True);
            Assert.That(world.Residents.TryEnroll(id), Is.True);
            Assert.That(world.Residents.TrySetSchedule(id, 0, 24, ResidentScheduleSlot.Work), Is.True);
            foreach (var work in world.Residents.WorkDefinitions)
                Assert.That(world.Residents.TrySetWorkPriority(id, work.Id, work.Id == kind ? 1 : 0), Is.True);
        }

        private static ConstructionWorkerSnapshot Worker(GridWorld world, string id = Miner) =>
            world.Construction.Workforce.WorkerSnapshots.Single(w => w.Id == id);
        private static int Stored(GridWorld world, string item) =>
            world.Construction.SupplySnapshots.Single(s => s.Id == Store).Inventory.Count(item);
        private static int Records(GridWorld world, string detail) => world.Residents.GetRecentActivity(Miner)
            .Where(record => record.Description.Contains(detail, StringComparison.Ordinal)).Sum(record => record.Count);
        private static GridWorld Reload(GridWorld world)
        {
            var data = JsonUtility.FromJson<GridWorldSaveData>(JsonUtility.ToJson(GridWorldPersistence.CaptureForSceneReload(world)));
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(data, world, out var restored, out var failure), Is.True, failure);
            return restored;
        }
        private static void Until(GridWorld world, Func<bool> ready, string phase, int ticks = 1100)
        {
            for (int n = 0; n < ticks && !ready(); n++) world.Tick(.1, Ambient);
            var w = Worker(world);
            Assert.That(ready(), Is.True, $"{phase}: {w.Stage} @ {w.Cell}, carrying {w.Bag.Total}, links {world.Navigation.Links.Count}, " +
                $"food={w.Bag.Count(Ration)} water={w.Bag.Count(Water)} journal=" +
                string.Join(", ", world.Residents.GetRecentActivity(Miner).Select(e => e.Description)) +
                " crew=" + string.Join(" / ", world.Construction.Workforce.WorkerSnapshots.Select(s =>
                    $"{s.Id} {s.Stage} {s.Cell} {s.Bag.Total} items")) +
                " piles=" + string.Join(",", world.Construction.Ground.PileSnapshots.Select(p => p.Cell + ":" + p.Inventory.Count(Ore))));
        }

        [TestCase(true)]
        [TestCase(false)]
        public static void InstallAndRecover(bool descent)
        {
            var world = CreateCliff(descent);
            string tool = descent ? "field-rope" : "field-ladder";
            int Count() => world.Navigation.Links.Count(l => l.InstalledItem == tool) + Stored(world, tool) +
                world.Construction.Ground.PileSnapshots.Sum(p => p.Inventory.Count(tool)) + Worker(world).Bag.Count(tool);
            Until(world, () => Worker(world).Stage == ConstructionWorkerStage.InstallingAccess, "assigned access");
            Assert.That(Count(), Is.EqualTo(1));
            world = Reload(world);
            Until(world, () => Worker(world).Bag.Count(tool) == 1, "real tool pickup");
            Assert.That(Stored(world, tool), Is.Zero);
            Assert.That(world.Construction.Workforce.TryReadAccessInstallation(Miner, out _, out _), Is.False);
            Assert.That(world.Construction.Workforce.TryReadCarryLoad(Miner, out long load, out _), Is.True);
            Assert.That(load, Is.EqualTo(descent ? 1000L : 3000L));
            world = Reload(world);
            Until(world, () => world.Construction.Workforce.TryReadAccessInstallation(Miner, out _, out float t) && t > .35f, "installing at the anchor");
            Assert.That(world.Construction.Workforce.TryReadAccessInstallation(Miner, out var end, out float before), Is.True);
            Assert.That(end.Y < Worker(world).Cell.Y, Is.EqualTo(descent));
            Assert.That(world.Navigation.Links.Any(l => l.InstalledItem == tool), Is.False);
            world = Reload(world);
            Assert.That(world.Construction.Workforce.TryReadAccessInstallation(Miner, out var restoredEnd, out float after), Is.True);
            Assert.That(restoredEnd, Is.EqualTo(end));
            Assert.That(after, Is.EqualTo(before).Within(.0001f));
            Until(world, () => world.Navigation.Links.Any(l => l.InstalledItem == tool), "actual deployment");
            Assert.That(world.Construction.Workforce.TryReadAccessInstallation(Miner, out _, out _), Is.False);
            Assert.That(Count(), Is.EqualTo(1));
            Assert.That(Records(world, "설치 완료"), Is.EqualTo(1));
            world = Reload(world);
            Until(world, () => world.Construction.Ground.PileSnapshots.Any(p => p.Inventory.Count(Ore) > 0), "mined beyond cliff");
            Assert.That(Records(world, "설치 완료"), Is.EqualTo(1));
            var link = world.Navigation.Links.Single(l => l.InstalledItem == tool);
            Assert.That(world.TryAddTraversalLink(link, out _), Is.False);
            Assert.That(world.TryRemoveTraversalLink(link.Id, out var why), Is.True, why.ToString());
            Assert.That(world.TryRemoveTraversalLink(link.Id, out _), Is.False);
            Assert.That(Count(), Is.EqualTo(1));
            Assert.That(world.Construction.Ground.PileSnapshots.Single(p => p.Cell == link.From).Inventory.Count(tool), Is.EqualTo(1));
        }

        [Test]
        public static void ReturnForSleep()
        {
            var world = CreateCliff(false, level: true, remoteRest: true);
            Assert.That(world.Facilities.TryPlaceForSetup("home-bed", "bed", new CellCoord(9, 1), 0, out var error), Is.True, error);
            Until(world, () => Worker(world).Cell.X >= 44, "reach the distant work face");
            world = Reload(world);
            Until(world, () => world.Residents.TryRead(Miner, out var state) && state.TargetId == "home-bed", "reserve a bed before exhaustion");
            Assert.That(ResidentNeedTests.Read(world, Miner, "need:sleep"), Is.GreaterThan(.30));
            Until(world, () => world.Residents.TryRead(Miner, out var state) && state.UsingFacility && state.TargetId == "home-bed", "reach bed");
        }

        [Test]
        public static void HighConstruction()
        {
            var world = CreateCliff(false);
            Assert.That(world.Construction.Ground.TryCancelHarvest(new CellCoord(16, 5)), Is.True);
            Assert.That(world.Construction.TryDepositSupply(Store, "stone", 1), Is.True);
            foreach (var work in world.Residents.WorkDefinitions)
                Assert.That(world.Residents.TrySetWorkPriority(Miner, work.Id,
                    work.Id == ResidentWorkKinds.Construction || work.Id == ResidentWorkKinds.Hauling ? 1 : 0), Is.True);
            var edge = new BoundaryCoord(14, 5, BoundaryAxis.Vertical);
            Assert.That(world.Construction.TryPlanBoundaries("boundary:stone-wall",
                new[] { new BoundaryEdit(edge, new CellBoundary(BoundaryKind.Wall)) }, out var error), Is.True, error);
            Until(world, () => world.Navigation.Links.Any(l => l.InstalledItem == "field-ladder"), "access for construction");
            world = Reload(world);
            Until(world, () => world.Grid.GetBoundary(edge).Kind == BoundaryKind.Wall, "deliver stone and build on the ledge");
            Assert.That(world.Construction.SiteSnapshots, Is.Empty);
            Assert.That(Stored(world, "stone") + Worker(world).Bag.Count("stone"), Is.Zero);
            Assert.That(Records(world, "설치 완료"), Is.EqualTo(1));
        }

        [Test]
        public static void MissingToolOverweightAndCancel()
        {
            foreach (bool supply in new[] { false, true })
            {
                var world = CreateCliff(false, supply ? 2 : 8, supply);
                for (int n = 0; n < 100; n++) world.Tick(.1, Ambient);
                Assert.That(world.Navigation.Links.Any(l => l.InstalledItem != null), Is.False);
                Assert.That(Worker(world).Bag.Count("field-ladder"), Is.Zero);
                Assert.That(Stored(world, "field-ladder"), Is.EqualTo(supply ? 1 : 0));
            }
            var cancelled = CreateCliff(true);
            Until(cancelled, () => Worker(cancelled).Bag.Count("field-rope") == 1, "pickup before cancellation");
            Assert.That(cancelled.Construction.Ground.TryCancelHarvest(new CellCoord(16, 1)), Is.True);
            Until(cancelled, () => Stored(cancelled, "field-rope") == 1, "cancel returns tool");
            Assert.That(cancelled.Navigation.Links.Any(l => l.InstalledItem != null), Is.False);
            Assert.That(Records(cancelled, "설치 완료"), Is.Zero);
        }

        [TestCase(2)]
        [TestCase(4)]
        public static void PayloadWinsOverProvisions(int kilos)
        {
            var world = CreateCliff(false, fieldMeals: true, level: true);
            Assert.That(world.Construction.Ground.TryCancelHarvest(new CellCoord(46, 1)), Is.True);
            Assert.That(world.Construction.Ground.TryDrop(new CellCoord(36, 1), Ore, 3), Is.True);
            Enroll(world, "porter", new CellCoord(5, 1), kilos, ResidentWorkKinds.Hauling);
            Until(world, () => Worker(world, "porter").Stage == ConstructionWorkerStage.GroundPickup, "reserved pickup after the 35s local-search preference", 370);
            world = Reload(world);
            Until(world, () => Worker(world, "porter").Cell.X >= 8, "leaving camp");
            var carrier = Worker(world, "porter");
            Assert.That(carrier.Units, Is.GreaterThan(0));
            Assert.That(carrier.Bag.Count(Ration) + carrier.Bag.Count(Water), Is.EqualTo(kilos - 2));
            Assert.That(carrier.Bag.Count(Ration), Is.EqualTo((kilos - 2) / 2));
            Assert.That(carrier.Bag.Count(Water), Is.EqualTo((kilos - 2) / 2));
            Assert.That(world.Construction.Workforce.TryReadCarryLoad("porter", out long grams, out long limit), Is.True);
            Assert.That(grams + carrier.Units * 2000L, Is.LessThanOrEqualTo(limit));
            Until(world, () => Worker(world, "porter").Bag.Count(Ore) > 0, "stock collected");
            world = Reload(world);
            if (kilos == 4)
            {
                Until(world, () => Worker(world, "porter").TakingFieldMeal, "consume a personal serving on the way back");
                Assert.That(Worker(world, "porter").Bag.Count(Ore), Is.EqualTo(1));
                world = Reload(world);
            }
            Until(world, () => Stored(world, Ore) > 0, "payload delivered");
            Assert.That(Stored(world, Ore) + world.Construction.Ground.PileSnapshots.Sum(p => p.Inventory.Count(Ore))
                + Worker(world, "porter").Bag.Count(Ore), Is.EqualTo(3));
        }

        [Test]
        public static void FieldMealsAndPickup()
        {
            var world = CreateCliff(false, fieldMeals: true);
            Until(world, () => Worker(world).Bag.Count(Ration) > 0 && Worker(world).Bag.Count(Water) > 0, "pack for a long work order", 160);
            world = Reload(world);
            int Servings(string kind) => world.Residents.GetRecentActivity(Miner).Where(e => e.KindId == kind).Sum(e => e.Count);
            Until(world, () => Worker(world).Cell.X >= 13, "cross the cliff with supplies");
            Assert.That(Worker(world).Bag.Count(Water), Is.GreaterThan(0));
            Assert.That(Worker(world).Bag.Count(Ration), Is.GreaterThan(0));
            Until(world, () => Servings("journal:meal") > 0 && Servings("journal:drink") > 0, "eat and drink in the field", 600);
            Assert.That(Worker(world).Cell.X, Is.GreaterThan(12));
            Assert.That(Stored(world, Ration) + Worker(world).Bag.Count(Ration), Is.EqualTo(1));
            Assert.That(Stored(world, Water) + Worker(world).Bag.Count(Water), Is.EqualTo(1));
            world = Reload(world);
            Assert.That(Servings("journal:meal"), Is.EqualTo(1));
            Assert.That(Servings("journal:drink"), Is.EqualTo(1));
        }
    }
}
