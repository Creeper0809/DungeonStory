using System;
using System.Collections.Generic;
using DungeonStory.World.Persistence;
using DungeonStory.World.Residents;
using DungeonStory.World.Inventory;

namespace DungeonStory.World.Industry
{
    [Serializable]
    public sealed class ShopCheckpoint
    {
        [Serializable] public sealed class Cashier
        {
            public string resident, checkout;
            public bool automatic;
        }

        [Serializable] public sealed class Line
        {
            public string shelf, item;
            public int unitPrice;
            public SavedCell origin;
            public bool returnOnly;
            public SavedStockLot[] food;
        }

        [Serializable] public sealed class Till
        {
            public string checkout;
            public long revenue;
            public int sales;
        }

        [Serializable] public sealed class Customer
        {
            public int id, wallet, maxItems, purchased, nonCarriedPurchases;
            public string[] boughtItems;
            public SavedStockLot[] boughtFood;
            public string characterId;
            public DungeonStory.World.Navigation.SavedForcedMotion motion;
            public SavedCell cell, entry;
            public ShopPhase phase;
            public string shelf, checkout;
            public string restService, restActivity, restSupply;
            public SavedCell restCell;
            public double restElapsed;
            public bool restArrived;
            public double elapsed;
            public double arrivalOffset;
            public long ticket;
            public Line[] basket;
        }

        public bool closed;
        public int totalAdmitted, totalExited, totalRecruited, completedSales;
        public long revenue, nextTicket, returnedUnits;
        public Cashier[] cashiers;
        public Customer[] customers;
        public Till[] tills;
        public DiningKitchenSave[] kitchens;
        public DiningOrderSave[] orders;
        public ResidentDiningSave[] residentOrders;
        public PendingMealDropSave[] pendingMealDrops;
    }

    public sealed partial class ShopSystem
    {
        internal ShopCheckpoint Capture()
        {
            var saved = new ShopCheckpoint
            {
                closed = IsEvacuating,
                totalAdmitted = TotalAdmitted, totalExited = TotalExited, totalRecruited = TotalRecruited,
                returnedUnits = ReturnedUnits, nextTicket = nextTicket,
                customers = new ShopCheckpoint.Customer[customers.Count]
            };
            saved.kitchens = CaptureKitchens();
            var queuePositions = CaptureQueuePositions();
            saved.residentOrders = CaptureResidentOrders(queuePositions);
            saved.pendingMealDrops = CapturePendingMealDrops();
            var activeCashiers = new List<ShopCheckpoint.Cashier>(assignments.Count);
            foreach (var pair in assignments)
                if (enrolled(pair.Key) && Station(pair.Value, ShopStationKind.Checkout, out _))
                    activeCashiers.Add(new ShopCheckpoint.Cashier { resident = pair.Key, checkout = pair.Value, automatic = automaticStaff.Contains(pair.Key) });
            saved.cashiers = activeCashiers.ToArray();
            salesLedger.Capture(saved, facilities);
            var orders = new List<DiningOrderSave>();
            for (int i = 0; i < customers.Count; i++)
            {
                var customer = customers[i];
                var row = new ShopCheckpoint.Customer
                {
                    id = customer.Id, characterId = customer.CharacterId, wallet = customer.Wallet, maxItems = customer.MaxItems, purchased = customer.Purchased,
                    boughtItems = customer.BoughtItems.ToArray(), boughtFood = customer.Purchases.CaptureLots(), nonCarriedPurchases = customer.NonCarriedPurchases,
                    motion=customer.Motion.Capture(), cell = new SavedCell(customer.Cell), entry = new SavedCell(customer.Entry), phase = customer.Phase,
                    shelf = customer.Shelf, checkout = customer.Checkout, elapsed = customer.Elapsed, ticket = customer.Ticket, arrivalOffset = customer.ArrivalOffset,
                    restService = customer.RestService, restActivity = customer.RestActivity, restSupply = customer.RestSupply, restCell = new SavedCell(customer.RestCell),
                    restElapsed = customer.RestElapsed, restArrived = customer.RestArrived,
                    basket = new ShopCheckpoint.Line[customer.Basket.Count]
                };
                for (int line = 0; line < row.basket.Length; line++)
                {
                    var item = customer.Basket[line];
                    row.basket[line] = new ShopCheckpoint.Line { shelf = item.Shelf, item = item.Item, unitPrice = item.Price,
                        origin = new SavedCell(item.Origin), returnOnly = item.ReturnOnly, food = item.Stock.CaptureLots() };
                }
                if (customer.Dinner != null) orders.Add(CaptureDinner(customer.Id, customer.Dinner, queuePositions));
                saved.customers[i] = row;
            }
            saved.orders = orders.ToArray();
            return saved;
        }

        internal void Restore(ShopCheckpoint saved, int version, Action<string> cancelResidentMeal = null)
        {
            if (saved?.customers == null || saved.cashiers == null || saved.totalExited < 0 ||
                saved.totalRecruited < 0 || version < 25 && saved.totalRecruited != 0 ||
                saved.totalAdmitted != (long)saved.totalExited + saved.totalRecruited + saved.customers.Length ||
                version < 19 && saved.completedSales > saved.totalAdmitted || saved.returnedUnits < 0 ||
                saved.returnedUnits > (long)saved.totalAdmitted * int.MaxValue ||
                saved.nextTicket < 0)
                throw new ArgumentException("Invalid shop roster or totals.");
            var restoredSales = ShopSalesLedger.Restore(saved, version, facilities);
            foreach (var assignment in saved.cashiers)
            {
                if (assignment == null || assignment.resident == null || assignments.ContainsKey(assignment.resident) ||
                    !TryBindCashier(assignment.checkout, assignment.resident))
                    throw new ArgumentException("Invalid or duplicate cashier assignment: " + assignment?.resident);
                if (version >= 39 && assignment.automatic) automaticStaff.Add(assignment.resident);
            }

            if (version >= 22) RestoreKitchens(saved.kitchens, version);
            var orders = new Dictionary<int, DiningOrderSave>();
            var queues = new Dictionary<DiningKitchen, SortedList<int, DiningOrder>>();
            if (version >= 22)
            {
                if (saved.orders == null) throw new ArgumentException("Missing restaurant orders.");
                foreach (var order in saved.orders)
                    if (order == null || order.guest <= 0 || !orders.TryAdd(order.guest, order))
                        throw new ArgumentException("Invalid or duplicate restaurant order.");
            }
            var identities = new HashSet<int>();
            var characterIds = new HashSet<string>(StringComparer.Ordinal);
            var tickets = new HashSet<long>();
            var payingAt = new HashSet<string>(StringComparer.Ordinal);
            int paidInside = 0;
            long purchasedInside = 0;
            foreach (var row in saved.customers)
            {
                if (row == null || row.id <= 0 || row.id > saved.totalAdmitted || !identities.Add(row.id) ||
                    version >= 25 && (string.IsNullOrWhiteSpace(row.characterId) || !characterIds.Add(row.characterId)) ||
                    row.ticket < 0 || row.ticket > saved.nextTicket || row.ticket != 0 && !tickets.Add(row.ticket) ||
                    !grid.Contains(row.cell.Coordinate) || !grid.Contains(row.entry.Coordinate) ||
                    row.wallet < 0 || row.maxItems <= 0 || row.purchased < 0 || row.purchased > row.maxItems ||
                    !Enum.IsDefined(typeof(ShopPhase), row.phase) || !double.IsFinite(row.elapsed) || row.elapsed < 0 ||
                    row.basket == null || row.basket.Length > row.maxItems - row.purchased)
                    throw new ArgumentException("Invalid saved customer: " + row?.id);
                Navigation.WorldEntrance.ValidateOffset(row.arrivalOffset, row.cell.Coordinate, row.entry.Coordinate, grid.Width);
                if (row.arrivalOffset != 0 && entrance == null) throw new ArgumentException("An exterior arrival requires its world entrance.");
                var shopper = new Shopper
                {
                    Id = row.id, Wallet = row.wallet, MaxItems = row.maxItems, ArrivalOffset = row.arrivalOffset,
                    Cell = row.cell.Coordinate, Entry = row.entry.Coordinate, Phase = row.phase, Ticket = row.ticket,
                    Shelf = CanonicalStation(row.shelf, ShopStationKind.Shelf),
                    Checkout = CanonicalStation(row.checkout, ShopStationKind.Checkout), Elapsed = row.elapsed
                };
                shopper.Motion.Restore(row.motion,shopper.Cell);
                string savedId = version >= 25 ? row.characterId : null;
                shopper.CharacterId = characters.Resume(shopper.Id, () => shopper.Cell, savedId, row.restService);
                if (string.IsNullOrWhiteSpace(shopper.CharacterId) || savedId != null && shopper.CharacterId != savedId)
                    throw new ArgumentException("Invalid restored customer identity: " + row.id);
                RestoreBasket(shopper, row.basket, version);
                if (version < 26)
                {
                    // Earlier formats stored only a count, including meals already eaten.
                    shopper.NonCarriedPurchases = row.purchased;
                }
                else
                {
                    if (row.boughtItems == null || row.nonCarriedPurchases < 0 ||
                        (long)row.boughtItems.Length + row.nonCarriedPurchases != row.purchased)
                        throw new ArgumentException("Invalid purchased merchandise for customer " + row.id);
                    foreach (var item in row.boughtItems)
                    {
                        if (!facilities.IsRegisteredMerchandise(item))
                            throw new ArgumentException("Unknown purchased merchandise: " + item);
                        shopper.BoughtItems.Add(item);
                    }
                    shopper.NonCarriedPurchases = row.nonCarriedPurchases;
                }
                shopper.Purchases = RestoreVisitorStock(shopper, shopper.MaxItems, shopper.BoughtItems, row.boughtFood);
                if (orders.Remove(shopper.Id, out var dinner))
                {
                    bool payingMeal = shopper.Phase is ShopPhase.ToCheckout or ShopPhase.Waiting or ShopPhase.Paying;
                    if (!dinner.paid && dinner.price > shopper.Wallet || shopper.MaxItems != 1 || shopper.Purchased != (dinner.paid ? 1 : 0) ||
                        shopper.Basket.Count != 0 || shopper.Shelf != null ||
                        !payingMeal && (shopper.Checkout != null || shopper.Ticket != 0) ||
                        payingMeal && dinner.paid)
                        throw new ArgumentException("Invalid customer custody for restaurant order.");
                    shopper.Dinner = RestoreDinner(dinner, GuestSeat(shopper.Id), shopper.Cell, shopper.Phase,
                        shopper.Elapsed, false, version, queues, shopper.CharacterId, shopper);
                    if (shopper.Dinner == null) shopper.Transition(ShopPhase.Leaving);
                    else if (shopper.Phase == ShopPhase.Eating) shopper.Duration = shopper.Dinner.Menu.EatSeconds;
                    else if (payingMeal) RestorePhase(shopper, version);
                }
                else
                {
                    if (shopper.Phase > ShopPhase.Leaving) throw new ArgumentException("Missing restaurant order.");
                    RestorePhase(shopper, version);
                }
                RestoreCustomerRest(shopper, row);
                if (shopper.Phase == ShopPhase.Paying && !payingAt.Add(shopper.Checkout))
                    throw new ArgumentException("Two simultaneous payments at checkout " + shopper.Checkout);
                if (shopper.Purchased > 0)
                {
                    paidInside++;
                    purchasedInside += shopper.Purchased;
                }
                customers.Add(shopper);
            }
            if (orders.Count != 0) throw new ArgumentException("Restaurant order without a diner.");
            if (payingAt.Count > 0)
            {
                var heads = new Dictionary<string, Shopper>(StringComparer.Ordinal);
                foreach (var shopper in customers)
                    if ((shopper.Phase == ShopPhase.Waiting || shopper.Phase == ShopPhase.Paying) &&
                        (!heads.TryGetValue(shopper.Checkout, out var head) || shopper.Ticket < head.Ticket))
                        heads[shopper.Checkout] = shopper;
                foreach (var checkout in payingAt)
                    if (heads[checkout].Phase != ShopPhase.Paying)
                        throw new ArgumentException("A payment is ahead of an earlier customer at " + checkout);
            }
            if (version >= 23)
            {
                RestorePendingMealDrops(saved.pendingMealDrops, version);
                RestoreResidentOrders(saved.residentOrders, version, queues, cancelResidentMeal);
                RestoreKitchenQueues(queues);
            }
            if (expectedMeals.Count != 0) throw new ArgumentException("Resident activity without a saved dining order.");
            if (saved.completedSales < paidInside || saved.totalExited == 0 && saved.totalRecruited == 0 && saved.completedSales > purchasedInside ||
                version < 19 && saved.completedSales - paidInside > saved.totalExited)
                throw new ArgumentException("Shop payment totals do not match active customers.");
            TotalAdmitted = saved.totalAdmitted;
            TotalExited = saved.totalExited;
            TotalRecruited = saved.totalRecruited;
            salesLedger = restoredSales;
            ReturnedUnits = checked(saved.returnedUnits + restoredMealReturns);
            nextTicket = saved.nextTicket;
            IsEvacuating = saved.closed;
            foreach (var assignment in saved.cashiers) CheckRestoredStaff(assignment.resident);
            if (version >= 22)
                foreach (var kitchen in saved.kitchens)
                    if (!string.IsNullOrEmpty(kitchen.cook)) CheckRestoredStaff(kitchen.cook);
            RefreshLayout();
            RefreshCheckoutQueue();
            RefreshWorkOffers();
            Revision++;

            // Prepared dishes and reserved ingredients now belong to their restored kitchen/order.
            void CheckRestoredStaff(string resident)
            {
                if (CanStaff(resident)) return;
                if (version >= 50) throw new ArgumentException("Saved shop worker cannot work at this age: " + resident);
                UnbindStaff(resident);
            }
        }

        private void RestoreBasket(Shopper shopper, ShopCheckpoint.Line[] lines, int version)
        {
            long due = 0;
            var shelvesVisited = new HashSet<string>(StringComparer.Ordinal);
            foreach (var line in lines)
            {
                // The shelf can be removed after pickup. Its historical price stays on the physical basket line.
                if (line == null || string.IsNullOrWhiteSpace(line.shelf) ||
                    line.unitPrice < 1 || !facilities.IsRegisteredMerchandise(line.item))
                    throw new ArgumentException("Invalid merchandise in the basket of customer " + shopper.Id);
                string shelfId = CanonicalStation(line.shelf, ShopStationKind.Shelf);
                if (!shelvesVisited.Add(shelfId)) throw new ArgumentException("Duplicate basket shelf for customer " + shopper.Id);
                due += line.unitPrice;
                var origin = line.origin.Coordinate;
                bool returnOnly = line.returnOnly;
                if (version < 19)
                {
                    returnOnly = !Station(line.shelf, ShopStationKind.Shelf, out var shelf);
                    origin = returnOnly ? shopper.Cell : shelf.Cell;
                }
                if (!grid.Contains(origin))
                    throw new ArgumentException("Invalid merchandise origin for customer " + shopper.Id);
                var stock = RestoreVisitorStock(shopper, 1, new[] { line.item }, line.food, shelfId);
                shopper.Basket.Add(new ShopLine(shelfId, line.item, line.unitPrice, origin, stock, returnOnly));
            }
            if (due > shopper.Wallet)
                throw new ArgumentException("Shop basket exceeds the wallet of customer " + shopper.Id);
        }

        private void RestorePhase(Shopper actor, int version)
        {
            bool shopping = actor.Phase <= ShopPhase.Picking;
            bool checkingOut = actor.Phase >= ShopPhase.ToCheckout && actor.Phase <= ShopPhase.Paying;
            bool queued = actor.Phase == ShopPhase.Waiting || actor.Phase == ShopPhase.Paying;
            if (shopping && actor.Shelf == null || checkingOut && actor.Basket.Count == 0 && actor.Dinner == null ||
                (queued || version < 19 && checkingOut) && actor.Checkout == null || queued && actor.Ticket == 0 ||
                version < 19 && actor.Purchased > 0 && (actor.Phase != ShopPhase.Leaving || actor.Basket.Count > 0))
                throw new ArgumentException("Invalid shopping phase or custody for customer " + actor.Id);
            switch (actor.Phase)
            {
                case ShopPhase.Browsing:
                case ShopPhase.Paying:
                    var stationKind = shopping ? ShopStationKind.Shelf : ShopStationKind.Checkout;
                    // A destination may have been demolished since the last world step. StepCustomer handles that transition.
                    if (!Station(shopping ? actor.Shelf : actor.Checkout, stationKind, out var station)) return;
                    actor.Duration = station.ServiceSeconds;
                    break;
                case ShopPhase.Picking:
                    actor.Duration = PickingSeconds;
                    break;
            }
            if (actor.Duration == 0 ? actor.Elapsed != 0 : actor.Elapsed >= actor.Duration)
                throw new ArgumentException("Invalid saved interaction time for customer " + actor.Id);
        }

        private static string EmptyToNull(string value) => string.IsNullOrEmpty(value) ? null : value;
    }
}

