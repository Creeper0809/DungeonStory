using System;
using System.Collections.Generic;
using DungeonStory.World.Navigation;
using DungeonStory.World.Production;
using DungeonStory.World.Residents;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Industry
{
    public sealed class DiningMenu
    {
        public string Id { get; }
        public string Item { get; }
        public int Price { get; }
        internal double CookSeconds { get; }
        internal double EatSeconds { get; }
        public int BuffetTarget { get; }

        public DiningMenu(string id, string item, int price, double cookSeconds, double eatSeconds, int buffetTarget = 0)
        {
            if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(item) || price < 0 ||
                !double.IsFinite(cookSeconds) || cookSeconds <= 0 || !double.IsFinite(eatSeconds) || eatSeconds <= 0)
                throw new ArgumentException("Invalid dining menu.");
            if (buffetTarget < 0) throw new ArgumentOutOfRangeException(nameof(buffetTarget));
            Id = id; Item = item; Price = price; CookSeconds = cookSeconds; EatSeconds = eatSeconds;
            BuffetTarget = buffetTarget;
        }
    }

    public readonly struct BuffetPlanSnapshot
    {
        public bool Selected { get; }
        public int Start { get; }
        public int Target { get; }
        public int Ready { get; }
        public int InProgress { get; }
        public int Remaining { get; }
        public bool Paused { get; }
        internal BuffetPlanSnapshot(bool selected, int start, int target, int ready, ProductionRefillPlan plan, int inProgress, bool paused)
        {
            Selected = selected; Start = start; Target = target; Ready = ready;
            InProgress = inProgress;
            Remaining = paused || plan == null ? 0 : (int)Math.Min(int.MaxValue,plan.Remaining(new ProductionSupply(ready,inProgress)));
            Paused = paused;
        }
    }

    public interface IMealReservation
    {
        bool AlreadyPrepared => false;
        bool IsUsable { get; }
        void Release();
        bool TryPrepare(Inventory.StockInventory destination);
    }

    public interface IRestaurantFacilities
    {
        bool PreparesMeals(string kitchen) => true;
        void RequestServingStock(string kitchen, Inventory.StockLoad load) => throw new NotSupportedException("Prepared-food replenishment is unavailable.");
        bool TryReadCookFoodExposure(string actor, out Inventory.FoodExposure exposure) { exposure = default; return false; }
        void MarkPreparedFood(string kitchen, string actor, string item, int units) { }
        void RecordPreparedInputs(string kitchen, string actor, string menu, int servings) { }
        IReadOnlyList<DiningMenu> Menus(string kitchen);
        bool IsMenuUnlocked(string kitchen, string menu);
        double CookingPowerFraction(string kitchen);
        void ReportCookingWork(string kitchen, double seconds);
        bool TryReserveMeal(string kitchen, string menu, string guest, out IMealReservation ingredients);
        int ReadyServings(string kitchen, string menu);
        int AvailableServings(string kitchen, string menu);
        bool CanStockServing(string kitchen, string menu);
        int MaximumServings(string kitchen, string menu);
        bool TryGetPreparationInputs(string kitchen, string menu, out ProductionBatchInputs inputs);
        bool TryReserveServing(string kitchen, string menu, string guest, out IMealReservation serving);
        bool MatchesMenuItem(string item, string filter);
        bool TrySeat(string table, string guest);
        bool RestoreSeat(string table, string guest);
        bool HoldsSeat(string table, string guest);
        bool TryReadSeatPosition(string table, string guest, out CellCoord cell, out float offsetX)
        { cell=default; offsetX=0; return false; }
        void ReleaseSeat(string table, string guest);
    }

    internal sealed class DiningKitchen
    {
        internal readonly ShopStation Station;
        internal readonly Dictionary<string, int> Prices = new(StringComparer.Ordinal);
        internal readonly LinkedList<DiningOrder> Queue = new();
        internal DiningOrder Next => Queue.First?.Value;
        internal string Cook, StationId;
        internal CellCoord? Stand;
        internal DiningMenu BatchMenu { get; private set; }
        internal DiningMenu PlannedMenu { get; private set; }
        internal int Start => Plan?.Start??0;
        private bool defaultsPaused;
        internal bool Paused => Plan?.Paused??defaultsPaused;
        internal ProductionRefillPlan Plan { get; private set; }
        internal ProductionRefillPlan BatchPlan { get; private set; }
        internal ProductionOrder Batch { get; private set; }
        private Dictionary<string, ProductionRefillPlan> displayPlans;
        internal ProductionRefillPlan DisplayPlan(DiningMenu menu)
        {
            if (PlannedMenu == menu) return Plan;
            displayPlans ??= new Dictionary<string, ProductionRefillPlan>(StringComparer.Ordinal);
            if (!displayPlans.TryGetValue(menu.Id, out var result))
                displayPlans.Add(menu.Id, result = new ProductionRefillPlan(menu.BuffetTarget / 3, menu.BuffetTarget));
            return result;
        }
        internal ProductionRefillPlan ReadDisplayPlan(DiningMenu menu) => PlannedMenu == menu ? Plan :
            displayPlans != null && displayPlans.TryGetValue(menu.Id, out var result) ? result : null;
        internal readonly List<(string item, int units)> DisplayRequirements = new();
        internal readonly List<(string menu, int target)> NextDisplayTargets = new();
        internal readonly Dictionary<string, int> DisplayTargets = new(StringComparer.Ordinal);
        internal bool Preparing => Batch?.InProgress > 0;
        internal string WorkIdentity;
        private readonly string batchOwner;
        internal void SetPlan(DiningMenu menu,int start,int target,int ready)
        {
            var plan=PlannedMenu==menu?Plan:null;
            if(plan==null)plan=new ProductionRefillPlan(start,target);else plan.Configure(start,target);
            PlannedMenu=menu;Plan=plan;defaultsPaused=false;
            if(BatchMenu==menu)
            {
                BatchPlan=plan;
                if(Preparing && (long)ready+Batch.InProgress>target)CancelPreparation();
            }
            plan.Observe(new ProductionSupply(ready,BatchMenu==menu?Batch?.InProgress??0:0));
        }
        internal void RestorePlanCycle(bool refilling)
        {
            if(Plan==null){if(refilling)throw new ArgumentException("A refill cycle lacks its plan.");return;}
            var old=Plan;Plan=new ProductionRefillPlan(old.Start,old.Target,old.Paused,refilling);
            if(BatchPlan==old)BatchPlan=Plan;
        }
        internal void BeginBatch(DiningMenu menu)
        {
            BatchMenu=menu;
            if(menu==PlannedMenu)
            {
                if(!Plan.Refilling)RestorePlanCycle(true);
                BatchPlan=Plan;
            }
            else BatchPlan=new ProductionRefillPlan(menu.BuffetTarget/3,menu.BuffetTarget,refilling:true);
            // Menu definitions require one plated serving. The refill policy owns the stock target.
            Batch=new ProductionOrder(1);
        }
        internal void EndBatch()
        {
            CancelPreparation();
            BatchMenu = null;
            Batch = null;
            BatchPlan=null;
        }
        internal void Pause()
        {
            EndBatch();
            if(Plan!=null)Plan.Pause();else defaultsPaused=true;
        }
        internal bool TryReservePreparation(IRestaurantFacilities dining, int ready)
        {
            bool started = !Preparing && BatchPlan.CanStart(new ProductionSupply(ready,0),1) &&
                dining.TryGetPreparationInputs(Station.Id,BatchMenu.Id,out var inputs) && Batch.TryStart(0,inputs,batchOwner);
            if (started) WorkIdentity = Guid.NewGuid().ToString("N");
            return started;
        }
        internal void FinishPreparation()
        {
            Batch.Finish();
            PrepElapsed = 0;
        }
        internal void CancelPreparation()
        {
            if (!Preparing) return;
            Batch.Cancel();
            PrepElapsed = 0;
        }
        internal bool Uses(DiningMenu menu) => PlannedMenu == null ? Prices.ContainsKey(menu.Id) : PlannedMenu == menu;
        internal double PrepElapsed;
        internal int OpenOrders;
        internal DiningKitchen(ShopStation station)
        {
            Station = station;
            batchOwner = "buffet/" + station.Id;
        }
    }

    internal sealed class DiningOrder
    {
        internal string WorkIdentity = Guid.NewGuid().ToString("N");
        internal readonly DiningKitchen Service;
        internal ShopStation Kitchen => Service.Station;
        internal readonly ShopStation Table;
        internal readonly DiningMenu Menu;
        internal readonly int Price;
        internal readonly string Guest;
        internal bool PortableBuffet => Kitchen.BuffetTarget > 0 && Table != Kitchen;
        internal bool Paid;
        internal IMealReservation Reservation;
        internal Inventory.StockInventory Dish;
        internal bool Prepared => Reservation == null;
        internal ShopPhase Phase = ShopPhase.ToDiningTable;
        internal double EatElapsed, CookingTime;
        internal bool Unreachable;
        internal string ServedBy, ServingActivity;
        internal CellCoord DishCell;
        internal LinkedListNode<DiningOrder> Ticket;
        internal DiningOrder(DiningKitchen service, ShopStation table, DiningMenu menu, int price, string guest, IMealReservation ingredients)
        {
            Service = service; Table = table; Menu = menu; Price = price; Guest = guest;
            Reservation = ingredients; DishCell = service.Station.Cell;
            service.OpenOrders++;
        }
        internal void Dequeue()
        {
            if (Ticket == null) return;
            Service.Queue.Remove(Ticket);
            Ticket = null;
        }
    }

    public sealed partial class ShopSystem
    {
        private readonly Dictionary<ShopStation, DiningKitchen> kitchens = new();
        private readonly Dictionary<string, DiningKitchen> cooks = new(StringComparer.Ordinal);
        private readonly List<ShopStation> diningTables = new();
        private readonly List<DiningKitchen> buffets = new();
        public IReadOnlyList<DiningMenu> Menus(string kitchenId) =>
            facilities.Menus(kitchenId);

        public bool IsMenuUnlocked(string kitchen, string menu) => facilities.IsMenuUnlocked(kitchen, menu);

        private DiningMenu FindMenu(string kitchen, string menu)
        {
            foreach (var definition in Menus(kitchen))
                if (definition.Id == menu) return definition;
            return null;
        }

        private DiningKitchen Kitchen(ShopStation station)
        {
            if (!kitchens.TryGetValue(station, out var service))
            {
                kitchens.Add(station, service = new DiningKitchen(station));
                if (station.BuffetTarget > 0) buffets.Add(service);
            }
            return service;
        }
        public bool TryReadMenuOffer(string kitchenId, string menuId, out int price)
        {
            price = 0;
            return menuId != null && Station(kitchenId, ShopStationKind.Kitchen, out var station) &&
                kitchens.TryGetValue(station, out var kitchen) && kitchen.Prices.TryGetValue(menuId, out price);
        }

        public int MenuPrice(string kitchenId, string menuId) =>
            TryReadMenuOffer(kitchenId, menuId, out int price) ? price : 0;

        // Existing callers use zero to withdraw an offer. Explicit offers can also be free.
        public bool TrySetMenuPrice(string kitchenId, string menuId, int price) =>
            SetMenuOffer(kitchenId, menuId, price > 0, price, false);

        public bool TrySetMenuOffer(string kitchenId, string menuId, bool offered, int price) =>
            SetMenuOffer(kitchenId, menuId, offered, price, false);

        private bool SetMenuOffer(string kitchenId, string menuId, bool offered, int price, bool restoring)
        {
            if (!restoring && offered && !IsMenuUnlocked(kitchenId, menuId)) return false;
            if (price < 0 || !Station(kitchenId, ShopStationKind.Kitchen, out var station) || FindMenu(kitchenId, menuId) == null)
                return false;
            var service = Kitchen(station);
            if (offered) service.Prices[menuId] = price;
            else service.Prices.Remove(menuId);
            if (!facilities.PreparesMeals(kitchenId) || !offered && service.PlannedMenu == null && service.BatchMenu?.Id == menuId) SelectPrepBatch(service);
            Revision++;
            return true;
        }

        public bool TrySetBuffetPlan(string kitchenId, string menuId, int start, int target)
            => SetBuffetPlan(kitchenId, menuId, start, target, false);

        private bool SetBuffetPlan(string kitchenId, string menuId, int start, int target, bool restoring)
        {
            if (!restoring && !IsMenuUnlocked(kitchenId, menuId)) return false;
            if (!Station(kitchenId, ShopStationKind.Kitchen, out var station) || station.BuffetTarget == 0 ||
                start < 0 || target <= start || target > facilities.MaximumServings(kitchenId, menuId)) return false;
            var menu = FindMenu(kitchenId, menuId);
            if (menu == null || menu.BuffetTarget == 0) return false;
            var kitchen = Kitchen(station);
            if (kitchen.BatchMenu != null && kitchen.BatchMenu != menu)
            {
                kitchen.EndBatch();
                ReleaseAutomaticClaim(kitchen.Cook);
            }
            kitchen.SetPlan(menu, start, target, facilities.ReadyServings(kitchenId, menuId));
            SelectPrepBatch(kitchen);
            Revision++;
            return true;
        }

        public bool TryCancelBuffetPlan(string kitchenId)
        {
            if (!Station(kitchenId, ShopStationKind.Kitchen, out var station) || station.BuffetTarget == 0) return false;
            var kitchen = Kitchen(station);
            if (kitchen.Paused) return false;
            kitchen.Pause();
            if (!facilities.PreparesMeals(kitchenId)) RefreshServingStock(kitchen);
            ReleaseAutomaticClaim(kitchen.Cook);
            Revision++;
            return true;
        }

        public bool TryReadBuffetPlan(string kitchenId, string menuId, out BuffetPlanSnapshot plan)
        {
            plan = default;
            if (!Station(kitchenId, ShopStationKind.Kitchen, out var station) || station.BuffetTarget == 0) return false;
            var menu = FindMenu(kitchenId, menuId);
            if (menu == null || menu.BuffetTarget == 0) return false;
            kitchens.TryGetValue(station, out var kitchen);
            bool configured = kitchen?.PlannedMenu == menu;
            var order = configured ? kitchen.Plan : kitchen?.BatchMenu == menu ? kitchen.BatchPlan : null;
            if (!facilities.PreparesMeals(kitchenId)) order = kitchen?.ReadDisplayPlan(menu);
            int inProgress=kitchen?.BatchMenu==menu?kitchen.Batch?.InProgress??0:0;
            plan = new BuffetPlanSnapshot(kitchen?.Uses(menu) == true, configured ? kitchen.Start : menu.BuffetTarget / 3,
                configured ? kitchen.Plan.Target : menu.BuffetTarget, facilities.ReadyServings(kitchenId, menuId),
                order, inProgress, kitchen?.Paused == true);
            return true;
        }

        public bool TryReadCook(string kitchenId, out string residentId)
        {
            residentId = null;
            if (!Station(kitchenId, ShopStationKind.Kitchen, out var station) || !kitchens.TryGetValue(station, out var kitchen) ||
                kitchen.Cook == null || !enrolled(kitchen.Cook)) return false;
            residentId = kitchen.Cook;
            return true;
        }

        public bool CanAssignCook(string kitchenId, string residentId) =>
            CanStaff(residentId) && TryFindCookOpening(kitchenId, residentId, out _);

        private bool TryFindCookOpening(string kitchenId, string residentId, out ShopStation station)
        {
            station = null;
            if (string.IsNullOrWhiteSpace(residentId) || !enrolled(residentId) || holdsOtherStation?.Invoke(residentId) == true ||
                !Station(kitchenId, ShopStationKind.Kitchen, out station) || !station.RequiresResident || TryReadAssignedCheckout(residentId, out _))
                return false;
            if (kitchens.TryGetValue(station, out var kitchen) && kitchen.Cook != null && enrolled(kitchen.Cook))
                return kitchen.Cook == residentId && automaticStaff.Contains(residentId);
            return !cooks.TryGetValue(residentId, out var assigned) || !Live(assigned.Station);
        }

        public bool TryAssignCook(string kitchenId, string residentId) =>
            CanStaff(residentId) && TryBindCook(kitchenId, residentId);

        private bool TryBindCook(string kitchenId, string residentId)
        {
            RefreshLayout();
            RefreshStaff();
            if (!TryFindCookOpening(kitchenId, residentId, out var station)) return false;
            var service = Kitchen(station);
            if (service.Cook == residentId) return TryPinAutomaticStaff(residentId);
            BindCook(service, residentId);
            return true;
        }

        private void BindCook(DiningKitchen service, string residentId)
        {
            if (service.Cook != null) UnbindStaff(service.Cook);
            cooks.Add(residentId, service); service.Cook = residentId; service.Stand = null;
            Revision++;
        }

        private void RefreshKitchens()
        {
            List<ShopStation> removed = null;
            foreach (var station in kitchens.Keys)
                if (!facilities.TryGet(station.Id, out var live) || live != station) (removed ??= new()).Add(station);
            if (removed == null) return;
            foreach (var station in removed)
            {
                var kitchen = kitchens[station];
                kitchen.EndBatch();
                if (kitchen.Cook != null) UnbindStaff(kitchen.Cook);
                if (station.BuffetTarget > 0) buffets.Remove(kitchen);
                if (lastAutomaticKitchen == kitchen) lastAutomaticKitchen = null;
                kitchens.Remove(station);
            }
        }

        public bool TryAdmitDiner(CellCoord entry, int wallet, string kitchenId, string menuId)
        {
            if (!TryResolveEntrance(entry, out entry)) return false;
#if UNITY_EDITOR || DUNGEONSTORY_GRID_RENDERED_QA
            admissionDiagnostics.DinerAttempts++;
#endif
            if (IsEvacuating || wallet < 0 || TotalAdmitted == int.MaxValue || !navigation.CanOccupy(entry, walking))
            {
#if UNITY_EDITOR || DUNGEONSTORY_GRID_RENDERED_QA
                admissionDiagnostics.DinerInputRejected++;
#endif
                return false;
            }
            RefreshLayout();
            if (menuId == null || !Station(kitchenId, ShopStationKind.Kitchen, out var requested))
            {
#if UNITY_EDITOR || DUNGEONSTORY_GRID_RENDERED_QA
                admissionDiagnostics.DinerStationRejected++;
#endif
                return false;
            }
            return TryAdmitForPurchase(entry, wallet, 1, requested, menuId);
        }

        private readonly Dictionary<string, DiningOrder> residentMeals = new(StringComparer.Ordinal);
        private readonly Dictionary<string, (string table, string item)> expectedMeals = new(StringComparer.Ordinal);
        private readonly List<(CellCoord cell, string item, bool customer, Inventory.StockInventory stock)> pendingMealDrops = new();
        internal bool HasPendingReturns => pendingMealDrops.Count != 0;
        private readonly List<(DiningKitchen kitchen, ShopStation table, DiningMenu menu, int price, long distance, PathResult path)> diningChoices = new();

#if UNITY_EDITOR || DUNGEONSTORY_GRID_RENDERED_QA
        private (long DinerAttempts, long DinerInputRejected, long DinerStationRejected, long OfferRejected, long ArrivalRejected, long ServingRejected, long Successes) admissionDiagnostics;
        public (long DinerAttempts, long DinerInputRejected, long DinerStationRejected, long OfferRejected, long ArrivalRejected, long ServingRejected, long Successes) AdmissionDiagnostics => admissionDiagnostics;
        private (long Attempts, long Successes, long Eligible, long RouteRejected, long SeatRejected, long IngredientsRejected) customerDiningDiagnostics, residentDiningDiagnostics;
        public (long Attempts, long Successes, long Eligible, long RouteRejected, long SeatRejected, long IngredientsRejected) CustomerDiningDiagnostics => customerDiningDiagnostics;
        public (long Attempts, long Successes, long Eligible, long RouteRejected, long SeatRejected, long IngredientsRejected) ResidentDiningDiagnostics => residentDiningDiagnostics;
#endif
        private readonly List<ServiceLocation> diningRouteLocations = new();
        private readonly List<long?> diningRouteCosts = new();
        private readonly Dictionary<string, int> diningRouteIndices = new(StringComparer.Ordinal);
        private readonly List<(DiningKitchen kitchen, ShopStation table, DiningMenu menu, int price)> eligibleDiningChoices = new();

#if UNITY_EDITOR || DUNGEONSTORY_GRID_RENDERED_QA
        public string DescribeDiningAccessForQa(CellCoord entry)
        {
            RefreshLayout();
            var text = new System.Text.StringBuilder();
            text.AppendLine($"entry={entry} occupiable={navigation.CanOccupy(entry, walking)} height={walking.StandingHeightCells} kinds={walking.AllowedKinds}");
            foreach (var kitchen in kitchens.Values)
            {
                var source = kitchen.Station;
                text.AppendLine($"KITCHEN {source.Id} {source.Cell} occupiable={navigation.CanOccupy(source.Cell, walking)}");
                foreach (var table in diningTables)
                {
                    if (!rooms.AreServiceConnected(source.Cell, table.Cell)) continue;
                    var arrival = Approach(entry, table, walking);
                    var delivery = Approach(source.Cell, table, walking);
                    var returning = Approach(table.Cell, source, walking);
                    text.AppendLine($"TABLE {table.Id} {table.Cell} arrival={arrival?.Cost} delivery={delivery?.Cost} return={returning?.Cost} occupiable={navigation.CanOccupy(table.Cell, walking)}");
                    for (int i = 0; i < table.Area.StandCount; i++)
                    {
                        var stand = table.Area.Stand(i);
                        text.AppendLine($"  stand={stand} room={rooms.AreInSameRoom(stand, table.Cell)} access={table.Area.AccessibleFrom(navigation, walking, i, stand)} occupy={navigation.CanOccupy(stand, walking)} path={Route(entry, stand, true, walking)?.Cost}");
                    }
                    if (delivery == null)
                        for (int i = 0; i < source.Area.StandCount; i++)
                        {
                            var stand = source.Area.Stand(i);
                            if (source.Area.AccessibleFrom(navigation, walking, i, stand))
                                text.AppendLine($"  kitchenStand={stand} delivery={Approach(stand, table, walking)?.Cost}");
                        }
                }
            }
            return text.ToString();
        }
#endif

        internal bool TryOrderResidentMeal(string resident, CellCoord start, string itemFilter, ReadResidentDiningRoutes readRoutes,
            Func<Predicate<string>, bool> hasOtherCook, long travelLimit, out string table, out string item)
        {
            table = item = null;
            if (kitchens.Count == 0 || readRoutes == null || string.IsNullOrEmpty(itemFilter) ||
                !enrolled(resident) || residentMeals.ContainsKey(resident)) return false;
            RefreshLayout();
            if (!TryBookDinner(resident, start, int.MaxValue, null, null, travelLimit, itemFilter, readRoutes, out var order, out _, hasOtherCook))
                return false;
            residentMeals.Add(resident, order);
            table = order.Table.Id; item = order.Menu.Item; Revision++;
            return true;
        }

        internal bool TryShortenResidentPickup(string resident, CellCoord start, ReadResidentDiningRoutes readRoutes,
            out string table, out string item)
        {
            table = item = null;
            if (readRoutes == null || !residentMeals.TryGetValue(resident, out var previous) ||
                !previous.PortableBuffet || previous.Prepared || previous.Phase != ShopPhase.ToMealPickup) return false;
            RefreshLayout();
            var policy = staffMovement == null ? walking : staffMovement(resident);
            var pickup = policy == null ? null : Approach(start, previous.Kitchen, policy);
            if (pickup == null || pickup.Cost <= 0) return false;
            var pickupCell = pickup.Steps.Count > 0 ? pickup.Steps[pickup.Steps.Count - 1].To : start;
            var onward = Approach(pickupCell, previous.Table, policy);
            if (onward == null) return false;
            // The seating owner retains the old seat during this call. Keep its
            // uncollected serving as well until a strictly shorter full trip commits.
            if (!TryBookDinner(resident, start, int.MaxValue, null, null, checked(pickup.Cost + onward.Cost),
                previous.Menu.Item, readRoutes, out var replacement, out _, pickupOnly: true)) return false;
            residentMeals[resident] = replacement;
            ReturnMeal(previous, start, true);
            CloseOrder(previous);
            table = replacement.Table.Id; item = replacement.Menu.Item; Revision++;
            return true;
        }

        private bool CanPrepareAt(DiningKitchen kitchen, string resident)
        {
            if (kitchen.Cook == resident) return true;
            if (kitchen.Cook != null && !automaticStaff.Contains(kitchen.Cook)) return false;
            return automaticStaff.Contains(resident) || !cooks.ContainsKey(resident) && !assignments.ContainsKey(resident);
        }

        private bool TryBookDinner(string guest, CellCoord entry, int budget, ShopStation requested, string menuId, long retailCost,
            string itemFilter, ReadResidentDiningRoutes readRoutes, out DiningOrder order, out PathResult route,
            Func<Predicate<string>, bool> hasOtherCook = null, TraversalPolicy customerPolicy = null, bool pickupOnly = false)
        {
            order = null; route = null;
#if UNITY_EDITOR || DUNGEONSTORY_GRID_RENDERED_QA
            ref var diagnostics = ref (readRoutes == null ? ref customerDiningDiagnostics : ref residentDiningDiagnostics);
            diagnostics.Attempts++;
#endif
            diningChoices.Clear();
            eligibleDiningChoices.Clear();
            diningRouteLocations.Clear(); diningRouteCosts.Clear(); diningRouteIndices.Clear();
            foreach (var service in kitchens.Values)
            {
                bool selfServe = service.Station.BuffetTarget > 0;
                if (pickupOnly && !selfServe) continue;
                if (requested != null && requested != service.Station || service.Prices.Count == 0) continue;
                if (!selfServe && (service.Cook == guest || hasOtherCook != null &&
                    !hasOtherCook(id => CanPrepareAt(service, id)))) continue;
                int tableCount = diningTables.Count;
                for (int i = 0; i < tableCount; i++)
                {
                    var table = diningTables[i];
                    if (!rooms.AreServiceConnected(service.Station.Cell, table.Cell)) continue;
                    foreach (var menu in Menus(service.Station.Id))
                        if (IsMenuUnlocked(service.Station.Id, menu.Id) && (menuId == null || menuId == menu.Id) && service.Prices.TryGetValue(menu.Id, out int price) &&
                            price <= budget && (!selfServe || facilities.AvailableServings(service.Station.Id, menu.Id) > 0) &&
                            (itemFilter == null ? characters.SupportsServing(menu.Item) : facilities.MatchesMenuItem(menu.Item, itemFilter)))
                        {
                            eligibleDiningChoices.Add((service, table, menu, price));
                            if (readRoutes != null && !diningRouteIndices.ContainsKey(table.Id))
                            {
                                diningRouteIndices.Add(table.Id, diningRouteLocations.Count);
                                diningRouteLocations.Add(new ServiceLocation(table.Id, table.Cell));
                            }
                        }
                }
            }
#if UNITY_EDITOR || DUNGEONSTORY_GRID_RENDERED_QA
            diagnostics.Eligible += eligibleDiningChoices.Count;
#endif
            if (readRoutes != null)
            {
                readRoutes(diningRouteLocations, diningRouteCosts);
                if (diningRouteCosts.Count != diningRouteLocations.Count)
                    throw new InvalidOperationException("Dining route query must return one cost per location.");
            }
            DiningKitchen previousKitchen = null; ShopStation previousTable = null;
            PathResult pairPath = null; long? pairDistance = null;
            var pickupPolicy = readRoutes == null ? customerPolicy ?? walking : staffMovement == null ? walking : staffMovement(guest);
            foreach (var choice in eligibleDiningChoices)
            {
                var service = choice.kitchen; var table = choice.table;
                if (service != previousKitchen || table != previousTable)
                {
                    previousKitchen = service; previousTable = table;
                    pairPath = null; pairDistance = null;
                    if (readRoutes == null || service.Station.BuffetTarget > 0)
                    {
                        pairPath = pickupPolicy == null || readRoutes != null && !diningRouteCosts[diningRouteIndices[table.Id]].HasValue
                            ? null : Approach(entry, service.Station.BuffetTarget > 0 ? service.Station : table, pickupPolicy);
                        if (pairPath != null) pairDistance = pairPath.Cost;
                        if (pairDistance.HasValue && service.Station.BuffetTarget > 0)
                        {
                            var pickupCell = pairPath.Steps.Count > 0 ? pairPath.Steps[pairPath.Steps.Count - 1].To : entry;
                            var toTable = Approach(pickupCell, table, pickupPolicy);
                            pairDistance = toTable == null ? null : checked(pairDistance.Value + toTable.Cost);
                        }
                    }
                    else pairDistance = diningRouteCosts[diningRouteIndices[table.Id]];
                    if (pairDistance.HasValue && pairDistance.Value >= retailCost) pairDistance = null;
                    // An unassigned kitchen queues work for the normal staff scheduler. Its eventual
                    // worker validates the real route when claiming and reaching the station.
                    if (pairDistance.HasValue && service.Station.BuffetTarget <= 0 && readRoutes == null && service.Cook != null)
                    {
                        // Standalone callers without a staff resolver retain their explicit shared policy.
                        var policy = staffMovement == null ? walking : staffMovement(service.Cook);
                        var delivery = policy != null ? Approach(service.Station.Cell, table, policy) : null;
                        var returning = policy != null ? Approach(table.Cell, service.Station, policy) : null;
                        pairDistance = delivery == null || returning == null ? null : checked(pairDistance.Value + delivery.Cost + returning.Cost);
                    }
                }
                if (!pairDistance.HasValue)
                {
#if UNITY_EDITOR || DUNGEONSTORY_GRID_RENDERED_QA
                    diagnostics.RouteRejected++;
#endif
                    continue;
                }
                long distance = pairDistance.Value;
                var path = pairPath;
                diningChoices.Add((service, table, choice.menu, choice.price, distance, path));
            }
            diningChoices.Sort((a,b) =>
            {
                int distance = a.distance.CompareTo(b.distance);
                if (distance != 0) return distance;
                int price = a.price.CompareTo(b.price);
                if (price != 0) return price;
                int backlog = a.kitchen.OpenOrders.CompareTo(b.kitchen.OpenOrders);
                if (backlog != 0) return backlog;
                int kitchen = string.CompareOrdinal(a.kitchen.Station.Id, b.kitchen.Station.Id);
                if (kitchen != 0) return kitchen;
                int table = string.CompareOrdinal(a.table.Id, b.table.Id);
                return table != 0 ? table : string.CompareOrdinal(a.menu.Id, b.menu.Id);
            });
            foreach (var choice in diningChoices)
            {
                var table = choice.table;
                if (!facilities.TrySeat(table.Id, guest))
                {
#if UNITY_EDITOR || DUNGEONSTORY_GRID_RENDERED_QA
                    diagnostics.SeatRejected++;
#endif
                    continue;
                }
                PathResult seatRoute=null;
                bool pickup = choice.kitchen.Station.BuffetTarget > 0;
                if (!facilities.TryReadSeatPosition(table.Id,guest,out var seatCell,out _) ||
                    pickup && (seatRoute=choice.path)==null ||
                    !pickup && readRoutes==null && (seatRoute=Route(entry,seatCell,true,customerPolicy ?? walking))==null ||
                    pickup && !(readRoutes == null && choice.price > 0 ? HasMealCheckout(choice.kitchen.Station,
                        seatRoute.Steps.Count > 0 ? seatRoute.Steps[seatRoute.Steps.Count - 1].To : entry, seatCell, pickupPolicy) :
                        Route(seatRoute.Steps.Count > 0 ? seatRoute.Steps[seatRoute.Steps.Count - 1].To : entry, seatCell, true, pickupPolicy) != null))
                {
#if UNITY_EDITOR || DUNGEONSTORY_GRID_RENDERED_QA
                    diagnostics.RouteRejected++;
#endif
                    facilities.ReleaseSeat(table.Id,guest); continue;
                }
                var kitchen = choice.kitchen.Station;
                IMealReservation ingredients;
                bool reserved = kitchen.BuffetTarget > 0
                    ? facilities.TryReserveServing(kitchen.Id, choice.menu.Id, guest, out ingredients)
                    : facilities.TryReserveMeal(kitchen.Id, choice.menu.Id, guest, out ingredients);
                if (!reserved)
                {
#if UNITY_EDITOR || DUNGEONSTORY_GRID_RENDERED_QA
                    diagnostics.IngredientsRejected++;
#endif
                    facilities.ReleaseSeat(table.Id, guest);
                    continue;
                }
                order = new DiningOrder(choice.kitchen, table, choice.menu, choice.price, guest, ingredients);
                if (pickup) order.Phase = ShopPhase.ToMealPickup;
                route = seatRoute;
                break;
            }
#if UNITY_EDITOR || DUNGEONSTORY_GRID_RENDERED_QA
            if (order != null) diagnostics.Successes++;
#endif
            diningChoices.Clear(); eligibleDiningChoices.Clear();
            diningRouteLocations.Clear(); diningRouteCosts.Clear(); diningRouteIndices.Clear();
            return order != null;
        }

        public bool TryReadResidentMeal(string resident, out string table, out ShopPhase phase, out float progress)
        {
            table = null; phase = default; progress = 0;
            if (resident == null || !residentMeals.TryGetValue(resident, out var order)) return false;
            table = order.Table.Id; phase = order.Phase;
            progress = (float)Math.Min(1, order.EatElapsed / order.Menu.EatSeconds);
            return true;
        }
        internal bool TryReadResidentPickup(string resident, out string facility)
        {
            facility = null;
            if (!residentMeals.TryGetValue(resident, out var order) || order.Phase != ShopPhase.ToMealPickup) return false;
            facility = order.Kitchen.Id; return true;
        }
        public bool IsCarryingResidentMeal(string resident) => resident != null && residentMeals.TryGetValue(resident, out var meal) &&
            meal.PortableBuffet && meal.Phase != ShopPhase.Eating && meal.Prepared && meal.Dish?.Available(meal.Menu.Item) > 0;
        internal bool TryReadResidentSeat(string resident, out CellCoord cell)
        {
            cell = default;
            return residentMeals.TryGetValue(resident, out var order) &&
                facilities.TryReadSeatPosition(order.Table.Id, resident, out cell, out _);
        }

        public bool TryReadCookDuty(string resident, out bool carryingMeal)
        {
            carryingMeal = false;
            if (resident == null || !cooks.TryGetValue(resident, out var kitchen)) return false;
            if (kitchen.BatchMenu != null && kitchen.Stand.HasValue) return true;
            if (kitchen.Next == null || kitchen.Next.Unreachable) return false;
            carryingMeal = kitchen.Next.Prepared;
            return true;
        }

        private static string GuestSeat(int id) => "restaurant-guest:" + id;
        private bool SelectPrepBatch(DiningKitchen kitchen)
        {
            if (!facilities.PreparesMeals(kitchen.Station.Id))
            {
                RefreshServingStock(kitchen);
                return false;
            }
            if (kitchen.Batch?.InputsExpired == true)
            {
                kitchen.CancelPreparation();
                ReleaseAutomaticClaim(kitchen.Cook);
            }
            if (kitchen.Paused) return false;
            string id = kitchen.Station.Id;
            var current = kitchen.BatchMenu;
            if (current != null && kitchen.Uses(current))
            {
                int ready = facilities.ReadyServings(id, current.Id);
                kitchen.BatchPlan.Observe(new ProductionSupply(ready,kitchen.Batch?.InProgress??0));
                if(kitchen.Preparing && (long)ready+kitchen.Batch.InProgress<=kitchen.BatchPlan.Target)return true;
                if(kitchen.Preparing)kitchen.CancelPreparation();
                if (!IsMenuUnlocked(id, current.Id)) return false;
                if(kitchen.BatchPlan.CanStart(new ProductionSupply(ready,0),1))
                {
                    if (facilities.CanStockServing(id, current.Id)) return true;
                    if (kitchen.PlannedMenu == current)
                    {
                        ReleaseAutomaticClaim(kitchen.Cook);
                        return false; // Keep the refill request open until ingredients arrive.
                    }
                }
            }
            if (current != null)
            {
                kitchen.EndBatch();
                ReleaseAutomaticClaim(kitchen.Cook);
            }
            if (kitchen.PlannedMenu is DiningMenu planned)
            {
                kitchen.Plan.Observe(new ProductionSupply(facilities.ReadyServings(id,planned.Id),0));
                if(!IsMenuUnlocked(id,planned.Id) || !kitchen.Plan.CanStart(new ProductionSupply(facilities.ReadyServings(id,planned.Id),0),1))return false;
                kitchen.BeginBatch(planned);
                return facilities.CanStockServing(id, planned.Id);
            }
            foreach (var menu in Menus(id))
            {
                if (menu.BuffetTarget == 0 || !IsMenuUnlocked(id, menu.Id) || !kitchen.Prices.ContainsKey(menu.Id) ||
                    !ProductionRefillPlan.NeedsCycle(new ProductionSupply(facilities.ReadyServings(id,menu.Id),0),menu.BuffetTarget/3) || !facilities.CanStockServing(id, menu.Id))continue;
                kitchen.BeginBatch(menu);
                return true;
            }
            return false;
        }

        private void RefreshServingStock(DiningKitchen kitchen)
        {
            string id = kitchen.Station.Id;
            var requirements = kitchen.DisplayRequirements;
            requirements.Clear();
            kitchen.NextDisplayTargets.Clear();
            bool changed = false;
            foreach (var menu in Menus(id))
            {
                var plan = kitchen.DisplayPlan(menu);
                plan.Observe(new ProductionSupply(facilities.ReadyServings(id, menu.Id), 0));
                int target = !kitchen.Paused && kitchen.Uses(menu) && IsMenuUnlocked(id, menu.Id) && plan.Refilling ? plan.Target : 0;
                if (!kitchen.DisplayTargets.TryGetValue(menu.Id, out int previous) || previous != target) changed = true;
                kitchen.NextDisplayTargets.Add((menu.Id, target));
                if (target > 0) requirements.Add((menu.Item, target));
            }
            if (changed)
            {
                facilities.RequestServingStock(id, Inventory.StockLoad.FromRequirements(requirements, row => row));
                foreach (var next in kitchen.NextDisplayTargets) kitchen.DisplayTargets[next.menu] = next.target;
            }
        }

        private void AdvancePrepBatch(DiningKitchen kitchen, double elapsed)
        {
            var menu = kitchen.BatchMenu;
            if (menu == null || kitchen.Station.RequiresResident && (kitchen.Cook == null || !enrolled(kitchen.Cook) ||
                kitchen.Stand is not CellCoord stand || !AtStation(stand, kitchen.Station))) return;
            double power = facilities.CookingPowerFraction(kitchen.Station.Id);
            if (power <= 0 || !SelectPrepBatch(kitchen) || kitchen.BatchMenu != menu) return;
            if (!kitchen.Preparing)
            {
                if (!kitchen.TryReservePreparation(facilities, facilities.ReadyServings(kitchen.Station.Id, menu.Id))) return;
                Revision++;
            }
            if (!AdvanceCooking(kitchen, menu, power, elapsed, ref kitchen.PrepElapsed)) return;
            int produced = kitchen.Batch.InProgress;
            kitchen.FinishPreparation();
            facilities.RecordPreparedInputs(kitchen.Station.Id, kitchen.Cook, menu.Id, produced);
            facilities.MarkPreparedFood(kitchen.Station.Id, kitchen.Cook, menu.Item, produced);
            if (kitchen.Cook != null) recordKitchenUse?.Invoke(kitchen.Cook, menu.Item);
            ReleaseAutomaticClaim(kitchen.Cook);
            Revision++;
            SelectPrepBatch(kitchen);
        }

        private bool AdvanceCooking(DiningKitchen kitchen, DiningMenu menu, double power, double elapsed, ref double progress)
        {
            double rate = power * (kitchen.Station.RequiresResident ? performance.CookingRate(kitchen.Cook) : 1);
            if (rate <= 0) return false;
            double accepted = Math.Min(elapsed, Math.Max(0, menu.CookSeconds - progress) / rate);
            progress += accepted * rate;
            facilities.ReportCookingWork(kitchen.Station.Id, accepted);
            return progress + 1e-8 >= menu.CookSeconds;
        }

        internal void ReportUnreachable(string resident, string station)
        {
            if (cooks.TryGetValue(resident, out var kitchen) && kitchen.Next is DiningOrder order &&
                order.Prepared && order.Table.Id == station)
                InterruptDelivery(order);
        }
        private void InterruptDelivery(DiningOrder order)
        {
            if (!order.Unreachable && order.Prepared)
                order.DishCell = cookLocation?.Invoke(order.Service.Cook) ?? order.DishCell;
            order.Unreachable = true;
        }
        private bool Live(ShopStation station) => facilities.TryGet(station.Id, out var current) && current == station;

        private void StepDining(Shopper diner, double elapsed)
        {
            var order = diner.Dinner;
            if (order.PortableBuffet && order.Phase != ShopPhase.Eating)
            {
                order.DishCell = diner.Cell;
                if (CanContinueOrder(order, false))
                {
                    if (order.Phase == ShopPhase.ToMealPickup)
                    {
                        if (diner.CheckedLayout != shopLayout && diner.Path is { } route && route.Steps.Count > 0 &&
                            !AtStation(route.Steps[route.Steps.Count - 1].To, order.Kitchen, CustomerPolicy(diner)))
                            diner.Transition(ShopPhase.ToMealPickup);
                        diner.CheckedLayout = shopLayout;
                        diner.Path ??= Approach(diner.Cell, order.Kitchen, CustomerPolicy(diner));
                        if (diner.Path == null) order.Unreachable = true;
                        else if (!Move(diner, elapsed)) { order.DishCell = diner.Cell; return; }
                        else if (!CollectBuffetServing(order, diner.Cell, CustomerPolicy(diner))) order.Unreachable = true;
                        else
                        {
                            diner.Handling.Hold();
                            order.DishCell = diner.Cell;
                            if (order.Price > 0) { ChooseCheckout(diner); order.Phase = diner.Phase; }
                            else { order.Phase = ShopPhase.ToDiningTable; diner.Transition(order.Phase); }
                            return;
                        }
                    }
                    else if (order.Phase is ShopPhase.ToCheckout or ShopPhase.Waiting or ShopPhase.Paying)
                    {
                        if (order.Phase != ShopPhase.ToCheckout && Station(diner.Checkout, ShopStationKind.Checkout, out var till) &&
                            !AtStation(diner.Cell, till, CustomerPolicy(diner)))
                        { diner.Transition(ShopPhase.ToCheckout); diner.Ticket = 0; }
                        StepCustomer(diner, elapsed);
                        order.Phase = diner.Phase; order.DishCell = diner.Cell;
                        return;
                    }
                }
                else order.Unreachable = true;
            }
            bool changed = diner.CheckedLayout != shopLayout;
            diner.CheckedLayout = shopLayout;
            bool arrived = true;
            if(!facilities.TryReadSeatPosition(order.Table.Id,order.Guest,out var seatCell,out _))
                order.Unreachable=true;
            else if (order.Phase == ShopPhase.ToDiningTable || diner.Cell!=seatCell)
            {
                if (changed) diner.Transition(order.Phase);
                diner.Path ??= Route(diner.Cell,seatCell,true,CustomerPolicy(diner));
                if (diner.Path == null) order.Unreachable = true;
                arrived = diner.Path != null && Move(diner, elapsed);
            }

            if (arrived && (!facilities.TryReadSeatPosition(order.Table.Id,order.Guest,out var occupiedCell,out _) ||
                diner.Cell!=occupiedCell)) InterruptDelivery(order);
            var result = AdvanceOrder(order, diner.Cell, arrived, elapsed);
            if (result == DiningProgress.Completed)
            {
                if (ConsumeDish(order, diner.CharacterId, () => characters.ConsumeSelectedServing(diner.CharacterId, order.Menu.Item, order.ServingActivity)))
                {
                    if (!order.Paid)
                    {
                        diner.NonCarriedPurchases++;
                        CompleteCustomerSale(diner, order.Price, order.ServedBy, new[] { order.Menu.Item });
                    }
                }
                else
                {
                    // Keep a failed completed meal in the return path; never retry its effect or settle a sale.
                    order.Unreachable = true;
                    if (!ReturnCustomerMeal(diner, false)) return;
                    if (order.Prepared && !order.Paid) ReturnedUnits++;
                }
            }
            else if (result == DiningProgress.Cancelled)
            {
                if (!ReturnCustomerMeal(diner, false)) return;
                if (order.Prepared && !order.Paid) ReturnedUnits++;
            }
            else
            {
                if (diner.Phase != order.Phase) diner.Transition(order.Phase,
                    order.Phase == ShopPhase.Eating ? order.Menu.EatSeconds : 0);
                diner.Elapsed = order.EatElapsed;
                return;
            }
            CloseOrder(order);
            diner.Dinner = null;
            diner.Transition(ShopPhase.Leaving);
        }

        internal DiningProgress AdvanceResidentMeal(string resident, CellCoord cell, bool arrived, double elapsed)
        {
            if (!residentMeals.TryGetValue(resident, out var order)) return DiningProgress.Cancelled;
            if (order.PortableBuffet) order.DishCell = cell;
            if (arrived && order.Phase == ShopPhase.ToDiningTable &&
                (!facilities.TryReadSeatPosition(order.Table.Id, resident, out var seat, out _) || cell != seat))
                order.Unreachable = true;
            if (order.Phase == ShopPhase.ToMealPickup)
            {
                if (!arrived) return DiningProgress.Moving;
                if (CollectBuffetServing(order, cell, staffMovement == null ? walking : staffMovement(resident), residentMeal: true))
                { order.Phase = ShopPhase.ToDiningTable; Revision++; return DiningProgress.Moving; }
                order.Unreachable = true;
            }
            var result = AdvanceOrder(order, cell, arrived, elapsed, residentMeal: true);
            if (result == DiningProgress.Completed || result == DiningProgress.Cancelled)
            {
                if (result == DiningProgress.Completed && !ConsumeDish(order, resident)) result = DiningProgress.Cancelled;
                if (result == DiningProgress.Cancelled) ReturnMeal(order, cell, true);
                CloseOrder(order);
                residentMeals.Remove(resident);
                Revision++;
            }
            return result;
        }

        internal bool ExpectRestoredMeal(string resident, string table, string item, string filter) =>
            !string.IsNullOrEmpty(resident) && !string.IsNullOrEmpty(table) && !string.IsNullOrEmpty(item) &&
            facilities.MatchesMenuItem(item, filter) && expectedMeals.TryAdd(resident, (table, item));

        internal void CancelResidentMeal(string resident)
        {
            if (!residentMeals.Remove(resident, out var order)) return;
            ReturnMeal(order, cookLocation?.Invoke(resident) ?? order.DishCell, true);
            CloseOrder(order);
            Revision++;
        }

        private DiningProgress AdvanceOrder(DiningOrder order, CellCoord cell, bool arrived, double elapsed, bool residentMeal = false)
        {
            var kitchen = order.Service;
            bool selfServe = kitchen.Station.BuffetTarget > 0;
            if (!CanContinueOrder(order, residentMeal))
                return DiningProgress.Cancelled;

            if (order.Phase == ShopPhase.ToDiningTable)
            {
                if (!arrived) return DiningProgress.Moving;
                if (!rooms.AreInSameRoom(cell, order.Table.Cell)) return DiningProgress.Cancelled;
                if (selfServe)
                {
                    if (order.PortableBuffet && (!order.Prepared || !residentMeal && order.Price > 0 && !order.Paid)) return DiningProgress.Cancelled;
                    if (!order.Prepared && !PrepareDish(order)) return DiningProgress.Cancelled;
                    order.DishCell = cell;
                    order.Phase = ShopPhase.Eating;
                    return DiningProgress.Eating;
                }
                order.Ticket = kitchen.Queue.AddLast(order);
                order.Phase = ShopPhase.AwaitingMeal;
                return DiningProgress.Waiting;
            }
            // Older saves may resume a held meal at the former generic table approach.
            // Keep its original dish and reservation while walking to the owned seat.
            if (arrived && !rooms.AreInSameRoom(cell, order.Table.Cell)) return DiningProgress.Cancelled;
            if (order.Phase == ShopPhase.Eating)
            {
                if (!arrived) return DiningProgress.Moving;
                order.EatElapsed += elapsed;
                return order.EatElapsed >= order.Menu.EatSeconds ? DiningProgress.Completed : DiningProgress.Eating;
            }
            if (kitchen.Next != order || kitchen.Cook == null || !enrolled(kitchen.Cook) || kitchen.Stand is not CellCoord stand) return DiningProgress.Waiting;
            var target = order.Prepared ? order.Table : order.Kitchen;
            if (kitchen.StationId != target.Id || !AtStation(stand, target)) return DiningProgress.Waiting;
            if (!order.Prepared)
            {
                if (AdvanceCooking(kitchen, order.Menu, facilities.CookingPowerFraction(order.Kitchen.Id), elapsed, ref order.CookingTime))
                {
                    if (!PrepareDish(order)) return DiningProgress.Cancelled;
                    order.DishCell = stand;
                    recordKitchenUse?.Invoke(kitchen.Cook, order.Menu.Item);
                }
                return DiningProgress.Waiting;
            }
            if (!facilities.TryReadSeatPosition(order.Table.Id, order.Guest, out var servingCell, out _))
                return DiningProgress.Cancelled;
            order.ServedBy = kitchen.Cook; order.DishCell = servingCell;
            order.Dequeue(); order.Phase = ShopPhase.Eating;
            ReleaseAutomaticClaim(order.ServedBy);
            return DiningProgress.Eating;
        }

        private bool CanContinueOrder(DiningOrder order, bool residentMeal) =>
            (!IsEvacuating || residentMeal) && !order.Unreachable && Live(order.Table) && Live(order.Kitchen) &&
            (order.Prepared ? order.Dish?.Available(order.Menu.Item) > 0 : order.Reservation.IsUsable) &&
            facilities.HoldsSeat(order.Table.Id, order.Guest) && rooms.AreServiceConnected(order.Kitchen.Cell, order.Table.Cell);
        private bool CollectBuffetServing(DiningOrder order, CellCoord cell, TraversalPolicy policy, bool residentMeal = false)
        {
            if (!CanContinueOrder(order, residentMeal) || policy == null || !AtStation(cell, order.Kitchen, policy) || !PrepareDish(order)) return false;
            order.DishCell = cell; return true;
        }

        private bool ReturnMeal(DiningOrder order, CellCoord cell, bool deferDrop)
        {
            if (!order.Prepared) { order.Reservation.Release(); return true; }
            CellCoord location = ReturnCell(order, cell);
            if (DropDish(order.Dish, location, order.Menu.Item)) { order.Dish = null; return true; }
            if (deferDrop) { pendingMealDrops.Add((location, order.Menu.Item, false, order.Dish)); order.Dish = null; }
            return deferDrop;
        }

        private CellCoord ReturnCell(DiningOrder order, CellCoord guestCell) => order.PortableBuffet ? guestCell : order.Phase == ShopPhase.Eating
            ? order.DishCell : order.Unreachable ? order.DishCell : cookLocation?.Invoke(order.Service.Cook) ?? order.DishCell;

        private bool HasMealCheckout(ShopStation kitchen, CellCoord pickup, CellCoord seat, TraversalPolicy policy)
        {
            foreach (var till in checkouts)
                if (rooms.AreServiceConnected(kitchen.Cell, till.Cell) && Approach(pickup, till, policy) is { } toTill &&
                    Route(toTill.Steps.Count > 0 ? toTill.Steps[toTill.Steps.Count - 1].To : pickup, seat, true, policy) != null) return true;
            return false;
        }

        private bool ReturnCustomerMeal(Shopper customer, bool deferDrop)
        {
            var order = customer.Dinner;
            if (order.PortableBuffet) order.DishCell = customer.Cell;
            if (order.Paid && order.Dish?.Available(order.Menu.Item) > 0)
            {
                if (!order.Dish.Transfers.TryTransferProductTo(customer.Purchases.Transfers, order.Menu.Item, 1))
                    throw new InvalidOperationException("Paid meal cannot enter its owner's purchase bag.");
                customer.BoughtItems.Add(order.Menu.Item); customer.NonCarriedPurchases--;
                RetireVisitorStock(order.Dish); order.Dish = null;
                return true;
            }
            bool returned = ReturnMeal(order, customer.Cell, deferDrop);
            if (returned && order.Prepared) customer.Handling.Hold();
            return returned;
        }

        private void CloseOrder(DiningOrder order)
        {
            if (order.Dish != null) { RetireVisitorStock(order.Dish); order.Dish = null; }
            order.Service.OpenOrders--;
            order.Dequeue();
            facilities.ReleaseSeat(order.Table.Id, order.Guest);
        }
    }
}
