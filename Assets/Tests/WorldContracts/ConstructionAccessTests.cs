using System;
using System.Linq;
using DungeonStory.World.Construction;
using DungeonStory.World.Content;
using DungeonStory.World.Environment;
using DungeonStory.World.Inventory;
using DungeonStory.World.Navigation;
using DungeonStory.World.Persistence;
using DungeonStory.World.Residents;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEditor;

namespace DungeonStory.Tests.WorldContracts
{
    [TestFixture]
    public sealed class ConstructionAccessTests
    {
        private static readonly CellData Ground = new CellData(TerrainKind.Ground, CellArea.Interior);
        private static readonly EnvironmentStepInputs Ambient = new EnvironmentStepInputs(20, 70);
        private static CellCoord At(int x, int y = 0) => new CellCoord(x, y);

        private static void Until(GridWorld world, Func<bool> reached)
        {
            for (int i = 0; i < 600 && !reached(); i++) world.Tick(.1, Ambient);
            Assert.That(reached(), Is.True);
        }

        private static GridWorld CatalogWorld(int width, int height = 1)
        {
            var catalog = AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>("Assets/Settings/World/SandboxContent/WorldCatalog.asset");
            Assert.That(catalog, Is.Not.Null);
            return catalog.CreateWorld(width, height, Ground);
        }

        private static GridWorld Reload(GridWorld world)
        {
            var save = GridWorldPersistence.CaptureForSceneReload(world);
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(save, world, out var restored, out var reason), Is.True, reason);
            return restored;
        }

        public static void Verify()
        {
            EmptyGroundPileLeavesIndexesBeforeObserversRun();
            BuilderUsesReachableEndOfRotatedBanquetTable(0);
            BuilderUsesReachableEndOfRotatedBanquetTable(1);
            OnlyAuthorizedCarrierReachesTheStoreAfterReload();
            IndividualEquipmentCannotEnterCountedStorageOrOrders();
            ExternalDispatcherChoosesTheSiteAndCanGiveBackTheWorker();
            MixedGroundPickupHonorsTheRemainingMass(8, 8);
            MixedGroundPickupHonorsTheRemainingMass(9, 8);
            UnsupportedSaveVersionRejectsWithoutChangingLiveCargoOrReservations(true);
            UnsupportedSaveVersionRejectsWithoutChangingLiveCargoOrReservations(false);
            HarvestSourceDefinesTheOutputAndWorkRateAcrossReload();
            GathererPerformanceSurvivesHandoffAndReload();
            AuthoredExtractionUsesTheWorkersSpeed("wood", "performance:work:logging:speed");
            AuthoredExtractionUsesTheWorkersSpeed("stone", "performance:work:quarry:speed");
        }

        [Test]
        public static void EmptyGroundPileLeavesIndexesBeforeObserversRun()
        {
            var cell = At(4);
            GroundStock ground = null;
            bool removed = false;
            ground = new GroundStock(quantityChanged =>
            {
                if (quantityChanged && !ground.TryGetPile(cell, "wood", out _))
                    removed = ground.At(cell).Count == 1 && ground.At(cell)[0].Item == "stone";
            });
            Assert.That(ground.TryDrop(cell, "wood", 4), Is.True);
            Assert.That(ground.TryDrop(cell, "stone", 2), Is.True);
            Assert.That(ground.TryGetPile(cell, "wood", out var wood), Is.True);
            Assert.That(wood.TryReserve("carrier", 4, out var pickup), Is.True);
            Assert.That(wood.TryReserve("other", 1, out _), Is.False);
            var before = ground.ReadAt(cell)[0];
            var bag = new StockInventory(4);
            Assert.That(pickup.Collect(bag, 1), Is.True);
            Assert.That(removed, Is.True);
            Assert.That(pickup.Collect(bag, 1), Is.False);
            Assert.That(before.Inventory.Count("wood"), Is.EqualTo(4));
            Assert.That(ground.Piles.Count, Is.EqualTo(1));
            Assert.That(ground.TryGetPile(cell, "stone", out var stone), Is.True);
            Assert.That(stone.Inventory.Count("stone"), Is.EqualTo(2));
            Assert.That(bag.Count("wood"), Is.EqualTo(4));
        }

        [TestCase(0)]
        [TestCase(1)]
        public static void BuilderUsesReachableEndOfRotatedBanquetTable(int rotation)
        {
            var world = CatalogWorld(12, 3);
            int level = rotation == 0 ? 0 : 2;
            if (rotation != 0)
            {
                for (int y = 1; y <= 2; y++)
                    for (int x = 0; x < 12; x++)
                        Assert.That(world.TryChangeBoundary(new BoundaryCoord(x, y, BoundaryAxis.Horizontal),
                            new CellBoundary(BoundaryKind.Floor), out _, out _), Is.True);
            }
            else
            {
                Assert.That(world.TryChangeBoundary(new BoundaryCoord(4, 0, BoundaryAxis.Vertical),
                    new CellBoundary(BoundaryKind.Wall), out _, out _), Is.True);
            }
            Assert.That(world.Construction.TryAddSupply("materials", At(9, level), 20, out _), Is.True);
            Assert.That(world.Construction.TryDepositSupply("materials", "wood", 4), Is.True);
            Assert.That(world.Construction.Workforce.TryAdd("builder", At(8, level), 4), Is.True);
            Assert.That(world.Construction.TryStart("banquet", "commons-table", At(2), rotation, out var error), Is.True, error);
            var farEnd = rotation == 0 ? At(4) : At(2, 2);
            Assert.That(world.Grid.GetPlacements(farEnd).Any(p => p.Id == "banquet"), Is.True);
            Assert.That(world.Construction.TryStart("overlap", "table", farEnd, 0, out _), Is.False);
            Until(world, () => world.Construction.Workforce.WorkerSnapshots[0].Bag.Count("wood") == 4);
            world = Reload(world);
            Until(world, () => world.Facilities.TryGetSnapshot("banquet", out _));
            var shape = world.Facilities.Definitions.Single(value => value.Id == "commons-table").ShapeAt(rotation);
            Assert.That(world.Construction.Workforce.WorkerSnapshots[0].Cell, Is.EqualTo(At(2 + shape.MaxX + 1, level)));
            Assert.That(world.Construction.Workforce.WorkerSnapshots[0].Bag.Total, Is.Zero);
            var restored = Reload(world);
            Assert.That(restored.Grid.GetPlacements(farEnd).Single().Id, Is.EqualTo("banquet"));
            Assert.That(restored.Facilities.TryGetSnapshot("banquet", out _), Is.True);
        }

        [Test]
        public static void OnlyAuthorizedCarrierReachesTheStoreAfterReload()
        {
            var world = ContractFacilityContent.CreateWorld(12, cell: Ground);
            var door = new BoundaryCoord(5, 0, BoundaryAxis.Vertical);
            Assert.That(world.TryChangeBoundary(door, new CellBoundary(BoundaryKind.ClosedDoor, 4), out _, out _), Is.True);
            Assert.That(world.Construction.TryAddSupply("depot", At(8), 16, out _), Is.True);
            Assert.That(world.Construction.Ground.TryDrop(At(1), "wood", 4), Is.True);
            Assert.That(world.Construction.Workforce.TryAdd("visitor", At(2), 4), Is.True);
            Assert.That(world.Construction.Workforce.TryAdd("staff", At(2), 4, new TraversalPolicy(access: 4)), Is.True);
            Until(world, () => world.Construction.Workforce.WorkerSnapshots[1].Bag.Total == 4);
            world = Reload(world);
            bool opened = false;
            world.Changed += change =>
            {
                if (change.Kind == GridChangeKind.Boundary && world.Grid.GetBoundary(door).Kind == BoundaryKind.OpenDoor) opened = true;
            };
            Until(world, () => world.Construction.SupplySnapshots.Single().Inventory.Count("wood") == 4);
            Assert.That(opened, Is.True, "The authorized carrier must actually open the door after restoring.");
            Assert.That(world.Grid.GetBoundary(door).Kind, Is.EqualTo(BoundaryKind.ClosedDoor), "The door closes after the carrier passes.");
            Assert.That(world.Grid.GetBoundary(door).RequiredAccess, Is.EqualTo(4u));
            Assert.That(world.Construction.Workforce.WorkerSnapshots[0].Cell, Is.EqualTo(At(2)));
            Assert.That(world.Construction.Workforce.WorkerSnapshots[1].Cell.X, Is.GreaterThan(5));
        }

        [Test]
        public static void ExternalDispatcherChoosesTheSiteAndCanGiveBackTheWorker()
        {
            var world = ContractFacilityContent.CreateWorld(14, cell: Ground);
            var jobs = world.Construction;
            Assert.That(jobs.TryAddSupply("store", At(12), 16, out _), Is.True);
            Assert.That(jobs.TryDepositSupply("store", "wood", 8), Is.True);
            Assert.That(jobs.TryStart("first", "table", At(2), 0, out _), Is.True);
            Assert.That(jobs.TryStart("selected", "table", At(7), 0, out _), Is.True);
            Assert.That(jobs.Workforce.TryAdd("resident", At(10), 4), Is.True);
            Assert.That(jobs.Workforce.TryAssignSite("resident", "selected"), Is.False);
            Assert.That(jobs.Workforce.SetExternalDispatch("resident", true), Is.True);
            Assert.That(jobs.Workforce.TryAssignSite("resident", "missing"), Is.False);
            Assert.That(jobs.Workforce.TryAssignSite("resident", "selected"), Is.True);
            Assert.That(jobs.Workforce.TryAssignSite("resident", "first"), Is.False);
            Until(world, () => jobs.Workforce.WorkerSnapshots[0].Bag.Total == 4);
            Assert.That(jobs.Workforce.SetPaused("resident", true), Is.True);
            Assert.That(jobs.Workforce.TryAssignSite("resident", "first"), Is.False);
            Assert.That(jobs.Workforce.WorkerSnapshots[0].Bag.Count("wood"), Is.EqualTo(4));
            world = Reload(world);
            jobs = world.Construction;
            Assert.That(jobs.Workforce.WorkerSnapshots[0].ExternalDispatch, Is.True);
            Assert.That(jobs.Workforce.SetPaused("resident", false), Is.True);
            Assert.That(jobs.Workforce.TryReturnCargo("resident"), Is.True);
            Until(world, () => jobs.SupplySnapshots[0].Inventory.Count("wood") == 8);
            Assert.That(jobs.Workforce.TryAssignSite("resident", "selected"), Is.True);
            Until(world, () => world.Facilities.TryGetSnapshot("selected", out _));
            for (int i = 0; i < 25; i++) world.Tick(.1, Ambient);
            Assert.That(jobs.SiteSnapshots.Single().Id, Is.EqualTo("first"));
            Assert.That(jobs.Workforce.WorkerSnapshots[0].Stage, Is.EqualTo(ConstructionWorkerStage.Idle));
            Assert.That(jobs.SupplySnapshots[0].Inventory.Available("wood"), Is.EqualTo(4));
            Assert.That(jobs.Workforce.SetExternalDispatch("resident", false), Is.True);
            Until(world, () => world.Facilities.TryGetSnapshot("first", out _));
        }

        [Test]
        public static void IndividualEquipmentCannotEnterCountedStorageOrOrders()
        {
            const string sword = "equipment-item:weapon:longsword";
            var world = CatalogWorld(20, 3);
            var jobs = world.Construction;
            var facilities = world.Facilities;
            Assert.That(facilities.ItemIds, Does.Contain(sword));
            Assert.That(facilities.AcceptsCountedItem(sword), Is.False);
            Assert.That(facilities.AcceptsCountedItem("wood"), Is.True);
            Assert.That(jobs.TryAddSupply("pile", At(1), 12, out _), Is.True);
            Assert.That(jobs.TryDepositSupply("pile", "wood", 4), Is.True);
            Assert.That(jobs.TryDepositSupply("pile", sword, 1), Is.False);
            Assert.That(jobs.Ground.TryDrop(At(4), sword, 2), Is.False);
            Assert.That(jobs.Ground.PileSnapshots, Is.Empty);
            Assert.That(jobs.Ground.TryDefineHarvest("bad-source", sword, 1, 1), Is.False);
            Assert.That(facilities.TryDefineTable("bad-site", 2, 12,
                new BuildSpecification(2, new[] { new ConstructionMaterial(sword, 1) })), Is.False);
            Assert.That(facilities.TryPlaceForSetup("rack", "equipment-rack", At(15), 0, out var reason), Is.True, reason);
            Assert.That(facilities.RequestedStock("rack", sword), Is.EqualTo(1), "Authored targets can request an individual weapon.");
            Assert.That(facilities.TryPlaceForSetup("warehouse", "warehouse", At(8), 0, out _), Is.True);
            Assert.That(facilities.TryDepositItem("warehouse", sword, 1), Is.False);
            Assert.That(facilities.TryRequestStock("warehouse", sword, 1), Is.True);
            Assert.That(facilities.TryGetSnapshot("warehouse", out var beforeDelivery), Is.True);
            Assert.That(beforeDelivery.Inventory.Count(sword), Is.Zero, "A physical delivery request cannot mint counted stock.");
            Assert.That(facilities.TryDepositItem("warehouse", "wood", 2), Is.True);
            Assert.That(jobs.Workforce.TryAdd("worker", At(3), 4), Is.True);
            Assert.That(jobs.Workforce.WorkerSnapshots[0].Bag.CanAdd(sword, 1), Is.False);
            world = Reload(world);
            Assert.That(world.Construction.SupplySnapshots.Single(p => p.Id == "pile").Inventory.Count("wood"), Is.EqualTo(4));
            var badStock = GridWorldPersistence.Capture(world);
            badStock.industry.facilities.Single(f => f.id == "warehouse").stock[0].item = sword;
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(badStock, world, out var candidate, out _), Is.False);
            Assert.That(candidate, Is.Null);
            Assert.That(world.Facilities.TryGetSnapshot("warehouse", out var stored), Is.True);
            Assert.That(stored.Inventory.Count("wood"), Is.EqualTo(2));

            var badBag = GridWorldPersistence.Capture(world);
            var carrier = badBag.construction.workers[0];
            carrier.bag = new[] { new SavedFacilityStack { item = sword, count = 1 } };
            carrier.stage = (int)ConstructionWorkerStage.Returning;
            carrier.item = sword; carrier.units = 1;
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(badBag, world, out candidate, out _), Is.False);
            Assert.That(candidate, Is.Null);
        }

        [TestCase(8, 8)]
        [TestCase(9, 8)]
        public static void MixedGroundPickupHonorsTheRemainingMass(int strawUnits, int expectedExtra)
        {
            var world = CatalogWorld(12);
            var c = world.Construction;
            Assert.That(c.TryAddSupply("warehouse", At(10), 32, out _), Is.True);
            Assert.That(c.Ground.TryDrop(At(1), "ore", 1), Is.True);
            Assert.That(c.Ground.TryDrop(At(4), "resource:grass-straw", strawUnits), Is.True);
            Assert.That(c.Workforce.TryAdd("carrier", At(2), 4), Is.True);
            Until(world, () => c.Workforce.WorkerSnapshots[0].Stage == ConstructionWorkerStage.GroundDeposit);
            var bag = c.Workforce.WorkerSnapshots[0].Bag;
            Assert.That(bag.Count("ore"), Is.EqualTo(1));
            Assert.That(bag.Count("resource:grass-straw"), Is.EqualTo(expectedExtra));
            Assert.That(bag.CanAdd("resource:grass-straw", 1), Is.False);
            Assert.That(c.Ground.PileSnapshots.Sum(p => p.Inventory.Count("resource:grass-straw")),
                Is.EqualTo(strawUnits - expectedExtra));
            world = Reload(world);
            c = world.Construction;
            Until(world, () => c.SupplySnapshots[0].Inventory.Total == strawUnits + 1);
            Assert.That(c.Ground.PileSnapshots, Is.Empty);
        }

        [Test]
        public static void RecoveredCarryCapacityRetriesAnUnchangedHeavyGroundJob()
        {
            var world = CatalogWorld(12);
            var c = world.Construction;
            Assert.That(c.TryAddSupply("warehouse", At(10), 32, out _), Is.True);
            Assert.That(c.Ground.TryDrop(At(1), "ore", 1), Is.True);
            Assert.That(c.Workforce.TryAdd("carrier", At(2), 2), Is.True);
            Assert.That(world.Bodies.TryInjure("carrier", "arm:left", 1), Is.True);
            Assert.That(world.TryReadPerformance("carrier", "performance:survival:haul-capacity", out double capacity) && capacity < 1, Is.True);
            for (int i = 0; i < 40; i++) world.Tick(.1, Ambient);
            Assert.That(world.Bodies.TryReadVitals("carrier", out var vitals) && !vitals.IsDowned, Is.True);
            Assert.That(c.Ground.PileSnapshots.Sum(p => p.Inventory.Count("ore")), Is.EqualTo(1),
                "The small arm injury must reduce the exact 2kg carrying allowance below the ore's 2kg mass.");
            Assert.That(c.Workforce.WorkerSnapshots[0].Stage, Is.EqualTo(ConstructionWorkerStage.Idle));
            Assert.That(world.Bodies.TryTreat("carrier", "arm:left", 1), Is.True);
            Until(world, () => c.SupplySnapshots[0].Inventory.Count("ore") == 1);
            Assert.That(c.Ground.PileSnapshots, Is.Empty);
        }

        [TestCase(true)]
        [TestCase(false)]
        public static void UnsupportedSaveVersionRejectsWithoutChangingLiveCargoOrReservations(bool collected)
        {
            var live = ContractFacilityContent.CreateWorld(14, cell: Ground);
            var c = live.Construction;
            Assert.That(c.TryAddSupply("store", At(13), 16, out _), Is.True);
            Assert.That(c.Ground.TryDrop(At(4), "ore", 4), Is.True);
            Assert.That(c.Workforce.TryAdd("carrier", At(0), 4), Is.True);
            Until(live, () => c.Workforce.WorkerSnapshots[0].Stage == (collected
                ? ConstructionWorkerStage.GroundDeposit : ConstructionWorkerStage.GroundPickup));
            var before = c.Workforce.WorkerSnapshots[0];
            int groundUnits = c.Ground.PileSnapshots.Sum(p => p.Inventory.Count("ore"));
            int available = c.Ground.PileSnapshots.Sum(p => p.Inventory.Available("ore"));
            Assert.That(before.Bag.Count("ore"), Is.EqualTo(collected ? 4 : 0));
            Assert.That(available, Is.Zero, "An uncollected load is reserved; a collected load has left the ground.");
            var save = GridWorldPersistence.Capture(live);
            save.version = 5;
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(save, live, out var rejected, out var reason), Is.False);
            Assert.That(rejected, Is.Null);
            Assert.That(reason, Does.Contain("Unsupported"));
            var after = c.Workforce.WorkerSnapshots[0];
            Assert.That(after.Stage, Is.EqualTo(before.Stage));
            Assert.That(after.Cell, Is.EqualTo(before.Cell));
            Assert.That(after.NextCell, Is.EqualTo(before.NextCell));
            Assert.That(after.SourceId, Is.EqualTo(before.SourceId));
            Assert.That(after.Item, Is.EqualTo(before.Item));
            Assert.That(after.Units, Is.EqualTo(before.Units));
            Assert.That(after.Bag.Count("ore"), Is.EqualTo(before.Bag.Count("ore")));
            Assert.That(c.Ground.PileSnapshots.Sum(p => p.Inventory.Count("ore")), Is.EqualTo(groundUnits));
            Assert.That(c.Ground.PileSnapshots.Sum(p => p.Inventory.Available("ore")), Is.EqualTo(available));
            Assert.That(c.SupplySnapshots.Single().Inventory.Count("ore"), Is.Zero);
            Until(live, () => c.SupplySnapshots.Single().Inventory.Count("ore") == 4);
            Assert.That(c.Workforce.WorkerSnapshots[0].Bag.Total, Is.Zero);
            Assert.That(c.Ground.PileSnapshots, Is.Empty);
        }

        [Test]
        public static void HarvestSourceDefinesTheOutputAndWorkRateAcrossReload()
        {
            var world = ContractFacilityContent.CreateWorld(8, cell: Ground);
            var sources = world.Construction.Ground;
            Assert.That(sources.TryDefineHarvest("source:grass", "resource:grass-straw", 4, 10), Is.True);
            Assert.That(sources.TryDefineHarvest("source:grass", "wood", 1, 1), Is.False);
            Assert.That(sources.TryAddNode(At(2), "resource:grass-straw", 4), Is.False);
            Assert.That(sources.TryAddNode(At(2), "source:grass", 6), Is.True);
            Assert.That(sources.TryOrderHarvest(At(2), 6), Is.True);
            Assert.That(world.Construction.Workforce.TryAdd("gatherer", At(3), 4), Is.True);
            for (int i = 0; i < 90; i++) world.Tick(.1, Ambient);
            Assert.That(sources.PileSnapshots, Is.Empty);
            world = Reload(world);
            sources = world.Construction.Ground;
            for (int i = 0; i < 11; i++) world.Tick(.1, Ambient);
            Assert.That(sources.PileSnapshots.Count, Is.EqualTo(1));
            Assert.That(sources.PileSnapshots[0].Inventory.Count("resource:grass-straw"), Is.EqualTo(4));
            world = Reload(world);
            sources = world.Construction.Ground;
            Assert.That(sources.NodeSnapshots.Single().DefinitionId, Is.EqualTo("source:grass"));
            Until(world, () => sources.NodeSnapshots.Count == 0);
            Assert.That(sources.PileSnapshots.Single().Inventory.Count("resource:grass-straw"), Is.EqualTo(6));
        }

        [TestCase("wood", "performance:work:logging:speed")]
        [TestCase("stone", "performance:work:quarry:speed")]
        public static void AuthoredExtractionUsesTheWorkersSpeed(string source, string formula)
        {
            var world = CatalogWorld(6);
            var field = world.Construction.Ground;
            Assert.That(field.TryAddNode(At(2), source, 2), Is.True);
            Assert.That(field.TryOrderHarvest(At(2), 1), Is.True);
            // Age 65 keeps the rate constant across all partial work and the checkpoint.
            var origin = new CharacterOriginProfile(1, Array.Empty<InitialProficiency>(), startingAge: 65);
            Assert.That(world.Construction.Workforce.TryAdd("extractor", At(3), 4, origin: origin), Is.True);
            Assert.That(world.Bodies.TryInjure("extractor", "arm:left", 22), Is.True);
            Assert.That(world.TryReadPerformance("extractor", formula, out var rate), Is.True);
            Assert.That(rate, Is.GreaterThan(0).And.LessThan(1));
            world.Tick(.1, Ambient);
            double progress = GridWorldPersistence.CaptureForSceneReload(world).construction.harvestNodes.Single().partialYield;
            Assert.That(progress, Is.EqualTo(.1 * rate).Within(1e-8));
            world = Reload(world);
            Assert.That(GridWorldPersistence.CaptureForSceneReload(world).construction.harvestNodes.Single().partialYield,
                Is.EqualTo(progress));
            field = world.Construction.Ground;
            Until(world, () => field.PileSnapshots.Count == 1);
            Assert.That(field.PileSnapshots[0].Inventory.Count(source), Is.EqualTo(1));
            Assert.That(field.NodeSnapshots.Single().Units, Is.EqualTo(1));
            double xp = CharacterPerformanceTests.SavedExperience(world, "extractor", "proficiency:fieldwork");
            Assert.That(xp, Is.EqualTo(.08 * .70).Within(1e-8));
        }

        [Test]
        public static void GathererPerformanceSurvivesHandoffAndReload()
        {
            const string first = "gatherer", next = "relief", item = "resource:grass-straw";
            var world = CatalogWorld(6);
            var workforce = world.Construction.Workforce;
            var field = world.Construction.Ground;
            Assert.That(field.TryAddNode(At(2), "source:grass", 7), Is.True);
            Assert.That(field.TryOrderHarvest(At(2), 4), Is.True);
            foreach (string id in new[] { first, next })
            {
                var origin = id == first ? null : new CharacterOriginProfile(2, Array.Empty<InitialProficiency>(), startingAge: 65);
                Assert.That(workforce.TryAdd(id, At(3), 4, origin: origin), Is.True);
                Assert.That(world.Residents.TryEnroll(id), Is.True);
                Assert.That(world.Residents.TryUnenroll(id), Is.True);
            }
            Assert.That(workforce.SetPaused(next, true), Is.True);
            Assert.That(world.Bodies.TryInjure(first, "leg:left", 100), Is.True);
            Assert.That(world.TryReadPerformance(first, "performance:work:gather:speed", out var reduced), Is.True);
            Assert.That(reduced, Is.GreaterThan(0).And.LessThan(1));
            world.Tick(.1, Ambient);
            double partial = GridWorldPersistence.CaptureForSceneReload(world).construction.harvestNodes.Single().partialYield;
            Assert.That(partial, Is.EqualTo(.1 * reduced).Within(1e-8));
            Assert.That(world.Bodies.TryReadAge(first, out var age), Is.True);
            Assert.That(world.Bodies.TryInjure(first, "leg:right", 100), Is.True);
            world.Tick(.2, Ambient);
            Assert.That(field.PileSnapshots, Is.Empty);
            double earned = CharacterPerformanceTests.SavedExperience(world, first, "proficiency:fieldwork");
            Assert.That(earned, Is.EqualTo(.08 * partial * BodyAgingRule.LearningMultiplier(age.Years)).Within(1e-8));
            Assert.That(world.Residents.GetRecentActivity(first).Any(e => e.KindId == "journal:harvest-completed"), Is.False);
            world = Reload(world);
            workforce = world.Construction.Workforce;
            field = world.Construction.Ground;
            Assert.That(workforce.SetPaused(next, false), Is.True);
            Until(world, () => field.PileSnapshots.Count != 0);
            Assert.That(field.PileSnapshots.Single().Inventory.Count(item), Is.EqualTo(4));
            Assert.That(field.NodeSnapshots.Single().Units, Is.EqualTo(3));
            Assert.That(field.NodeSnapshots.Single().OrderedUnits, Is.Zero);
            double reliefXp = CharacterPerformanceTests.SavedExperience(world, next, "proficiency:fieldwork");
            Assert.That(reliefXp, Is.EqualTo((4 - partial) * .08 * .70).Within(1e-8));
            Assert.That(CharacterPerformanceTests.SavedExperience(world, first, "proficiency:fieldwork"), Is.EqualTo(earned));
            var record = world.Residents.GetRecentActivity(next).Single(e => e.KindId == "journal:harvest-completed");
            Assert.That(record.Description, Does.Contain("4개").And.Contain(item));
            world = Reload(world);
            world.Tick(1, Ambient);
            Assert.That(world.Residents.GetRecentActivity(next).Single(e => e.KindId == "journal:harvest-completed").EventId,
                Is.EqualTo(record.EventId));
            Assert.That(world.Residents.GetRecentActivity(first).Any(e => e.KindId == "journal:harvest-completed"), Is.False);
        }
    }
}
