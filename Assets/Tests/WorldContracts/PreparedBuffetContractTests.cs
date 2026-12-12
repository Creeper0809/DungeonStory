using System;
using System.Linq;
using DungeonStory.World.Content;
using DungeonStory.World.Environment;
using DungeonStory.World.Liquids;
using DungeonStory.World.ResourceSites;
using DungeonStory.World.Persistence;
using DungeonStory.World.Residents;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using DungeonStory.World.Navigation;
using NUnit.Framework;
using ShopPhase = DungeonStory.World.Industry.ShopPhase;
using UnityEditor;
using Object = UnityEngine.Object;

namespace DungeonStory.Tests.WorldContracts
{
    public sealed class PreparedBuffetContractTests
    {
        public static GridWorld CreateResidentBarScene(bool withTable = true, int residentX = 3)
        {
            var catalog = Object.Instantiate(AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>(
                "Assets/Settings/World/Demo/DemoCatalog.asset"));
            ResidentRoutineSO routine = null;
            try
            {
                using (var data = new SerializedObject(catalog))
                {
                    var input = data.FindProperty("residentRoutine");
                    routine = Object.Instantiate((ResidentRoutineSO)input.objectReferenceValue);
                    input.objectReferenceValue = routine;
                    data.ApplyModifiedPropertiesWithoutUndo();
                }
                using (var data = new SerializedObject(routine))
                {
                    var needs = data.FindProperty("needs");
                    bool configured = false;
                    for (int i = 0; i < needs.arraySize; i++)
                    {
                        var need = needs.GetArrayElementAtIndex(i);
                        using var definition = new SerializedObject(need.FindPropertyRelative("definition").objectReferenceValue);
                        if (definition.FindProperty("id").stringValue != "need:hunger") continue;
                        need.FindPropertyRelative("initialSatisfaction").floatValue = .15f;
                        configured = true;
                        break;
                    }
                    Assert.That(configured, Is.True, "The scene requires the authored hunger need.");
                    data.ApplyModifiedPropertiesWithoutUndo();
                }
                var world = catalog.CreateWorld(Math.Max(20, residentX + 6), 6, new CellData(TerrainKind.Ground, CellArea.Interior),
                    naturalEnvironment: new NaturalEnvironmentSetup(new LiquidDefinition("water", 100, 20, .1),
                        Array.Empty<LiquidCellVolume>(), Array.Empty<ResourceSiteDefinition>(), Array.Empty<ResourceSitePlacement>()));
                Assert.That(world.Facilities.TryPlaceForSetup("bar-counter", "buffet-counter", new CellCoord(5, 0), 0, out var reason), Is.True, reason);
                if (withTable)
                    Assert.That(world.Facilities.TryPlaceForSetup("resident-table", "commons-table", new CellCoord(12, 0), 0, out reason), Is.True, reason);
                foreach (int x in new[] { 1, 9, 17 })
                    Assert.That(world.Facilities.TryPlaceForSetup("bar-light-" + x, "cave-torch", new CellCoord(x, 0), 0, out reason), Is.True, reason);
                Assert.That(world.Shops.TrySetMenuOffer("bar-counter", "buffet-stew", true, 0), Is.True);
                Assert.That(world.Facilities.TryDepositItem("bar-counter", "stew", 4), Is.True);
                Assert.That(world.Construction.Workforce.TryAdd("bar-resident", new CellCoord(residentX, 0), 8,
                    origin: new CharacterOriginProfile(3, Array.Empty<InitialProficiency>(), "bar-resident", "beastfolk")), Is.True);
                Assert.That(world.Residents.TryEnroll("bar-resident"), Is.True);
                Assert.That(world.TryGrantStartingEquipmentForSetup("bar-resident", new[] {
                    "equipment-item:clothing:underwear", "equipment-item:clothing:shirt", "equipment-item:clothing:trousers" }), Is.True);
                return world;
            }
            finally { if (routine) Object.DestroyImmediate(routine); Object.DestroyImmediate(catalog); }
        }

        [TestCase(false)]
        [TestCase(true)]
        public void PendingBuffetPickupUsesCloserReplenishmentAndKeepsFoodAcrossReload(bool replenished)
        {
            const string resident = "bar-resident";
            var world = CreateResidentBarScene(residentX: 35);
            var air = new EnvironmentStepInputs(20, 70);
            bool booked = false;
            for (int i = 0; i < 100; i++)
            {
                world.Tick(.05, air);
                if (world.Shops.TryReadResidentMeal(resident, out _, out var phase, out _) &&
                    phase == DungeonStory.World.Industry.ShopPhase.ToMealPickup) { booked = true; break; }
            }
            Assert.That(booked, Is.True);
            Assert.That(world.Facilities.TryPlaceForSetup("near-counter", "buffet-counter", new CellCoord(27, 0), 0, out var reason), Is.True, reason);
            Assert.That(world.Facilities.TryPlaceForSetup("near-table", "commons-table", new CellCoord(33, 0), 0, out reason), Is.True, reason);
            Assert.That(world.Shops.TrySetMenuOffer("near-counter", "buffet-stew", true, 0), Is.True);
            if (replenished) Assert.That(world.Facilities.TryDepositItem("near-counter", "stew", 1), Is.True);
            for (int i = 0; i < 12; i++) world.Tick(.05, air);
            Assert.That(world.Shops.TryReadResidentMeal(resident, out var table, out _, out _), Is.True);
            Assert.That(world.Facilities.TryGetServiceSnapshot(table, out var chosen), Is.True);
            Assert.That(chosen.Id, Is.EqualTo(replenished ? "near-table" : "resident-table"));
            Assert.That(world.Facilities.TryGetSnapshot(replenished ? "resident-table" : "near-table", out var unused), Is.True);
            Assert.That(unused.OccupiedSeats, Is.Zero);
            var saved = ResidentNeedTests.Save(world);
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved, world, out var restored, out reason), Is.True, reason);
            world = restored;
            for (int i = 0; i < 4000; i++)
            {
                world.Residents.TryRead(resident, out var actor);
                if (actor.Meals > 0) break;
                world.Tick(.05, air);
            }
            world.Residents.TryRead(resident, out var finished);
            Assert.That(finished.Meals, Is.EqualTo(1));
            int remaining = world.Facilities.Snapshots.Sum(f => f.Inventory.Count("stew"));
            Assert.That(remaining, Is.EqualTo(replenished ? 4 : 3));
            Assert.That(world.Construction.Ground.PileSnapshots.Sum(p => p.Inventory.Count("stew")), Is.Zero);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void ResidentBuffetTransitRestoresTheSameFoodAndReservedSeat(bool carrying)
        {
            var world = CreateResidentBarScene();
            bool reached = false;
            for (int i = 0; i < 800; i++)
            {
                world.Tick(.05, new EnvironmentStepInputs(20, 70));
                if (!world.Shops.TryReadResidentMeal("bar-resident", out var table, out var phase, out _)) continue;
                Assert.That(world.Facilities.TryGetServiceSnapshot(table, out var chosen), Is.True);
                Assert.That(chosen.Id, Is.EqualTo("resident-table"));
                if (carrying ? world.Shops.IsCarryingResidentMeal("bar-resident") : phase == DungeonStory.World.Industry.ShopPhase.ToMealPickup)
                { reached = true; break; }
            }
            Assert.That(reached, Is.True, "The actual resident must reach the requested pickup/carry state.");
            var save = ResidentNeedTests.Save(world);
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(save, CreateResidentBarScene(), out var loaded, out var why), Is.True, why);
            Assert.That(loaded.Shops.IsCarryingResidentMeal("bar-resident"), Is.EqualTo(carrying));
            Assert.That(loaded.Facilities.TryGetSnapshot("resident-table", out var held), Is.True);
            Assert.That(held.OccupiedSeats, Is.EqualTo(1));
            bool finished = false;
            for (int i = 0; i < 1200; i++)
            {
                loaded.Tick(.05, new EnvironmentStepInputs(20, 70));
                Assert.That(loaded.Residents.TryRead("bar-resident", out var resident), Is.True);
                if (loaded.Shops.TryReadResidentMeal("bar-resident", out var diningTable, out var diningPhase, out _) && diningPhase == DungeonStory.World.Industry.ShopPhase.Eating)
                {
                    Assert.That(loaded.Facilities.TryGetServiceSnapshot(diningTable, out var node), Is.True);
                    int slot = Enumerable.Range(0, node.Definition.Seats).Single(s => node.SeatHolder(s) == "bar-resident");
                    Assert.That(node.TryReadSeatPosition(slot, out var seatedCell, out _), Is.True);
                    Assert.That(loaded.Construction.Workforce.WorkerSnapshots.Single(w => w.Id == "bar-resident").Cell, Is.EqualTo(seatedCell));
                }
                if (resident.Meals > 0 && !loaded.Shops.TryReadResidentMeal("bar-resident", out _, out _, out _))
                {
                    Assert.That(loaded.Facilities.TryGetSnapshot("bar-counter", out var counter), Is.True);
                    Assert.That(counter.Inventory.Count("stew") + resident.Meals, Is.EqualTo(4));
                    Assert.That(loaded.Facilities.TryGetSnapshot("resident-table", out held), Is.True);
                    Assert.That(held.OccupiedSeats, Is.Zero);
                    finished = true; break;
                }
            }
            Assert.That(finished, Is.True, "Restored pickup/carry must finish at its separate table without duplicated food.");
        }

        [Test]
        public void ResidentBuffetDoesNotReserveItsOwnCounterSeats()
        {
            var world = CreateResidentBarScene(false);
            for (int i = 0; i < 100; i++)
            {
                world.Tick(.05, new EnvironmentStepInputs(20, 70));
                Assert.That(world.Shops.TryReadResidentMeal("bar-resident", out _, out _, out _), Is.False);
            }
            Assert.That(world.Facilities.TryGetSnapshot("bar-counter", out var counter), Is.True);
            Assert.That(counter.OccupiedSeats, Is.Zero);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void FreeBuffetChecksTheReservedSeatRouteAndPreservesRejectedServing(bool reachable)
        {
            var catalog = Object.Instantiate(AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>(
                "Assets/Settings/World/Demo/DemoCatalog.asset"));
            var table = Object.Instantiate(AssetDatabase.LoadAssetAtPath<FacilityBlueprintSO>(
                "Assets/Settings/World/SandboxContent/CommonsTable.asset"));
            var seats = Object.Instantiate(FacilityCompositionTests.Features(table).OfType<FacilitySeatsSO>().Single());
            try
            {
                using (var data = new SerializedObject(seats))
                {
                    data.FindProperty("count").intValue = 1;
                    var cells = data.FindProperty("seatCells"); cells.arraySize = 1;
                    cells.GetArrayElementAtIndex(0).vector2IntValue = new UnityEngine.Vector2Int(2, 0);
                    data.ApplyModifiedPropertiesWithoutUndo();
                }
                FacilityCompositionTests.Configure(table, "contract-buffet-seat", FacilityCompositionTests.Features(table)
                    .Select(feature => feature is FacilitySeatsSO ? seats : feature).ToArray());
                using (var data = new SerializedObject(catalog))
                {
                    var facilities = data.FindProperty("facilities"); facilities.arraySize++;
                    facilities.GetArrayElementAtIndex(facilities.arraySize - 1).objectReferenceValue = table;
                    data.ApplyModifiedPropertiesWithoutUndo();
                }
                var world = catalog.CreateWorld(36, 6, new CellData(TerrainKind.Ground, CellArea.Interior),
                    naturalEnvironment: new NaturalEnvironmentSetup(new LiquidDefinition("water", 100, 20, .1),
                        Array.Empty<LiquidCellVolume>(), Array.Empty<ResourceSiteDefinition>(), Array.Empty<ResourceSitePlacement>()));
                Assert.That(world.Facilities.TryPlaceForSetup("counter", "buffet-counter", new CellCoord(5, 0), 0, out var why), Is.True, why);
                Assert.That(world.Facilities.TryPlaceForSetup("table", table.Id, new CellCoord(24, 0), 0, out why), Is.True, why);
                Assert.That(world.Facilities.TryGetSnapshot("table", out var placed), Is.True);
                Assert.That(placed.TryReadSeatPosition(0, out var seat, out _), Is.True);
                Assert.That(seat, Is.EqualTo(new CellCoord(26, 0)));
                if (!reachable)
                    for (int y = 0; y < world.Grid.Height; y++)
                        Assert.That(world.TryChangeBoundary(new BoundaryCoord(26, y, BoundaryAxis.Vertical),
                            new CellBoundary(BoundaryKind.Wall), out _, out var failure), Is.True, failure.ToString());
                var entry = new CellCoord(0, 0);
                Assert.That(world.Navigation.FindPath(entry, new CellCoord(24, 0), new TraversalPolicy()).Status, Is.EqualTo(PathStatus.Success));
                Assert.That(world.Navigation.FindPath(entry, seat, new TraversalPolicy()).Status,
                    Is.EqualTo(reachable ? PathStatus.Success : PathStatus.Unreachable));
                Assert.That(world.Shops.TrySetMenuOffer("counter", "buffet-stew", true, 0), Is.True);
                Assert.That(world.Facilities.TryDepositItem("counter", "stew", 1), Is.True);
                Assert.That(world.Shops.TryAdmitDiner(entry, 0, "counter", "buffet-stew"), Is.EqualTo(reachable));
                if (!reachable)
                {
                    Assert.That(world.Shops.Customers, Is.Empty);
                    Assert.That(world.Facilities.TryGetSnapshot("table", out placed), Is.True);
                    Assert.That(placed.OccupiedSeats, Is.Zero);
                    Assert.That(world.Facilities.TryWithdrawItem("counter", "stew", 1), Is.True);
                    Assert.That(world.Shops.CompletedSales, Is.Zero);
                    return;
                }
                string guest = world.Shops.Customers.Single().CharacterId;
                for (int i = 0; i < 1800 && world.Shops.CompletedSales == 0; i++)
                    world.Tick(.05, new EnvironmentStepInputs(20, 70));
                Assert.That(world.Shops.CompletedSales, Is.EqualTo(1));
                Assert.That(world.Shops.Revenue, Is.Zero);
                Assert.That(world.Facilities.TryGetSnapshot("table", out placed), Is.True);
                Assert.That(placed.OccupiedSeats, Is.Zero);
                Assert.That(world.Residents.GetRecentActivity(guest).Where(e => e.KindId == "journal:meal").Sum(e => e.Count), Is.EqualTo(1));
                Assert.That(world.Facilities.TryGetSnapshot("counter", out var counter), Is.True);
                Assert.That(counter.Inventory.Count("stew"), Is.Zero);
            }
            finally { Object.DestroyImmediate(seats); Object.DestroyImmediate(table); Object.DestroyImmediate(catalog); }
        }

        internal static GridWorld CreatePaidBuffet(int servings = 2)
        {
            var catalog = AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>("Assets/Settings/World/Demo/DemoCatalog.asset");
            var world = catalog.CreateWorld(36, 6, new CellData(TerrainKind.Ground, CellArea.Interior),
                naturalEnvironment: new NaturalEnvironmentSetup(new LiquidDefinition("water", 100, 20, .1),
                    Array.Empty<LiquidCellVolume>(), Array.Empty<ResourceSiteDefinition>(), Array.Empty<ResourceSitePlacement>()));
            foreach (var row in new[] { ("counter", "buffet-counter", 3), ("dining", "commons-table", 21), ("checkout", "shop-checkout", 27) })
                Assert.That(world.Facilities.TryPlaceForSetup(row.Item1, row.Item2, new CellCoord(row.Item3, 0), 0, out var why), Is.True, why);
            Assert.That(world.Shops.TrySetMenuOffer("counter", "buffet-stew", true, 3), Is.True);
            Assert.That(world.Facilities.TryDepositItem("counter", "stew", servings), Is.True);
            Assert.That(world.Construction.Workforce.TryAdd("cashier", new CellCoord(30, 0), 8,
                origin: new CharacterOriginProfile(3, Array.Empty<InitialProficiency>(), "cashier", "human")), Is.True);
            Assert.That(world.Residents.TryEnroll("cashier"), Is.True);
            Assert.That(world.Residents.TrySetSchedule("cashier", 0, 24, ResidentScheduleSlot.Work), Is.True);
            foreach (string kind in ResidentWorkKinds.Supported)
                Assert.That(world.Residents.TrySetWorkPriority("cashier", kind, kind == ResidentWorkKinds.Checkout ? 1 : 0), Is.True);
            return world;
        }

        [Test]
        public void CheckoutCallsStaffOnApproachAndKeepsTheCashierUntilBothGuestsPay()
        {
            var world = CreatePaidBuffet();
            for (int i = 0; i < 2; i++)
                Assert.That(world.Shops.TryAdmitDiner(new CellCoord(0, 0), 20, "counter", "buffet-stew"), Is.True);
            bool approaching = false;
            for (int i = 0; i < 600 && !approaching; i++)
            {
                world.Tick(.05, new EnvironmentStepInputs(20, 70));
                approaching = world.Shops.Customers.All(c => c.Phase == ShopPhase.ToCheckout) &&
                    world.Shops.TryReadAssignedCheckout("cashier", out _);
            }
            Assert.That(approaching, Is.True);
            Assert.That(world.Shops.CompletedSales, Is.Zero);
            var save = ResidentNeedTests.Save(world);
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(save, world, out var loaded, out var reason), Is.True, reason);
            Assert.That(loaded.Shops.TryReadAssignedCheckout("cashier", out _), Is.True);
            for (int i = 0; i < 1800 && loaded.Shops.CompletedSales == 0; i++)
                loaded.Tick(.05, new EnvironmentStepInputs(20, 70));
            Assert.That(loaded.Shops.CompletedSales, Is.EqualTo(1));
            Assert.That(loaded.Shops.TryReadCashier("cashier", out _, out _), Is.True);
            for (int i = 0; i < 1800 && loaded.Shops.CompletedSales < 2; i++)
                loaded.Tick(.05, new EnvironmentStepInputs(20, 70));
            Assert.That(loaded.Shops.CompletedSales, Is.EqualTo(2));
            Assert.That(loaded.Shops.Revenue, Is.EqualTo(6));
            Assert.That(loaded.Shops.TryReadAssignedCheckout("cashier", out _), Is.False);
        }

        [Test]
        public void CustomerAwayForWaterReleasesTheTillButKeepsTheirDishAndSeat()
        {
            var world = CreatePaidBuffet();
            var input = new EnvironmentStepInputs(20, 70);
            Assert.That(world.Construction.TryAddSupply("drinks", new CellCoord(1, 0), 8, out var why), Is.True, why);
            Assert.That(world.Construction.TryDepositSupply("drinks", "drinking-water", 1), Is.True);
            for (int i = 0; i < 2; i++)
                Assert.That(world.Shops.TryAdmitDiner(new CellCoord(0, 0), 20, "counter", "buffet-stew"), Is.True);
            for (int i = 0; i < 1200 && !world.Shops.Customers.Any(c => c.Phase == ShopPhase.Paying); i++)
                world.Tick(.05, input);
            var first = world.Shops.Customers.Single(c => c.Phase == ShopPhase.Paying);
            var saved = GridWorldPersistence.CaptureForSceneReload(world);
            saved.residents.visitors.Single(v => v.id == first.CharacterId).needs.Single(n => n.id == "need:thirst").value = .03;
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved, world, out var loaded, out why), Is.True, why);
            for (int i = 0; i < 300 && loaded.Shops.CompletedSales == 0; i++) loaded.Tick(.05, input);
            Assert.That(loaded.Shops.CompletedSales, Is.EqualTo(1));
            var away = loaded.Shops.Customers.Single(c => c.CharacterId == first.CharacterId);
            Assert.That(away.Phase, Is.EqualTo(ShopPhase.ToCheckout));
            Assert.That(away.CarryingMeal, Is.True);
            Assert.That(away.DiningSeatOwner, Is.EqualTo(first.DiningSeatOwner));
            Assert.That(away.Wallet, Is.EqualTo(first.Wallet));
            var midTrip = GridWorldPersistence.CaptureForSceneReload(loaded);
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(midTrip, loaded, out var resumed, out why), Is.True, why);
            for (int i = 0; i < 2400 && resumed.Shops.CompletedSales < 2; i++) resumed.Tick(.05, input);
            Assert.That(resumed.Shops.CompletedSales, Is.EqualTo(2));
            Assert.That(resumed.Shops.Revenue, Is.EqualTo(6));
            Assert.That(resumed.Construction.SupplySnapshots.Single(s => s.Id == "drinks").Inventory.Count("drinking-water"), Is.Zero);
        }

        [Test]
        public void RemovingCheckoutDuringBuffetPaymentPreservesFoodAndRestoresQueueProgress()
        {
            // A normal world interruption; this does not exercise reentrant CompletePayment rejection directly.
            var world = CreatePaidBuffet();
            int initialStaffMeals = StaffMeals();
            Assert.That(world.Shops.TryAdmitDiner(new CellCoord(0, 0), 20, "counter", "buffet-stew"), Is.True);
            Until(() => world.Shops.Customers.Any(c => c.Phase == DungeonStory.World.Industry.ShopPhase.Paying));
            Assert.That(world.Shops.CompletedSales, Is.Zero);
            Assert.That(world.TryRemove("checkout", out _, out var failure), Is.True, failure.ToString());
            for (int i = 0; i < 20; i++) world.Tick(.05, new EnvironmentStepInputs(20, 70));
            Assert.That(world.Shops.CompletedSales, Is.Zero);
            Assert.That(world.Shops.Revenue, Is.Zero);
            Assert.That(world.Shops.Customers.All(c => c.Phase != DungeonStory.World.Industry.ShopPhase.Paying), Is.True);
            Assert.That(world.Shops.Customers.Single().CarryingMeal, Is.True);
            Assert.That(world.Facilities.TryGetSnapshot("dining", out var heldTable), Is.True);
            Assert.That(heldTable.OccupiedSeats, Is.EqualTo(1));
            Assert.That(world.Facilities.TryPlaceForSetup("replacement", "shop-checkout", new CellCoord(27, 0), 0, out var reason), Is.True, reason);
            Until(() => world.Shops.Customers.All(c => c.MenuId == null));
            int firstSales = world.Shops.CompletedSales;
            Assert.That(firstSales, Is.EqualTo(1));
            Assert.That(world.Facilities.TryGetSnapshot("dining", out var table), Is.True);
            Assert.That(table.OccupiedSeats, Is.Zero);
            AssertConserved(2, firstSales);
            Assert.That(world.Facilities.TryDepositItem("counter", "stew", 1), Is.True,
                "Supply the next customer explicitly while the cashier retains normal hunger and eating behavior.");
            Assert.That(world.Shops.TryAdmitDiner(new CellCoord(0, 0), 20, "counter", "buffet-stew"), Is.True);
            Until(() => world.Shops.CompletedSales == firstSales + 1);
            Assert.That(world.Shops.Revenue, Is.EqualTo(3 * (firstSales + 1)));
            Until(() => world.Shops.Customers.All(c => c.MenuId == null));
            AssertConserved(3, firstSales + 1);
            int StaffMeals() => world.Residents.GetRecentActivity("cashier")
                .Where(e => e.KindId == "journal:meal").Sum(e => e.Count);
            void AssertConserved(int supplied, int customerMeals)
            {
                var shops = GridWorldPersistence.CaptureForSceneReload(world).shops;
                int physical = world.Facilities.Snapshots.Sum(f => f.Inventory.Count("stew")) +
                    world.Construction.Ground.PileSnapshots.Sum(p => p.Inventory.Count("stew")) +
                    world.Construction.Workforce.WorkerSnapshots.Sum(w => w.Bag.Count("stew")) +
                    shops.orders.Sum(o => o.food.Where(l => l.item == "stew").Sum(l => l.units)) +
                    shops.residentOrders.Sum(o => o.order.food.Where(l => l.item == "stew").Sum(l => l.units)) +
                    shops.pendingMealDrops.Sum(p => p.food.Where(l => l.item == "stew").Sum(l => l.units));
                int staffMeals = StaffMeals() - initialStaffMeals;
                Assert.That(world.Residents.TryRead("cashier", out var staff), Is.True);
                Assert.That(staff.Meals, Is.EqualTo(staffMeals), "The cashier's actual meal count and journal must agree.");
                Assert.That(physical + customerMeals + staffMeals, Is.EqualTo(supplied),
                    "Count actual held portions and completed customer/cashier meals without losing or duplicating food.");
            }
            void Until(Func<bool> done)
            {
                for (int i = 0; i < 1800 && !done(); i++) world.Tick(.05, new EnvironmentStepInputs(20, 70));
                Assert.That(done(), Is.True, "The checkout interruption must not block later service.");
            }
        }

        [Test]
        public void RetiredOnCounterCookingRestoresRawStockWithoutFinishingOrDuplicatingFood()
        {
            var blueprint = Object.Instantiate(AssetDatabase.LoadAssetAtPath<FacilityBlueprintSO>(
                "Assets/Settings/World/SandboxContent/Buffet counter.asset"));
            var kitchen = FacilityCompositionTests.CookingFeature(blueprint);
            try
            {
                FacilityCompositionTests.Configure(blueprint, "contract-retired-buffet", FacilityCompositionTests.Features(blueprint));
                Staffing(1);
                var oldWorld = FacilityCompositionTests.World(blueprint);
                FacilityCompositionTests.Place(oldWorld, "buffet", blueprint.Id, 8);
                Assert.That(oldWorld.Shops.TrySetMenuPrice("buffet", "buffet-stew", 3), Is.True);
                Assert.That(oldWorld.Shops.TrySetBuffetPlan("buffet", "buffet-stew", 0, 2), Is.True);
                Assert.That(oldWorld.Facilities.TryDepositItem("buffet", "survival:preserved_food", 2), Is.True);
                Assert.That(oldWorld.Facilities.TryDepositItem("buffet", "drinking-water", 2), Is.True);
                Assert.That(oldWorld.Shops.TryAssignCook("buffet", ResidentNeedTests.Person), Is.True);
                FacilityCompositionTests.Until(oldWorld, () => GridWorldPersistence.CaptureForSceneReload(oldWorld).shops.kitchens
                    .Any(k => k.kitchen == "buffet" && k.servingReserved && k.batchSeconds > 0));
                var save = ResidentNeedTests.Save(oldWorld);
                using (var data = new SerializedObject(kitchen))
                {
                    data.FindProperty("preparesFood").boolValue = false;
                    data.ApplyModifiedPropertiesWithoutUndo();
                }
                Staffing(2);
                var currentTemplate = FacilityCompositionTests.World(blueprint);
                Assert.That(GridWorldPersistence.TryRestoreForSceneReload(save, currentTemplate, out var loaded, out var why), Is.True, why);
                Assert.That(loaded.Shops.TryReadCook("buffet", out _), Is.False);
                for (int i = 0; i < 100; i++) loaded.Tick(.05, new EnvironmentStepInputs(20, 70));
                Assert.That(loaded.Facilities.TryGetSnapshot("buffet", out var counter), Is.True);
                Assert.That(counter.Inventory.Count("survival:preserved_food"), Is.EqualTo(2));
                Assert.That(counter.Inventory.Count("drinking-water"), Is.EqualTo(2));
                Assert.That(counter.Inventory.Count("stew"), Is.Zero);
                Assert.That(loaded.Shops.TryReadBuffetPlan("buffet", "buffet-stew", out var plan), Is.True);
                Assert.That(plan.InProgress, Is.Zero);
                Assert.That(plan.Target, Is.EqualTo(2));
            }
            finally { Object.DestroyImmediate(kitchen); Object.DestroyImmediate(blueprint); }
            void Staffing(int value)
            {
                using var data = new SerializedObject(blueprint);
                data.FindProperty("productionStaffing").enumValueIndex = value;
                data.ApplyModifiedPropertiesWithoutUndo();
            }
        }

        [Test]
        public void CountersRejectCookingAndNeverTurnRawIngredientsIntoFood()
        {
            var catalog = AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>("Assets/Settings/World/Demo/DemoCatalog.asset");
            var world = catalog.CreateWorld(36, 6, new CellData(TerrainKind.Ground, CellArea.Interior),
                naturalEnvironment: new NaturalEnvironmentSetup(new LiquidDefinition("water", 100, 20, .1),
                    Array.Empty<LiquidCellVolume>(), Array.Empty<ResourceSiteDefinition>(), Array.Empty<ResourceSitePlacement>()));
            Assert.That(world.Facilities.Definitions.Single(d => d.Id == "restaurant-kitchen").PreparesMeals, Is.True);
            foreach (var row in new[] { ("buffet-counter", 3), ("unattended-buffet", 14) })
            {
                Assert.That(world.Facilities.TryPlaceForSetup(row.Item1, row.Item1, new CellCoord(row.Item2, 0), 0, out var why), Is.True, why);
                Assert.That(world.Facilities.TryGetSnapshot(row.Item1, out var counter), Is.True);
                Assert.That(counter.Definition.PreparesMeals, Is.False);
                Assert.That(counter.Definition.RequiresProductionResident, Is.False);
                Assert.That(counter.Definition.ProductionOptions, Is.Empty);
                Assert.That(world.Facilities.TryQueueProduction(row.Item1, "stew", 1), Is.False);
                Assert.That(world.Facilities.TryDepositItem(row.Item1, "survival:preserved_food", 1), Is.True);
                Assert.That(world.Facilities.TryDepositItem(row.Item1, "drinking-water", 1), Is.True);
                Assert.That(world.Shops.TrySetMenuPrice(row.Item1, "buffet-stew", 3), Is.True);
                Assert.That(world.Shops.TrySetBuffetPlan(row.Item1, "buffet-stew", 0, 3), Is.True);
                Assert.That(world.Shops.TrySetBuffetPlan(row.Item1, "buffet-stew", 3, 3), Is.False);
                Assert.That(world.Shops.TryReadBuffetPlan(row.Item1, "buffet-stew", out var plan), Is.True);
                Assert.That(plan.Target, Is.EqualTo(3));
                Assert.That(world.Shops.TryAdmitDiner(new CellCoord(0, 0), 20, row.Item1, "buffet-stew"), Is.False);
            }
            for (int i = 0; i < 100; i++) world.Tick(.1, new EnvironmentStepInputs(20, 70));
            Assert.That(world.Facilities.TryDepositItem("buffet-counter", "stew", 1), Is.True);
            Assert.That(world.Shops.TryAdmitDiner(new CellCoord(0, 0), 100, "buffet-counter", "buffet-stew"), Is.False,
                "A serving counter must not substitute for a dining table.");
            Assert.That(world.Facilities.TryPlaceForSetup("dining", "commons-table", new CellCoord(21, 0), 0, out var reason), Is.True, reason);
            Assert.That(world.Shops.TryAdmitDiner(new CellCoord(0, 0), 100, "buffet-counter", "buffet-stew"), Is.False,
                "Paid self-service food requires a reachable checkout.");
            Assert.That(world.Facilities.TryPlaceForSetup("checkout", "shop-checkout", new CellCoord(27, 0), 0, out reason), Is.True, reason);
            Assert.That(world.Construction.Workforce.TryAdd("cashier", new CellCoord(30, 0), 8,
                origin: new CharacterOriginProfile(3, Array.Empty<InitialProficiency>(), "cashier", "human")), Is.True);
            Assert.That(world.Residents.TryEnroll("cashier"), Is.True);
            Assert.That(world.Residents.TrySetSchedule("cashier", 0, 24, ResidentScheduleSlot.Work), Is.True);
            foreach (string kind in ResidentWorkKinds.Supported)
                Assert.That(world.Residents.TrySetWorkPriority("cashier", kind, kind == ResidentWorkKinds.Checkout ? 1 : 0), Is.True);
            foreach (string id in new[] { "buffet-counter", "unattended-buffet" })
            {
                Assert.That(world.Facilities.TryGetSnapshot(id, out var counter), Is.True);
                Assert.That(counter.Inventory.Count("stew"), Is.EqualTo(id == "buffet-counter" ? 1 : 0));
                Assert.That(counter.Inventory.Count("survival:preserved_food"), Is.EqualTo(1));
                Assert.That(counter.Inventory.Count("drinking-water"), Is.EqualTo(1));
                Assert.That(world.Shops.TryCancelBuffetPlan(id), Is.True);
                Assert.That(world.Shops.TryReadBuffetPlan(id, "buffet-stew", out var plan), Is.True);
                Assert.That(plan.Paused, Is.True);
                if (id != "buffet-counter") Assert.That(world.Facilities.TryDepositItem(id, "stew", 1), Is.True);
                Assert.That(world.Shops.TryAdmitDiner(new CellCoord(0, 0), 100, id, "buffet-stew"), Is.True,
                    "Disabling cooking must still allow reserving and eating prepared food.");
            }
            Assert.That(world.Facilities.TryGetSnapshot("dining", out var occupied), Is.True);
            Assert.That(occupied.OccupiedSeats, Is.EqualTo(2));
            int remaining = occupied.Definition.Seats - occupied.OccupiedSeats;
            for (int i = 0; i < remaining; i++) Assert.That(world.Facilities.TryReserveSeat("dining", "occupied-" + i, out _), Is.True);
            Assert.That(world.Facilities.TryDepositItem("buffet-counter", "stew", 1), Is.True);
            Assert.That(world.Shops.TryAdmitDiner(new CellCoord(0, 0), 100, "buffet-counter", "buffet-stew"), Is.False);
            Assert.That(world.Facilities.TryWithdrawItem("buffet-counter", "stew", 1), Is.True,
                "A rejected visit must leave the probe portion unreserved.");
            for (int i = 0; i < remaining; i++) Assert.That(world.Facilities.TryReleaseSeat("dining", "occupied-" + i), Is.True);
            for (int i = 0; i < 1800 && world.Shops.Customers.Any(c => c.MenuId != null); i++) world.Tick(.05, new EnvironmentStepInputs(20, 70));
            Assert.That(world.Shops.CompletedSales, Is.EqualTo(2));
            Assert.That(world.Facilities.Snapshots.Sum(f => f.Inventory.Count("stew")), Is.Zero);
            Assert.That(world.Shops.Customers.All(c => c.MenuId == null), Is.True);
            Assert.That(world.Residents.GetRecentActivity("cashier").Where(e => e.KindId == "journal:checkout").Sum(e => e.Count), Is.EqualTo(2));
        }
    }
}
