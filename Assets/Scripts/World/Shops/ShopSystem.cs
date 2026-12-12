using System;
using System.Collections.Generic;
using DungeonStory.World.Inventory;
using DungeonStory.World.Construction;
using DungeonStory.World.Navigation;
using DungeonStory.World.Environment;
using DungeonStory.World.Residents;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Industry
{
    public enum ShopPhase { ToShelf, Browsing, Picking, ToCheckout, Waiting, Paying, Leaving, ToDiningTable, AwaitingMeal, Eating, ToMealPickup }

    public readonly struct CustomerSnapshot
    {
        public int Id { get; }
        public string CharacterId { get; }
        public CellCoord Cell { get; }
        public CellCoord NextCell { get; }
        public float TravelFraction { get; }
        public float TravelLift { get; }
        public bool IsForcedMoving { get; }
        public double WalkingCellsPerSecond { get; }
        public float ArrivalOffsetX { get; }
        public ShopPhase Phase { get; }
        public float Progress { get; }
        public int Wallet { get; }
        public int BasketUnits { get; }
        public int PurchasedUnits { get; }
        public string ShelfId { get; }
        public string CheckoutId { get; }
        public string KitchenId { get; }
        public string TableId { get; }
        public string DiningSeatOwner { get; }
        public string MenuId { get; }
        public bool MealPrepared { get; }
        public bool CarryingMeal { get; }
        public string RestServiceId { get; }
        public bool IsResting { get; }
        public double RestElapsed { get; }
        public string ExperienceId { get; }
        public string ActivityLabel { get; }

        internal CustomerSnapshot(Shopper actor, double walkingCellsPerSecond)
        {
            IsForcedMoving=actor.Motion.Active;
            WalkingCellsPerSecond=walkingCellsPerSecond;
            ArrivalOffsetX = (float)actor.ArrivalOffset;
            Id = actor.Id; CharacterId = actor.CharacterId; Cell = actor.Cell; Phase = actor.Phase; Wallet = actor.Wallet;
            ShelfId = actor.Shelf; CheckoutId = actor.Checkout;
            KitchenId = actor.Dinner?.Kitchen.Id; TableId = actor.Dinner?.Table.Id;
            DiningSeatOwner = actor.Dinner?.Guest;
            MenuId = actor.Dinner?.Menu.Id; MealPrepared = actor.Dinner?.Prepared == true;
            CarryingMeal = actor.Dinner is { PortableBuffet: true, Prepared: true } meal &&
                meal.Phase != ShopPhase.Eating && meal.Dish?.Available(meal.Menu.Item) > 0;
            RestServiceId = actor.RestService; IsResting = actor.RestArrived; RestElapsed = actor.RestElapsed;
            ExperienceId = actor.Experience?.Id; ActivityLabel = actor.Experience?.Label;
            BasketUnits = actor.Basket.Count; PurchasedUnits = actor.Purchased;
            NextCell = actor.Cell;
            TravelFraction = 0; TravelLift = 0;
            if (actor.ArrivalOffset == 0 && (actor.PendingStep.HasValue || actor.Path != null && actor.Step < actor.Path.Steps.Count))
            {
                var step = actor.PendingStep ?? actor.Path.Steps[actor.Step];
                NextCell = step.To;
                double duration=actor.PendingStep.HasValue?actor.PendingDuration:actor.StepDuration;
                if (duration > 0)
                {
                    double progress = actor.PendingStep.HasValue?actor.PendingTravel/duration:actor.Travel/duration;
                    TravelFraction = (float)step.PositionFraction(progress);
                    TravelLift = (float)step.PositionLift(progress);
                }
            }
            if(actor.Motion.Active)
            {
                NextCell=new CellCoord(Cell.X+Math.Sign(actor.Motion.View.X-Cell.X),Cell.Y);
                TravelFraction=(float)Math.Abs(actor.Motion.View.X-Cell.X);TravelLift=(float)(actor.Motion.View.Y-Cell.Y);
            }
            Progress = actor.Duration > 0 ? (float)Math.Clamp(actor.Elapsed / actor.Duration, 0, 1) : 0;
        }
    }

    internal readonly struct ShopLine
    {
        internal readonly string Shelf, Item;
        internal readonly int Price;
        internal readonly CellCoord Origin;
        internal readonly bool ReturnOnly;
        internal readonly StockInventory Stock;
        internal ShopLine(string shelf, string item, int price, CellCoord origin, StockInventory stock, bool returnOnly = false)
        { Shelf = shelf; Item = item; Price = price; Origin = origin; Stock = stock; ReturnOnly = returnOnly; }
    }

    internal sealed class Shopper
    {
        internal ShopSystem.CustomerActionContext ActionContext;
        // Rebuilt from the provider; only a route/presentation cache, never a saved session.
        internal CustomerExperience? Experience;
        internal bool CombatSteeringActive;
        internal CellCoord? CombatSteeringGoal;
        internal readonly ForcedMotionState Motion=new();
        internal DiningOrder Dinner;
        internal IVisitingIntakeSession Intake;
        internal Func<CellCoord, long?> IntakeRouteCost;
        internal string RestActivity, RestService, RestSupply;
        internal CellCoord RestCell;
        internal double RestElapsed;
        internal bool RestArrived;
        internal int Id, Wallet, MaxItems, NonCarriedPurchases;
        internal readonly List<string> BoughtItems = new();
        internal StockInventory Purchases;
        internal int Purchased => NonCarriedPurchases + BoughtItems.Count;
        internal CellCoord Cell, Entry;
        internal ShopPhase Phase;
        internal string CharacterId, Shelf, Checkout;
        internal double Elapsed, Duration, Travel, StepDuration, RescueRetry;
        internal ItemHandlingPause Handling;
        internal double ArrivalOffset;
        internal long Ticket, LastCheckoutSearch = -1, CheckedLayout = -1;
        internal readonly List<ShopLine> Basket = new();
        private PathResult path;
        internal TraversalStep? PendingStep;
        internal double PendingTravel,PendingDuration;
        internal PathResult Path
        {
            get=>path;
            set
            {
                if(!PendingStep.HasValue && path!=null && Step<path.Steps.Count && Travel>0)
                {PendingStep=path.Steps[Step];PendingTravel=Travel;PendingDuration=StepDuration;}
                path=value;
            }
        }
        internal void ClearPathAfterStep()
        {path=null;Step=0;Travel=StepDuration=0;}
        internal void TransferToExternalMovement()
        {PendingStep=null;PendingTravel=PendingDuration=0;ClearPathAfterStep();}
        internal TraversalPolicy MovementPolicy;
        internal int Step;
        internal int Due { get { int due = 0; foreach (var line in Basket) due += line.Price; return due; } }
        internal void Transition(ShopPhase phase, double duration = 0)
        {
            Path=null;
            Phase = phase; Duration = duration; Elapsed = Travel = StepDuration = 0; Step = 0;
        }
    }

    [DungeonStory.World.Loading.PrepareOnWorldLoad(nameof(TryAdmit), nameof(ChooseShelf), nameof(Approach), nameof(Route),
        nameof(RefreshLayout), nameof(Advance), nameof(StepCustomer))]
    public sealed partial class ShopSystem
    {
        private readonly WorldEntrance entrance;
        private Action<string, CellCoord, CellCoord> movedObservers;
        private Action<string, CellCoord, CellCoord>[] movedHandlers = Array.Empty<Action<string, CellCoord, CellCoord>>();
        private Action<Exception> movementError = error => System.Diagnostics.Trace.TraceError(error.ToString());
        public void BindMovementErrorReporter(Action<Exception> report) => movementError = report ?? throw new ArgumentNullException(nameof(report));
        public event Action<string, CellCoord, CellCoord> Moved
        {
            add { movedObservers += value; RefreshMovementObservers(); }
            remove { movedObservers -= value; RefreshMovementObservers(); }
        }
        private void RefreshMovementObservers() => movedHandlers = movedObservers == null ? Array.Empty<Action<string, CellCoord, CellCoord>>()
            : Array.ConvertAll(movedObservers.GetInvocationList(), value => (Action<string, CellCoord, CellCoord>)value);
        private void ReportMoved(string actor, CellCoord previous, CellCoord next)
        {
            var handlers = movedHandlers;
            foreach (var handler in handlers)
                try { handler(actor, previous, next); }
                catch (Exception error) { movementError(error); }
        }
        private const double PickingSeconds = .4;
        // Existing routes continue moving. Only uncached evacuation searches share this per-tick budget.
        private const long EvacuationSearchNodesPerTick = 256;
        private long evacuationStartNodes;
        private readonly IShopFacilities facilities;
        private readonly Spatial.Grid grid;
        private readonly RoomMap rooms;
        private ShopSalesLedger salesLedger = new();
        private long shopLayout;
        private readonly NavigationService navigation;
        private readonly Func<CellCoord, string, int, bool> tryDrop;
        private readonly Func<CellCoord, string, int, bool> canDrop;
        private readonly IVisitingPatrons characters;
        private readonly Func<string,bool> enrolled;
        private readonly Action<string,string,int> recordSale;
        private readonly Func<bool> hasRaiders;
        private readonly Func<string, CellCoord?> cookLocation;
        private readonly Action<string,string> recordKitchenUse;
        private readonly List<Shopper> customers = new();
        private readonly Dictionary<string,string> assignments = new();
        private readonly Dictionary<string,string> cashiers = new();
        private readonly Dictionary<string, CellCoord> present = new();
        private readonly Dictionary<string,Shopper> first = new();
        private readonly List<ShopStation> shelves = new();
        private readonly List<ShopStation> checkouts = new();
        private readonly Dictionary<(CellCoord, CellCoord, TraversalPolicy),PathResult> routes = new();
        private readonly Dictionary<(CellCoord, bool, TraversalPolicy), int> requestsPerAnchor = new();
        private readonly Dictionary<(CellCoord, bool, TraversalPolicy), NavigationRoutes> sharedRoutes = new();
        private readonly TraversalPolicy walking;
        private readonly Func<string, TraversalPolicy> staffMovement;
        private readonly Func<BoundaryCoord,bool> openDoor;
        private Func<bool> admissionPermit;
        public bool CanAdmitNewCustomers=>admissionPermit==null || admissionPermit();
        internal void ConfigureAdmission(Func<bool> permit)
        {
            if(permit==null)throw new ArgumentNullException(nameof(permit));
            if(admissionPermit!=null || TotalAdmitted!=0)throw new InvalidOperationException("Configure admission before visits begin.");
            admissionPermit=permit;
        }
        internal bool IntersectsBoundaries(in BoundaryBodyQuery query)
        {
            foreach(var actor in customers)
            {
                int height=CustomerPolicy(actor).StandingHeightCells;
                if(actor.Motion.Active)
                {
                    var motion=actor.Motion.View;
                    if(query.IntersectsBody(motion.X,motion.Y,height))return true;
                    continue;
                }
                var view=new CustomerSnapshot(actor,characters.Walking(actor.CharacterId)*100/walking.WalkCost);
                if(view.TravelFraction>0 && query.IntersectsBodyMovement(view.Cell,view.NextCell,height))return true;
                double x=view.Cell.X+(view.NextCell.X-view.Cell.X)*view.TravelFraction+view.ArrivalOffsetX;
                double y=view.Cell.Y+(view.NextCell.Y-view.Cell.Y)*view.TravelFraction+view.TravelLift;
                if(query.IntersectsBody(x,y,height))return true;
            }
            return false;
        }
        private long layout = -1, terrain = -1, links = -1, nextTicket;
        public IReadOnlyList<CustomerSnapshot> Customers { get; }
        public int TotalAdmitted { get; private set; }
        public int TotalExited { get; private set; }
        public int TotalRecruited { get; private set; }
        public int CompletedSales => salesLedger.CompletedSales;
        public long ReturnedUnits { get; private set; }
        public long Revenue => salesLedger.Revenue;
        public long Revision { get; private set; }
        public bool IsEvacuating { get; private set; }

        private readonly IShopPerformance performance;
        private readonly Func<string, bool> holdsOtherStation;
        private readonly Func<string, bool> canWork, conversing;
        private bool CanStaff(string id) => id != null && (canWork == null || canWork(id));
        internal bool HasStaffAssignment(string residentId) => residentId != null &&
            (cooks.ContainsKey(residentId) || assignments.ContainsKey(residentId));

        internal ShopSystem(IShopFacilities facilities, Spatial.Grid grid, RoomMap rooms, NavigationService navigation,
            Func<CellCoord, string, int, bool> tryDrop, Func<string,bool> enrolled, Action<string,string,int> recordSale, Func<bool> hasRaiders, Func<string, CellCoord?> cookLocation, Action<string,string> recordKitchenUse,
            IVisitingPatrons characters, Func<CellCoord, string, int, bool> canDrop,
            IShopPerformance performance, Func<CellCoord, string, int, StockReservation, bool> dropStock,
            Action<StockInventory, Func<CellCoord?>, SavedStockLot[]> bindStorage,
            Func<string, bool> holdsOtherStation, Func<string, bool> canWork, Func<string, bool> conversing,
            Func<string, InventoryAllowance?> purchaseAllowance, Func<string, StockInventory, bool> receivePurchases,
            Func<string, IReadOnlyList<string>, int?> selectStaffTarget, Func<BoundaryCoord,bool> openDoor, WorldEntrance entrance,
            Func<string, TraversalPolicy> staffMovement)
        {
            this.entrance = entrance;
            this.staffMovement = staffMovement;
            this.performance = performance ?? throw new ArgumentNullException(nameof(performance));
            this.selectStaffTarget = selectStaffTarget;
            this.openDoor=openDoor;
            walking=new TraversalPolicy(canOpenDoors:openDoor!=null,canSwim:true,walkCost:40);
            this.dropStock = dropStock ?? throw new ArgumentNullException(nameof(dropStock));
            this.bindStorage = bindStorage;
            this.purchaseAllowance = purchaseAllowance; this.receivePurchases = receivePurchases;
            this.holdsOtherStation = holdsOtherStation;
            this.canWork = canWork; this.conversing = conversing;
            this.rooms = rooms; this.facilities = facilities ?? throw new ArgumentNullException(nameof(facilities)); this.grid = grid; this.navigation = navigation; this.tryDrop = tryDrop;
            this.characters = characters ?? throw new ArgumentNullException(nameof(characters));
            this.canDrop = canDrop ?? throw new ArgumentNullException(nameof(canDrop));
            this.enrolled = enrolled; this.recordSale = recordSale; this.hasRaiders = hasRaiders;
            this.cookLocation = cookLocation; this.recordKitchenUse = recordKitchenUse;
            Customers = new SnapshotList<Shopper, CustomerSnapshot>(customers, c => new CustomerSnapshot(c,characters.Walking(c.CharacterId)*100/walking.WalkCost));
        }

        public bool TryAssignCashier(string checkoutId, string enrolledResidentId) =>
            CanStaff(enrolledResidentId) && TryBindCashier(checkoutId, enrolledResidentId);

        private bool TryBindCashier(string checkoutId, string enrolledResidentId)
        {
            RefreshLayout();
            RefreshStaff();
            if (string.IsNullOrEmpty(enrolledResidentId) || !enrolled(enrolledResidentId) || holdsOtherStation?.Invoke(enrolledResidentId) == true ||
                !Station(checkoutId, ShopStationKind.Checkout, out var checkout) || cooks.ContainsKey(enrolledResidentId)) return false;
            checkoutId = checkout.Id;
            if (cashiers.TryGetValue(checkoutId, out var current))
                return current == enrolledResidentId && TryPinAutomaticStaff(current);
            if (assignments.ContainsKey(enrolledResidentId)) return false;
            BindCheckout(checkoutId, enrolledResidentId);
            return true;
        }

        public bool TryReadCashier(string residentId, out string checkoutId, out bool scanning)
        {
            scanning = false;
            if (residentId == null || !assignments.TryGetValue(residentId, out checkoutId)) { checkoutId = null; return false; }
            if (!Station(checkoutId, ShopStationKind.Checkout, out var node) || !CashierAt(node)) return false;
            scanning = first.TryGetValue(checkoutId, out var current) && current.Phase == ShopPhase.Paying;
            return true;
        }

        internal bool TryGetAssignedStation(string residentId, out string facilityId)
        {
            facilityId = null;
            if (residentId == null) return false;
            if (cooks.TryGetValue(residentId, out var kitchen))
            {
                return TryGetKitchenTarget(kitchen, out facilityId);
            }
            return !IsEvacuating && assignments.TryGetValue(residentId, out facilityId) && HasCheckoutDemand(facilityId) &&
                Station(facilityId, ShopStationKind.Checkout, out _);
        }

        internal void ReportPresence(string residentId, string facilityId, CellCoord? stand)
        {
            if (cooks.TryGetValue(residentId, out var kitchen))
            {
                if (stand.HasValue) { kitchen.StationId = facilityId; kitchen.Stand = stand; }
                else if (kitchen.StationId == facilityId) kitchen.Stand = null;
                return;
            }
            if (!assignments.TryGetValue(residentId, out var assigned) || facilityId != assigned) return;
            if (!stand.HasValue)
            {
                if (present.Remove(assigned)) Revision++;
                return;
            }
            if (present.TryGetValue(assigned, out var previous) && previous == stand.Value) return;
            present[assigned] = stand.Value; Revision++;
        }

        public bool CanConverseWith(string character)
        {
            if (IsEvacuating || character == null || characters.IsDowned(character)) return false;
            foreach (var customer in customers) if (customer.CharacterId == character) return customer.ArrivalOffset == 0;
            return false;
        }

        public bool TryAdmit(CellCoord entry, int wallet, int maxItems = 3)
        {
            if (!TryResolveEntrance(entry, out entry)) return false;
            if (IsEvacuating || wallet < 0 || maxItems <= 0 || TotalAdmitted == int.MaxValue ||
                !navigation.CanOccupy(entry, walking)) return false;
            RefreshLayout();
            return TryAdmitForPurchase(entry, wallet, maxItems, null, null);
        }

        public bool TryAdmitTraveller(string identity, CellCoord entry, int wallet, int maxItems)
        {
            if (!TryResolveEntrance(entry, out entry)) return false;
            if (string.IsNullOrWhiteSpace(identity) || IsEvacuating || wallet < 0 || maxItems <= 0 || TotalAdmitted == int.MaxValue ||
                !navigation.CanOccupy(entry, walking)) return false;
            foreach (var customer in customers) if (customer.CharacterId == identity) return false;
            RefreshLayout();
            return TryAdmitForPurchase(entry, wallet, maxItems, null, null, identity);
        }

        public bool TryResolveEntrance(CellCoord hint, out CellCoord entry)
        {
            if (entrance != null) return entrance.TryResolve(hint, walking, out entry);
            entry = hint;
            return navigation.CanOccupy(entry, walking);
        }

        private bool TryAdmitForPurchase(CellCoord entry, int wallet, int maxItems, ShopStation kitchen, string menu, string traveller = null)
        {
            if(!CanAdmitNewCustomers)return false;
            int serial = TotalAdmitted + 1;
            var shopper = new Shopper { Entry = entry, Cell = entry, Wallet = wallet, MaxItems = maxItems, MovementPolicy = walking };
            // Check for an available offer before admitting a visitor or advancing their patronage history.
            // Travellers still belong to Travel here; expose their visitor identity only after transfer succeeds.
            if (!ChooseOffer(shopper, serial, wallet, kitchen, menu))
            {
#if UNITY_EDITOR || DUNGEONSTORY_GRID_RENDERED_QA
                admissionDiagnostics.OfferRejected++;
#endif
                return false;
            }
            try { shopper.CharacterId = traveller == null ? characters.Arrive(serial, () => shopper.Cell) :
                characters.ReceiveTraveller(traveller, () => shopper.Cell) ? traveller : null; }
            finally { if (string.IsNullOrWhiteSpace(shopper.CharacterId)) ReleaseInitialDinner(shopper); }
            if (string.IsNullOrWhiteSpace(shopper.CharacterId))
            {
#if UNITY_EDITOR || DUNGEONSTORY_GRID_RENDERED_QA
                admissionDiagnostics.ArrivalRejected++;
#endif
                return false;
            }

            int budget = PurchaseBudget(shopper);
            if (budget < wallet)
            {
                ReleaseInitialDinner(shopper);
                shopper.MaxItems = maxItems;
                shopper.Shelf = null;
                shopper.Transition(ShopPhase.Leaving);
                ChooseOffer(shopper, serial, budget, kitchen, menu);
            }
            if (shopper.Dinner != null)
            {
                if (!characters.TrySelectServing(shopper.CharacterId, shopper.Dinner.Menu.Item, false, out var servingActivity))
                {
#if UNITY_EDITOR || DUNGEONSTORY_GRID_RENDERED_QA
                    admissionDiagnostics.ServingRejected++;
#endif
                    ReleaseInitialDinner(shopper);
                    characters.Depart(shopper.CharacterId);
                    return false;
                }
                shopper.Dinner.ServingActivity = servingActivity;
            }
            shopper.Id = TotalAdmitted = serial;
            shopper.ArrivalOffset = entrance == null ? 0 : WorldEntrance.StartOffset(entry);
            shopper.Purchases = CreateVisitorStock(shopper, shopper.MaxItems);
            customers.Add(shopper);
#if UNITY_EDITOR || DUNGEONSTORY_GRID_RENDERED_QA
            admissionDiagnostics.Successes++;
#endif
            Revision++;
            return true;
        }

        private bool ChooseOffer(Shopper shopper, int serial, int budget, ShopStation kitchen, string menu)
        {
            bool retail = kitchen == null && ChooseShelf(shopper, budget);
            if (kitchens.Count == 0 || !TryBookDinner(GuestSeat(serial), shopper.Entry, budget, kitchen, menu,
                shopper.Path?.Cost ?? long.MaxValue, null, null, out var order, out var path, customerPolicy: CustomerPolicy(shopper))) return retail;
            shopper.Dinner = order;
            shopper.MaxItems = 1;
            shopper.Shelf = null;
            shopper.Transition(order.Phase);
            shopper.Path = path;
            return true;
        }

        private void ReleaseInitialDinner(Shopper shopper)
        {
            if (shopper.Dinner == null) return;
            shopper.Dinner.Reservation.Release();
            CloseOrder(shopper.Dinner);
            shopper.Dinner = null;
        }

        private int PurchaseBudget(Shopper actor) =>
            (int)(actor.Wallet * Math.Clamp(performance.SpendingFraction(actor.CharacterId), 0d, 1d));

        internal bool TryPrepareRecruitment(string characterId, out Action settle, out string reason)
        {
            settle = null;
            reason = "This customer is no longer visiting.";
            if (string.IsNullOrEmpty(characterId)) return false;
            for (int i = 0; i < customers.Count; i++)
            {
                var shopper = customers[i];
                if (shopper.CharacterId != characterId) continue;
                var dinner = shopper.Dinner;
                Dictionary<(CellCoord cell, string item), int> returns = null;
                foreach (var line in shopper.Basket) AddReturn(shopper.Cell, line.Item);
                foreach (var item in shopper.BoughtItems) AddReturn(shopper.Cell, item);
                if (dinner?.Prepared == true) AddReturn(ReturnCell(dinner, shopper.Cell), dinner.Menu.Item);
                if (returns != null)
                    foreach (var entry in returns)
                        if (!canDrop(entry.Key.cell, entry.Key.item, entry.Value))
                        { reason = $"No space for {entry.Value} {entry.Key.item} at {entry.Key.cell}."; return false; }
                settle = () =>
                {
                    if (i >= customers.Count || customers[i] != shopper)
                        throw new InvalidOperationException("The customer recruitment is no longer current.");
                    if (!ReturnUnpaidBasket(shopper) || dinner?.Prepared == true && !ReturnCustomerMeal(shopper, false) || !DropVisitorPurchases(shopper))
                        throw new InvalidOperationException("Customer return space changed during recruitment.");
                    ReturnedUnits += dinner?.Prepared == true && !dinner.Paid ? 1 : 0;
                    if (dinner != null)
                    {
                        if (!dinner.Prepared) dinner.Reservation.Release();
                        CloseOrder(dinner);
                    }
                    if (shopper.Checkout != null && first.TryGetValue(shopper.Checkout, out var head) && head == shopper)
                        first.Remove(shopper.Checkout);
                    CancelCustomerRest(shopper);
                    CancelCustomerIntake(shopper);
                    CancelCustomerExperience(shopper);
                    RetireVisitorStock(shopper.Purchases);
                    customers.RemoveAt(i);
                    if (shopper.Checkout != null) RefreshCheckoutOffers();
                    TotalRecruited++;
                    Revision++;
                };
                reason = null;
                return true;

                void AddReturn(CellCoord cell, string item)
                {
                    // Individual returns use the same world's loose-instance container, not counted pile capacity.
                    if (merchandiseInstances?.IsIndividualProduct(item) == true) return;
                    returns ??= new();
                    returns.TryGetValue((cell, item), out int units);
                    returns[(cell, item)] = units + 1;
                }
            }
            return false;
        }

        public void BeginEvacuation()
        {
            IsEvacuating = true;
            foreach (var customer in customers)
            { CancelCustomerExperience(customer); CancelCustomerIntake(customer); }
            Revision++;
        }
        public bool TryReopen()
        {
            if (hasRaiders() || (IsEvacuating && customers.Count > 0)) return false;
            IsEvacuating = false;
            Revision++;
            return true;
        }

        private bool Station(string id, ShopStationKind kind, out ShopStation node)
        {
            return ShopStation.TryResolve(facilities, id, kind, out node);
        }

        private string CanonicalStation(string id, ShopStationKind kind) =>
            Station(id, kind, out var station) ? station.Id : EmptyToNull(id);

        internal void SynchronizeFacilities(Action<string> cancelResidentMeal)
        {
            if (cancelResidentMeal == null) throw new ArgumentNullException(nameof(cancelResidentMeal));
            RefreshLayout();
            RefreshStaff();
            foreach (var customer in customers)
                if (customer.RestService != null &&
                    (!characters.TryReadRestLocation(customer.RestService, out _) || !characters.HoldsRest(customer.CharacterId, customer.RestService)))
                    CancelCustomerRest(customer);
            List<string> displaced = null;
            foreach (var pair in residentMeals)
                if (!Live(pair.Value.Kitchen) || !Live(pair.Value.Table)) (displaced ??= new()).Add(pair.Key);
            if (displaced == null) return;
            foreach (var resident in displaced)
            {
                CancelResidentMeal(resident);
                cancelResidentMeal(resident);
            }
        }

        private void RefreshLayout()
        {
            if (terrain != grid.Revision || links != navigation.GetTraversalRevision(walking))
            {
                shopLayout++;
                routes.Clear(); requestsPerAnchor.Clear(); sharedRoutes.Clear(); terrain = grid.Revision; links = navigation.GetTraversalRevision(walking);
                foreach (var actor in customers)
                {
                    if (actor.Path == null || actor.Step >= actor.Path.Steps.Count) continue;
                    // Candidate costs use the new world state. An admitted step keeps its progress
                    // while the shared traversal rule refreshes its current validity and physical time.
                    double fraction=actor.StepDuration>0?actor.Travel/actor.StepDuration:0;
                    if (!TraversalProgress.TryReadDuration(navigation, actor.Path.Steps[actor.Step], CustomerPolicy(actor),
                        ref actor.StepDuration, refreshDuration: true))
                    { actor.Path = null; actor.Step = 0; actor.Travel = actor.StepDuration = 0; }
                    else actor.Travel=fraction*actor.StepDuration;
                }
            }
            if (layout == facilities.LayoutRevision) return;
            shopLayout++;
            salesLedger.ForgetRemovedTills(facilities);
            RefreshKitchens();
            diningTables.Clear();
            shelves.Clear();
            checkouts.Clear();
            foreach (var facility in facilities.Stations)
                if (facility.Kind == ShopStationKind.Shelf) shelves.Add(facility);
                else if (facility.Kind == ShopStationKind.Checkout) checkouts.Add(facility);
                else if (facility.Kind == ShopStationKind.DiningTable) diningTables.Add(facility);
            layout = facilities.LayoutRevision;
        }

        private void RefreshStaff()
        {
            List<string> removed = null;
            foreach (var pair in assignments)
                if (!enrolled(pair.Key) || !Station(pair.Value, ShopStationKind.Checkout, out _)) (removed ??= new()).Add(pair.Key);
            if (removed != null) foreach (var id in removed)
                UnbindStaff(id);
        }

        public bool TryCopyMovementPath(string id, List<TraversalStep> destination)
        {
            if (destination == null) throw new ArgumentNullException(nameof(destination));
            destination.Clear();
            foreach (var person in customers)
                if (person.CharacterId == id)
                {
                    // A changed goal must first finish the already-started step.
                    if (person.PendingStep.HasValue) destination.Add(person.PendingStep.Value);
                    else if (person.Path != null)
                        for (int i = person.Step; i < person.Path.Steps.Count; i++) destination.Add(person.Path.Steps[i]);
                    return true;
                }
            return false;
        }

        public bool TryReadTraversalPolicy(string id, out TraversalPolicy policy)
        {
            foreach (var person in customers)
                if (person.CharacterId == id) { policy = CustomerPolicy(person); return true; }
            policy = null; return false;
        }

        private TraversalPolicy CustomerPolicy(Shopper actor) => actor.CharacterId == null ? walking :
            walking.ForMobility(walking.CanSwim && !CanCarryPurchase(actor) ? 0 : characters.Walking(actor.CharacterId));

        private void RefreshCustomerPolicy(Shopper actor)
        {
            var policy = CustomerPolicy(actor);
            if (ReferenceEquals(actor.MovementPolicy, policy)) return;
            actor.MovementPolicy = policy;
            actor.Path = null; actor.Step = 0; actor.Travel = actor.StepDuration = 0;
            actor.LastCheckoutSearch = actor.CheckedLayout = -1;
        }

        private PathResult Route(CellCoord start, CellCoord end, bool towardAnchor, TraversalPolicy policy)
        {
            if (!routes.TryGetValue((start,end,policy), out var route))
            {
                if (IsEvacuating && !towardAnchor &&
                    navigation.ExpandedNodes - evacuationStartNodes >= EvacuationSearchNodesPerTick)
                    return null;

                var anchor = towardAnchor ? end : start;
                var key = (anchor, towardAnchor, policy);
                if (!sharedRoutes.TryGetValue(key, out var shared))
                {
                    requestsPerAnchor.TryGetValue(key, out int trips);
                    // Unique destinations share the departure tree. Unique origins share the arrival tree.
                    if (trips == 4 && sharedRoutes.Count < 16 && !(IsEvacuating && !towardAnchor))
                    {
                        shared = navigation.MapRoutes(anchor, policy, towardAnchor);
                        sharedRoutes.Add(key, shared);
                    }
                    if (trips < 4) requestsPerAnchor[key] = trips + 1;
                }
                route = shared == null ? navigation.FindPath(start,end,policy) : shared.PathToOrFrom(towardAnchor ? start : end);
                if (routes.Count >= Math.Max(256, grid.CellCount * 2)) routes.Clear();
                routes.Add((start,end,policy),route);
            }
            return route.Status == PathStatus.Success ? route : null;
        }

        private PathResult Approach(CellCoord start, ShopStation station, TraversalPolicy policy)
        {
            var area = station.Area;
            PathResult best = null;
            for (int i = 0; i < area.GetStandCount(policy); i++)
            {
                var stand = area.Stand(i, policy);
                if (!rooms.AreInSameRoom(stand, station.Cell) || !area.AccessibleFrom(navigation,policy,i,stand)) continue;
                var option = Route(start,stand,true,policy);
                if (option != null && (best == null || option.Cost < best.Cost)) best = option;
            }
            return best;
        }

        private bool ChooseShelf(Shopper actor, int budget)
        {
            PathResult best = null; ShopStation chosen = null;
            int remaining = budget - actor.Due;
            if (actor.Purchased + actor.Basket.Count >= actor.MaxItems) return false;
            foreach (var node in shelves)
            {
                var offer = node;
                if (!CanShopAt(actor, node) || offer.UnitPrice > remaining || !facilities.HasStock(node) || !CanCarryPurchase(actor, offer.Item)) continue;
                bool visited = false;
                foreach (var line in actor.Basket) if (line.Shelf == node.Id) { visited = true; break; }
                if (visited) continue;
                var path = Approach(actor.Cell,node,CustomerPolicy(actor));
                if (path != null && (best == null || path.Cost < best.Cost)) { best = path; chosen = node; }
            }
            if (chosen == null) return false;
            actor.Transition(ShopPhase.ToShelf); actor.Shelf = chosen.Id; actor.Path = best;
            return true;
        }

        private bool CanShopAt(Shopper actor, ShopStation shelf) =>
            actor.Basket.Count == 0 || rooms.AreInSameRoom(actor.Basket[0].Origin, shelf.Cell);

        private bool CashierAt(ShopStation till) =>
            present.TryGetValue(till.Id, out var cell) && AtStation(cell, till);

        private bool CanSettleLine(ShopLine line, ShopStation till) =>
            !line.ReturnOnly && line.Stock.ProductAvailable(line.Item) > 0 && rooms.AreInSameRoom(line.Origin, till.Cell);

        private bool CanCharge(Shopper actor, ShopStation checkout)
        {
            if (actor.Dinner is { PortableBuffet: true, Paid: false } meal)
                return meal.Prepared && meal.Price > 0 && meal.Dish?.Available(meal.Menu.Item) > 0 &&
                    rooms.AreServiceConnected(meal.Kitchen.Cell, checkout.Cell);
            foreach (var line in actor.Basket)
                if (CanSettleLine(line, checkout)) return true;
            return false;
        }

        private bool AtStation(CellCoord cell, ShopStation station, TraversalPolicy policy = null) =>
            rooms.AreInSameRoom(cell, station.Cell) && station.Area
                .CanInteract(navigation, policy ?? walking, cell);

        private void ChooseCheckout(Shopper actor)
        {
            PathResult best = null; string chosen = null;
            foreach (var node in checkouts)
            {
                if (!CanCharge(actor, node)) continue;
                var path = Approach(actor.Cell,node,CustomerPolicy(actor));
                if (path != null && (best == null || path.Cost < best.Cost)) { best = path; chosen = node.Id; }
            }
            actor.Transition(ShopPhase.ToCheckout);
            actor.Checkout = chosen; actor.Path = best; actor.Ticket = 0;
            actor.LastCheckoutSearch = shopLayout;
        }

        private void FinishBrowsing(Shopper actor)
        {
            if (ChooseShelf(actor, PurchaseBudget(actor))) return;
            if (actor.Basket.Count > 0) { ChooseCheckout(actor); return; }
            actor.Transition(ShopPhase.Leaving);
        }

        private void CompletePayment(Shopper actor, ShopStation till)
        {
            if (actor.Dinner is { PortableBuffet: true, Paid: false } meal)
            {
                if (!CanCharge(actor, till) || meal.Price > actor.Wallet)
                {
                    PrepareCustomerDeparture(actor);
                    actor.Checkout = null; actor.Ticket = 0;
                    return;
                }
                var cashier = cashiers[till.Id];
                meal.Paid = true; actor.NonCarriedPurchases++;
                CompleteCustomerSale(actor, meal.Price, cashier, new[] { meal.Menu.Item }, till);
                actor.Checkout = null; actor.Ticket = 0;
                meal.Phase = ShopPhase.ToDiningTable;
                actor.Transition(ShopPhase.ToDiningTable);
                return;
            }
            int firstPurchase = actor.BoughtItems.Count;
            int amount = 0, units = 0;
            for (int i = actor.Basket.Count - 1; i >= 0; i--)
            {
                var line = actor.Basket[i];
                if (!CanSettleLine(line, till)) continue;
                if (!line.Stock.Transfers.TryTransferProductTo(actor.Purchases.Transfers, line.Item, 1)) continue;
                RetireVisitorStock(line.Stock);
                amount += line.Price;
                units++;
                actor.BoughtItems.Add(line.Item);
                actor.Basket.RemoveAt(i);
            }
            if (units > 0)
            {
                var cashier = cashiers[till.Id];
                CompleteCustomerSale(actor, amount, cashier, actor.BoughtItems.GetRange(firstPurchase, units), till);
            }
            if (actor.Basket.Count > 0) ChooseCheckout(actor);
            else actor.Transition(ShopPhase.Leaving);
        }

        private void CompleteCustomerSale(Shopper customer, int amount, string staff, IReadOnlyList<string> items, ShopStation till = null)
        {
            customer.Wallet -= amount;
            salesLedger.Record(amount, till);
            if (staff != null) recordSale(staff, customer.CharacterId, amount);
            characters.Served(customer.CharacterId, staff, items);
        }

        private bool OpenPassage(TraversalStep step, TraversalPolicy policy)
        {
            if(step.Kind!=TraversalKind.Walk || step.IsLedge || step.IsFall)return true;
            var door=grid.GetBoundary(step.WalkBoundary);
            if(door.Kind!=BoundaryKind.ClosedDoor)return true;
            return policy.CanOpenDoors && policy.CanPass(door) &&
                navigation.IsStepCurrent(step,policy) &&
                openDoor!=null && openDoor(step.WalkBoundary);
        }

        private bool Move(Shopper actor, double elapsed)
        {
            if (actor.Handling.IsHolding) return false;
            elapsed = actor.Handling.MovementSeconds(elapsed);
            RefreshCustomerPolicy(actor);
            if(actor.PendingStep.HasValue)
            {AdvancePendingStep(actor,elapsed);return false;}
            if (actor.Path == null) return false;
            while (actor.Step < actor.Path.Steps.Count)
            {
                var step = actor.Path.Steps[actor.Step];
                if (!OpenPassage(step, CustomerPolicy(actor))) return false;
                if (!TraversalProgress.TryReadDuration(navigation, step, CustomerPolicy(actor), ref actor.StepDuration))
                { actor.Path = null; actor.Step = 0; actor.Travel = actor.StepDuration = 0; return false; }
                double rate = step.UsesWalkingSpeed ? characters.Walking(actor.CharacterId) : 1;
                if (rate <= 0) return false;
                if (!TraversalProgress.Advance(actor.StepDuration, rate, ref actor.Travel, ref elapsed)) return false;
                var previous = actor.Cell; actor.Cell = step.To; actor.Step++; actor.Travel = actor.StepDuration = 0;
                if (previous != actor.Cell) ReportMoved(actor.CharacterId, previous, actor.Cell);
            }
            return true;
        }

        private MovementResult AdvancePendingStep(Shopper actor,double seconds)
        {
            if (actor.Handling.IsHolding) return MovementResult.Moving;
            seconds = actor.Handling.MovementSeconds(seconds);
            var step=actor.PendingStep.Value;
            if(!OpenPassage(step,CustomerPolicy(actor)))return MovementResult.Unreachable;
            double duration=actor.PendingDuration;
            double fraction=duration>0?actor.PendingTravel/duration:0;
            if(!TraversalProgress.TryReadDuration(navigation,step,CustomerPolicy(actor),ref duration,refreshDuration:true))
                return MovementResult.Unreachable;
            actor.PendingDuration=duration;actor.PendingTravel=fraction*duration;
            double rate=step.UsesWalkingSpeed?characters.Walking(actor.CharacterId):1;
            if(rate<=0)return MovementResult.Unreachable;
            if(!TraversalProgress.Advance(duration,rate,ref actor.PendingTravel,ref seconds))return MovementResult.Moving;
            var previous=actor.Cell;actor.Cell=step.To;
            actor.PendingStep=null;actor.PendingTravel=actor.PendingDuration=0;
            // Any replacement route was planned from the former logical origin.
            // Rebuild it from this actually reached cell on the following work tick.
            actor.ClearPathAfterStep();
            if(previous!=actor.Cell)ReportMoved(actor.CharacterId,previous,actor.Cell);
            return MovementResult.Arrived;
        }

        private void PrepareCustomerDeparture(Shopper actor)
        {
            CancelCustomerIntake(actor);
            CancelCustomerRest(actor);CancelCustomerExperience(actor);
            if(actor.Dinner is {} order)
            {
                ReturnCustomerMeal(actor, deferDrop:true);
                if(order.Prepared && !order.Paid)ReturnedUnits++;
                CloseOrder(order);actor.Dinner=null;
            }
            if(actor.Phase!=ShopPhase.Leaving)actor.Transition(ShopPhase.Leaving);
            ReturnUnpaidBasket(actor);
        }

        private Func<string,CellCoord,CellCoord?> combatDestination;
        public void BindCombatSteering(Func<string,CellCoord,CellCoord?> destination)
        {
            if(destination==null)throw new ArgumentNullException(nameof(destination));
            if(combatDestination!=null)throw new InvalidOperationException("Combat steering is already bound.");
            combatDestination=destination;
        }
        private bool ConsumeCombatSteering(Shopper actor,double seconds)
        {
            var goal=combatDestination?.Invoke(actor.CharacterId,actor.Cell);
            if(!goal.HasValue)
            {
                if(actor.CombatSteeringActive){actor.Path=null;actor.CombatSteeringActive=false;actor.CombatSteeringGoal=null;}
                return false;
            }
            if(!actor.CombatSteeringActive || actor.CombatSteeringGoal!=goal)
            {
                actor.Path=null;actor.Step=0;actor.Travel=actor.StepDuration=0;
                actor.CombatSteeringActive=true;actor.CombatSteeringGoal=goal;
            }
            if(goal.Value!=actor.Cell)
            {
                if(actor.PendingStep.HasValue){AdvancePendingStep(actor,seconds);return true;}
                if(actor.Path==null)
                {
                    var route=navigation.FindPath(actor.Cell,goal.Value,CustomerPolicy(actor));
                    if(route.Status==PathStatus.Success)actor.Path=route;
                }
                Move(actor,seconds);
            }
            return true;
        }
        private ForcedMotionProfile MotionProfile;
        private Action<string,double> MotionLanded;
        private Func<CellCoord,double> motionIceCoverage;
        public void ConfigureForcedMotion(ForcedMotionProfile profile,Action<string,double> landed,Func<CellCoord,double> iceCoverage=null)
        {
            if(profile==null || landed==null)throw new ArgumentNullException(profile==null?nameof(profile):nameof(landed));
            if(MotionProfile!=null)throw new InvalidOperationException("Forced motion is already configured.");
            MotionProfile=profile;MotionLanded=landed;motionIceCoverage=iceCoverage;
        }
        // Customer-held commerce stock is separate from the character's personal possessions.
        public bool TryReadCarriedMassGrams(string id,Func<string,int> itemMassGrams,out long grams)
        {
            if(itemMassGrams==null)throw new ArgumentNullException(nameof(itemMassGrams));
            grams=0;
            foreach(var actor in customers)
            {
                if(actor.CharacterId!=id)continue;
                grams=actor.Purchases?.ReadMassGrams(itemMassGrams)??0;
                foreach(var line in actor.Basket)grams=checked(grams+line.Stock.ReadMassGrams(itemMassGrams));
                if(actor.Dinner is {PortableBuffet:true,Prepared:true} meal && meal.Phase!=ShopPhase.Eating && meal.Dish?.Available(meal.Menu.Item)>0)
                    grams=checked(grams+meal.Dish.ReadMassGrams(itemMassGrams));
                return true;
            }
            return false;
        }
        public bool CanApplyImpulse(string id)
        {if(MotionProfile==null)return false;foreach(var actor in customers)if(actor.CharacterId==id)return actor.ArrivalOffset==0;return false;}
        public bool TryApplyImpulse(string id,double dx,double dy,double magnitude,double mass,double resistance)
        {
            if(!CanApplyImpulse(id))return false;
            foreach(var actor in customers)
            {
                if(actor.CharacterId!=id || actor.ArrivalOffset!=0)continue;
                var view=new CustomerSnapshot(actor,0);
                double x=actor.Cell.X+(view.NextCell.X-actor.Cell.X)*view.TravelFraction;
                double y=actor.Cell.Y+(view.NextCell.Y-actor.Cell.Y)*view.TravelFraction+view.TravelLift;
                if(!actor.Motion.TryApplyImpulse(dx,dy,magnitude,mass,resistance,x,y,MotionProfile,anchor=>{var previous=actor.Cell;actor.Cell=anchor;if(previous!=anchor)ReportMoved(actor.CharacterId,previous,anchor);} ))return false;
                actor.TransferToExternalMovement();return true;
            }
            return false;
        }
        public void DetachRemovedTraversalLink(string id)
        {
            if(MotionProfile==null||id==null)return;
            foreach(var link in navigation.Links)if(link.Id==id)return;
            foreach(var actor in customers)
            {
                var step=actor.PendingStep??(actor.Path!=null&&actor.Step<actor.Path.Steps.Count?actor.Path.Steps[actor.Step]:(TraversalStep?)null);
                if(actor.ArrivalOffset!=0||!step.HasValue||step.Value.Link?.Id!=id)continue;
                double duration=actor.PendingStep.HasValue?actor.PendingDuration:actor.StepDuration;
                double elapsed=actor.PendingStep.HasValue?actor.PendingTravel:actor.Travel;
                if(duration>0&&actor.Motion.TryDetachTraversal(step.Value,elapsed/duration,next=>
                    {var previous=actor.Cell;actor.Cell=next;if(previous!=next)ReportMoved(actor.CharacterId,previous,next);}))actor.TransferToExternalMovement();
            }
        }
        private bool AdvanceForcedMotion(Shopper actor,double seconds)
        {
            if(actor.ArrivalOffset!=0 || MotionProfile==null || !actor.Motion.Active && navigation.HasMotionSupport(actor.Cell,CustomerPolicy(actor)))return false;
            var view=new CustomerSnapshot(actor,0);
            double x=actor.Cell.X+(view.NextCell.X-actor.Cell.X)*view.TravelFraction;
            double y=actor.Cell.Y+(view.NextCell.Y-actor.Cell.Y)*view.TravelFraction+view.TravelLift;
            return actor.Motion.Advance(navigation,CustomerPolicy(actor),MotionProfile,actor.Cell,seconds,
                next=>{var previous=actor.Cell;actor.Cell=next;if(previous!=next)ReportMoved(actor.CharacterId,previous,next);},injury=>MotionLanded(actor.CharacterId,injury),x,y,motionIceCoverage);
        }
        public bool TryReadMotion(string id,out ForcedMotionView view)
        {foreach(var actor in customers)if(actor.CharacterId==id){view=actor.Motion.View;return true;}view=default;return false;}
        internal void Advance(double elapsed)
        {
            for (int i = pendingMealDrops.Count - 1; i >= 0; i--)
            {
                var drop = pendingMealDrops[i];
                if (DropDish(drop.stock, drop.cell, drop.item))
                {
                    if (drop.customer) ReturnedUnits++;
                    pendingMealDrops.RemoveAt(i);
                }
            }
            if (customers.Count == 0 && residentMeals.Count == 0 && buffets.Count == 0) return;
            RefreshLayout();
            foreach (var kitchen in buffets) AdvancePrepBatch(kitchen, elapsed);
            if (customers.Count == 0 && residentMeals.Count == 0) { RefreshWorkOffers(); return; }
            RefreshStaff();
            evacuationStartNodes = navigation.ExpandedNodes;
            RefreshCheckoutQueue();
            for (int i = customers.Count - 1; i >= 0; i--)
            {
                var actor = customers[i];
                actor.Handling.BeginStep(elapsed);
                double available = elapsed;
                characters.AdvanceNeeds(actor.CharacterId, elapsed, false);
                RefreshCustomerPolicy(actor);
                if(AdvanceForcedMotion(actor,elapsed))
                {actor.TransferToExternalMovement();continue;}
                if (characters.IsDowned(actor.CharacterId))
                {
                    CancelCustomerIntake(actor);
                    CancelCustomerRest(actor);
                    CancelCustomerExperience(actor);
                    if (!StepInjuredEvacuation(actor, elapsed)) continue;
                    DepartCustomer(i, actor);
                    continue;
                }
                if (actor.ArrivalOffset != 0)
                {
                    if (entrance.TryEnter(actor.Entry, CustomerPolicy(actor)))
                        WorldEntrance.Advance(ref actor.ArrivalOffset, characters.Walking(actor.CharacterId) * 100 / walking.WalkCost, ref available);
                    // Service work begins on the next tick; no movement time is credited twice.
                    continue;
                }
                if(ConsumeCombatSteering(actor,elapsed))continue;
                if (actor.RescueRetry != 0 || actor.Phase == ShopPhase.Leaving)
                    characters.EndEvacuationCarry(actor.CharacterId);
                actor.RescueRetry = 0;
                if (!IsEvacuating && conversing?.Invoke(actor.CharacterId) == true)
                { AdvanceAwayDinner(actor, elapsed); continue; }
                if(IsEvacuating && actor.PendingStep.HasValue)PrepareCustomerDeparture(actor);
                if(actor.PendingStep.HasValue)
                {
                    if(AdvancePendingStep(actor,elapsed)==MovementResult.Unreachable)PrepareCustomerDeparture(actor);
                    else if (!IsEvacuating && actor.Intake != null) AdvanceAwayDinner(actor, elapsed);
                    continue;
                }
                if (!IsEvacuating && StepCustomerIntake(actor, elapsed))
                { AdvanceAwayDinner(actor, elapsed); continue; }
                if (actor.Dinner != null)
                {
                    CancelCustomerExperience(actor);
                    StepDining(actor, elapsed);
                    continue;
                }
                if (IsEvacuating)
                {
                    CancelCustomerRest(actor);
                    CancelCustomerExperience(actor);
                    if (actor.Phase != ShopPhase.Leaving) actor.Transition(ShopPhase.Leaving);
                }
                else if (actor.RestService != null) { CancelCustomerExperience(actor); StepCustomerRest(actor, elapsed); continue; }
                else if (StepCustomerExperience(actor, elapsed)) continue;
                else if (actor.Basket.Count == 0 && !ChooseShoppingAction(actor)) continue;
                if (StepCustomer(actor, elapsed)) DepartCustomer(i, actor);
            }
            RefreshWorkOffers();
            Revision++;
        }

        private void DepartCustomer(int index, Shopper actor)
        {
            if (actor.Basket.Count != 0) throw new InvalidOperationException("A departing customer still owns unpaid merchandise.");
            if (receivePurchases != null && !receivePurchases(actor.CharacterId, actor.Purchases)) return;
            if (!TryRetireDepartingPurchases(actor)) return;
            CancelCustomerIntake(actor);
            CancelCustomerExperience(actor);
            customers.RemoveAt(index);
            characters.EndEvacuationCarry(actor.CharacterId);
            characters.Depart(actor.CharacterId);
            TotalExited++;
        }

        private bool StepInjuredEvacuation(Shopper actor, double seconds)
        {
            if (actor.Dinner is { } order)
            {
                ReturnCustomerMeal(actor, deferDrop: true);
                if (order.Prepared && !order.Paid) ReturnedUnits++;
                CloseOrder(order);
                actor.Dinner = null;
            }
            if (actor.Phase != ShopPhase.Leaving) actor.Transition(ShopPhase.Leaving);
            if (!ReturnUnpaidBasket(actor)) return false;
            if (actor.Cell == actor.Entry && !actor.PendingStep.HasValue) return true;
            actor.RescueRetry = Math.Max(0, actor.RescueRetry - seconds);
            if (actor.RescueRetry > 0) return false;
            var result = characters.EvacuateInjured(actor.CharacterId, actor.Entry, seconds, out var place);
            if(place!=actor.Cell || result==MovementResult.Arrived)actor.TransferToExternalMovement();
            actor.Cell = place;
            if (result is MovementResult.Unreachable or MovementResult.Interrupted) actor.RescueRetry = .5;
            return result == MovementResult.Arrived;
        }

        private bool ChooseShoppingAction(Shopper actor)
        {
            int serving = -1;
            string servingActivity = null;
            for (int i = 0; i < actor.BoughtItems.Count; i++)
                if (actor.Purchases.Available(actor.BoughtItems[i]) > 0 && characters.TrySelectServing(actor.CharacterId, actor.BoughtItems[i], true, out servingActivity))
                {
                    serving = i;
                    break;
                }
            actor.ActionContext ??= new CustomerActionContext(this, actor);
            return actor.ActionContext.Choose(serving, servingActivity);
        }

        private void RefreshCheckoutQueue()
        {
            first.Clear();
            foreach (var actor in customers)
                if ((actor.Phase == ShopPhase.Waiting || actor.Phase == ShopPhase.Paying) && actor.Checkout != null && !characters.IsDowned(actor.CharacterId) &&
                    (!first.TryGetValue(actor.Checkout,out var other) || actor.Ticket < other.Ticket)) first[actor.Checkout] = actor;
        }

        private bool ReturnUnpaidBasket(Shopper actor)
        {
            while (actor.Basket.Count > 0)
            {
                int last = actor.Basket.Count - 1;
                if (!DropVisitorLine(actor, actor.Basket[last])) return false;
                actor.Basket.RemoveAt(last);
                ReturnedUnits++;
            }
            return true;
        }

        private bool StepCustomer(Shopper actor, double elapsed)
        {
            if (actor.Phase == ShopPhase.Leaving)
            {
                if (!ReturnUnpaidBasket(actor)) return false;
                actor.Path ??= Route(actor.Cell, actor.Entry, towardAnchor: false, CustomerPolicy(actor));
                return Move(actor,elapsed);
            }
            // Saves from before item origins were recorded may contain goods from a demolished shelf.
            for (int i = actor.Basket.Count - 1; i >= 0; i--)
            {
                var line = actor.Basket[i];
                if (!line.ReturnOnly && line.Stock.ProductAvailable(line.Item) > 0) continue;
                if (!DropVisitorLine(actor, line)) return false;
                actor.Basket.RemoveAt(i); ReturnedUnits++;
            }
            bool shopping = actor.Phase <= ShopPhase.Picking;
            if (!shopping && actor.Basket.Count == 0 && actor.Dinner is not { PortableBuffet: true, Paid: false })
            { actor.Transition(ShopPhase.Leaving); return false; }
            if (actor.Checkout == null && !shopping && actor.LastCheckoutSearch == shopLayout) return false;
            bool layoutChanged = actor.CheckedLayout != shopLayout;
            actor.CheckedLayout = shopLayout;
            if (!Station(shopping ? actor.Shelf : actor.Checkout,
                shopping ? ShopStationKind.Shelf : ShopStationKind.Checkout, out var node) ||
                (layoutChanged && (shopping ? !CanShopAt(actor, node) : !CanCharge(actor, node))))
            {
                if (shopping) FinishBrowsing(actor); else ChooseCheckout(actor);
                return false;
            }
            if (layoutChanged)
            {
                bool travelling = actor.Phase == ShopPhase.ToShelf || actor.Phase == ShopPhase.ToCheckout;
                var path = actor.Path;
                var endpoint = path != null && path.Steps.Count > 0 ? path.Steps[path.Steps.Count - 1].To : actor.Cell;
                if ((!travelling || path != null) && !AtStation(endpoint, node, CustomerPolicy(actor)))
                    actor.Transition(shopping ? ShopPhase.ToShelf : ShopPhase.ToCheckout);
            }
            var spec = node;
            switch (actor.Phase)
            {
                case ShopPhase.ToShelf:
                case ShopPhase.ToCheckout:
                    actor.Path ??= Approach(actor.Cell,node,CustomerPolicy(actor));
                    if (actor.Path == null)
                    {
                        if (shopping) FinishBrowsing(actor); else ChooseCheckout(actor);
                        break;
                    }
                    if (Move(actor,elapsed))
                    {
                        if (shopping) actor.Transition(ShopPhase.Browsing,spec.ServiceSeconds);
                        else { actor.Transition(ShopPhase.Waiting); actor.Ticket = ++nextTicket; }
                    }
                    break;
                case ShopPhase.Browsing:
                    if ((actor.Elapsed += elapsed) + 1e-8 >= spec.ServiceSeconds) actor.Transition(ShopPhase.Picking,PickingSeconds);
                    break;
                case ShopPhase.Picking:
                    if ((actor.Elapsed += elapsed) + 1e-8 >= PickingSeconds)
                    {
                        if (spec.UnitPrice <= PurchaseBudget(actor) - actor.Due) PickVisitorItem(actor, node);
                        FinishBrowsing(actor);
                    }
                    break;
                case ShopPhase.Waiting:
                    if (first.TryGetValue(node.Id,out var next) && next == actor && CashierAt(node))
                        actor.Transition(ShopPhase.Paying,spec.ServiceSeconds);
                    break;
                case ShopPhase.Paying:
                    if (!first.TryGetValue(node.Id, out var head) || head != actor || !CashierAt(node)) break;
                    if ((actor.Elapsed += elapsed * performance.CheckoutRate(cashiers[node.Id])) + 1e-8 >= spec.ServiceSeconds)
                    {
                        CompletePayment(actor, node);
                    }
                    break;
            }
            return false;
        }
    }
}
