#if DUNGEONSTORY_GRID_RENDERED_QA
using System;
using System.Collections.Generic;
using System.Diagnostics;
using DungeonStory.World.Environment;
using DungeonStory.World.Industry;
using DungeonStory.World.Navigation;
using DungeonStory.World.Persistence;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using UnityEngine;

namespace DungeonStory.World.Presentation
{
    internal sealed class GridDiningTrial
    {
        private const int Columns = 5, Floors = 5, RoomWidth = 12, Restaurants = Columns * Floors;
        private const int PerRoom = 8, ResidentsPerRoom = 4;
        private const int KitchenFood = 20, KitchenWater = 12, StaffMeals = 6;
        private const uint StaffAccess = 1;
        internal const int Orders = Restaurants * PerRoom;
        private const string Stew = "stew", Plate = "ration-plate", Food = "survival:preserved_food", Water = "drinking-water";
        private readonly string[] kitchens = new string[Restaurants];
        private readonly List<string> supplyStores = new List<string>();
        private readonly bool[] buffetRooms = new bool[Restaurants];
        private readonly bool[] recordedPayment = new bool[Orders + 1];
        private readonly string[] staffTables = new string[Restaurants];
        private readonly string[] residents = new string[Restaurants * ResidentsPerRoom];
        private readonly CellCoord[] entries = new CellCoord[Restaurants];
        private readonly ArrivalCadence arrivals = new ArrivalCadence(3);
        private long step = -1;
        private double lastGame, nextServiceSample;

        [Serializable] internal sealed class Report
        {
            public int residents, residentsAtEnd, kitchens, cooksAtEnd, requested = Orders;
            public int buffetCounters, buffetSales, tableServiceSales, buffetStewsRemaining, buffetPlatesRemaining;
            public int residentsWithTraits, residentsWithBothTraits;
            public int admitted, exited, sales, stewOrders, plateOrders, admissionRetries, peakDiners, peakDrawn, peakInCamera;
            public int peakPreparedForDelivery, peakEating, foodSupplied, waterSupplied, foodRemaining, waterRemaining;
            public int peakResidentOrders, peakResidentsEating, peakResidentOrdersWithVisitors, residentMealsCompleted, staffMealsConsumed;
            public int residentStewsCooked, residentPlatesCooked, activePreparedStews, activePreparedPlates, cancelledStews, cancelledPlates;
            public long revenue;
            public double firstAdmissionGameSeconds = -1, lastAdmissionGameSeconds, mealsPerGameMinute, mealsPerWallSecond;
            public AdmissionTiming arrivals = new AdmissionTiming();
        }

        internal Report Results { get; } = new Report();

        internal void SetUp(GridWorldBehaviour host)
        {
            int width = Columns * RoomWidth;
            bool mixedService = System.Environment.GetEnvironmentVariable("DUNGEONSTORY_QA_BUFFET") == "1";
            bool mixedTraits = System.Environment.GetEnvironmentVariable("DUNGEONSTORY_QA_RESIDENT_TRAITS") == "1";
            var world = host.Definition.CreateWorld(width, Floors, new CellData(TerrainKind.Ground, CellArea.Interior));
            var layout = new List<BoundaryEdit>();
            var staffPolicy = new TraversalPolicy(access: StaffAccess);
            for (int y = 1; y <= Floors; y++)
            for (int x = 0; x < width; x++)
                layout.Add(new BoundaryEdit(new BoundaryCoord(x, y, BoundaryAxis.Horizontal),
                    new CellBoundary(y == Floors ? BoundaryKind.Roof : BoundaryKind.Floor)));
            for (int y = 0; y < Floors; y++)
            {
                layout.Add(Wall(0, y));
                for (int column = 0; column < Columns; column++)
                {
                    int x = column * RoomWidth;
                    layout.Add(new BoundaryEdit(new BoundaryCoord(x + 1, y, BoundaryAxis.Vertical), new CellBoundary(BoundaryKind.OpenDoor)));
                    layout.Add(new BoundaryEdit(new BoundaryCoord(x + 10, y, BoundaryAxis.Vertical),
                        new CellBoundary(BoundaryKind.OpenDoor, StaffAccess)));
                    layout.Add(Wall(x + RoomWidth, y));
                }
            }
            Require(world.TryChangeBoundaries(layout, out _, out var failure), "Dining rooms: " + failure);
            for (int room = 0; room < Restaurants; room++)
            {
                int x = room % Columns * RoomWidth, y = room / Columns;
                var entry = entries[room] = new CellCoord(x, y);
                if (y > 0)
                    Require(world.TryAddTraversalLink(new TraversalLink("dining-stairs-" + room, entry,
                        new CellCoord(x, y - 1), TraversalKind.Stairs, 100), out failure), "Dining stairs: " + failure);
                bool buffet = buffetRooms[room] = mixedService && room % Columns == y;
                if (buffet) Results.buffetCounters++;
                var kitchen = kitchens[room] = Place(buffet ? "buffet-counter" : "restaurant-kitchen", 5);
                Place("banquet-table", 3);
                Place("banquet-table", 7);
                string publicTable = Place("banquet-table", 9);
                Stock(publicTable, Water, 16);
                // Cooks can eat while their own kitchen has a queue. Patrons share the regular dining tables.
                staffTables[room] = Place("banquet-table", 11);
                Stock(staffTables[room], "meal", StaffMeals);
                Place("bed", 2);
                Place("toilet", 8);
                string basin = Place("washbasin", 6);
                Stock(basin, Water, 8);
                Stock(kitchen, Food, KitchenFood);
                Stock(kitchen, Water, KitchenWater);
                Results.foodSupplied += KitchenFood;
                Results.waterSupplied += KitchenWater;
                if (buffet)
                {
                    string store = Place("warehouse", 4);
                    supplyStores.Add(store);
                    Stock(store, Food, 40);
                    Stock(store, Water, 16);
                    Results.foodSupplied += 40;
                    Results.waterSupplied += 16;
                }
                Require(world.Shops.TrySetMenuPrice(kitchen, Menu(room, true), 5) && world.Shops.TrySetMenuPrice(kitchen, Menu(room, false), 3),
                    "Could not list both dishes at " + kitchen);
                for (int i = 0; i < ResidentsPerRoom; i++)
                {
                    string id = residents[room * ResidentsPerRoom + i] = $"dining-resident-{room}-{i}";
                    Require(world.Construction.Workforce.TryAdd(id, new CellCoord(x + 2 + 2 * i, y), 4, i == 0 ? staffPolicy : null) &&
                        world.Residents.TryEnroll(id), "Could not enroll " + id);
                    Results.residents++;
                    if (mixedTraits)
                    {
                        // Rotate the four profiles across jobs as well as across rooms.
                        int profile = (room + i) % 4;
                        if ((profile & 1) != 0) Require(world.Residents.TryGainTrait(id, "trait:small-appetite"), id + " appetite trait");
                        if ((profile & 2) != 0) Require(world.Residents.TryGainTrait(id, "trait:light-sleeper"), id + " sleep trait");
                        int count = 0;
                        foreach (var trait in world.Residents.GetTraits(id))
                            if (trait.Id is "trait:small-appetite" or "trait:light-sleeper") count++;
                        if (count > 0) Results.residentsWithTraits++;
                        if (count == 2) Results.residentsWithBothTraits++;
                    }
                    if (i == 0) Require(world.Shops.TryAssignCook(kitchen, id), "Could not staff " + kitchen);
                }
                Results.kitchens++;

                string Place(string kind, int offset)
                {
                    string id = $"dining-{room}-{offset}";
                    Require(world.Facilities.TryPlaceForSetup(id, kind, new CellCoord(x + offset, y), 0, out var error), id + ": " + error);
                    return id;
                }
            }
            var mapping = host.Coordinates;
            host.ReplaceWorld(world, mapping, new EnvironmentStepInputs(20, 70));
            host.SetSimulationSpeed(0);
            host.WorldCamera.transform.position = mapping.GetCellOriginWorld(new CellCoord(width / 2, Floors / 2)) - mapping.Normal * 10;
            host.WorldCamera.orthographicSize = Mathf.Max(Floors * mapping.CellHeight, width * mapping.CellWidth * 9f / 16f) * .56f;

            void Stock(string id, string item, int units) =>
                Require(world.Facilities.TryDepositItem(id, item, units), $"Could not supply {units} {item} to {id}.");
        }

        private static BoundaryEdit Wall(int x, int y) =>
            new BoundaryEdit(new BoundaryCoord(x, y, BoundaryAxis.Vertical), new CellBoundary(BoundaryKind.Wall));

        private string Menu(int room, bool stew) =>
            buffetRooms[room] ? (stew ? "buffet-stew" : "buffet-ration-plate") : (stew ? Stew : Plate);

        internal void Observe(GridWorld world, double game, double frameMs, double tickMs)
        {
            Results.arrivals.RecordFollowingFrame(frameMs, tickMs);
            if (step == world.CompletedWorkSteps) return;
            step = world.CompletedWorkSteps;
            var shops = world.Shops;
            double completed = game - world.Facilities.SecondsSinceLastStep;
            int due = arrivals.TakeDue(Math.Max(0, completed - lastGame), Orders - shops.TotalAdmitted);
            lastGame = completed;
            int previousAdmitted = shops.TotalAdmitted;
            long start = due > 0 ? Stopwatch.GetTimestamp() : 0;
            for (int i = 0; i < due; i++)
            {
                int room = shops.TotalAdmitted % Restaurants;
                bool stew = (shops.TotalAdmitted / Restaurants) % 2 == 0;
                if (!shops.TryAdmitDiner(entries[room], 10, kitchens[room], Menu(room, stew)))
                {
                    Results.admissionRetries++;
                    break;
                }
                if (stew) Results.stewOrders++;
                else Results.plateOrders++;
                if (Results.firstAdmissionGameSeconds < 0) Results.firstAdmissionGameSeconds = game;
                Results.lastAdmissionGameSeconds = game;
            }
            if (shops.TotalAdmitted > previousAdmitted)
                Results.arrivals.RecordCommand((Stopwatch.GetTimestamp() - start) * 1000.0 / Stopwatch.Frequency,
                    shops.TotalAdmitted - previousAdmitted);
            Results.peakDiners = Math.Max(Results.peakDiners, shops.Customers.Count);
            if (Results.buffetCounters > 0 && shops.CompletedSales > Results.buffetSales + Results.tableServiceSales)
            {
                foreach (var guest in shops.Customers)
                {
                    if (guest.PurchasedUnits != 1 || recordedPayment[guest.Id]) continue;
                    recordedPayment[guest.Id] = true;
                    int room = (guest.Id - 1) % Restaurants;
                    if (buffetRooms[room]) Results.buffetSales++;
                    else Results.tableServiceSales++;
                }
            }
            if (game < nextServiceSample) return;
            nextServiceSample = game + .5;
            int prepared = 0, eating = 0;
            foreach (var guest in shops.Customers)
            {
                if (guest.Phase == ShopPhase.AwaitingMeal && guest.MealPrepared) prepared++;
                if (guest.Phase == ShopPhase.Eating) eating++;
            }
            Results.peakPreparedForDelivery = Math.Max(Results.peakPreparedForDelivery, prepared);
            Results.peakEating = Math.Max(Results.peakEating, eating);
            int orders = 0, residentsEating = 0;
            foreach (string id in residents)
            {
                if (!shops.TryReadResidentMeal(id, out _, out var phase, out _)) continue;
                orders++;
                if (phase == ShopPhase.Eating) residentsEating++;
            }
            Results.peakResidentOrders = Math.Max(Results.peakResidentOrders, orders);
            Results.peakResidentsEating = Math.Max(Results.peakResidentsEating, residentsEating);
            if (prepared + eating > 0) Results.peakResidentOrdersWithVisitors = Math.Max(Results.peakResidentOrdersWithVisitors, orders);
        }

        internal void ObserveCamera(GridWorldBehaviour host, GridFacilityView view)
        {
            int drawn = view.DrawnCustomerCount;
            Results.peakDrawn = Math.Max(Results.peakDrawn, drawn);
            if (drawn <= Results.peakInCamera || drawn != host.World.Shops.Customers.Count) return;
            int visible = 0;
            foreach (var diner in host.World.Shops.Customers)
            {
                var p = host.WorldCamera.WorldToViewportPoint(host.Coordinates.GetCellCenterWorld(diner.Cell));
                if (p.z > 0 && p.x >= 0 && p.x <= 1 && p.y >= 0 && p.y <= 1) visible++;
            }
            Results.peakInCamera = Math.Max(Results.peakInCamera, visible);
        }

        internal IEnumerable<string> Complete(GridWorld world, double game, double wall)
        {
            var shops = world.Shops;
            Results.arrivals.Finish();
            Results.admitted = shops.TotalAdmitted; Results.exited = shops.TotalExited;
            Results.sales = shops.CompletedSales; Results.revenue = shops.Revenue;
            Results.mealsPerGameMinute = 60 * Results.sales / game;
            Results.mealsPerWallSecond = Results.sales / wall;
            foreach (var kitchen in kitchens)
            {
                if (shops.TryReadCook(kitchen, out _)) Results.cooksAtEnd++;
                if (!world.Facilities.TryGetSnapshot(kitchen, out var fixture)) { yield return "Missing kitchen " + kitchen; continue; }
                Results.foodRemaining += fixture.Inventory.Count(Food);
                Results.waterRemaining += fixture.Inventory.Count(Water);
                Results.buffetStewsRemaining += fixture.Inventory.Count(Stew);
                Results.buffetPlatesRemaining += fixture.Inventory.Count(Plate);
            }
            foreach (string id in staffTables)
            {
                if (!world.Facilities.TryGetSnapshot(id, out var table)) { yield return "Missing staff table " + id; continue; }
                Results.staffMealsConsumed += StaffMeals - table.Inventory.Count("meal");
            }
            foreach (string id in residents)
            {
                if (!world.Residents.TryRead(id, out var resident)) continue;
                Results.residentsAtEnd++;
                Results.residentMealsCompleted += resident.Meals;
            }
            Results.residentMealsCompleted -= Results.staffMealsConsumed;
            foreach (string id in supplyStores)
            {
                if (!world.Facilities.TryGetSnapshot(id, out var store)) { yield return "Missing dining supply store " + id; continue; }
                Results.foodRemaining += store.Inventory.Count(Food);
                Results.waterRemaining += store.Inventory.Count(Water);
                Results.cancelledStews += store.Inventory.Count(Stew);
                Results.cancelledPlates += store.Inventory.Count(Plate);
            }
            if (supplyStores.Count > 0)
            {
                foreach (var worker in world.Construction.Workforce.WorkerSnapshots)
                {
                    Results.foodRemaining += worker.Bag.Count(Food);
                    Results.waterRemaining += worker.Bag.Count(Water);
                    Results.cancelledStews += worker.Bag.Count(Stew);
                    Results.cancelledPlates += worker.Bag.Count(Plate);
                }
            }
            foreach (var pile in world.Construction.Ground.PileSnapshots)
            {
                Results.foodRemaining += pile.Inventory.Count(Food);
                Results.waterRemaining += pile.Inventory.Count(Water);
                Results.cancelledStews += pile.Inventory.Count(Stew);
                Results.cancelledPlates += pile.Inventory.Count(Plate);
            }
            // Physical stock includes reserved raw ingredients until cooking completes. The guest ledger
            // accounts for all paid dishes once every visitor has left.
            int cooked = Results.foodSupplied - Results.foodRemaining;
            int stews = Results.waterSupplied - Results.waterRemaining;
            Results.residentStewsCooked = stews - Results.stewOrders - Results.buffetStewsRemaining;
            Results.residentPlatesCooked = cooked - stews - Results.plateOrders - Results.buffetPlatesRemaining;
            var shopSave = GridWorldPersistence.Capture(world).shops;
            foreach (var meal in shopSave.residentOrders)
            {
                if (!meal.order.prepared) continue;
                if (meal.order.item == Stew) Results.activePreparedStews++;
                else if (meal.order.item == Plate) Results.activePreparedPlates++;
                else yield return "Unexpected prepared resident dish " + meal.order.item;
            }
            foreach (var drop in shopSave.pendingMealDrops)
            {
                if (drop.item == Stew) Results.cancelledStews++;
                else if (drop.item == Plate) Results.cancelledPlates++;
                else yield return "Unexpected pending dish " + drop.item;
            }
            if (Results.residentsAtEnd != Restaurants * ResidentsPerRoom || Results.cooksAtEnd != Restaurants)
                yield return "Missing enrolled residents or assigned cooks.";
            if (Results.stewOrders != Orders / 2 || Results.plateOrders != Orders / 2 || Results.admitted != Orders ||
                Results.sales != Orders || Results.exited != Orders || shops.Customers.Count != 0 || shops.ReturnedUnits != 0 ||
                Results.revenue != Results.stewOrders * 5 + Results.plateOrders * 3)
                yield return "The 200 diners must order, eat, pay the listed price and leave.";
            if (Results.buffetCounters == 0) Results.tableServiceSales = Results.sales;
            else if (Results.buffetSales != Results.buffetCounters * PerRoom || Results.tableServiceSales != (Restaurants - Results.buffetCounters) * PerRoom)
                yield return "Paid departures must include eight diners from each buffet and each table-service kitchen.";
            int residentStewsEaten = Results.residentStewsCooked - Results.activePreparedStews - Results.cancelledStews;
            int residentPlatesEaten = Results.residentPlatesCooked - Results.activePreparedPlates - Results.cancelledPlates;
            if (residentStewsEaten < 0 || residentPlatesEaten < 0 || residentStewsEaten + residentPlatesEaten != Results.residentMealsCompleted)
                yield return "Raw kitchen stock must reconcile to paid and resident meals, prepared counter stock, active dishes and returns.";
            if (Results.residentMealsCompleted <= 0 || Results.peakResidentsEating == 0 || Results.peakResidentOrdersWithVisitors == 0)
                yield return "Residents must order alongside paying diners, receive a cooked dish and finish eating.";
            if (Results.peakPreparedForDelivery == 0 || Results.peakEating == 0 ||
                Results.peakInCamera == 0 || Results.peakInCamera != Results.peakDrawn)
                yield return "The dining sample lacks prepared dishes, eating guests or rendered diners on camera.";
        }

        private static void Require(bool condition, string reason)
        {
            if (!condition) throw new InvalidOperationException(reason);
        }
    }
}
#endif
