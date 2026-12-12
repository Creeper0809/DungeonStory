using System;
using System.Collections.Generic;
using System.Linq;
using DungeonStory.World.Construction;
using DungeonStory.World.Environment;
using DungeonStory.World.Industry;
using DungeonStory.World.Persistence;
using DungeonStory.World.Residents;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;

namespace DungeonStory.Tests.WorldContracts
{
    public static class ServiceDoorWorldContractTests
    {
        private static readonly EnvironmentStepInputs Air = new(20, 70);
        private static readonly BoundaryCoord Door = new(10, 0, BoundaryAxis.Vertical);
        private static readonly CellCoord KitchenCell = new(4, 0), TableCell = new(16, 0);
        private static readonly EnvironmentStepInputs DiningAir = Air.WithSources(new[]
        {
            new EnvironmentSource(KitchenCell, "light", 100, 8),
            new EnvironmentSource(TableCell, "light", 100, 8)
        });
        private static BoundaryConstructionDefinition Blueprint(GridWorld world) => world.Construction.BoundaryDefinitions.Single(d => d.ConnectsServices);

        [Test]
        public static void ResidentBuildsSelectedServiceDoorAcrossJson_AndInvalidDefinitionDoesNotChangeWork()
        {
            var world = BuildWorld();
            int required = Blueprint(world).Construction.Quantity("wood");
            Assert.That(required, Is.GreaterThan(0));
            var edits = new[] { new BoundaryEdit(Door, new CellBoundary(BoundaryKind.ClosedDoor, connectsServices: true)) };
            Assert.That(world.Construction.TryPlanBoundaries("missing", edits, out _), Is.False);
            Assert.That(world.Construction.TryPlanBoundaries(null, edits, out _), Is.False);
            Assert.That(world.Construction.TryPlanBoundaries(Blueprint(world).Id,
                new[] { new BoundaryEdit(Door, new CellBoundary(BoundaryKind.ClosedDoor)) }, out _), Is.False);
            Assert.That(world.Construction.SiteSnapshots, Is.Empty);
            Assert.That(OwnedWood(world), Is.EqualTo(required));
            Assert.That(world.Construction.TryPlanBoundaries(Blueprint(world).Id, edits, out var reason), Is.True, reason);
            Until(world, () => world.Construction.SiteSnapshots.Any(s => s.Delivered.Count("wood") > 0));
            var save = ResidentNeedTests.Save(world);
            Assert.That(save.construction.sites.Single().boundary.after.connectsServices, Is.True);
            var bad = ResidentNeedTests.Save(world);
            bad.construction.sites.Single().boundary.after.connectsServices = false;
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(bad, world, out var rejected, out reason), Is.False);
            Assert.That(rejected, Is.Null);
            Assert.That(OwnedWood(world), Is.EqualTo(required));
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(save, world, out var restored, out reason), Is.True, reason);
            world = restored;
            Until(world, () => world.Grid.GetBoundary(Door).Kind == BoundaryKind.ClosedDoor);
            Assert.That(world.Grid.GetBoundary(Door).ConnectsServices, Is.True);
            Assert.That(world.Construction.SiteSnapshots, Is.Empty);
            Assert.That(OwnedWood(world), Is.Zero);
            world = Reload(world);
            Assert.That(world.Grid.GetBoundary(Door).ConnectsServices, Is.True);
            Assert.That(OwnedWood(world), Is.Zero);
            var old = ResidentNeedTests.Save(world); old.version--;
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(old, world, out _, out _), Is.False);
        }

        [Test]
        public static void CancelledServiceDoorReturnsMaterials_AndRejectsDoorMetadataOnWall()
        {
            var world = BuildWorld();
            int required = Blueprint(world).Construction.Quantity("wood");
            Assert.That(required, Is.GreaterThan(0));
            Assert.That(world.Construction.TryPlanBoundaries(Blueprint(world).Id,
                new[] { new BoundaryEdit(Door, new CellBoundary(BoundaryKind.ClosedDoor, connectsServices: true)) }, out var reason), Is.True, reason);
            Until(world, () => world.Construction.SiteSnapshots.Any(s => s.Delivered.Count("wood") > 0));
            string id = world.Construction.SiteSnapshots.Single().Id;
            Assert.That(world.Construction.TryCancel(id, out reason), Is.True, reason);
            Until(world, () => world.Construction.SiteSnapshots.Count == 0);
            world = Reload(world);
            Assert.That(world.Grid.GetBoundary(Door).Kind, Is.EqualTo(BoundaryKind.Open));
            Assert.That(OwnedWood(world), Is.EqualTo(required));
            Assert.That(world.TryChangeBoundary(Door, new CellBoundary(BoundaryKind.ClosedDoor, connectsServices: true), out _, out _), Is.True);
            var bad = ResidentNeedTests.Save(world);
            bad.vertical[Door.Y * (bad.width + 1) + Door.X] = (int)BoundaryKind.Wall;
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(bad, world, out var rejected, out reason), Is.False);
            Assert.That(rejected, Is.Null);
            Assert.That(world.Grid.GetBoundary(Door).ConnectsServices, Is.True);
            Assert.That(OwnedWood(world), Is.EqualTo(required));
        }

        [Test]
        public static void SeparateKitchenServesHallThroughServiceDoor_AndLoadedMealPaysOnce()
        {
            foreach (var _ in Frames()) { }
        }

        [Test]
        public static void UnassignedKitchenQueuesMeal_AndResidentAutomaticallyCooksAndServesThroughStaffDoor()
        {
            string automaticCook = null;
            bool queuedWithoutCook = false, crossedWithMeal = false, openedStaffDoor = false;
            GridWorld completed = null;
            foreach (var (world, moment) in Frames(automaticCook: true))
            {
                completed = world;
                if (moment == "order-through-service-door")
                {
                    Assert.That(world.Shops.TryReadCook("kitchen", out _), Is.False);
                    Assert.That(world.Shops.Customers.Count, Is.EqualTo(1));
                    Assert.That(world.Shops.Customers.Single().MealPrepared, Is.False);
                    Assert.That(Read(world, "kitchen").Inventory.Count("survival:preserved_food"), Is.EqualTo(2));
                    Assert.That(Read(world, "kitchen").Inventory.Available("survival:preserved_food"), Is.EqualTo(1));
                    Assert.That(Read(world, "kitchen").Inventory.Count("drinking-water"), Is.EqualTo(1));
                    Assert.That(Read(world, "kitchen").Inventory.Available("drinking-water"), Is.Zero);
                    Assert.That(Read(world, "dining-table").OccupiedSeats, Is.EqualTo(1));
                    Assert.That(world.Shops.CompletedSales, Is.Zero);
                    queuedWithoutCook = true;
                }
                if (world.Shops.TryReadCook("kitchen", out var cook))
                {
                    Assert.That(cook, Is.EqualTo(ResidentNeedTests.Person));
                    Assert.That(world.Shops.TryReadFixedStaff("kitchen", out _), Is.False,
                        "The resident scheduler must claim the kitchen without a fixed assignment.");
                    automaticCook = cook;
                }
                openedStaffDoor |= world.Grid.GetBoundary(Door).Kind == BoundaryKind.OpenDoor;
                if (world.Shops.Customers.Any(c => c.MealPrepared) &&
                    world.Construction.Workforce.TryReadWorker(ResidentNeedTests.Person, out var worker) && worker.Cell.X >= Door.X)
                {
                    Assert.That(automaticCook, Is.EqualTo(ResidentNeedTests.Person));
                    crossedWithMeal = true;
                }
            }
            Assert.That(queuedWithoutCook, Is.True);
            Assert.That(automaticCook, Is.EqualTo(ResidentNeedTests.Person));
            Assert.That(openedStaffDoor, Is.True);
            Assert.That(crossedWithMeal, Is.True, "The automatically assigned cook must carry the real meal through the staff-only service door.");
            Assert.That(completed, Is.Not.Null);
            Assert.That(completed.Shops.TotalAdmitted, Is.EqualTo(1));
            var journal = completed.Residents.GetRecentActivity(automaticCook);
            Assert.That(journal.Where(row => row.KindId == "journal:checkout").Sum(row => row.Count), Is.EqualTo(1));
            Assert.That(journal.Where(row => row.KindId == "journal:facility-use" && row.Description.Contains("주방 / ")).Sum(row => row.Count), Is.EqualTo(1));
        }

        // A controlled real kitchen, resident and customer. Needs are held by the existing fixture.
        public static IEnumerable<(GridWorld world, string moment)> Frames(bool automaticCook = false)
        {
            var world = RestaurantContractTests.Restaurant();
            if (automaticCook)
            {
                Assert.That(world.Shops.TryClearFixedStaff("kitchen"), Is.True);
                Assert.That(world.Shops.TryReadCook("kitchen", out _), Is.False);
                Assert.That(world.Shops.TryReadFixedStaff("kitchen", out _), Is.False);
            }
            Assert.That(world.TryRemove("dining-table", out _, out _), Is.True);
            Assert.That(world.Facilities.TryPlaceForSetup("dining-table", "commons-table", TableCell, 0, out var tableReason), Is.True, tableReason);
            Assert.That(world.Shops.TrySetMenuPrice("kitchen", "stew", 7), Is.True);
            Assert.That(world.Facilities.TryDepositItem("kitchen", "survival:preserved_food", 2), Is.True);
            Assert.That(world.Facilities.TryDepositItem("kitchen", "drinking-water", 1), Is.True);
            var divider = new List<BoundaryEdit>();
            for (int y = 0; y < world.Grid.Height; y++)
                divider.Add(new BoundaryEdit(new BoundaryCoord(Door.X, y, BoundaryAxis.Vertical),
                    new CellBoundary(y == 0 ? BoundaryKind.ClosedDoor : BoundaryKind.Wall)));
            Assert.That(world.TryChangeBoundaries(divider, out _, out var failure), Is.True, failure.ToString());
            Assert.That(world.Rooms.AreInSameRoom(KitchenCell, TableCell), Is.False);
            Assert.That(world.Shops.TryAdmitDiner(new CellCoord(19, 0), 10, "kitchen", "stew"), Is.False);
            Assert.That(Read(world, "kitchen").Inventory.Available("survival:preserved_food"), Is.EqualTo(2));
            Assert.That(world.TryChangeBoundary(Door, new CellBoundary(BoundaryKind.ClosedDoor, admission: new DoorAdmission(DoorAdmissionMode.Nobody), connectsServices: true), out _, out failure), Is.True, failure.ToString());
            Assert.That(world.Rooms.AreServiceConnected(KitchenCell, TableCell), Is.True);
            if (!automaticCook)
                Assert.That(world.Shops.TryAdmitDiner(new CellCoord(19, 0), 10, "kitchen", "stew"), Is.False, "The assigned cook cannot cross a forbidden service door.");
            Assert.That(Read(world, "kitchen").Inventory.Available("survival:preserved_food"), Is.EqualTo(2));
            var admission = new DoorAdmission(DoorAdmissionMode.SelectedResidents, new[] { ResidentNeedTests.Person });
            Assert.That(world.TryChangeBoundary(Door, new CellBoundary(BoundaryKind.ClosedDoor, admission: admission, connectsServices: true), out _, out failure), Is.True, failure.ToString());
            Assert.That(world.Rooms.AreInSameRoom(KitchenCell, TableCell), Is.False);
            Assert.That(world.Rooms.AreServiceConnected(KitchenCell, TableCell), Is.True);
            Assert.That(world.Shops.TryAdmitDiner(new CellCoord(19, 0), 10, "kitchen", "stew"), Is.True,
                world.Shops.DescribeDiningAccessForQa(new CellCoord(19, 0)));
            yield return (world, "order-through-service-door");
            bool saved = false;
            for (int tick = 0; tick < 1200 && world.Shops.CompletedSales == 0; tick++)
            {
                world.Tick(.1, DiningAir);
                Assert.That(world.Rooms.AreInSameRoom(KitchenCell, TableCell), Is.False);
                Assert.That(world.Rooms.AreServiceConnected(KitchenCell, TableCell), Is.True);
                yield return (world, "cooking-and-serving");
                if (!saved && world.Shops.Customers.Any(c => c.MealPrepared) &&
                    world.Construction.Workforce.TryReadWorker(ResidentNeedTests.Person, out var worker) && worker.Cell.X >= 8)
                {
                    yield return (world, "carried-dish-before-json");
                    world = Reload(world); saved = true;
                    Assert.That(world.Grid.GetBoundary(Door).ConnectsServices, Is.True);
                    Assert.That(world.Grid.GetBoundary(Door).Admission.Equals(admission), Is.True);
                    yield return (world, "carried-dish-restored");
                }
            }
            Assert.That(saved, Is.True, "The real cook must carry the prepared dish toward the separate hall.");
            Assert.That(world.Shops.CompletedSales, Is.EqualTo(1));
            Assert.That(world.Shops.Revenue, Is.EqualTo(7));
            Assert.That(Read(world, "kitchen").Inventory.Count("survival:preserved_food"), Is.EqualTo(1));
            Assert.That(Read(world, "kitchen").Inventory.Count("drinking-water"), Is.Zero);
            world = Reload(world);
            for (int i = 0; i < 20; i++) { world.Tick(.1, DiningAir); yield return (world, "meal-paid-once"); }
            Assert.That(world.Shops.CompletedSales, Is.EqualTo(1));
            Assert.That(world.Shops.Revenue, Is.EqualTo(7));
            Assert.That(world.Grid.GetBoundary(Door).Admission.Equals(admission), Is.True);
        }

        private static GridWorld BuildWorld()
        {
            var world = ResidentNeedTests.World(routine => ResidentNeedTests.HoldNeedsAtFraction(routine), height: 3);
            foreach (string kind in ResidentWorkKinds.Supported)
                Assert.That(world.Residents.TrySetWorkPriority(ResidentNeedTests.Person, kind,
                    kind == ResidentWorkKinds.Construction || kind == ResidentWorkKinds.Hauling ? 1 : 0), Is.True);
            Assert.That(world.Construction.TryAddSupply("service-door-materials", new CellCoord(2, 0), 10000, out var reason), Is.True, reason);
            var specification = Blueprint(world).Construction;
            foreach (string item in specification.Items)
                Assert.That(world.Construction.TryDepositSupply("service-door-materials", item, specification.Quantity(item)), Is.True);
            return world;
        }
        private static int OwnedWood(GridWorld world) =>
            world.Construction.SupplySnapshots.Sum(s => s.Inventory.Count("wood")) +
            world.Construction.Workforce.WorkerSnapshots.Sum(w => w.Bag.Count("wood")) +
            world.Construction.Ground.PileSnapshots.Sum(p => p.Inventory.Count("wood")) +
            world.Construction.SiteSnapshots.Sum(s => s.Delivered.Count("wood"));
        private static FacilitySnapshot Read(GridWorld world, string id)
        {
            Assert.That(world.Facilities.TryGetSnapshot(id, out var value), Is.True); return value;
        }
        private static GridWorld Reload(GridWorld world)
        {
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(ResidentNeedTests.Save(world), world, out var restored, out var reason), Is.True, reason);
            return restored;
        }
        private static void Until(GridWorld world, Func<bool> predicate)
        {
            for (int i = 0; i < 1200 && !predicate(); i++) world.Tick(.1, Air);
            Assert.That(predicate(), Is.True, "The real resident must deliver, build or release the pending site.");
        }
    }
}
