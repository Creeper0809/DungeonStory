#if DUNGEONSTORY_GRID_RENDERED_QA
using System;
using System.Collections.Generic;
using System.Diagnostics;
using DungeonStory.World.Navigation;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Presentation
{
    internal sealed class GridCustomerTrial
    {
        private const int Floor = 13, Visitors = 200, EntrancesPerFloor = 22;
        private readonly bool paced, restock;
        private readonly ArrivalCadence cadence;
        private const string Goods = "drinking-water";
        private const string Warehouse = "trial-retail-warehouse";
        internal readonly Report Results = new Report();

        [Serializable] internal sealed class ShopRoom
        {
            public string shelf, checkout, cashier;
            public int admissions, initialStock, finalStock, paidSales;
            public int stockAtOpening, receivedUnits, unpaidAtEvacuation, salesAtFirstRefill = -1;
            public long revenue;
            internal ShopRoom(string side) { shelf = "trial-shop-shelf-" + side; checkout = "trial-shop-checkout-" + side; }
        }

        [Serializable] internal sealed class Report
        {
            public int enrolledAtOpening, peakCustomers, peakDrawnCustomers, fullCrowdInCamera, peakUnpaidBaskets;
            public long admitted, exited, paidSales, returnedUnits, revenue;
            public int initialStock, finalStock;
            public bool physicalRestocking;
            public int warehouseUnitsSupplied, remainingInSupplies, remainingInBags, remainingOnGround;
            public long workerRestockedUnits;
            public AdmissionTiming arrivalTiming = new AdmissionTiming();
            public double firstAdmissionAt = -1, lastAdmissionAt = -1;
            public double openedAt = -1, evacuationAt = -1, emptyAt = -1;
            public double batchAdmissionCommandMs, batchAdmissionFrameMs;
            public int batchAdmissionUnityFrame;
            public string cashier;
            public ShopRoom west = new ShopRoom("west"), east = new ShopRoom("east");
            public GridDefenseTrial.FrameWindow fullPeacefulCrowd = new GridDefenseTrial.FrameWindow();
            public GridDefenseTrial.FrameWindow evacuation = new GridDefenseTrial.FrameWindow();
        }

        private long sampledStep = -1;
        private int previousCustomers, nextEntrance, lastCameraPopulation, largestSampledPopulation, observedSales;
        private bool admittedLastFrame;
        private double lastArrivalUpdate;

        internal GridCustomerTrial(bool paced = false, bool restock = false)
        {
            this.paced = paced;
            this.restock = restock;
            Results.physicalRestocking = restock;
            if (paced) cadence = new ArrivalCadence(10);
        }

        internal bool ReadyForRaid => Results.emptyAt >= 0;

        internal void AppendFloors(List<BoundaryEdit> layout)
        {
            // The workshop's continuous floor at y=14 forms the ceiling. Enter either shop from the outside stair landing.
            for (int x = 1; x <= 22; x++)
                layout.Add(new BoundaryEdit(new BoundaryCoord(x, Floor, BoundaryAxis.Horizontal), new CellBoundary(BoundaryKind.Floor)));
            layout.Add(new BoundaryEdit(new BoundaryCoord(4, Floor, BoundaryAxis.Vertical), new CellBoundary(BoundaryKind.OpenDoor)));
            layout.Add(new BoundaryEdit(new BoundaryCoord(11, Floor, BoundaryAxis.Vertical), new CellBoundary(BoundaryKind.Wall)));
            layout.Add(new BoundaryEdit(new BoundaryCoord(19, Floor, BoundaryAxis.Vertical), new CellBoundary(BoundaryKind.OpenDoor)));
        }

        internal void SetUp(GridWorld world)
        {
            int west = Place(Results.west, 3, 6, 9);
            int east = Place(Results.east, 21, 16, 13);
            if (west == east) throw new InvalidOperationException("Both shops occupy the same room.");
            Results.initialStock = Results.west.initialStock + Results.east.initialStock;
            if (restock && !world.Facilities.TryPlaceForSetup(Warehouse, "warehouse", new CellCoord(2, Floor), 0, out var reason))
                throw new InvalidOperationException("Could not place the retail warehouse: " + reason);

            int Place(ShopRoom shop, int stairX, int shelfX, int tillX)
            {
                var landing = new CellCoord(stairX, Floor);
                if (!world.TryAddTraversalLink(new TraversalLink("stairs-" + shop.checkout, landing,
                    new CellCoord(stairX, Floor + 1), TraversalKind.Stairs, 100), out var failure))
                    throw new InvalidOperationException("Could not connect " + shop.checkout + ": " + failure);
                var shelf = new CellCoord(shelfX, Floor);
                var till = new CellCoord(tillX, Floor);
                if (!world.Rooms.TryGetRoom(shelf, out var room) || room.IsExterior ||
                    !world.Rooms.TryGetRoom(till, out var cashierRoom) || cashierRoom.Id != room.Id ||
                    !world.Rooms.TryGetRoom(landing, out var approach) || approach.Id == room.Id)
                    throw new InvalidOperationException("Invalid showroom or entrance at " + shop.checkout);
                if (!world.Facilities.TryPlaceForSetup(shop.shelf, "shop-shelf", shelf, 0, out var error) ||
                    !world.Facilities.TryPlaceForSetup(shop.checkout, "shop-checkout", till, 0, out error))
                    throw new InvalidOperationException("Could not place " + shop.checkout + ": " + error);
                if (restock)
                {
                    shop.initialStock = Stock(world, shop.shelf);
                    if (shop.initialStock != 0 || world.Facilities.RequestedStock(shop.shelf, Goods) <= 0)
                        throw new InvalidOperationException("Expected an empty shelf with an authored stock target: " + shop.shelf);
                }
                else
                {
                    shop.initialStock = Visitors / 2;
                    if (!world.Facilities.TryRequestStock(shop.shelf, Goods, 0) ||
                        !world.Facilities.TryDepositItem(shop.shelf, Goods, shop.initialStock))
                        throw new InvalidOperationException("Could not stock " + shop.shelf);
                }
                return room.Id;
            }
        }

        internal void Observe(GridWorldBehaviour host, GridFacilityView view, double game, double frameMs, double worldTickMs)
        {
            var world = host.World;
            var shops = world.Shops;
            Results.arrivalTiming.RecordFollowingFrame(frameMs, worldTickMs);
            int active = shops.Customers.Count;
            if (world.Defense.ActiveCount > 0 && active != 0)
                throw new InvalidOperationException("Customers and invaders overlapped.");
            if (ReadyForRaid) return;
            if (Results.openedAt >= 0)
            {
                Results.peakCustomers = Math.Max(Results.peakCustomers, active);
                Results.peakDrawnCustomers = Math.Max(Results.peakDrawnCustomers, view.DrawnCustomerCount);
                if (!paced && admittedLastFrame) Results.batchAdmissionFrameMs = frameMs;
                if (!admittedLastFrame && previousCustomers == Visitors && active == Visitors && Results.evacuationAt < 0)
                    Results.fullPeacefulCrowd.Add(frameMs);
                if (Results.evacuationAt >= 0)
                {
                    Results.evacuation.Add(frameMs);
                    if (active == 0) Results.emptyAt = game;
                    return;
                }
            }
            admittedLastFrame = false;
            previousCustomers = active;
            if (world.CompletedWorkSteps == sampledStep) return;
            sampledStep = world.CompletedWorkSteps;
            if (Results.openedAt < 0)
            {
                if (world.Residents.EvacuationMetrics.Completed < GridCrowdConstructionTrial.WorkerCount) return;
                if (Results.cashier == null)
                {
                    foreach (var worker in world.Construction.Workforce.WorkerSnapshots)
                    {
                        var shop = Results.west.cashier == null ? Results.west : Results.east;
                        if (shops.TryAssignCashier(shop.checkout, worker.Id)) shop.cashier = worker.Id;
                        if (Results.east.cashier != null) break;
                    }
                    if (Results.west.cashier == null || Results.east.cashier == null)
                        throw new InvalidOperationException("Each showroom needs its own enrolled cashier.");
                    Results.cashier = Results.west.cashier;
                }
                if (restock)
                {
                    if (Results.warehouseUnitsSupplied == 0)
                    {
                        const int units = 128;
                        if (!world.Facilities.TryDepositItem(Warehouse, Goods, units))
                            throw new InvalidOperationException("The retail warehouse could not accept its shipment.");
                        Results.warehouseUnitsSupplied = units;
                    }
                    Results.west.stockAtOpening = Stock(world, Results.west.shelf);
                    Results.east.stockAtOpening = Stock(world, Results.east.shelf);
                    if (Results.west.stockAtOpening < world.Facilities.RequestedStock(Results.west.shelf, Goods) ||
                        Results.east.stockAtOpening < world.Facilities.RequestedStock(Results.east.shelf, Goods)) return;
                }
                foreach (var worker in world.Construction.Workforce.WorkerSnapshots)
                    if (world.Residents.TryRead(worker.Id, out _)) Results.enrolledAtOpening++;
                Results.openedAt = game;
                lastArrivalUpdate = game - world.Facilities.SecondsSinceLastStep;
            }
            if (shops.TotalAdmitted < Visitors)
            {
                if (restock && (Results.west.salesAtFirstRefill < 0 || Results.east.salesAtFirstRefill < 0))
                    ObservePurchases(world, game, false);
                int remaining = Visitors - shops.TotalAdmitted;
                double completedTime = game - world.Facilities.SecondsSinceLastStep;
                if (restock && Stock(world, Results.west.shelf) == 0 && Stock(world, Results.east.shelf) == 0)
                {
                    lastArrivalUpdate = completedTime;
                    return;
                }
                int due = paced ? cadence.TakeDue(completedTime - lastArrivalUpdate, remaining) : remaining;
                lastArrivalUpdate = completedTime;
                if (due > 0) Admit(world, due, game);
                // Observe at least one subsequent frame with the final arrivals before closing the shop.
                return;
            }
            ObservePurchases(world, game, true);
        }

        private void ObservePurchases(GridWorld world, double game, bool allArrived)
        {
            var shops = world.Shops;
            int unpaid = 0, unpaidWest = 0, unpaidEast = 0;
            foreach (var visitor in shops.Customers)
            {
                if (visitor.BasketUnits == 0) continue;
                unpaid++;
                if (visitor.ShelfId == Results.west.shelf) unpaidWest += visitor.BasketUnits;
                else if (visitor.ShelfId == Results.east.shelf) unpaidEast += visitor.BasketUnits;
            }
            Results.peakUnpaidBaskets = Math.Max(Results.peakUnpaidBaskets, unpaid);
            if (observedSales != shops.CompletedSales)
            {
                ReadSales(world, Results.west);
                ReadSales(world, Results.east);
                observedSales = shops.CompletedSales;
            }
            if (restock)
            {
                ObserveRefill(world, Results.west, unpaidWest);
                ObserveRefill(world, Results.east, unpaidEast);
                if (!SoldAfterRefill(Results.west) || !SoldAfterRefill(Results.east)) return;
            }
            if (allArrived && Results.west.paidSales > 0 && Results.east.paidSales > 0 && unpaid > 0)
            {
                Results.west.unpaidAtEvacuation = unpaidWest;
                Results.east.unpaidAtEvacuation = unpaidEast;
                shops.BeginEvacuation();
                Results.evacuationAt = game;
            }
        }

        private static int Stock(GridWorld world, string id) =>
            world.Facilities.TryGetSnapshot(id, out var node) ? node.Inventory.Count(Goods) :
                throw new InvalidOperationException("Missing retail inventory at " + id);

        private static void ObserveRefill(GridWorld world, ShopRoom shop, int baskets)
        {
            if (shop.salesAtFirstRefill >= 0) return;
            // Visitors buy one item and can only pay for it in the room of its shelf.
            if (Stock(world, shop.shelf) + shop.paidSales + baskets > shop.stockAtOpening)
                shop.salesAtFirstRefill = shop.paidSales;
        }

        private static bool SoldAfterRefill(ShopRoom shop) =>
            shop.salesAtFirstRefill >= 0 && shop.paidSales > shop.salesAtFirstRefill && shop.paidSales >= 2;

        private void Admit(GridWorld world, int due, double game)
        {
            int arrived = 0;
            int previousCount = world.Shops.Customers.Count;
            long started = Stopwatch.GetTimestamp();
            while (arrived < due && nextEntrance < GridResidentRoutineTrial.Floors * EntrancesPerFloor)
            {
                var entrance = new CellCoord(1 + nextEntrance % EntrancesPerFloor,
                    GridResidentRoutineTrial.FirstFloor + nextEntrance / EntrancesPerFloor);
                nextEntrance++;
                if (world.Shops.TryAdmit(entrance, 10, 1)) arrived++;
            }
            double commandMs = (Stopwatch.GetTimestamp() - started) * 1000.0 / Stopwatch.Frequency;
            Results.arrivalTiming.RecordCommand(commandMs, arrived);
            for (int i = previousCount; i < world.Shops.Customers.Count; i++)
            {
                string shelf = world.Shops.Customers[i].ShelfId;
                if (shelf == Results.west.shelf) Results.west.admissions++;
                else if (shelf == Results.east.shelf) Results.east.admissions++;
                else throw new InvalidOperationException("Admitted shopper has no market shelf: " + shelf);
            }
            if (arrived != due)
                throw new InvalidOperationException($"Only {world.Shops.TotalAdmitted} of {Visitors} distinct visitor arrivals could reach the shop.");
            if (!paced)
            {
                Results.batchAdmissionUnityFrame = UnityEngine.Time.frameCount;
                Results.batchAdmissionCommandMs = commandMs;
            }
            if (Results.firstAdmissionAt < 0) Results.firstAdmissionAt = game;
            Results.lastAdmissionAt = game;
            admittedLastFrame = true;
        }

        internal void ObserveCamera(GridWorldBehaviour host, GridFacilityView view)
        {
            var visitors = host.World.Shops.Customers;
            int population = visitors.Count;
            if (population <= largestSampledPopulation || (!paced && population != Visitors)) return;
            // Sample the stable population on a following render, outside the measured admission frame.
            if (lastCameraPopulation != population) { lastCameraPopulation = population; return; }
            if (view.DrawnCustomerCount != population) return;
            int visible = 0;
            for (int i = 0; i < population; i++)
            {
                var point = host.WorldCamera.WorldToViewportPoint(host.Coordinates.GetCellCenterWorld(visitors[i].Cell));
                if (point.z > 0 && point.x >= 0 && point.x <= 1 && point.y >= 0 && point.y <= 1) visible++;
            }
            largestSampledPopulation = population;
            Results.fullCrowdInCamera = Math.Max(Results.fullCrowdInCamera, visible);
        }

        private static void ReadSales(GridWorld world, ShopRoom shop)
        {
            if (!world.Shops.TryReadShopRoom(shop.checkout, out var room) ||
                room.CheckoutCount != 1 || room.ShelfCount != 1 || room.CashierCount != 1)
                throw new InvalidOperationException("Missing independent shelf, checkout or cashier at " + shop.checkout);
            shop.paidSales = room.CompletedSales;
            shop.revenue = room.Revenue;
        }

        internal IEnumerable<string> Complete(GridWorld world)
        {
            var shops = world.Shops;
            Results.arrivalTiming.Finish();
            Results.fullPeacefulCrowd.Finish();
            Results.evacuation.Finish();
            Results.admitted = shops.TotalAdmitted;
            Results.exited = shops.TotalExited;
            Results.paidSales = shops.CompletedSales;
            Results.returnedUnits = shops.ReturnedUnits;
            Results.revenue = shops.Revenue;
            foreach (var shop in new[] { Results.west, Results.east })
            {
                if (!world.Facilities.TryGetSnapshot(shop.shelf, out var shelf))
                { yield return "The shop shelf disappeared: " + shop.shelf; continue; }
                shop.finalStock = shelf.Inventory.Count(Goods);
                shop.receivedUnits = shop.finalStock + shop.paidSales + shop.unpaidAtEvacuation - shop.initialStock;
                if (restock && (!SoldAfterRefill(shop) || shop.receivedUnits <= shop.stockAtOpening ||
                    shop.finalStock > world.Facilities.RequestedStock(shop.shelf, Goods)))
                    yield return "Missing physical replenishment and subsequent sale at " + shop.checkout;
                if (shop.admissions <= 0 || shop.paidSales <= 0 || shop.revenue != 3L * shop.paidSales ||
                    (!restock && shop.initialStock - shop.finalStock < shop.paidSales))
                    yield return "Missing arrivals, sales or stock at " + shop.checkout;
            }
            Results.finalStock = Results.west.finalStock + Results.east.finalStock;
            if (restock)
            {
                foreach (var supply in world.Construction.SupplySnapshots)
                    Results.remainingInSupplies += supply.Inventory.Count(Goods);
                foreach (var worker in world.Construction.Workforce.WorkerSnapshots)
                {
                    Results.remainingInBags += worker.Bag.Count(Goods);
                    Results.workerRestockedUnits += worker.RestockedUnits;
                }
                foreach (var pile in world.Construction.Ground.PileSnapshots)
                    Results.remainingOnGround += pile.Inventory.Count(Goods);
                if (Results.remainingInSupplies + Results.remainingInBags + Results.remainingOnGround +
                    Results.finalStock + Results.paidSales != Results.warehouseUnitsSupplied)
                    yield return "Warehouse shipment, carried goods, shelves, ground and sales do not balance.";
                if (Results.workerRestockedUnits != Results.west.receivedUnits + Results.east.receivedUnits)
                    yield return "Physical worker deliveries disagree with goods received by the two shops.";
            }
            if (Results.west.admissions + Results.east.admissions != Results.admitted ||
                Results.west.paidSales + Results.east.paidSales != Results.paidSales ||
                Results.west.revenue + Results.east.revenue != Results.revenue)
                yield return "The two showrooms must account for all admissions and receipts.";
            if (Results.enrolledAtOpening != GridCrowdConstructionTrial.WorkerCount ||
                Results.peakCustomers <= 0 || Results.peakDrawnCustomers != Results.peakCustomers ||
                Results.fullCrowdInCamera != Results.peakCustomers)
                yield return "The shop must render its observed peak customer population alongside 100 enrolled residents.";
            if (!paced && (Results.peakCustomers != Visitors || Results.fullPeacefulCrowd.frames == 0))
                yield return "The batch run must render all 200 customers together.";
            if (paced && Results.lastAdmissionAt <= Results.firstAdmissionAt)
                yield return "The paced run must admit customers over multiple game steps.";
            if (!ReadyForRaid || Results.admitted != Visitors || Results.exited != Visitors || shops.Customers.Count != 0 ||
                Results.paidSales <= 0 || Results.returnedUnits <= 0 || Results.revenue != 3 * Results.paidSales ||
                Results.west.unpaidAtEvacuation + Results.east.unpaidAtEvacuation != Results.returnedUnits ||
                (!restock && Results.finalStock + Results.paidSales + Results.returnedUnits != Results.initialStock))
                yield return "The shop must sell stock, recover unpaid baskets and evacuate everyone before the raid.";
        }
    }
}
#endif
