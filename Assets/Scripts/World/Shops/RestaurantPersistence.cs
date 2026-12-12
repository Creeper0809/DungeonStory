using System;
using System.Collections.Generic;
using DungeonStory.World.Persistence;
using DungeonStory.World.Spatial;
using DungeonStory.World.Inventory;

namespace DungeonStory.World.Industry
{
    [Serializable]
    public sealed class DiningKitchenSave
    {
        [Serializable] public struct Offer { public string menu; public int price; }
        public string kitchen, cook;
        public string workIdentity;
        public bool automatic;
        public string buffetBatch, buffetMenu;
        public int buffetStart, buffetTarget;
        public bool servingReserved, buffetPaused, buffetRefilling;
        public double batchSeconds;
        public Offer[] offers;
    }

    [Serializable]
    public sealed class DiningOrderSave
    {
        public string kitchen, table, menu, item, servedBy, servingActivity;
        public string workIdentity;
        public bool prepared, placementLost, interrupted, paid;
        public bool inputsExpired;
        public SavedStockLot[] food;
        public int guest, price, queuePosition;
        public double cooking;
        public SavedCell dishCell;
    }

    [Serializable]
    public sealed class ResidentDiningSave
    {
        public string resident;
        public ShopPhase phase;
        public double elapsed;
        public DiningOrderSave order;
    }

    [Serializable]
    public struct PendingMealDropSave
    {
        public SavedCell cell;
        public string item;
        public bool customer;
        public SavedStockLot[] food;
    }

    public sealed partial class ShopSystem
    {
        private DiningKitchenSave[] CaptureKitchens()
        {
            var rows = new List<DiningKitchenSave>(kitchens.Count);
            foreach (var pair in kitchens)
            {
                var service = pair.Value;
                if (!Live(pair.Key)) continue;
                var row = new DiningKitchenSave { kitchen = pair.Key.Id,
                    workIdentity = service.Preparing ? service.WorkIdentity : null,
                    buffetMenu = service.PlannedMenu?.Id, buffetStart = service.Start, buffetTarget = service.Plan?.Target ?? 0,
                    servingReserved = service.Preparing, buffetBatch = service.BatchMenu?.Id, batchSeconds = service.PrepElapsed,
                    buffetPaused = service.Paused, buffetRefilling=service.Plan?.Refilling==true,
                    cook = service.Cook != null && enrolled(service.Cook) ? service.Cook : null,
                    automatic = service.Cook != null && enrolled(service.Cook) && automaticStaff.Contains(service.Cook),
                    offers = new DiningKitchenSave.Offer[service.Prices.Count] };
                int i = 0;
                foreach (var offer in service.Prices)
                    row.offers[i++] = new DiningKitchenSave.Offer { menu = offer.Key, price = offer.Value };
                rows.Add(row);
            }
            return rows.ToArray();
        }

        private Dictionary<DiningOrder, int> CaptureQueuePositions()
        {
            var positions = new Dictionary<DiningOrder, int>();
            foreach (var service in kitchens.Values)
            {
                int position = 0;
                foreach (var order in service.Queue) positions.Add(order, ++position);
            }
            return positions;
        }

        private DiningOrderSave CaptureDinner(int guest, DiningOrder order, Dictionary<DiningOrder, int> queuePositions) => new()
        {
            workIdentity = order.WorkIdentity,
            guest = guest, kitchen = order.Kitchen.Id, table = order.Table.Id, menu = order.Menu.Id, item = order.Menu.Item,
            price = order.Price, prepared = order.Prepared, cooking = order.CookingTime, servedBy = order.ServedBy, paid = order.Paid,
            food = order.Dish?.CaptureLots() ?? Array.Empty<SavedStockLot>(), inputsExpired = !order.Prepared && !order.Reservation.IsUsable,
            servingActivity = order.ServingActivity,
            placementLost = !Live(order.Kitchen) || !Live(order.Table),
            interrupted = order.Unreachable,
            queuePosition = queuePositions.TryGetValue(order, out int position) ? position : 0,
            dishCell = new SavedCell(order.Phase == ShopPhase.AwaitingMeal && order.Prepared ?
                ReturnCell(order, order.DishCell) : order.DishCell)
        };

        private ResidentDiningSave[] CaptureResidentOrders(Dictionary<DiningOrder, int> queuePositions)
        {
            var rows = new ResidentDiningSave[residentMeals.Count];
            int i = 0;
            foreach (var pair in residentMeals)
            {
                var order = pair.Value;
                var row = CaptureDinner(0, order, queuePositions);
                if ((order.Phase == ShopPhase.Eating || order.PortableBuffet && order.Prepared) && cookLocation?.Invoke(pair.Key) is CellCoord cell)
                    row.dishCell = new SavedCell(cell);
                rows[i++] = new ResidentDiningSave { resident = pair.Key, phase = order.Phase, elapsed = order.EatElapsed, order = row };
            }
            return rows;
        }

        private PendingMealDropSave[] CapturePendingMealDrops()
        {
            var rows = new PendingMealDropSave[pendingMealDrops.Count];
            for (int i = 0; i < rows.Length; i++)
            {
                var drop = pendingMealDrops[i];
                rows[i] = new PendingMealDropSave { cell = new SavedCell(drop.cell), item = drop.item, customer = drop.customer, food = drop.stock.CaptureLots() };
            }
            return rows;
        }

        private void RestorePendingMealDrops(PendingMealDropSave[] rows, int version)
        {
            if (rows == null) throw new ArgumentException("Missing pending restaurant returns.");
            foreach (var drop in rows)
            {
                if (!grid.Contains(drop.cell.Coordinate) || !facilities.IsRegisteredMerchandise(drop.item))
                    throw new ArgumentException("Invalid pending restaurant return.");
                var cell = drop.cell.Coordinate;
                var stock = RestoreMerchandiseStock(() => cell, 1, new[] { drop.item }, drop.food);
                pendingMealDrops.Add((cell, drop.item, version >= 26 && drop.customer, stock));
            }
        }

        private void RestoreKitchens(DiningKitchenSave[] rows, int version)
        {
            if (rows == null) throw new ArgumentException("Missing restaurant configuration.");
            var seen = new HashSet<string>();
            foreach (var row in rows)
            {
                if (row == null || !seen.Add(row.kitchen) || !Station(row.kitchen, ShopStationKind.Kitchen, out _) ||
                    row.offers == null || version >= 39 && row.automatic && string.IsNullOrEmpty(row.cook) ||
                    !string.IsNullOrEmpty(row.cook) && (facilities.PreparesMeals(row.kitchen) ? !TryBindCook(row.kitchen, row.cook) : !enrolled(row.cook)))
                    throw new ArgumentException("Invalid restaurant or cook.");
                if (version >= 39 && row.automatic && facilities.PreparesMeals(row.kitchen)) automaticStaff.Add(row.cook);
                foreach (var offer in row.offers)
                    if (offer.price < 0 || TryReadMenuOffer(row.kitchen, offer.menu, out _) || !SetMenuOffer(row.kitchen, offer.menu, true, offer.price, true))
                        throw new ArgumentException("Invalid or duplicate restaurant offer.");
                if (version < 39) continue;
                if (version >= 40)
                {
                    bool valid = string.IsNullOrEmpty(row.buffetMenu)
                        ? row.buffetStart == 0 && row.buffetTarget == 0
                        : SetBuffetPlan(row.kitchen, row.buffetMenu, row.buffetStart, row.buffetTarget, true);
                    if (!valid) throw new ArgumentException("Invalid saved buffet plan: " + row.kitchen);
                    if(version>=76){Station(row.kitchen,ShopStationKind.Kitchen,out var configuredStation);Kitchen(configuredStation).RestorePlanCycle(row.buffetRefilling);}
                }
                if (string.IsNullOrEmpty(row.buffetBatch))
                {
                    if (row.batchSeconds != 0 || row.servingReserved) throw new ArgumentException("Buffet progress is missing its menu.");
                    if (row.buffetPaused && (row.automatic || !TryCancelBuffetPlan(row.kitchen)))
                        throw new ArgumentException("Invalid paused buffet: " + row.kitchen);
                    if (!facilities.PreparesMeals(row.kitchen)) { Station(row.kitchen, ShopStationKind.Kitchen, out var counter); SelectPrepBatch(Kitchen(counter)); }
                    continue;
                }
                if (row.buffetPaused) throw new ArgumentException("Paused buffet has an active batch: " + row.kitchen);
                var menu = FindMenu(row.kitchen, row.buffetBatch);
                if (menu == null || menu.BuffetTarget <= 0 || !double.IsFinite(row.batchSeconds) ||
                    row.batchSeconds < 0 || row.batchSeconds >= menu.CookSeconds ||
                    !Station(row.kitchen, ShopStationKind.Kitchen, out var station) || station.BuffetTarget <= 0)
                    throw new ArgumentException("Invalid buffet preparation.");
                // The current definition may retire on-counter cooking. Legacy ingredients
                // are still in the restored pantry; discard only the old preparation progress.
                if (!facilities.PreparesMeals(row.kitchen)) { SelectPrepBatch(Kitchen(station)); continue; }
                var kitchen = Kitchen(station);
                if (version >= 40 && (!kitchen.Uses(menu) || !row.servingReserved && row.batchSeconds != 0))
                    throw new ArgumentException("Buffet preparation conflicts with its plan.");
                kitchen.BeginBatch(menu);
                if (row.servingReserved || version == 39 && row.batchSeconds > 0)
                {
                    // The saved unit was already admitted. A delivery since then can have raised physical stock.
                    if (kitchen.TryReservePreparation(facilities, 0))
                    {
                        kitchen.PrepElapsed = row.batchSeconds;
                        if (version >= 100)
                        {
                            if (!Guid.TryParseExact(row.workIdentity, "N", out _)) throw new ArgumentException("Invalid cooking work identity.");
                            kitchen.WorkIdentity = row.workIdentity;
                        }
                    }
                    else if (version >= 40) throw new ArgumentException("Missing reserved buffet ingredients: " + row.kitchen);
                }
            }
        }

        private void RestoreResidentOrders(ResidentDiningSave[] rows, int version,
            Dictionary<DiningKitchen, SortedList<int, DiningOrder>> queues, Action<string> cancelResidentMeal)
        {
            if (rows == null) throw new ArgumentException("Missing resident restaurant orders.");
            foreach (var row in rows)
            {
                if (row?.order == null || row.order.guest != 0 || string.IsNullOrWhiteSpace(row.resident) ||
                    !expectedMeals.Remove(row.resident, out var expected) || CanonicalStation(expected.table, ShopStationKind.DiningTable) != CanonicalStation(row.order.table, ShopStationKind.DiningTable) ||
                    expected.item != row.order.item || !enrolled(row.resident) || cookLocation?.Invoke(row.resident) is not CellCoord cell)
                    throw new ArgumentException("Restaurant order does not match resident activity: " + row?.resident);
                var order = RestoreDinner(row.order, row.resident, cell, row.phase, row.elapsed, true, version, queues);
                if (order != null) residentMeals.Add(row.resident, order);
                else if (cancelResidentMeal != null) cancelResidentMeal(row.resident);
                else throw new ArgumentException("The resident's displaced dining activity could not be closed.");
            }
        }

        private DiningOrder RestoreDinner(DiningOrderSave row, string guest, CellCoord cell, ShopPhase phase, double elapsed,
            bool resident, int version, Dictionary<DiningKitchen, SortedList<int, DiningOrder>> queues, string characterId = null, Shopper customer = null)
        {
            if (row.price < 0 || !double.IsFinite(row.cooking) || row.cooking < 0 ||
                !double.IsFinite(elapsed) || elapsed < 0 || string.IsNullOrWhiteSpace(row.kitchen) ||
                string.IsNullOrWhiteSpace(row.table) || string.IsNullOrWhiteSpace(row.menu) || !grid.Contains(cell) ||
                !grid.Contains(row.dishCell.Coordinate) || !facilities.IsRegisteredMerchandise(row.item))
                throw new ArgumentException("Invalid restaurant order or dish.");
            bool eating = phase == ShopPhase.Eating;
            bool waiting = phase == ShopPhase.AwaitingMeal;
            bool hasStove = Station(row.kitchen, ShopStationKind.Kitchen, out var stove);
            bool bar = row.kitchen == row.table;
            bool checkout = phase is ShopPhase.ToCheckout or ShopPhase.Waiting or ShopPhase.Paying;
            bool pickingUp = phase == ShopPhase.ToMealPickup;
            // Removed kitchens no longer expose their definition. The saved
            // procedure and owned uncooked portion still identify a pickup order.
            bool portable = !bar && (hasStove ? stove.BuffetTarget > 0 : row.paid || checkout || pickingUp ||
                row.prepared && row.cooking == 0 && string.IsNullOrEmpty(row.servedBy));
            bool buffet = bar || portable;
            bool served = !string.IsNullOrEmpty(row.servedBy);
            if (row.prepared && row.inputsExpired || !row.prepared && row.food is { Length: > 0 })
                throw new ArgumentException("Unprepared order cannot own a dish.");
            if (!eating && !waiting && phase != ShopPhase.ToDiningTable && !(portable && (checkout || pickingUp)) ||
                (buffet ? served || waiting || row.cooking != 0 : eating != served) ||
                served && cookLocation?.Invoke(row.servedBy) == null ||
                eating && !row.prepared || phase == ShopPhase.ToDiningTable && (!portable && row.prepared || row.cooking != 0) ||
                pickingUp && row.prepared || checkout && (!row.prepared || row.paid || row.price <= 0) ||
                portable && phase == ShopPhase.ToDiningTable && !row.prepared ||
                row.paid && (!portable || resident || !row.prepared || row.price == 0) ||
                portable && !resident && !pickingUp && !checkout && row.price > 0 && !row.paid ||
                !eating && phase != ShopPhase.Paying && elapsed != 0 || version >= 23 && (row.queuePosition < 0 || !waiting && row.queuePosition != 0))
                throw new ArgumentException("Invalid restaurant service phase.");

            var table = stove;
            bool hasTable = bar ? hasStove : Station(row.table, ShopStationKind.DiningTable, out table);
            bool displaced = !hasStove || !hasTable || version >= 23 && row.placementLost;
            var menu = hasStove ? FindMenu(row.kitchen, row.menu) : null;
            if (!displaced && (buffet != (stove.BuffetTarget > 0) || menu == null || menu.Item != row.item ||
                !buffet && (row.prepared ? row.cooking + 1e-8 < menu.CookSeconds : row.cooking >= menu.CookSeconds) ||
                eating && elapsed >= menu.EatSeconds && !row.interrupted))
                throw new ArgumentException("Invalid restaurant menu or service time.");
            string servingActivity = row.servingActivity;
            if (!resident && !displaced)
            {
                if (version >= 59 && (string.IsNullOrWhiteSpace(servingActivity) || !characters.SupportsServing(row.item, servingActivity)))
                    throw new ArgumentException("Invalid selected consumption activity for restaurant order: " + guest + " / " + servingActivity);
                if (version < 59 && !characters.TrySelectServing(characterId, row.item, false, out servingActivity)) displaced = true;
            }
            if (!displaced && !facilities.RestoreSeat(row.table, guest)) throw new ArgumentException("Missing or conflicting saved dining seat.");

            // A removed fixture has no runtime instance to resume. Live orders recheck the layout on their next step.
            if (displaced || row.inputsExpired)
            {
                if (row.prepared)
                {
                    var drop = row.dishCell.Coordinate;
                    var dish = RestoreMerchandiseStock(() => drop, 1, new[] { row.item }, row.food);
                    if (row.paid && customer != null && dish.Available(row.item) > 0)
                    {
                        if (!dish.Transfers.TryTransferProductTo(customer.Purchases.Transfers, row.item, 1))
                            throw new ArgumentException("Cannot restore the customer's paid meal.");
                        customer.BoughtItems.Add(row.item); customer.NonCarriedPurchases--;
                        RetireVisitorStock(dish);
                    }
                    else if (!DropDish(dish, drop, row.item)) pendingMealDrops.Add((drop, row.item, !resident, dish));
                    else if (!resident) restoredMealReturns++;
                }
                facilities.ReleaseSeat(row.table, guest);
                return null;
            }
            var kitchen = Kitchen(stove);
            IMealReservation ingredients = null;
            if (!row.prepared)
            {
                if (buffet)
                {
                    if (!facilities.TryReserveServing(stove.Id, menu.Id, guest, out ingredients))
                        throw new ArgumentException("Missing prepared serving for a saved buffet order.");
                }
                else if (!facilities.TryReserveMeal(stove.Id, menu.Id, guest, out ingredients))
                    throw new ArgumentException("Missing ingredients for a saved restaurant order.");
            }
            var order = new DiningOrder(kitchen, table, menu, row.price, guest, ingredients)
            { CookingTime = row.cooking, ServedBy = EmptyToNull(row.servedBy), ServingActivity = servingActivity, DishCell = row.dishCell.Coordinate,
                Phase = phase, Paid = row.paid, EatElapsed = eating ? elapsed : 0, Unreachable = version >= 26 && row.interrupted ||
                    waiting && row.prepared && kitchen.Cook == null };
            if (version >= 100)
            {
                if (!Guid.TryParseExact(row.workIdentity, "N", out _)) throw new ArgumentException("Invalid meal work identity.");
                order.WorkIdentity = row.workIdentity;
            }
            if (row.prepared) order.Dish = RestoreDish(order, row.food);
            if (waiting && version >= 23)
            {
                if (!queues.TryGetValue(kitchen, out var queue)) queues.Add(kitchen, queue = new());
                if (row.queuePosition <= 0 || queue.ContainsKey(row.queuePosition))
                    throw new ArgumentException("Missing or duplicate restaurant queue position.");
                queue.Add(row.queuePosition, order);
            }
            else if (waiting)
            {
                bool inWork = row.prepared || row.cooking > 0;
                if (inWork && kitchen.Next != null && (kitchen.Next.Prepared || kitchen.Next.CookingTime > 0))
                    throw new ArgumentException("Two dishes simultaneously assigned to one cook.");
                order.Ticket = inWork ? kitchen.Queue.AddFirst(order) : kitchen.Queue.AddLast(order);
            }
            return order;
        }

        private static void RestoreKitchenQueues(Dictionary<DiningKitchen, SortedList<int, DiningOrder>> queues)
        {
            foreach (var pair in queues)
                foreach (var order in pair.Value.Values)
                {
                    if (pair.Key.Next != null && (order.Prepared || order.CookingTime > 0))
                        throw new ArgumentException("Only the first restaurant order can be in preparation.");
                    order.Ticket = pair.Key.Queue.AddLast(order);
                }
        }

        private int restoredMealReturns;
    }
}
