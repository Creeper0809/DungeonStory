using System;
using System.Linq;
using DungeonStory.World.Content;
using DungeonStory.World.Environment;
using DungeonStory.World.Liquids;
using DungeonStory.World.ResourceSites;
using DungeonStory.World.Persistence;
using DungeonStory.World.Residents;
using DungeonStory.World.Runtime;
using DungeonStory.World.Industry;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace DungeonStory.Tests.WorldContracts
{
    public static class CustomerIntakeTests
    {
        private const string Kitchen = "intake-kitchen", Table = "intake-table", Store = "intake-water";
        private const string Water = "drinking-water", Food = "survival:preserved_food";
        private static readonly CellCoord Entry = new(19, 0);
        private static readonly EnvironmentStepInputs Ambient = new(20, 70);

        public static void Verify()
        {
            WaitingDinerWalksToStoredWaterConsumesOnceAndKeepsItsDinner();
            AbsentDrinkingDinerDoesNotBlockCookingDeliveryOrTheNextQueuedGuest();
            RestaurantTableChoiceIncludesTheCooksRoundTrip();
            PendingVisitorDrinkSurvivesReloadAndRaidCancellationWithoutLosingItsUnit(false);
            PendingVisitorDrinkSurvivesReloadAndRaidCancellationWithoutLosingItsUnit(true);
            DownedDinerIsActuallyCarriedToItsEntranceWithoutASettlementRaid();
        }

        [Test]
        public static void WaitingDinerWalksToStoredWaterConsumesOnceAndKeepsItsDinner()
        {
            var world = WaitingDiner(out string guest);
            world = MakeThirsty(world, guest);
            var dinner = Customer(world);
            Until(world, () => WaterAvailable(world) == 0, "The thirsty visitor must reserve actual stored water.");
            Assert.That(WaterCount(world), Is.EqualTo(1), "A remote reservation cannot consume the serving.");
            var origin = Customer(world).Cell;
            Until(world, () => Need(world, guest, "need:thirst") > .4,
                "The visitor must physically reach the water and consume it.");
            Assert.That(Customer(world).Cell, Is.Not.EqualTo(origin));
            Assert.That(WaterCount(world), Is.Zero);
            Assert.That(world.Residents.GetRecentActivity(guest).Where(e => e.KindId == "journal:drink").Sum(e => e.Count), Is.EqualTo(1));
            Assert.That(Customer(world).KitchenId, Is.EqualTo(dinner.KitchenId));
            Assert.That(Customer(world).TableId, Is.EqualTo(dinner.TableId));
            Assert.That(Customer(world).DiningSeatOwner, Is.EqualTo(dinner.DiningSeatOwner));
            Assert.That(Facility(world, Table).OccupiedSeats, Is.EqualTo(1));
            Assert.That(Facility(world, Kitchen).Inventory.Count(Food), Is.EqualTo(1));
            Assert.That(Facility(world, Kitchen).Inventory.Available(Food), Is.Zero, "The original dinner still owns its ingredient.");
            Assert.That(world.Shops.CompletedSales, Is.Zero, "Drinking cannot settle a dinner sale.");
            world = Reload(world);
            Assert.That(WaterCount(world), Is.Zero);
            Assert.That(world.Residents.GetRecentActivity(guest).Where(e => e.KindId == "journal:drink").Sum(e => e.Count), Is.EqualTo(1));
            Assert.That(world.Construction.Workforce.TryAdd("intake-cook", new CellCoord(1, 0), 4), Is.True);
            Assert.That(world.Residents.TryEnroll("intake-cook"), Is.True);
            Assert.That(world.Residents.TrySetSchedule("intake-cook", 0, 24, ResidentScheduleSlot.Work), Is.True);
            Assert.That(world.Residents.TrySetWorkPriority("intake-cook", ResidentWorkKinds.Cooking, 1), Is.True);
            Assert.That(world.Shops.TryAssignCook(Kitchen, "intake-cook"), Is.True);
            Until(world, () => world.Shops.TotalExited == 1, "The same dinner must resume and finish after the drink.");
            Assert.That(world.Shops.TotalAdmitted, Is.EqualTo(1));
            Assert.That(world.Shops.CompletedSales, Is.EqualTo(1));
            Assert.That(world.Shops.Revenue, Is.EqualTo(3));
            Assert.That(Facility(world, Kitchen).Inventory.Count(Food), Is.Zero);
            Assert.That(WaterCount(world), Is.Zero);
            Assert.That(Facility(world, Table).OccupiedSeats, Is.Zero);
        }

        [Test]
        public static void AbsentDrinkingDinerDoesNotBlockCookingDeliveryOrTheNextQueuedGuest()
        {
            var world = WaitingDiner(out string first, width: 40, kitchenX: 27, tableX: 30, waterX: 1);
            var firstSeat = Customer(world).Cell;
            string diagnosticStage = "reserve-distant-drink-before-adding-a-cook";
            world = MakeThirsty(world, first);
            Until(world, () => WaterAvailable(world) == 0 && First().Cell != firstSeat,
                "The first queued guest must reserve and leave for its distant drink before any worker can haul that water.");
            Assert.That(WaterCount(world), Is.EqualTo(1), "The moving guest owns a reservation, not a remotely consumed serving.");
            Assert.That(First().PurchasedUnits, Is.Zero);
            Assert.That(First().Phase, Is.EqualTo(ShopPhase.AwaitingMeal));
            Assert.That(Need(world, first, "need:thirst"), Is.EqualTo(.03).Within(1e-6));
            Assert.That(world.Facilities.TryDepositItem(Kitchen, Food, 1), Is.True);
            Assert.That(world.Construction.Workforce.TryAdd("active-intake-cook", new CellCoord(27, 0), 4), Is.True);
            Assert.That(world.Residents.TryEnroll("active-intake-cook"), Is.True);
            Assert.That(world.Residents.TrySetSchedule("active-intake-cook", 0, 24, ResidentScheduleSlot.Work), Is.True);
            Assert.That(world.Residents.TrySetWorkPriority("active-intake-cook", ResidentWorkKinds.Cooking, 1), Is.True);
            // Keep this contract focused on cooking: an idle cook may otherwise
            // legitimately reserve the drink for kitchen restocking after reload.
            Assert.That(world.Residents.TrySetWorkPriority("active-intake-cook", ResidentWorkKinds.Hauling, 0), Is.True);
            Assert.That(world.Shops.TryAssignCook(Kitchen, "active-intake-cook"), Is.True);
            Assert.That(world.Shops.TryAdmitDiner(new CellCoord(39, 0), 10, Kitchen, "ration-plate"), Is.True);
            diagnosticStage = "waiting-for-away-delivery";
            Until(world, () => First().MealPrepared && First().Phase == ShopPhase.Eating,
                "A queued diner's drink trip must not stop its cook from preparing and delivering the held meal.");
            Assert.That(First().Cell, Is.Not.EqualTo(firstSeat));
            Assert.That(First().PurchasedUnits, Is.Zero, "An absent diner cannot consume or settle its waiting dish.");
            var snapshot = GridWorldPersistence.CaptureForSceneReload(world);
            var held = snapshot.shops.orders.Single(order => order.guest == First().Id);
            Assert.That(held.dishCell.Coordinate, Is.EqualTo(firstSeat), "The delivered dish belongs at the reserved seat, not the guest's remote intake position.");
            Until(world, () => world.Shops.CompletedSales == 1,
                "The next queued customer must be cooked for and served while the first customer is away.");
            Assert.That(First().PurchasedUnits, Is.Zero);
            Assert.That(First().Cell, Is.Not.EqualTo(firstSeat));
            Assert.That(WaterCount(world), Is.EqualTo(1), "The distant drink is still reserved, not remotely consumed.");
            Assert.That(WaterAvailable(world), Is.Zero);
            Assert.That(Facility(world, Kitchen).Inventory.Count(Food), Is.Zero, "Both dishes must use their actual reserved ingredients.");
            // A separate continuation cancels the served-away meal. Its real dish
            // must return at the reserved seat, independently of the remote guest.
            diagnosticStage = "original-served-away-before-cloned-cancellation";
            var cancelled = Reload(world);
            cancelled.Shops.BeginEvacuation();
            cancelled.Tick(.1, Ambient);
            Assert.That(cancelled.Shops.CompletedSales, Is.EqualTo(1));
            Assert.That(cancelled.Shops.ReturnedUnits, Is.EqualTo(1));
            Assert.That(cancelled.Construction.Ground.ReadPilesAt(firstSeat).Sum(pile => pile.Inventory.Count("ration-plate")), Is.EqualTo(1),
                "Cancelling an already delivered dish returns it at its reserved seat, not the distant drinking guest.");
            Assert.That(Facility(cancelled, Table).OccupiedSeats, Is.Zero);
            Assert.That(WaterCount(cancelled), Is.EqualTo(1));
            cancelled = Reload(cancelled);
            Assert.That(cancelled.Construction.Ground.ReadPilesAt(firstSeat).Sum(pile => pile.Inventory.Count("ration-plate")), Is.EqualTo(1));
            Assert.That(cancelled.Shops.ReturnedUnits, Is.EqualTo(1));
            diagnosticStage = "resume-original-drink-and-served-dinner-after-reload";
            world = Reload(world);
            Assert.That(First().MealPrepared, Is.True);
            Assert.That(First().Phase, Is.EqualTo(ShopPhase.Eating));
            Assert.That(WaterCount(world), Is.EqualTo(1));
            Until(world, () => world.Shops.TotalExited == 2,
                "The first guest must finish its real drink, return to its seat and consume the already delivered meal across reload.");
            Assert.That(world.Shops.TotalAdmitted, Is.EqualTo(2));
            Assert.That(world.Shops.CompletedSales, Is.EqualTo(2));
            Assert.That(world.Shops.Revenue, Is.EqualTo(6));
            Assert.That(Facility(world, Kitchen).Inventory.Count(Food), Is.Zero);
            diagnosticStage = "original-finished-two-sales-before-water-assertion";
            Assert.That(WaterCount(world), Is.Zero);
            Assert.That(Facility(world, Table).OccupiedSeats, Is.Zero);
            Assert.That(world.Residents.GetRecentActivity(first).Where(row => row.KindId == "journal:drink").Sum(row => row.Count), Is.EqualTo(1));
            CustomerSnapshot First()
            {
                var found = world.Shops.Customers.Where(customer => customer.CharacterId == first).ToArray();
                if (found.Length != 1)
                {
                    Dump();
                    Assert.Fail("Expected the first diner to remain present during " + diagnosticStage +
                        "; matches=" + found.Length + "; inspect ABSENT_DINER_STATE for the actual order, stock and journal owners.");
                }
                return found[0];
            }
            void Dump() => Debug.Log("ABSENT_DINER_STATE stage=" + diagnosticStage + " first=" + first +
                " waterCount=" + WaterCount(world) + " waterAvailable=" + WaterAvailable(world) +
                " state=" + JsonUtility.ToJson(GridWorldPersistence.CaptureForSceneReload(world)));
        }

        [Test]
        public static void RestaurantTableChoiceIncludesTheCooksRoundTrip()
        {
            var world = ResidentNeedTests.World(routine => ResidentNeedTests.HoldNeedsAtFraction(routine));
            Assert.That(world.Facilities.TryPlaceForSetup("route-kitchen", "restaurant-kitchen", new CellCoord(12, 0), 0, out var reason), Is.True, reason);
            Assert.That(world.Facilities.TryPlaceForSetup("entry-near-table", "table", new CellCoord(2, 0), 0, out reason), Is.True, reason);
            Assert.That(world.Facilities.TryPlaceForSetup("kitchen-near-table", "table", new CellCoord(15, 0), 0, out reason), Is.True, reason);
            Assert.That(world.Facilities.TryDepositItem("route-kitchen", Food, 1), Is.True);
            Assert.That(world.Shops.TrySetMenuPrice("route-kitchen", "ration-plate", 3), Is.True);
            Assert.That(world.Shops.TryAdmitDiner(new CellCoord(0, 0), 10, "route-kitchen", "ration-plate"), Is.True);
            var nearKitchen = Facility(world, "kitchen-near-table");
            Assert.That(Customer(world).TableId, Is.EqualTo(nearKitchen.Definition.DiningStationId("kitchen-near-table")),
                "A small increase in guest travel must be weighed against the cook's delivery and return travel.");
            Assert.That(Facility(world, "entry-near-table").OccupiedSeats, Is.Zero);
            Assert.That(nearKitchen.OccupiedSeats, Is.EqualTo(1));
        }

        [TestCase(false)]
        [TestCase(true)]
        public static void PendingVisitorDrinkSurvivesReloadAndRaidCancellationWithoutLosingItsUnit(bool reloadBeforeRaid)
        {
            var world = WaitingDiner(out string guest);
            world = MakeThirsty(world, guest);
            Until(world, () => WaterAvailable(world) == 0, "Expected a pending drink reservation before cancellation.");
            Assert.That(WaterCount(world), Is.EqualTo(1));
            if (reloadBeforeRaid)
            {
                world = Reload(world);
                Assert.That(WaterCount(world), Is.EqualTo(1));
                Assert.That(WaterAvailable(world), Is.EqualTo(1), "Transient intake reservations must be released by restoration.");
                Until(world, () => WaterAvailable(world) == 0, "The same visitor must be able to reserve the restored physical unit.");
            }
            Assert.That(world.Defense.TryEnter("invader:scout", new CellCoord(0, 0), Entry), Is.True);
            Assert.That(world.Shops.IsEvacuating, Is.True);
            world.Tick(.1, Ambient);
            Assert.That(WaterCount(world), Is.EqualTo(1));
            Assert.That(WaterAvailable(world), Is.EqualTo(1), "Raid evacuation must cancel the unconsumed drink.");
            Assert.That(world.Residents.GetRecentActivity(guest).Where(e => e.KindId == "journal:drink").Sum(e => e.Count), Is.Zero);
            world = Reload(world);
            Until(world, () => world.Shops.TotalExited == 1, "The interrupted visitor must evacuate normally.");
            Assert.That(world.Shops.CompletedSales, Is.Zero);
            Assert.That(Facility(world, Kitchen).Inventory.Count(Food), Is.EqualTo(1));
            Assert.That(Facility(world, Kitchen).Inventory.Available(Food), Is.EqualTo(1));
            Assert.That(Facility(world, Table).OccupiedSeats, Is.Zero);
            Assert.That(WaterCount(world), Is.EqualTo(1));
            Assert.That(WaterAvailable(world), Is.EqualTo(1));
        }

        [Test]
        public static void DownedDinerIsActuallyCarriedToItsEntranceWithoutASettlementRaid()
        {
            var world = WaitingDiner(out string guest);
            Assert.That(world.Construction.Workforce.TryAdd("intake-rescuer", new CellCoord(17, 0), 4), Is.True);
            Assert.That(world.Residents.TryEnroll("intake-rescuer"), Is.True);
            var initial = Customer(world).Cell;
            Assert.That(world.Bodies.TryInjure(guest, "brain", 100), Is.True);
            Assert.That(world.Bodies.TryReadVitals(guest, out var vitals) && vitals.IsDowned, Is.True);
            Assert.That(world.Defense.RaidInProgress, Is.False);
            Assert.That(world.Shops.IsEvacuating, Is.False);
            world.Tick(.1, Ambient);
            Assert.That(Customer(world).Cell, Is.EqualTo(initial), "Rescue cannot teleport a downed visitor to its entrance.");
            Until(world, () => world.Shops.Customers.Count == 1 && Customer(world).Cell != initial,
                "A real resident must pick up and carry the downed visitor.");
            Assert.That(Customer(world).Cell.X, Is.GreaterThan(initial.X).And.LessThan(Entry.X));
            world = Reload(world);
            Until(world, () => world.Shops.TotalExited == 1, "The real rescue must finish across reload without a global raid.");
            Assert.That(world.Shops.IsEvacuating, Is.False);
            Assert.That(world.Defense.Entered, Is.Zero);
            Assert.That(world.Shops.CompletedSales, Is.Zero);
            Assert.That(Facility(world, Kitchen).Inventory.Count(Food), Is.EqualTo(1));
            Assert.That(WaterCount(world) + Facility(world, Kitchen).Inventory.Count(Water) + Facility(world, Table).Inventory.Count(Water) +
                world.Construction.Workforce.WorkerSnapshots.Sum(w => w.Bag.Count(Water)) +
                world.Construction.Ground.PileSnapshots.Sum(p => p.Inventory.Count(Water)), Is.EqualTo(1),
                "The rescuer may haul the unused water; its physical unit must remain in storage, a bag or on the ground.");
            Assert.That(Facility(world, Table).OccupiedSeats, Is.Zero);
        }

        private static GridWorld WaitingDiner(out string guest, int width = 20, int kitchenX = 2, int tableX = 14, int waterX = 6)
        {
            var catalog = Object.Instantiate(AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>("Assets/Settings/World/Demo/DemoCatalog.asset"));
            ResidentRoutineSO routine;
            using (var data = new SerializedObject(catalog))
                routine = Object.Instantiate((ResidentRoutineSO)data.FindProperty("residentRoutine").objectReferenceValue);
            try
            {
                using (var settings = new SerializedObject(routine))
                {
                    ResidentNeedTests.HoldNeedsAtFraction(settings);
                    settings.FindProperty("maxBreakdownChance").floatValue = 0;
                    settings.ApplyModifiedPropertiesWithoutUndo();
                }
                using (var data = new SerializedObject(catalog))
                {
                    data.FindProperty("residentRoutine").objectReferenceValue = routine;
                    data.ApplyModifiedPropertiesWithoutUndo();
                }
                var world = catalog.CreateWorld(width, 1, new CellData(TerrainKind.Ground, CellArea.Interior), null,
                    new NaturalEnvironmentSetup(new LiquidDefinition("water"), Array.Empty<LiquidCellVolume>(),
                        Array.Empty<ResourceSiteDefinition>(), Array.Empty<ResourceSitePlacement>()));
                Place(Kitchen, "restaurant-kitchen", kitchenX);
                Place(Table, "demo-commons-table", tableX);
                Assert.That(world.Construction.TryAddSupply(Store, new CellCoord(waterX, 0), 8, out var reason), Is.True, reason);
                Assert.That(world.Construction.TryDepositSupply(Store, Water, 1), Is.True);
                Assert.That(world.Facilities.TryDepositItem(Kitchen, Food, 1), Is.True);
                Assert.That(world.Shops.TrySetMenuPrice(Kitchen, "ration-plate", 3), Is.True);
                Assert.That(world.Shops.TryAdmitDiner(new CellCoord(width - 1, 0), 10, Kitchen, "ration-plate"), Is.True);
                guest = Customer(world).CharacterId;
                Until(world, () => Customer(world).Phase == ShopPhase.AwaitingMeal,
                    "The actual diner must reach its reserved seat and wait for an unstaffed kitchen.");
                return world;
                void Place(string id, string definition, int x) =>
                    Assert.That(world.Facilities.TryPlaceForSetup(id, definition, new CellCoord(x, 0), 0, out var error), Is.True, error);
            }
            finally { Object.DestroyImmediate(routine); Object.DestroyImmediate(catalog); }
        }
        private static GridWorld MakeThirsty(GridWorld world, string guest)
        {
            var saved = GridWorldPersistence.CaptureForSceneReload(world);
            saved.residents.visitors.Single(v => v.id == guest).needs.Single(n => n.id == "need:thirst").value = .03;
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved, world, out var loaded, out var error), Is.True, error);
            return loaded;
        }
        private static GridWorld Reload(GridWorld world)
        {
            var saved = GridWorldPersistence.CaptureForSceneReload(world);
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved, world, out var loaded, out var error), Is.True, error);
            return loaded;
        }
        private static CustomerSnapshot Customer(GridWorld world) => world.Shops.Customers.Single();
        private static DungeonStory.World.Industry.FacilitySnapshot Facility(GridWorld world, string id)
        { Assert.That(world.Facilities.TryGetSnapshot(id, out var value), Is.True); return value; }
        private static int WaterCount(GridWorld world) => world.Construction.SupplySnapshots.Single(s => s.Id == Store).Inventory.Count(Water);
        private static int WaterAvailable(GridWorld world) => world.Construction.SupplySnapshots.Single(s => s.Id == Store).Inventory.Available(Water);
        private static double Need(GridWorld world, string id, string need)
        { Assert.That(world.Residents.TryReadNeed(id, need, out double value), Is.True); return value; }
        private static void Until(GridWorld world, Func<bool> done, string message)
        {
            for (int i = 0; i < 1200 && !done(); i++) world.Tick(.1, Ambient);
            Assert.That(done(), Is.True, message);
        }
    }
}
