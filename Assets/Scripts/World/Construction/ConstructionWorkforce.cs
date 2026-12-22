using ConstructionSite = DungeonStory.World.Construction.ConstructionSite<DungeonStory.World.Construction.IConstructionBlueprint>;
using System;
using DungeonStory.World.Hauling;
using System.Collections.Generic;
using DungeonStory.World.Industry;
using DungeonStory.World.Inventory;
using DungeonStory.World.Navigation;
using DungeonStory.World.Residents;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Construction
{
    public enum ConstructionWorkerStage { Idle, ToSupply, ToSite, Building, ToRecovery, Returning, GroundPickup, GroundDeposit, Harvesting, ToRestockSupply, ToRestockDestination, InstallingAccess }

    public readonly struct ConstructionWorkerSnapshot
    {
        public string Id { get; }
        public ResidentAutonomy Autonomy { get; }
        public CellCoord Cell { get; }
        public InventorySnapshot Bag { get; }
        public string CarriedIndividualItem { get; }
        public int CarriedIndividualUnits { get; }
        public BuilderQualifications Qualifications { get; }
        public bool Paused { get; }
        public bool ExternalDispatch { get; }
        public bool Escorting { get; }
        public bool IsCarried { get; }
        public ConstructionWorkerStage Stage { get; }
        public string SiteId { get; }
        public string SourceId { get; }
        public string Item { get; }
        public int Units { get; }
        public bool PreparingSupplies { get; }
        public bool TakingFieldMeal { get; }
        public CellCoord GroundPickupCell { get; }
        public CellCoord? NextCell { get; }
        public float TravelFraction { get; }
        public float TravelLift { get; }
        public double WalkingCellsPerSecond { get; }
#if DUNGEONSTORY_GRID_RENDERED_QA
        public long PickedUnits { get; }
        public long PickupTrips { get; }
        public int LargestPickup { get; }
        public long DeliveredUnits { get; }
        public long RestockedUnits { get; }
        public long WalkedSteps { get; }
        public double LabourSeconds { get; }
        public double AcceptedWorkUnits { get; }
#endif
        internal ConstructionWorkerSnapshot(ConstructionWorker worker)
        {
            Id = worker.Id; Cell = worker.Cell; Bag = worker.Bag; Qualifications = worker.Qualifications; Paused = worker.Paused; ExternalDispatch = worker.ExternalDispatch; Stage = worker.Stage;
            CarriedIndividualItem = worker.CarriedIndividualItem; CarriedIndividualUnits = worker.CarriedIndividualUnits;
            Escorting = worker.Escort is { Medical: false };
            IsCarried = worker.IsCarried;
            Autonomy = worker.Autonomy;
            SiteId = worker.SiteId; SourceId = worker.SourceId; Item = worker.Item; Units = worker.Units;
            PreparingSupplies = worker.GatheringProvisions;
            TakingFieldMeal = worker.TakingFieldMeal;
            GroundPickupCell = worker.GroundPickupCell; NextCell = worker.NextCell; TravelFraction = worker.TravelFraction;
            TravelLift = worker.TravelLift;
            WalkingCellsPerSecond = worker.Navigation.Walking * 100 / worker.Navigation.Definition.WalkCost;
#if DUNGEONSTORY_GRID_RENDERED_QA
            PickedUnits = worker.PickedUnits; PickupTrips = worker.PickupTrips; LargestPickup = worker.LargestPickup;
            DeliveredUnits = worker.DeliveredUnits; RestockedUnits = worker.RestockedUnits;
            WalkedSteps = worker.WalkedSteps; LabourSeconds = worker.LabourSeconds; AcceptedWorkUnits = worker.AcceptedWorkUnits;
#endif
        }
    }

    // A resident observes this worker throughout its routine. Commands remain with the workforce.
    [DungeonStory.World.Loading.PrepareOnWorldLoad(nameof(ChoosePickup), nameof(TryWorkAt), nameof(Advance), nameof(AssignAvailableWork), nameof(ChooseJob),
        nameof(Execute), nameof(WorkInputs), nameof(TryChooseRestock), nameof(TryAddDeliveryLine), nameof(FreeCarryUnits), nameof(Drops),
        nameof(ContinueDeliveries), nameof(TryBeginDelivery), nameof(BeginPickup), nameof(CollectReservedStock))]
    internal sealed partial class ConstructionWorker : IRoutineWorker, ITravelPack
    {
        public string Id => actor.Id;
        public ResidentAutonomy Autonomy => actor.Autonomy;
        public void LearnProficiency(string skill, double xp, double ceiling) => actor.LearnProficiency(skill, xp, ceiling);
        internal bool CanWork => (Autonomy & ResidentAutonomy.Work) != 0;
        private bool CanMoveIndependently => (Autonomy & ResidentAutonomy.Move) != 0;
        public CellCoord Cell => actor.Cell;
        private readonly StockInventory cargo;
        internal BuilderQualifications Qualifications { get; }
        public InventorySnapshot Bag => cargo.Snapshot;
        internal string CarriedIndividualItem => cargo.HauledProduct;
        internal int CarriedIndividualUnits => cargo.HauledUnits;
        internal SavedStockLot[] CaptureFood() => cargo.CaptureLots();
        public bool HasCargo => cargo.CountedTotal > 0 || cargo.HauledUnits > 0;
        private ProductPickup deferredPickup;
        private bool deferredCargo;
        internal bool CarriesIndividualKind(string item) => cargo.IsIndividualProduct(item);
        private int FreightCount(string item) => cargo.HauledProduct==item ? cargo.HauledUnits : cargo.Count(item);
        internal bool CollectActivityPickup(PickupReservation pickup)
        {
            if (!CanApproachActivity(true)) return false;
            var before = cargo.Snapshot; int physical = cargo.HauledUnits;
            if (!pickup.Collect(cargo, CarryFactor)) return false;
            ReportCollectedCargo(before, physical); return true;
        }
        public void PauseForItemHandling() => Navigation.PauseForItemHandling();
        private void ReportCollectedCargo(InventorySnapshot before, int physicalBefore)
        {
            var after = cargo.Snapshot;
            if (after.Total != before.Total || cargo.HauledUnits != physicalBefore) PauseForItemHandling();
            for (int i = 0; i < after.StackCount; i++)
            {
                var row = after.GetStack(i);
                system.RecordMaterialCollected(Id, row.Item, row.Count - before.Count(row.Item), StockUse.Usable, Cell);
            }
            system.RecordMaterialCollected(Id, cargo.HauledProduct, cargo.HauledUnits - physicalBefore, StockUse.Usable, Cell);
        }
        internal bool ReserveActivityCargo(string owner, string item, int units, out StockReservation reservation, StockUse use = StockUse.Usable)
        {
            reservation = default;
            return CanApproachActivity(true) && !OnExpedition && units > 0 &&
                cargo.TryReserve(owner, item, units, use, out reservation);
        }
        internal ConstructionWorkerSnapshot Snapshot => new ConstructionWorkerSnapshot(this);
        public bool Paused { get; private set; }
        internal bool OnExpedition => actor.OnExpedition;
        internal bool WithoutHomeDuty => WaitingForOrder && !OnExternalDuty && !actor.IsVisiting &&
            !Navigation.HasActivityRoute && system.Shipments.LoadedBy(Id) == null;
        internal bool CanLeaveForExpedition => WithoutHomeDuty && CanWork && CanMoveIndependently &&
            actor.HasCombatBody && actor.Walking > 0;
        internal bool CanUseExpeditionPack
        {
            get
            {
                if (!OnExpedition || !WithoutHomeDuty || cargo.AvailableSpace != cargo.Capacity - cargo.Total) return false;
                var bag = cargo.Snapshot;
                for (int i = 0; i < bag.StackCount; i++)
                {
                    var stack = bag.GetStack(i);
                    if (stack.Available != stack.Count) return false;
                }
                return true;
            }
        }
        int ITravelPack.Available(string item) => CanUseExpeditionPack && item != null ? cargo.ProductAvailable(item) : 0;
        int ITravelPack.FreeUnits(string item) => CanUseExpeditionPack ? cargo.FreeProductUnits(item, CarryFactor) : 0;
        bool ITravelPack.TryReceive(StockInventory.TransferPort source, string item, int units)
        {
            if (!CanUseExpeditionPack || units <= 0 || units > cargo.FreeProductUnits(item, CarryFactor) ||
                !source.TryTransferProductTo(cargo.Transfers, item, units, CarryFactor)) return false;
            PauseForItemHandling(); ResetJob(); return true;
        }
        bool ITravelPack.TryGiveTo(StockInventory.TransferPort destination, string item, int units)
        {
            if (!CanUseExpeditionPack || item == null || units <= 0 || !cargo.Transfers.TryTransferProductTo(destination, item, units)) return false;
            PauseForItemHandling(); ResetJob(); return true;
        }
        bool ITravelPack.TryReserve(string owner, string item, int units, out StockReservation reservation)
        {
            reservation = default;
            return CanUseExpeditionPack && !string.IsNullOrWhiteSpace(owner) && units > 0 && cargo.TryReserve(owner, item, units, out reservation);
        }
        internal void ReadExpeditionCondition(out bool downed, out bool wounded)
        { downed = actor.IsDowned; wounded = actor.Wounded; }
        internal WorkerDuty Duty { get; }
        internal bool OnExternalDuty => Duty.IsBusy || actor.CapturedAway || HostileCaptor!=null;
        internal EscortWorker Escort => Duty.Escort;
        bool IRoutineWorker.Paused => Paused || actor.IsDowned || OnExternalDuty;
        private bool HasUnassignedLoad => Stage == ConstructionWorkerStage.Returning && SourceId == null && HasCargo;
        internal bool HasCarriedCareUnits(string item, int minimum) => item != null && minimum > 0 &&
            HasUnassignedLoad && cargo.Available(item) >= minimum;
        internal bool HasRetainedMedicalCargo(string item, int count) => count > 0 && item != null &&
            Stage == ConstructionWorkerStage.Returning && cargo.CountedTotal == count && cargo.HauledUnits == 0 &&
            cargo.Available(item) == count && system.Shipments.LoadedBy(Id) == null;
        internal bool TryResumeMedicalCargo(string item, int count, out EscortWorker traveler)
        {
            traveler = null;
            if (!CanWork || !CanMoveIndependently || Paused || actor.IsVisiting || OnExternalDuty ||
                Navigation.HasActivityRoute || Navigation.Evacuating || !HasRetainedMedicalCargo(item, count)) return false;
            // Cancel only the ordinary return plan; the same counted units remain in this worker's bag.
            ResetJob();
            traveler = Duty.ReserveEscort(null, default, medical: true);
            return true;
        }
        internal bool HasFieldMaterial(string item, int count = 1) => count > 0 && cargo.CountedTotal == count && HasCarriedCareUnits(item, count);
        internal bool CanAttendWithFieldMaterial(string item, int count = 1) => CanWork && Duty.CanResumeClinicalWork(item, count);
        // A restored order must reclaim its original stock before an obsolete assignment is released.
        internal bool CollectFieldMaterial(EscortWorker responder, string item, PickupReservation pickup)
        {
            if (Escort != responder || responder == null || !responder.Medical || HasCargo) return false;
            var before = cargo.Snapshot; int physical = cargo.HauledUnits;
            if (!pickup.Collect(cargo, CarryFactor)) return false;
            ReportCollectedCargo(before, physical);
            // Returning with no destination is the ordinary saved state for an unassigned load.
            ResetJob();
            return true;
        }
        internal bool CollectAdditionalCareMaterial(EscortWorker escort, string item, PickupReservation claim)
        {
            if (escort == null || Escort != escort || !escort.Medical || !HasUnassignedLoad) return false;
            var before = cargo.Snapshot; int physical = cargo.HauledUnits;
            if (!claim.Collect(cargo, CarryFactor)) return false;
            ReportCollectedCargo(before, physical);
            // Item/Units describe one returnable stack. Other stacks stay in the bag.
            Units = cargo.Count(Item);
            system.MarkChanged();
            return true;
        }
        internal bool CanServeFromCareBag(EscortWorker escort, string item) =>
            escort != null && Escort == escort && escort.Medical && !Paused && !actor.IsDowned &&
            !actor.IsVisiting && HasCarriedCareUnits(item, 1);
        internal bool ReserveFieldMaterial(string item, int count, out PickupReservation reservation) =>
            cargo.TryReservePickup(Id, item, count, out reservation);

        private bool capacityBlockedSearch;
        private FieldWork unavailableKinds;
        private bool Allows(CharacterPerformance formula)
        {
            if (formula == null || formula.AllowsWork(actor)) return true;
            capacityBlockedSearch = true;
            return false;
        }
        private enum DispatchOwner { Automatic, Manual, Routine }
        private DispatchOwner dispatchOwner;
        internal bool ExternalDispatch => dispatchOwner != DispatchOwner.Automatic;
        internal bool RoutineControlled => dispatchOwner == DispatchOwner.Routine;
        private ConstructionWorkerStage stage;
        public ConstructionWorkerStage Stage
        {
            get => stage;
            private set
            {
                if (stage == value) return;
                if (HasStoreDestination(stage) != HasStoreDestination(value))
                    workforce.TrackStoreTrip(this, HasStoreDestination(value));
                stage = value;
            }
        }
        private static bool HasStoreDestination(ConstructionWorkerStage value) =>
            value == ConstructionWorkerStage.GroundPickup || value == ConstructionWorkerStage.GroundDeposit ||
            value == ConstructionWorkerStage.Returning || value == ConstructionWorkerStage.ToRecovery;

        internal (long matching, long total) IncomingLoad(string item)
        {
            if (Stage == ConstructionWorkerStage.GroundDeposit) return (cargo.Count(item), cargo.CountedTotal);
            if (Stage == ConstructionWorkerStage.GroundPickup)
                return ((long)cargo.Count(item) + (Item == item ? Units : 0), (long)cargo.CountedTotal + Units);
            return (Item == item ? Units : 0, Units);
        }
        public string SiteId { get; private set; }
        public string SourceId { get; private set; }
        public string Item { get; private set; }
        public int Units { get; private set; }
        public CellCoord GroundPickupCell => TargetCell;
        internal string HostileCaptor;
        internal Func<DungeonStory.World.Industry.CaptorMotion> HostileMotion;
        internal bool HostileCarrying;
        internal bool CapturedAway => actor.CapturedAway;
        internal bool CanHostileTarget => !actor.IsVisiting && !actor.CapturedAway && !Navigation.Motion.Active && !Duty.IsBusy && HostileCaptor==null;
        internal bool CanHostileCarry => actor.IsDowned && !actor.IsVisiting && !actor.CapturedAway && !Duty.HasIndependentDuty;
        internal void CarryStep(CellCoord previous,CellCoord next) => actor.CompleteStep(new TraversalStep(previous,next));
        internal bool IsCarried => HostileCarrying || Duty.Rescue?.Carrying == true;
        public CellCoord? NextCell => HostileCarrying ? new CellCoord(Cell.X+Math.Sign(HostileMotion().X-Cell.X),Cell.Y) : IsCarried ? Duty.Rescue.Carrier.NextCell : Escort?.SharedNextCell ?? Navigation.NextCell;
        public float TravelFraction => HostileCarrying ? Math.Abs(HostileMotion().X-Cell.X) : IsCarried ? Duty.Rescue.Carrier.Fraction :
            Escort?.SharedNextCell != null ? Escort.SharedFraction : Navigation.Fraction;
        internal float TravelLift => HostileCarrying ? HostileMotion().Y-Cell.Y : IsCarried ? Duty.Rescue.Carrier.Lift :
            Escort?.SharedNextCell != null ? Escort.SharedLift : Navigation.Lift;
#if DUNGEONSTORY_GRID_RENDERED_QA
        public long PickedUnits { get; private set; }
        public long PickupTrips { get; private set; }
        public int LargestPickup { get; private set; }
        public long DeliveredUnits { get; private set; }
        internal long RestockedUnits { get; private set; }
        public long WalkedSteps => Navigation.WalkedSteps;
        public double LabourSeconds { get; private set; }
        internal double AcceptedWorkUnits { get; private set; }
#endif
        private readonly WorldActor actor;
        internal readonly WorkerNavigation Navigation;
        private GroundPickup groundPickup;
        private readonly HaulBooking<PickupReservation, StockInventory> delivery = new();
        private IWorkDeliveryDestination Destination => (IWorkDeliveryDestination)delivery.Current.Destination;
        internal string DeliveryKind => Destination?.DeliveryKind;
        internal bool UsedGroundDetour { get; private set; }
        internal IReadOnlyList<HaulLine> Drops => delivery.Additional;
        internal bool IsAssignedTo(string id)
        {
            if (SiteId == id) return true;
            var queued = Drops;
            for (int i = 0; i < queued.Count; i++) if (queued[i].SiteId == id) return true;
            return false;
        }
        private WorkArea targetArea;
        // The supply choice already proved the loaded leg from its selected pickup face.
        private PathResult plannedDelivery;
        private CellCoord TargetCell => hunted?.Cell ?? targetArea.Origin;
        private double RetryDelay;
        private (long work, long grid, long links, long bag, long environment, CellCoord cell, bool mobile, double carrying)? lastUnavailable;
        private (long, long, long, long, long, CellCoord, bool, double) WorkInputs =>
            (system.WorkRevision + (system.CollectionSources?.Revision ?? 0), system.Travel.GridRevision, system.Travel.Navigation.Revision, cargo.Revision,
            system.Travel.Navigation.GetTraversalRevision(Navigation.Policy), Cell, Navigation.CanWalk, CarryFactor);

        private readonly ConstructionWorkforce workforce;
        internal ConstructionWorkforce Crew => workforce;
        private ConstructionSystem system => workforce.System;

        internal ConstructionWorker(WorldActor actor, StockInventory bag, ConstructionWorkforce workforce, TraversalPolicy policy, BuilderQualifications qualifications)
        {
            this.actor = actor;
            this.workforce = workforce;
            cargo = bag;
            cargo.ContentsChanged += OnCarriedContentsChanged;
            Navigation = new WorkerNavigation(policy, actor, CanCarryCurrentLoad);
            Qualifications = qualifications ?? new BuilderQualifications();
            Duty = new WorkerDuty(this);
        }

        internal bool CanOrderGroundHaul => CanWork && CanMoveIndependently && Navigation.CanWalk &&
            RoutineControlled && !OnExternalDuty && !Paused && !actor.IsDowned && !actor.IsVisiting &&
            !Navigation.Evacuating && (workforce.HaulSpeed == null || workforce.HaulSpeed.AllowsWork(actor));

        internal bool CanTakeDependent => CanWork && CanMoveIndependently && Navigation.CanWalk &&
            RoutineControlled && !OnExternalDuty && !Paused && !actor.IsDowned && !actor.IsVisiting;
        internal void ResetJob()
        {
            if (Stage == ConstructionWorkerStage.Harvesting)
            {
                system.Ground.ReleaseHarvest(TargetCell, Id);
                ReleaseHunt();
            }
            CancelFieldStop();
            workforce.ReleaseAssignment(this);
            delivery.Cancel();
            UsedGroundDetour = false;
            groundPickup.Release();
            groundPickup = default;
            plannedDelivery = default;
            Navigation.SetPath(null);
            SiteId = SourceId = null;
            RefreshReturnLoad();
            RetryDelay = 0;
            lastUnavailable = null;
            system.MarkChanged();
        }

        private void RefreshReturnLoad()
        {
            Item = cargo.HauledProduct ?? cargo.FirstItem(); Units = FreightCount(Item);
            Stage = Item == null ? ConstructionWorkerStage.Idle : ConstructionWorkerStage.Returning;
            if (Item == null) packedForWork = false;
        }
        private void OnCarriedContentsChanged()
        {
            if (deferredCargo || deferredPickup != null) return;
            if (!OnExpedition && !WaitingForOrder) return;
            RefreshReturnLoad(); system.MarkChanged();
        }

        internal void ReleaseBagNotifications() => cargo.ContentsChanged -= OnCarriedContentsChanged;

        // False means this ready worker should be first to request a route next tick.
        internal bool Advance(double seconds, bool allowNewRoute)
        {
            Navigation.SteeringConsumedTick=false;
            Navigation.MotionConsumedTick=false;
            if(!IsCarried && !actor.IsVisiting && workforce.MotionProfile!=null &&
                (Navigation.Motion.Active || !system.Travel.Navigation.HasMotionSupport(Cell,Navigation.Policy)))
                Navigation.AdvanceMotion(system.Travel,workforce.MotionProfile,seconds,injury=>workforce.MotionLanded?.Invoke(Id,injury),workforce.MotionIceCoverage);
            if(Navigation.MotionConsumedTick)return true;
            var steering=actor.IsDowned || OnExternalDuty ? null : workforce.CombatDestination?.Invoke(Id,Cell);
            Navigation.BeginWorkStep(system.Travel,seconds,!steering.HasValue && !Paused && !actor.IsDowned && !OnExternalDuty);
            if(!actor.IsDowned && !OnExternalDuty && ConsumeCombatSteering(steering,seconds))return true;
            ReconcileFoodDelivery();
            if (Stage == ConstructionWorkerStage.Harvesting && (actor.IsDowned ||
                !system.Ground.TryGetAssignment(TargetCell, Id, out var harvest) || harvest.WorkerId != Id)) ResetJob();
            if (!CanWork)
            {
                if (HasAssignedWork) ResetJob();
                return true;
            }
            if (Paused || actor.IsDowned || OnExternalDuty) return true;
            if (Navigation.IsHandlingItem) return true;
            if (RetryDelay > 0) { RetryDelay -= seconds; if (RetryDelay > 1e-9) return true; }
            if (WaitingForOrder)
            {
                if (ExternalDispatch) return true;
                var revisions = WorkInputs;
                if (lastUnavailable.HasValue && lastUnavailable.Value == revisions && unavailableKinds == FieldWork.All) return true;
                if (!allowNewRoute) return false;
                if (!ChooseJob()) { if (!capacityBlockedSearch) { lastUnavailable = revisions; unavailableKinds = FieldWork.All; } RetryDelay = .5; return true; }
                lastUnavailable = null;
            }
            if (Stage == ConstructionWorkerStage.InstallingAccess) AdvanceAccess(seconds);
            else if (!AdvanceFieldStop(seconds))
            {
                if (hunted != null) AdvanceHunt(seconds);
                else Execute(seconds);
            }
            return true;
        }
        private bool combatSteeringActive;
        private bool ConsumeCombatSteering(CellCoord? destination,double seconds)
        {
            if(!destination.HasValue)
            {
                if(combatSteeringActive){Navigation.SetPath(null);combatSteeringActive=false;}
                return false;
            }
            if(!combatSteeringActive){Navigation.SetPath(null);combatSteeringActive=true;}
            Navigation.AdvanceCombatSteering(system.Travel,destination.Value,seconds);
            return true;
        }
        private bool ChooseJob(FieldWork allowed = FieldWork.All, long haulCostLimit = long.MaxValue)
        {
            using var routes = Navigation.BeginRouteSelection(system.Travel);
            capacityBlockedSearch = false;
            bool carrying = HasCargo;
            bool haul = (allowed & FieldWork.Hauling) != 0;
            var field = allowed & FieldWork.HarvestOrders;
            if (carrying && PackedForWork && field != 0 && ChooseHarvest(field)) return true;
            if (carrying && system.Shipments.LoadedBy(Id) is ShipmentTrip loaded)
                return haul && TryResumeShipment(loaded);
            if (haul && carrying && TryChooseCarriedDelivery(StockUse.Usable)) return true;
            if (haul && !carrying && system.Shipments.Count != 0 && system.Shipments.TryAssign(this)) return true;
            if (haul && !carrying && TryChooseRestock(haulCostLimit)) return true;
            var sites = system.Sites;
            for (int index = 0; index < sites.Count; index++)
            {
                if (TryWorkAt(sites[index], carrying, allowed)) return true;
            }
            if (carrying) return haul && TryChooseCarriedDelivery(StockUse.Disposal) || ChooseReturn();
            bool gather = (allowed & FieldWork.Harvesting) != 0;
            if (haul && gather && NeedsCollection() && GroundHauling.ChoosePickup(this, haulCostLimit)) return true;
            return field != 0 && ChooseHarvest(field) || haul && GroundHauling.ChoosePickup(this, haulCostLimit);
        }

        internal bool TryStartShipment(OutboundShipment order)
        {
            int units = Math.Min(order.Free, FreeCarryUnits(order.Item));
            if (units <= 0 || !Allows(workforce.HaulSpeed) || !Navigation.TryPlan(system.Travel, Cell, order.Source.Area,
                order.Destination, out var pickup, out var outward)) return false;
            var trip = new ShipmentTrip(order, Id);
            return BeginPickup(trip, order.Source, trip, order.Item, units, (pickup, outward), false);
        }

        private bool TryResumeShipment(ShipmentTrip trip)
        {
            if (!Allows(workforce.HaulSpeed) || !Navigation.TryPlan(system.Travel, Cell, trip.Area, out var route) ||
                !delivery.TryAssignCarried(new HaulLine(trip, trip.Order.Item, trip.CargoUnits))) return false;
            Stage = ConstructionWorkerStage.ToSite;
            SiteId = trip.Id; SourceId = trip.Order.Source.Id; Item = trip.Order.Item; Units = trip.CargoUnits;
            Navigation.SetPath(route);
            return true;
        }

        private bool TryChooseRestock(long haulCostLimit)
        {
            if (!Allows(workforce.HaulSpeed)) return false;
            var demands = system.Restocking;
            IWorkStockSource source = null;
            IWorkDeliveryDestination destination = null;
            (PathResult pickup, PathResult outward) route = default;
            string item = null;
            int quantity = 0;
            double bestCostPerRelievedUnit = double.PositiveInfinity;
            for (int i = 0; i < demands.DemandCount; i++)
            {
                var demand = demands.ReadDemand(i);
                int need = Math.Min(demand.Available, FreeCarryUnits(demand.Item));
                if (need <= 0 || demand.UnfilledFraction <= 0) continue;
                // Compare destinations by time to first relief as well as throughput.
                // The geometric mean of the trip cost and unit cost prevents
                // a distant full load from starving a nearby small harvest.
                double upperCost = bestCostPerRelievedUnit * Math.Sqrt(need) * demand.UnfilledFraction;
                long costLimit = upperCost >= long.MaxValue ? long.MaxValue : (long)Math.Ceiling(upperCost);
                if (!NearbyHaulPlanner.TryFindSupply(this, demand.Destination, demand.Destination.Area,
                    demand.Item, need, out var candidate, out var candidateRoute, out int units,
                    Math.Min(costLimit, haulCostLimit))) continue;
                long cost = candidateRoute.pickup.Cost + candidateRoute.outward.Cost;
                double costPerRelievedUnit = Math.Max(1, cost) / (Math.Sqrt(units) * demand.UnfilledFraction);
                if (costPerRelievedUnit >= bestCostPerRelievedUnit) continue;
                source = candidate; destination = demand.Destination; route = candidateRoute;
                item = demand.Item; quantity = units; bestCostPerRelievedUnit = costPerRelievedUnit;
            }
            // Fulfil an explicit facility request before putting loose goods into
            // storage. Compare the actual load and complete trip, weighted by the
            // owner's unfilled fraction (which already excludes incoming reservations).
            if (source == null || !BeginPickup(source, source, destination, item, quantity, route, true)) return false;
            return true;
        }

        private bool TryChooseCarriedDelivery(StockUse use)
        {
            if (!Allows(workforce.HaulSpeed)) return false;
            var demands = system.Restocking;
            IWorkDeliveryDestination destination=null;
            string item=null; int quantity=0; PathResult selectedRoute=null;
            double best=double.PositiveInfinity;
            for (int i = 0; i < demands.DemandCount; i++)
            {
                var offer = demands.ReadDemand(i);
                if (offer.Destination.Use != use || offer.UnfilledFraction<=0) continue;
                int units = Math.Min(offer.Available, cargo.Available(offer.Item, use));
                if (units <= 0 || !Navigation.TryPlan(system.Travel, Cell, offer.Destination.Area, out var route)) continue;
                double cost=Math.Max(1,route.Cost)/(units*offer.UnfilledFraction);
                if(cost>=best)continue;
                best=cost;destination=offer.Destination;item=offer.Item;quantity=units;selectedRoute=route;
            }
            if(destination==null || !delivery.TryAssignCarried(new HaulLine(destination,item,quantity,use)))return false;
            packedForWork = false;
            Stage=ConstructionWorkerStage.ToRestockDestination;SiteId=destination.Id;
            SourceId=null;Item=item;Units=quantity;Navigation.SetPath(selectedRoute);
            return true;
        }

        private bool TryWorkAt(ConstructionSite site, bool carrying, FieldWork allowed = FieldWork.All)
        {
            if (site.IsCancelled)
            {
                return (allowed & FieldWork.Hauling) != 0 && !carrying && ChooseRecovery(site);
            }
            if (!system.IsSiteCleared(site))
            {
                if (carrying || (allowed & FieldWork.Construction) == 0) return false;
                var footprint = site.Definition.ShapeAt(site.Rotation);
                for (int i = 0; i < footprint.Count; i++)
                {
                    var offset = footprint.GetOffset(i);
                    var cell = new CellCoord(site.Cell.X + offset.X, site.Cell.Y + offset.Y);
                    if (system.Ground.TryGetNode(cell, out var node) && node.Wild == null && TryChooseHarvest(node)) return true;
                }
                return false;
            }
            if ((allowed & FieldWork.Construction) != 0 && !carrying && system.CanWorkOnSite(site) && site.CanWork(Qualifications) && HasCrewOpening(site) && Allows(workforce.BuildSpeed))
            {
                if (!Navigation.TryPlan(system.Travel, Cell, site.Area, out var route)) return TryEquipAccess(site.Area, site.Id);
                ClaimConstruction(site); Navigation.SetPath(route);
                return true;
            }
            if ((allowed & FieldWork.Hauling) == 0 || !site.NeedsDelivery) return false;
            var materials = site.MaterialItems;
            for (int materialIndex = 0; materialIndex < materials.Count; materialIndex++)
            {
                string item = materials[materialIndex];
                int need = site.UnclaimedDelivery(item);
                if (need <= 0) continue;
                if (carrying)
                {
                    int carried = cargo.UsableCount(item);
                    if (!Allows(workforce.HaulSpeed) || carried == 0 ||
                        !Navigation.TryPlan(system.Travel, Cell, site.Area, out var route)) continue;
                    int units = Math.Min(need, carried);
                    if (!delivery.TryAssignCarried(new HaulLine(site, item, units))) continue;
                    packedForWork = false;
                    Stage = ConstructionWorkerStage.ToSite; SiteId = site.Id; SourceId = null;
                    Item = item; Units = units; Navigation.SetPath(route);
                    return true;
                }
                if (ChoosePickup(site, site.Area, item, need)) return true;
            }
            return !carrying && workforce.FieldPolicy != null &&
                !Navigation.TryPlan(system.Travel, Cell, site.Area, out _) && TryEquipAccess(site.Area, site.Id);
        }

        private bool WaitingForOrder => Stage == ConstructionWorkerStage.Idle || Stage == ConstructionWorkerStage.Returning && SourceId == null;
        public bool AwaitsDispatch => !OnExternalDuty && !actor.IsDowned && !Paused && ExternalDispatch && !Navigation.HasActivityRoute && WaitingForOrder;
        public bool HasAssignedWork => !WaitingForOrder;
        // A return trip may collect another pile on the way to the same store.
        public bool IsDeliveringCargo => HasCargo && HasAssignedWork &&
            Stage is ConstructionWorkerStage.ToSite or ConstructionWorkerStage.ToRestockDestination or
                ConstructionWorkerStage.Returning or ConstructionWorkerStage.GroundPickup or ConstructionWorkerStage.GroundDeposit;
        public bool CanResumeWork => CanWork && Stage != ConstructionWorkerStage.Idle && !AwaitsDispatch;
        public string WorkTarget => SiteId ?? SourceId;

        bool IRoutineWorker.CanTraverse(TraversalStep step) =>
            system.Travel.Navigation.IsStepCurrent(step, Navigation.Policy);
        bool IRoutineWorker.TryGetStepDuration(TraversalStep step, out double duration) =>
            system.Travel.Navigation.TryGetStepDuration(step, Navigation.Policy, out duration);

        internal void UseExternalDispatch(bool external)
        {
            if (ExternalDispatch == external) return;
            ResetJob();
            dispatchOwner = external ? DispatchOwner.Manual : DispatchOwner.Automatic;
        }

        internal void RestoreDispatchControl() => dispatchOwner = DispatchOwner.Manual;

        private Func<bool> acceptsRoutineCommands, continueBuildingHere;
        internal bool AcceptsManualPause => acceptsRoutineCommands == null || acceptsRoutineCommands();

        internal bool ClaimForRoutine(bool restoring, Func<bool> acceptsCommands, Func<bool> mayBuildAfterDelivery)
        {
            if (!restoring && OnExternalDuty || dispatchOwner != (restoring ? DispatchOwner.Manual : DispatchOwner.Automatic)) return false;
            // Keep the current job and cargo. The routine chooses its first order when this job finishes.
            continueBuildingHere = mayBuildAfterDelivery ?? throw new ArgumentNullException(nameof(mayBuildAfterDelivery));
            acceptsRoutineCommands = acceptsCommands ?? throw new ArgumentNullException(nameof(acceptsCommands));
            dispatchOwner = DispatchOwner.Routine;
            return true;
        }

        internal bool ReleaseFromRoutine()
        {
            if (!RoutineControlled) return false;
            acceptsRoutineCommands = continueBuildingHere = null;
            if (!OnExternalDuty) UseExternalDispatch(false);
            else dispatchOwner = DispatchOwner.Automatic;
            return true;
        }

        public bool CanMoveForActivity => Navigation.CanWalk && CanApproachActivity(false);
        public bool CanApproachActivity(bool acceptHeldCargo) => CanMoveIndependently && RoutineControlled && !OnExternalDuty && !Paused && !actor.IsDowned &&
            !Navigation.Evacuating && CanResumeLocalActivity(acceptHeldCargo);
        public bool CanResumeLocalActivity(bool acceptHeldCargo) => acceptHeldCargo
            ? WaitingForOrder : Stage == ConstructionWorkerStage.Idle && !HasCargo;

        public bool CanYieldForCare => RoutineControlled && !OnExternalDuty && !Paused && !actor.IsDowned && !Navigation.Evacuating && !HasCargo;
        public bool CanYieldForSurvivalCare => CanMoveIndependently && RoutineControlled && !OnExternalDuty && !Paused && !actor.IsDowned && !Navigation.Evacuating;

        internal bool InterruptForRoutine()
        {
            if (!RoutineControlled || Paused || OnExternalDuty) return false;
            if (!WaitingForOrder) ResetJob();
            else if (!Navigation.Evacuating) Navigation.StopActivityMovement();
            return true;
        }

        internal bool CanEvacuate => CanMoveIndependently && RoutineControlled && !OnExternalDuty && !Paused && !actor.IsDowned && WaitingForOrder &&
            (!Navigation.HasActivityRoute || Navigation.Evacuating);

        internal bool AssignAvailableWork(FieldWork allowed, long haulCostLimit = long.MaxValue)
        {
            if (!CanWork || !RoutineControlled || !AwaitsDispatch) return false;
            var inputs = WorkInputs;
            if (!lastUnavailable.HasValue || lastUnavailable.Value != inputs) unavailableKinds = FieldWork.None;
            if ((unavailableKinds & allowed) == allowed) return false;
            if (ChooseJob(allowed, haulCostLimit)) { lastUnavailable = null; return true; }
            // A bounded miss can become eligible without a stock or navigation revision.
            if (haulCostLimit != long.MaxValue && (allowed & FieldWork.Hauling) != 0) return false;
            if (!capacityBlockedSearch) { lastUnavailable = inputs; unavailableKinds |= allowed; }
            return false;
        }

        internal bool AcceptSite(ConstructionSite site) => CanWork && !RoutineControlled && AwaitsDispatch && system.Shipments.LoadedBy(Id) == null && TryWorkAt(site, cargo.CountedTotal > 0);
        internal bool ReturnCargoOnRequest() => CanWork && !RoutineControlled && AwaitsDispatch && HasCargo && system.Shipments.LoadedBy(Id) == null && ChooseReturn();

        private bool ChooseHarvest(FieldWork allowed)
        {
            var nodes = system.Ground.Nodes;
            for (int i = 0; i < nodes.Count; i++)
            {
                var node = nodes[i];
                if (node.OrderedUnits <= 0 || node.WorkerId != null) continue;
                var kind = node.Wild == null ? FieldWork.Harvesting :
                    node.Wild.Mood == WildlifeMood.Dead ? FieldWork.Butchery : FieldWork.Hunting;
                if ((allowed & kind) != 0 && TryChooseHarvest(node)) return true;
            }
            return false;
        }

        private bool TryChooseHarvest(IHarvestNode node, PathResult preparedRoute = null)
        {
            if (node.OrderedUnits == 0 || node.WorkerId != null || !system.Ground.CanWorkHarvest(node)) return false;
            if (node.Wild != null) return ChooseHunt(node);
            // Prefer only an existing upper order this worker can actually perform.
            // A hidden coordinate intent or an unreachable upper face cannot deadlock the exposed lower face.
            if (system.Ground.TryGetOrderedExcavationAbove(node, out var above))
            {
                if (above.WorkerId != null) return false;
                if (TryPlanHarvest(above, out var upperRoute)) return TryChooseHarvest(above, upperRoute);
            }
            if (preparedRoute == null && !TryPlanHarvest(node, out preparedRoute))
            {
                if (node.Definition.WorkSpeedFormula != null && workforce.HarvestSpeed(Id, node.Definition.WorkSpeedFormula) <= 0) return false;
                return TryEquipAccess(node.Area);
            }
            if (!system.Ground.TryClaimHarvest(node, Id)) return false;
            Stage = ConstructionWorkerStage.Harvesting;
            targetArea = node.Area;
            Item = node.Item;
            Units = 0;
            SourceId = null;
            double work = (node.OrderedUnits - node.PartialYield) * node.Definition.WorkSeconds / node.Definition.YieldUnits;
            if (node.Definition.WorkSpeedFormula != null) work /= workforce.HarvestSpeed(Id, node.Definition.WorkSpeedFormula);
            int noFreight = 0;
            PrepareFieldStop(node.Area, ref preparedRoute, work, null, null, ref noFreight);
            Navigation.SetPath(preparedRoute);
            return true;
        }
        private bool TryPlanHarvest(IHarvestNode node, out PathResult route)
        {
            route = null;
            if (node.OrderedUnits == 0 || node.WorkerId != null || !system.Ground.CanWorkHarvest(node)) return false;
            if (node.Definition.WorkSpeedFormula != null && workforce.HarvestSpeed(Id, node.Definition.WorkSpeedFormula) <= 0)
            { capacityBlockedSearch = true; return false; }
            return Navigation.TryPlan(system.Travel, Cell, node.Area, out route,
                returnTo: node.Definition.ExcavatesTerrain ? Cell : (CellCoord?)null);
        }

        private bool HasCrewOpening(ConstructionSite site)
        {
            return site.AssignedBuilders == 0 || Navigation.HasMoreInteractionSides(system.Travel, site.Area, site.AssignedBuilders);
        }

        private void ClaimConstruction(ConstructionSite site)
        {
            SiteId = site.Id;
            Stage = ConstructionWorkerStage.Building;
            workforce.RecordAssignment(this);
        }

        private double CarryFactor => workforce.CarryingLimit?.Invoke(Id) ?? 1;
        private bool CanCarryCurrentLoad() => cargo.Total == 0 || !cargo.RemainingLoad(CarryFactor).IsOverloaded;
        internal InventoryAllowance CarryLoad(bool emptyBag = false) => cargo.RemainingLoad(CarryFactor, emptyBag);
        internal int FreeCarryUnits(string item, bool emptyBag = false) => CarriesIndividualKind(item) ?
            CarryLoad(emptyBag).FreeInstancesFor(item) : CarryLoad(emptyBag).FreeUnitsFor(item);

        private bool ChoosePickup(IWorkDeliveryDestination endpoint, WorkArea destination, string item, int need)
        {
            int loadCapacity = FreeCarryUnits(item);
            if (!Allows(workforce.HaulSpeed) || loadCapacity == 0) return false;
            if (!NearbyHaulPlanner.TryFindSupply(this, endpoint, destination, item, Math.Min(loadCapacity, need),
                out var chosen, out var route, out int quantity)) return false;
            return BeginPickup(chosen, chosen, endpoint, item, quantity, route, true);
        }

        private bool BeginPickup(IHaulSource<PickupReservation> source, IWorkStockSource chosen,
            IWorkDeliveryDestination endpoint, string item, int quantity, (PathResult pickup, PathResult outward) route, bool allowNearby)
        {
            if (CarriesIndividualKind(item) && endpoint is IFilteredProductDestination product && chosen is ConstructionSupply sender)
            { source = new ConstructionSupply.ProductSource(sender, product, false, system, endpoint.Id, item); allowNearby=false; }
            if (!delivery.TryStart(source, Id, new HaulLine(endpoint, item, quantity, endpoint.Use))) return false;
            plannedDelivery = route.outward;
            Stage = endpoint.IsResupply ? ConstructionWorkerStage.ToRestockSupply : ConstructionWorkerStage.ToSupply;
            SiteId = endpoint.Id; SourceId = chosen.Id; Item = item; Units = quantity; targetArea = chosen.Area;
            if (allowNearby) NearbyHaulPlanner.Fill(this, chosen, route.outward, dispatchOwner == DispatchOwner.Manual);
            Navigation.SetPath(route.pickup);
            return true;
        }

        private bool TryBeginDelivery(WorkArea destination, out PathResult delivery)
        {
            var planned = plannedDelivery;
            plannedDelivery = default;
            var travel = system.Travel;
            // Navigation owns validity for geometry, links and the policy's actual environmental inputs.
            if (planned != null && planned.Start == Cell && travel.Navigation.IsPathCurrent(planned, Navigation.Policy) &&
                (Navigation.CanWalk || planned.Steps.Count == 0))
            {
                delivery = planned;
                return true;
            }
            return Navigation.TryPlan(travel, Cell, destination, out delivery);
        }

        internal bool HasDeliveryLine(string id, string item) => delivery.Contains(id, item);
        internal StockUse DeliveryUse => delivery.Current.Use;

        internal bool TryAddDeliveryLine(string id, string item, int units)
        {
            var destination = system.FindDeliveryAt(id, item, DeliveryUse)?.Destination;
            return destination != null && delivery.TryAddPickup(new HaulLine(destination, item, units, destination.Use));
        }

        private bool CollectReservedStock()
        {
            int loadBefore = cargo.CountedTotal + cargo.HauledUnits;
#if DUNGEONSTORY_GRID_RENDERED_QA
            int before = cargo.CountedTotal + cargo.HauledUnits;
#endif
            bool ground = Stage == ConstructionWorkerStage.GroundPickup;
            if (ground)
            {
                if (!groundPickup.Collect(cargo, CarryFactor)) return false;
                groundPickup = default;
            }
            else if (!delivery.TryCollect(cargo, CarryFactor)) return false;
            else if (Destination is ShipmentTrip shipment) shipment.Collected(cargo);
            if (cargo.CountedTotal + cargo.HauledUnits != loadBefore) PauseForItemHandling();
            system.StockPickupCompleted(SourceId);
            if (ground) system.RecordMaterialCollected(Id, Item, Units, StockUse.Usable, Cell);
            else
            {
                var current = delivery.Current;
                system.RecordMaterialCollected(Id, current.Item, current.Units, current.Use, Cell);
                foreach (var line in delivery.Additional) system.RecordMaterialCollected(Id, line.Item, line.Units, line.Use, Cell);
            }
#if DUNGEONSTORY_GRID_RENDERED_QA
            int picked = cargo.CountedTotal + cargo.HauledUnits - before;
            PickedUnits += picked;
            PickupTrips++;
            LargestPickup = Math.Max(LargestPickup, picked);
#endif
            return true;
        }

        internal bool ReserveGroundPickup(GroundResourcePile pile, ConstructionSupply store, int units, bool detour = false)
        {
            if (!Allows(workforce.HaulSpeed) || units > FreeCarryUnits(pile.Item) ||
                units > workforce.FreeReturnSpace(store, this) - cargo.CountedTotal ||
                !pile.TryReserve(Id, units, out var claim)) return false;
            groundPickup = claim;
            Stage = ConstructionWorkerStage.GroundPickup;
            targetArea = pile.Area;
            SourceId = store.Id;
            Item = pile.Item;
            Units = units;
            UsedGroundDetour |= detour;
            return true;
        }

        private void PickUpFromGround()
        {
            if (!system.TryGetSupply(SourceId, out var store) || !store.CanAccept(Item, Units) || workforce.FreeReturnSpace(store, this) - cargo.CountedTotal < Units
                || !Navigation.TryPlan(system.Travel, Cell, store.Area, out var home) || !CollectReservedStock())
            {
                ResetJob();
                return;
            }
            // Keep the freight stack distinct from personal servings on the return leg.
            if (!PackedForWork && dispatchOwner != DispatchOwner.Manual && GroundHauling.TryJoinStorageTrip(this, store, home)) return;
            Stage = ConstructionWorkerStage.GroundDeposit;
            SourceId = store.Id;
            targetArea = store.Area;
            if (!PackedForWork) Item = cargo.FirstItem();
            Units = cargo.CountedTotal;
            Navigation.SetPath(home);
        }

        private void DepositGroundCargo()
        {
            bool delivered = false;
            if (system.TryGetSupply(SourceId, out var store) && store.Area.Origin == TargetCell)
            {
                int free = workforce.FreeReturnSpace(store, this);
                while (free > 0 && cargo.CountedTotal > 0)
                {
                    string item = cargo.FirstItem();
                    int units = Math.Min(free, cargo.Count(item));
                    if (!store.AcceptFrom(cargo.Transfers, item, units)) break;
                    PauseForItemHandling();
                    workforce.CreditCompletedWork(Id, workforce.HaulSpeed, units);
                    delivered = true;
                    free -= units;
                }
            }
            bool completed = delivered && cargo.CountedTotal == 0;
            ResetJob();
            if (completed) system.RecordGroundHaulCompleted(Id);
        }

        internal void CancelDestination(string id)
        {
            if (Destination is ShipmentTrip || !IsAssignedTo(id)) return;
            bool carrying = Stage == ConstructionWorkerStage.ToSite || Stage == ConstructionWorkerStage.ToRestockDestination;
            if (!carrying) { ResetJob(); return; }
            delivery.RemoveLaterStops(id);
            if (SiteId == id && !ContinueDeliveries(fromCancelledStop: true)) ResetJob();
        }

        private bool ContinueDeliveries(bool fromCancelledStop = false)
        {
            if (Drops.Count == 0) return false;
            var next = Drops[0];
            var nextDestination = (IWorkDeliveryDestination)next.Destination;
            int receivable = nextDestination.Receivable(next.Item, next.Units);
            if (receivable < (nextDestination.IsResupply ? 1 : next.Units)) return false;
            WorkArea area = nextDestination.Area;
            if (next.Units > cargo.Count(next.Item) || !Navigation.TryPlan(system.Travel, Cell, area, out var route) ||
                !fromCancelledStop && route.Cost > 2L * Navigation.Policy.WalkCost) return false;
            // The next stop is already claimed. Only the stop just served leaves inbound.
            delivery.AdvanceToNextStop();
            Stage = Destination.IsResupply ? ConstructionWorkerStage.ToRestockDestination : ConstructionWorkerStage.ToSite;
            Item = next.Item;
            SiteId = next.SiteId;
            Units = next.Units;
            Navigation.SetPath(route);
            return true;
        }

        private bool ChooseRecovery(ConstructionSite site)
        {
            var materials = site.MaterialItems;
            for (int materialIndex = 0; materialIndex < materials.Count; materialIndex++)
            {
                string item = materials[materialIndex];
                int quantity = Math.Min(FreeCarryUnits(item), workforce.UnclaimedRecovery(site, item));
                if (quantity <= 0 || !Allows(workforce.HaulSpeed)) continue;
                if (!NearbyHaulPlanner.TryFindStore(this, item, quantity, site.Area, HaulRouteOrder.FirstReachable,
                    out var store, out var route, out int units)) continue;
                Stage = ConstructionWorkerStage.ToRecovery; SiteId = site.Id; SourceId = store.Id;
                Item = item; Units = units; Navigation.SetPath(route);
                return true;
            }
            return false;
        }

        private bool ChooseReturn()
        {
            if (!Allows(workforce.HaulSpeed)) return false;
            if (cargo.HauledUnits>0)
            {
                if(!NearbyHaulPlanner.TryFindStore(this,cargo.HauledProduct,cargo.HauledUnits,null,HaulRouteOrder.LowestCost,
                    out var receiver,out var path,out int deliver))return false;
                Stage=ConstructionWorkerStage.Returning;SourceId=receiver.Id;SiteId=null;Item=cargo.HauledProduct;Units=deliver;
                targetArea=receiver.Area;Navigation.SetPath(path);return true;
            }
            packedForWork = false;
            var bag = cargo.Snapshot;
            for (int stack = 0; stack < bag.StackCount; stack++)
            {
                var load = bag.GetStack(stack);
                int usable = cargo.Available(load.Item);
                if (usable == 0 || !NearbyHaulPlanner.TryFindStore(this, load.Item, usable, null, HaulRouteOrder.LowestCost,
                    out var store, out var route, out int units)) continue;
                if (dispatchOwner != DispatchOwner.Manual && units == cargo.CountedTotal && GroundHauling.TryJoinStorageTrip(this, store, route)) return true;
                Stage = ConstructionWorkerStage.Returning; SourceId = store.Id; SiteId = null;
                targetArea = store.Area; Item = load.Item; Units = units; Navigation.SetPath(route);
                return true;
            }
            return false;
        }

        private void Execute(double seconds)
        {
            ConstructionSite site = null;
            var endpoint = Destination;
            if (endpoint == null && SiteId != null && (!system.TryGetSite(SiteId, out site) || site.IsCancelled != (Stage == ConstructionWorkerStage.ToRecovery)))
            { ResetJob(); return; }
            if (Stage == ConstructionWorkerStage.ToSite) site = endpoint as ConstructionSite;
            var target = Stage == ConstructionWorkerStage.ToSite || Stage == ConstructionWorkerStage.ToRestockDestination
                ? endpoint.Area : site?.Area ?? targetArea;
            bool replenishing = Stage == ConstructionWorkerStage.ToRestockSupply || Stage == ConstructionWorkerStage.ToRestockDestination;
            double walkingRate = replenishing ? workforce.ResupplyRate?.Invoke(Id) ?? 1 : 1;
            bool hauling = Stage != ConstructionWorkerStage.Building && Stage != ConstructionWorkerStage.Harvesting;
            var formula = replenishing && workforce.RestockSpeed != null ? workforce.RestockSpeed :
                hauling ? workforce.HaulSpeed : Stage == ConstructionWorkerStage.Building ? workforce.BuildSpeed : null;
            double capacity = formula?.CapacityFactor(actor) ?? 1;
            if (capacity <= 0)
            {
                // An immobile carrier releases the unreachable destination while keeping its load.
                if (hauling && !Navigation.CanWalk) ResetJob();
                return;
            }
            double proficiency = formula?.WorkRateBeforeCapacity(actor) ?? 1;
            if (formula != null && workforce.Performance != null)
                proficiency *= workforce.Performance.WorkMultiplier(Id, formula);
            if (hauling) walkingRate *= proficiency;
            var result = Navigation.Approach(system.Travel, target, ref seconds, walkingRate,
                hauling ? capacity : double.PositiveInfinity);
            if (result == MovementResult.Unreachable) { ResetJob(); RetryDelay = .5; return; }
            if (result != MovementResult.Arrived) return;

            switch (Stage)
            {
                case ConstructionWorkerStage.GroundPickup:
                    PickUpFromGround();
                    break;
                case ConstructionWorkerStage.GroundDeposit:
                    DepositGroundCargo();
                    break;
                case ConstructionWorkerStage.Harvesting:
                    if (!system.Ground.TryGetNode(TargetCell, out var node) || node.WorkerId != Id)
                    { ResetJob(); break; }
                    if (seconds <= 0) break;
                    CheckHomeRoute();
                    double gatherRate = node.Definition.WorkSpeedFormula == null ? 1 :
                        workforce.HarvestSpeed(Id, node.Definition.WorkSpeedFormula);
                    if (gatherRate <= 0 || !system.Ground.WorkHarvest(TargetCell, Id, seconds * gatherRate, Cell) ||
                        node.OrderedUnits == 0) ResetJob();
                    break;
                case ConstructionWorkerStage.ToSupply:
                case ConstructionWorkerStage.ToRestockSupply:
                    if (endpoint.Receivable(Item, Units) >= Units
                        && TryBeginDelivery(endpoint.Area, out var delivery)
                        && CollectReservedStock())
                    {
                        Stage = Destination.IsResupply ? ConstructionWorkerStage.ToRestockDestination : ConstructionWorkerStage.ToSite;
                        Navigation.SetPath(delivery);
                    }
                    else ResetJob();
                    break;
                case ConstructionWorkerStage.ToSite:
                case ConstructionWorkerStage.ToRestockDestination:
                    int deliver = endpoint.DeliverReserved(cargo.Transfers, Item, Units);
                    bool delivered = deliver > 0;
                    if (delivered) PauseForItemHandling();
                    if (delivered && !endpoint.IsResupply) system.MarkChanged();
                    if (delivered) workforce.CreditCompletedWork(Id, formula, deliver);
                    if (delivered && endpoint.IsResupply && endpoint.Use == StockUse.Usable) system.RecordReplenishment(Id, SiteId, Item, deliver);
#if DUNGEONSTORY_GRID_RENDERED_QA
                    if (delivered)
                    {
                        if (endpoint.IsResupply) RestockedUnits += deliver;
                        else DeliveredUnits += deliver;
                    }
#endif
                    bool continued = delivered && ContinueDeliveries();
                    if (!continued) ResetJob();
                    // Settlement observers may save, pause a worker or cancel the remaining loads.
                    if (delivered) endpoint.HandoffCompleted(Id, deliver);
                    if (continued) break;
                    if (delivered && site != null && cargo.CountedTotal == 0 && site.CanWork(Qualifications) &&
                        HasCrewOpening(site) && Allows(workforce.BuildSpeed) && (!RoutineControlled || continueBuildingHere()))
                        ClaimConstruction(site);
                    break;
                case ConstructionWorkerStage.Building:
                    if (!site.CanWork(Qualifications)) ResetJob();
                    else if (seconds > 0)
                    {
                        double before = site.WorkDone;
                        double rate = capacity * proficiency;
                        if (system.Work(site, seconds * rate, Qualifications, Id))
                        {
                            double accepted = site.WorkDone - before;
                            workforce.CreditCompletedWork(Id, workforce.BuildSpeed, accepted);
#if DUNGEONSTORY_GRID_RENDERED_QA
                            AcceptedWorkUnits += accepted;
                            LabourSeconds += Math.Min(seconds, accepted / rate);
#endif
                        }
                        if (!system.TryGetSite(site.Id, out _)) workforce.CancelSite(site.Id);
                        else if (!site.CanWork(Qualifications)) ResetJob();
                    }
                    break;
                case ConstructionWorkerStage.ToRecovery:
                    if (system.TryGetSupply(SourceId, out var store)
                        && workforce.FreeReturnSpace(store, this) >= Units && store.CanAccept(Item, Units)
                        && Navigation.TryPlan(system.Travel, Cell, store.Area, out var home)
                        && system.TryRecover(site, cargo.Transfers, Item, Units, CarryFactor))
                    {
                        PauseForItemHandling();
                        SiteId = null;
                        if (dispatchOwner != DispatchOwner.Manual && GroundHauling.TryJoinStorageTrip(this, store, home)) break;
                        Stage = ConstructionWorkerStage.Returning; targetArea = store.Area; Navigation.SetPath(home);
                    }
                    else ResetJob();
                    break;
                case ConstructionWorkerStage.Returning:
                    if (system.TryGetSupply(SourceId, out var receiver) && receiver.Area.Origin == target.Origin)
                    {
                        int units = Math.Min(Units, workforce.FreeReturnSpace(receiver, this));
                        if (units > 0 && receiver.AcceptFrom(cargo.Transfers, Item, units))
                        { PauseForItemHandling(); workforce.CreditCompletedWork(Id, workforce.HaulSpeed, units); }
                    }
                    ResetJob();
                    break;
            }
        }

        private void ReconcileFoodDelivery()
        {
            if (!OnExpedition && cargo.FreshHauledUnits < cargo.HauledUnits)
            {
                cargo.DropExpiredHaul(WorldSites.Local, Cell.X, Cell.Y);
                if (Stage == ConstructionWorkerStage.Returning && CarriesIndividualKind(Item) && Units > cargo.HauledUnits)
                    ResetJob();
            }
            bool pickingUp = Stage == ConstructionWorkerStage.ToSupply || Stage == ConstructionWorkerStage.ToRestockSupply;
            if (pickingUp && !delivery.IsPickupUsable || Stage == ConstructionWorkerStage.GroundPickup && !groundPickup.IsUsable)
            { ResetJob(); return; }
            if ((Stage != ConstructionWorkerStage.ToSite && Stage != ConstructionWorkerStage.ToRestockDestination) || DeliveryUse != StockUse.Usable) return;
            var current = delivery.Current;
            int Required(string item)
            {
                int total = current.Item == item ? current.Units : 0;
                foreach (var line in Drops) if (line.Item == item) total += line.Units;
                return total;
            }
            if (cargo.HauledProduct == current.Item && cargo.FreshHauledUnits > 0)
            {
                if (cargo.FreshHauledUnits < current.Units)
                {
                    Units = cargo.FreshHauledUnits;
                    delivery.ReduceCarriedUnits(Units);
                    system.MarkChanged();
                }
                return;
            }
            if (cargo.UsableCount(current.Item) < Required(current.Item)) { ResetJob(); return; }
            foreach (var line in Drops)
                if (cargo.UsableCount(line.Item) < Required(line.Item)) { ResetJob(); return; }
        }

        internal (ConstructionWorkerStage stage, string item) JobToResume()
        {
            ReconcileFoodDelivery();
            if (Stage == ConstructionWorkerStage.Harvesting &&
                (!system.Ground.TryGetAssignment(TargetCell, Id, out var node) || node.WorkerId != Id))
            {
                if (HasCargo) ResetJob();
                else return (ConstructionWorkerStage.Idle, null);
            }
            return (Stage, Item);
        }

        internal SavedBody CaptureBody() => actor.CaptureBody();

        internal void ChangePause(bool paused)
        {
            ResetJob();
            Paused = paused;
        }

        internal bool RestoreJob(ConstructionWorkerStage stage, string siteId, string sourceId,
            string item, int units, bool paused, List<HaulLine> queued, CellCoord groundCell, bool usedGroundDetour, bool legacyCountCapacity, string destinationKind, bool legacyDestination)
        {
            if (Stage != ConstructionWorkerStage.Idle
                || units < 0 || paused && stage != ConstructionWorkerStage.Idle && stage != ConstructionWorkerStage.Returning
                || sourceId != null && string.IsNullOrWhiteSpace(sourceId)
                || usedGroundDetour && (cargo.CountedTotal == 0 || stage != ConstructionWorkerStage.GroundPickup && stage != ConstructionWorkerStage.GroundDeposit))
                return false;
            ConstructionSite site = null;
            bool stocking = stage == ConstructionWorkerStage.ToRestockSupply || stage == ConstructionWorkerStage.ToRestockDestination;
            bool physical = cargo.IsIndividualProduct(item) && (stocking || stage==ConstructionWorkerStage.Returning);
            if(physical && queued?.Count>0)return false;
            bool deliveryStage = stocking || stage == ConstructionWorkerStage.ToSupply || stage == ConstructionWorkerStage.ToSite;
            IWorkDeliveryDestination endpoint = null;
            var carried = system.Shipments.LoadedBy(Id);
            bool outbound = destinationKind == OutboundShipment.Kind;
            if (carried != null && (!carried.BindCargo(cargo) ||
                !(outbound && stage == ConstructionWorkerStage.ToSite && carried.Id == siteId && carried.CargoUnits == units ||
                  stage == ConstructionWorkerStage.Returning && sourceId == null))) return false;
            if (deliveryStage)
            {
                if (legacyDestination) destinationKind = stocking ? RestockDemand.DeliveryKind : ConstructionSite.DeliveryKind;
                if (outbound)
                {
                    var order = system.Shipments.Find(siteId);
                    if (order == null || order.Item != item || order.Source.Id != sourceId || queued?.Count > 0 ||
                        stage != ConstructionWorkerStage.ToSupply && stage != ConstructionWorkerStage.ToSite ||
                        (stage == ConstructionWorkerStage.ToSite) != (carried != null)) return false;
                    endpoint = carried ?? new ShipmentTrip(order, Id);
                }
                else endpoint = system.FindDelivery(destinationKind, siteId, item);
                if (endpoint == null || endpoint.IsResupply != stocking || !outbound && siteId == sourceId) return false;
            }
            else if (!string.IsNullOrEmpty(destinationKind) || siteId != null && !system.TryGetSite(siteId, out site)) return false;
            int total = units;
            if (queued != null && queued.Count > 0)
            {
                if (!deliveryStage ||
                    string.IsNullOrWhiteSpace(item)) return false;
                var seen = new HashSet<(string, string)> { (siteId, item) };
                var byItem = new Dictionary<string, int>(StringComparer.Ordinal) { [item] = units };
                for (int i = 0; i < queued.Count; i++)
                {
                    var drop = queued[i];
                    if (string.IsNullOrWhiteSpace(drop.Item) || !seen.Add((drop.SiteId, drop.Item)) ||
                        drop.Units <= 0 || drop.Units > int.MaxValue - total || drop.SiteId == sourceId) return false;
                    total += drop.Units;
                    byItem.TryGetValue(drop.Item, out int previous);
                    byItem[drop.Item] = previous + drop.Units;
                }
                if (stage == ConstructionWorkerStage.ToSite || stage == ConstructionWorkerStage.ToRestockDestination)
                    foreach (var line in byItem)
                        if (line.Value > cargo.Count(line.Key)) return false;
            }
            if (legacyCountCapacity && (cargo.CountedTotal > cargo.Capacity || total > cargo.Capacity)) return false;
            bool FitsPickup() => legacyCountCapacity ? total <= cargo.Capacity - cargo.CountedTotal :
                FitsPhysicalLoad(item, units, queued);
            IWorkStockSource pendingSource = null;
            switch (stage)
            {
                case ConstructionWorkerStage.Idle:
                    if (cargo.CountedTotal != 0 || units != 0 || item != null || siteId != null || sourceId != null) return false;
                    break;
                case ConstructionWorkerStage.Building:
                    if (cargo.CountedTotal != 0 || units != 0 || item != null || site == null || site.IsCancelled || sourceId != null) return false;
                    // Another builder may have finished a phase after this worker's last tick.
                    if (!site.CanWork(Qualifications))
                        return site.WorkDone > 0 && site.Specification.StageAt(site.WorkDone).Id != site.Specification.StageAt(0).Id;
                    break;
                case ConstructionWorkerStage.ToSupply:
                    if (cargo.CountedTotal != 0 || units == 0 || string.IsNullOrWhiteSpace(item) || !FitsPickup() ||
                        !system.TryGetWorkSource(sourceId, out pendingSource)) return false;
                    targetArea = pendingSource.Area;
                    break;
                case ConstructionWorkerStage.ToSite:
                    if (string.IsNullOrWhiteSpace(item) || units == 0 || units > cargo.Count(item)) return false;
                    break;
                case ConstructionWorkerStage.ToRestockSupply:
                    if (cargo.CountedTotal != 0 || units == 0 || !FitsPickup() ||
                        !system.TryGetWorkSource(sourceId, out pendingSource)) return false;
                    targetArea = pendingSource.Area;
                    break;
                case ConstructionWorkerStage.ToRestockDestination:
                    if (units == 0 || !physical && units > cargo.Count(item)) return false;
                    deferredCargo=physical;
                    break;
                case ConstructionWorkerStage.InstallingAccess:
                    if (siteId != null || units != 1 || item == null || workforce.FieldPolicy == null) return false;
                    break;
                case ConstructionWorkerStage.Harvesting:
                    if (siteId != null || sourceId != null || units != 0 ||
                        !system.Ground.CanHarvestItem(item) || !system.Travel.Contains(groundCell)) return false;
                    // A manual harvest may have finished the order between the last worker tick and saving.
                    if (!system.Ground.TryGetAssignment(groundCell, Id, out var node) ||
                        node.OrderedUnits == 0 && !(node.Wild?.Busy == true && node.Wild.Hunter == Id && node.Definition.Life.Swims)) return true;
                    if (node.Item != item || node.Wild == null && cargo.CountedTotal != 0 && !PackedForWork ||
                        !system.Ground.TryClaimHarvest(node, Id)) return false;
                    if (node.Wild != null)
                    {
                        if (node.Wild.Hunter != null && node.Wild.Hunter != Id) return false;
                        hunted = node;
                        node.Wild.Hunter = Id;
                        if (node.Wild.Phase == HuntPhase.None) node.Wild.Phase = HuntPhase.Approach;
                    }
                    targetArea = node.Area;
                    break;
                case ConstructionWorkerStage.GroundPickup:
                    if (siteId != null || units <= 0 || !FitsPickup() ||
                        !system.HasSupply(sourceId) || !system.Ground.TryGetPile(groundCell, item, out var pile) ||
                        !pile.TryReserve(Id, units, out groundPickup)) return false;
                    targetArea = pile.Area;
                    break;
                case ConstructionWorkerStage.GroundDeposit:
                    if (siteId != null || units <= 0 || units != cargo.CountedTotal || cargo.Count(item) <= 0 ||
                        !system.TryGetSupply(sourceId, out var dest)) return false;
                    targetArea = dest.Area;
                    break;
                case ConstructionWorkerStage.ToRecovery:
                    if (site == null || !site.IsCancelled || cargo.CountedTotal != 0 || string.IsNullOrWhiteSpace(item)
                        || units == 0 || sourceId == null || !FitsPickup() || units > workforce.UnclaimedRecovery(site, item)) return false;
                    targetArea = site.Area;
                    break;
                case ConstructionWorkerStage.Returning:
                    if (siteId != null || string.IsNullOrWhiteSpace(item) || units == 0 || !physical && units > cargo.Count(item) || paused && sourceId != null) return false;
                    deferredCargo=physical;
                    if (sourceId != null)
                    {
                        if (system.TryGetSupply(sourceId, out var receiver)) targetArea = receiver.Area;
                        else sourceId = null;
                    }
                    // An old or removed destination could accept only part of the stack.
                    // With no active destination, resume from the actual carried count.
                    if (sourceId == null && !physical) units = cargo.Count(item);
                    break;
                default: return false;
            }
            IHaulSource<PickupReservation> bookingSource = pendingSource;
            ConstructionSupply.ProductSource physicalSource=null;
            if (physical && pendingSource!=null)
            {
                if(pendingSource is not ConstructionSupply sender || endpoint is not IFilteredProductDestination destination)return false;
                bookingSource=physicalSource=new ConstructionSupply.ProductSource(sender,destination,true,system,siteId,item);
            }
            if (pendingSource != null && endpoint is ShipmentTrip shipment) bookingSource = shipment;
            if (deliveryStage && !delivery.TryRestore(bookingSource, Id, new HaulLine(endpoint, item, units, endpoint.Use), queued))
                return false;
            deferredPickup=physicalSource?.Ticket;
            Stage = stage; SiteId = siteId; SourceId = sourceId; Item = item; Units = units; Paused = paused;
            UsedGroundDetour = stage == ConstructionWorkerStage.GroundPickup && usedGroundDetour;
            workforce.RecordAssignment(this);
            return true;
        }

        private bool FitsPhysicalLoad(string item, int units, IReadOnlyList<HaulLine> queued)
        {
            var remaining = cargo.RemainingLoad();
            if (cargo.IsIndividualProduct(item)) return units>0 && remaining.FreeInstancesFor(item)>=units && (queued==null || queued.Count==0);
            if (!remaining.TryInclude(item, units)) return false;
            if (queued != null)
                foreach (var stop in queued)
                    if (!remaining.TryInclude(stop.Item, stop.Units)) return false;
            return true;
        }

        internal void RestorePickupRoute()
        {
            if(deferredCargo || deferredPickup!=null)return;
            // Older saves can promise the same slots to a belt, a replenisher and a return trip.
            // Give the existing deliveries their space and reassign the loose cargo without destroying it.
            if (HasStoreDestination(Stage) && SourceId != null && system.TryGetSupply(SourceId, out var destination) &&
                IncomingLoad(null).total > workforce.FreeReturnSpace(destination, this))
            { ResetJob(); return; }
            bool outboundPickup = Stage == ConstructionWorkerStage.ToSupply || Stage == ConstructionWorkerStage.ToRestockSupply;
            if (!outboundPickup && Stage != ConstructionWorkerStage.GroundPickup &&
                Stage != ConstructionWorkerStage.ToRecovery) return;
            // Old saves reserved by item count. Validate all of those claims together before
            // releasing a pickup that no longer fits the carrier's mass allowance.
            if (!FitsPhysicalLoad(Item, Units, outboundPickup ? Drops : null)) { ResetJob(); return; }
            // An incapacitated worker can own a valid pickup. Replan from its logical cell when it can act again.
            if (actor.IsDowned) return;
            WorkArea delivery;
            if (outboundPickup && Destination != null) delivery = Destination.Area;
            else if (!outboundPickup && system.TryGetSupply(SourceId, out var store)) delivery = store.Area;
            else { ResetJob(); return; }
            if (provisionSource != null) return;
            if (Navigation.TryPlan(system.Travel, Cell, targetArea, out var route, delivery)) Navigation.SetPath(route);
            else ResetJob();
        }
        internal bool FinishPhysicalHaulRestore()
        {
            if (!deferredCargo && deferredPickup == null) return false;
            bool valid = deferredCargo ? (hunted != null ?
                cargo.RestoreHaulLoad(Id, hunted.Definition.Life.Wildlife.Tool, 1, false) :
                cargo.RestoreHaulLoad(Id,Item,Units,Stage==ConstructionWorkerStage.Returning)) : deferredPickup.FinishRestore();
            if (!valid) throw new ArgumentException("Physical haul claim differs from saved worker manifest: " + Id);
            deferredPickup=null;deferredCargo=false;
            RestorePickupRoute();
            return true;
        }

        internal sealed class WorkerDuty
        {
            private readonly ConstructionWorker worker;
            internal EscortWorker Escort { get; private set; }
            internal ResidentRescueCarry Rescue { get; private set; }
            private bool medicalRest, inMedicalCare;
            internal bool HasIndependentDuty => Escort != null || Rescue != null || medicalRest || inMedicalCare;
            internal bool IsBusy => HasIndependentDuty || worker.HostileCaptor!=null || worker.actor.CapturedAway;
            internal WorkerDuty(ConstructionWorker worker) => this.worker = worker;
            internal bool FreeAtBedside => !IsBusy && !worker.Paused && worker.Stage == ConstructionWorkerStage.Idle &&
                !worker.HasCargo && !worker.Navigation.HasActivityRoute && !worker.actor.IsVisiting;
            internal bool CanAttendBedside => worker.CanWork && FreeAtBedside;
            internal bool CanResumeClinicalWork(string material, int count = 1) => material == null ? FreeAtBedside :
                !IsBusy && !worker.Paused && !worker.actor.IsVisiting && !worker.Navigation.HasActivityRoute && worker.HasFieldMaterial(material, count);
            internal bool CanReceiveBedsideCare => FreeAtBedside ||
                (medicalRest || worker.actor.IsDowned) && Escort == null && Rescue == null && !inMedicalCare && !worker.actor.IsVisiting;
            internal bool CanReserveAsPatient(bool restoring) => !IsBusy && !worker.actor.IsVisiting &&
                (worker.actor.IsDowned && !restoring || worker.WaitingForOrder && !worker.Navigation.HasActivityRoute);
            internal bool CanReserveEscort(bool restoring) => worker.CanWork && worker.CanMoveIndependently && !IsBusy && !worker.actor.IsVisiting && !worker.Paused &&
                worker.Stage == ConstructionWorkerStage.Idle && !worker.HasCargo && !worker.Navigation.HasActivityRoute &&
                (restoring || worker.Navigation.CanWalk && worker.AcceptsManualPause);
            internal bool CanTravelForTreatment => worker.CanMoveIndependently && !IsBusy && !worker.actor.IsVisiting && !worker.Paused &&
                worker.Navigation.CanWalk && !worker.Navigation.Evacuating && worker.AcceptsManualPause;
            internal bool CanResumeMedicalTravel => !IsBusy && !worker.actor.IsVisiting && !worker.Paused && worker.WaitingForOrder && !worker.Navigation.HasActivityRoute;
            internal bool TryHoldMedicalRest(bool restoring)
            {
                if (Escort != null || Rescue != null || medicalRest || worker.actor.IsVisiting || inMedicalCare && !restoring) return false;
                if (!worker.WaitingForOrder || worker.Navigation.HasActivityRoute)
                {
                    if (restoring || !worker.actor.IsDowned) return false;
                    worker.ResetJob();
                }
                medicalRest = true;
                worker.system.MarkChanged();
                return true;
            }
            internal void ReleaseMedicalRest()
            {
                if (!medicalRest) return;
                medicalRest = false;
                worker.system.MarkChanged();
            }
            internal void HoldForMedicine(bool held) { inMedicalCare = held; worker.system.MarkChanged(); }
            internal EscortWorker ReserveEscort(PathResult route, CellCoord pickup, bool medical = false)
            {
                if (!worker.WaitingForOrder || worker.Navigation.HasActivityRoute) worker.ResetJob();
                Escort = new EscortWorker(worker, worker.actor, worker.system.Travel, medical);
                if (route != null) worker.Navigation.BeginActivityRoute(route, pickup);
                worker.system.MarkChanged();
                return Escort;
            }
            internal ResidentRescueCarry ReserveAsPatient(EscortWorker carrier, bool carrying)
            {
                if (!worker.WaitingForOrder || worker.Navigation.HasActivityRoute) worker.ResetJob();
                Rescue = new ResidentRescueCarry(carrier, worker, worker.actor, carrying);
                worker.system.MarkChanged();
                return Rescue;
            }
            internal void ReleasePatient(ResidentRescueCarry claim)
            {
                if (Rescue != claim) return;
                Rescue = null;
                worker.system.MarkChanged();
            }
            internal void ReleaseEscort(EscortWorker claim)
            {
                if (Escort != claim) return;
                worker.Navigation.StopActivityMovement();
                Escort = null;
                worker.system.MarkChanged();
            }
        }
    }

    [DungeonStory.World.Loading.PrepareOnWorldLoad(nameof(Advance), nameof(RecordAssignment),
        nameof(AssignedUnits), nameof(TryReserveRescue), nameof(TryReserveTravel))]
    public sealed partial class ConstructionWorkforce
    {
        internal readonly ConstructionSystem System;
        private readonly ActorPopulation actors;
        internal ActorPerformance Performance { get; set; }
        internal Func<string, string, double> HarvestSpeed { get; set; }
        internal Action<string, string, double> AwardHarvest { get; set; }
        internal Func<string, double> CarryingLimit { get; set; }
        internal CharacterPerformance RestockSpeed { get; private set; }
        internal void ConfigureRestock(CharacterPerformance rule) => RestockSpeed = rule;
        internal Func<string, double> ResupplyRate { get; set; }
        internal CharacterPerformance HaulSpeed { get; private set; }
        internal CharacterPerformance BuildSpeed { get; private set; }

        internal void ConfigurePerformance(CharacterPerformance haul, CharacterPerformance build)
        {
            if (haul == null && build == null) return;
            HaulSpeed = haul;
            BuildSpeed = build;
        }

        internal void CreditCompletedWork(string actorId, CharacterPerformance rule, double units)
        {
            if (Performance != null) Performance.Credit(actorId, rule, units);
            else if (rule?.Primary != null) actors.CreditCompletedWork(actorId, rule.Primary, units);
        }

        internal void CopyPerformanceTo(ConstructionWorkforce target)
        {
            target.HaulSpeed = HaulSpeed;
            target.BuildSpeed = BuildSpeed;
            target.RestockSpeed = RestockSpeed;
        }

        // Budget new job searches in units of graph work. In-flight trips and labour advance every tick.
        private const long DispatchNodeBudget = 256;
        private int firstForDispatch;
        private readonly List<ConstructionWorker> workers = new List<ConstructionWorker>();
        private readonly Dictionary<string, ConstructionWorker> byId = new Dictionary<string, ConstructionWorker>(StringComparer.Ordinal);
        private TraversalPolicy DefaultPolicy = new TraversalPolicy();
        private bool defaultTraversalConfigured;
        internal void ConfigureDefaultTraversal(TraversalPolicy policy)
        {
            if (policy == null || defaultTraversalConfigured || workers.Count != 0)
                throw new InvalidOperationException("Configure default traversal once before workers are created.");
            DefaultPolicy = policy; defaultTraversalConfigured = true;
        }
        internal IReadOnlyList<ConstructionWorker> Workers { get; }
        internal Dictionary<string, ConstructionWorker>.ValueCollection AllWorkers => byId.Values;
        public IReadOnlyList<ConstructionWorkerSnapshot> WorkerSnapshots { get; }

        internal ConstructionWorkforce(ConstructionSystem system, ActorPopulation actors)
        {
            System = system;
            this.actors = actors;
            Workers = workers.AsReadOnly();
            WorkerSnapshots = new SnapshotList<ConstructionWorker, ConstructionWorkerSnapshot>(workers, worker => worker.Snapshot);
        }

        internal bool TryGet(string id, out ConstructionWorker worker)
        {
            if (id != null && byId.TryGetValue(id, out worker) && !worker.OnExpedition && !worker.CapturedAway) return true;
            worker = null;
            return false;
        }

        internal bool ContainsWorker(string id) => TryGet(id, out _);

        internal bool TryReadExpeditionPack(string id, out ITravelPack pack)
        {
            pack = null;
            if (id == null || !byId.TryGetValue(id, out var worker) || !worker.CanUseExpeditionPack) return false;
            pack = worker; return true;
        }

        internal bool CanLeaveForExpedition(string id) => TryGet(id, out var worker) && worker.CanLeaveForExpedition;

        internal bool TryReadDepartureAllowance(string id, out InventoryAllowance allowance)
        {
            allowance = default;
            if (!TryGet(id, out var worker) || !worker.CanLeaveForExpedition) return false;
            allowance = worker.CarryLoad(); return true;
        }

        internal bool SetExpeditionAway(string id, bool away, bool restoring)
        {
            if (id == null || !byId.TryGetValue(id, out var worker) || worker.OnExpedition == away ||
                away && !(restoring ? worker.WithoutHomeDuty : worker.CanLeaveForExpedition)) return false;
            if (!actors.SetExpeditionAway(id, away)) return false;
            if (away) workers.Remove(worker); else workers.Add(worker);
            System.MarkChanged();
            return true;
        }

        internal bool TryApplyExpeditionHit(string id, uint hitSeed, double damageFraction, out BodyPartSnapshot hit) =>
            actors.TryApplyExpeditionHit(id, hitSeed, damageFraction, out hit);

        internal bool TryReadExpeditionCondition(string id, out bool downed, out bool wounded)
        {
            downed = wounded = false;
            if (id == null || !byId.TryGetValue(id, out var worker)) return false;
            worker.ReadExpeditionCondition(out downed, out wounded);
            return true;
        }
        // Copies only committed remaining movement; querying never plans or advances a route.
        public bool TryCopyMovementPath(string id, List<TraversalStep> destination)
        {
            if (destination == null) throw new ArgumentNullException(nameof(destination));
            destination.Clear();
            if (!TryGet(id, out var worker)) return false;
            if(worker.HostileCarrying)return true;
            if (worker.IsCarried) worker.Duty.Rescue.Carrier.CopyMovementPath(destination);
            else if (worker.Escort != null) worker.Escort.CopyMovementPath(destination);
            else worker.Navigation.CopyMovementPath(destination);
            return true;
        }

        internal Func<string,CellCoord,CellCoord?> CombatDestination { get; private set; }
        public void BindCombatSteering(Func<string,CellCoord,CellCoord?> destination)
        {
            if(destination==null)throw new ArgumentNullException(nameof(destination));
            if(CombatDestination!=null)throw new InvalidOperationException("Combat steering is already bound.");
            CombatDestination=destination;
        }
        internal ForcedMotionProfile MotionProfile { get; private set; }
        internal Action<string,double> MotionLanded { get; private set; }
        internal Func<CellCoord,double> MotionIceCoverage { get; private set; }
        public void ConfigureForcedMotion(ForcedMotionProfile profile,Action<string,double> landed,Func<CellCoord,double> iceCoverage=null)
        {
            if(profile==null || landed==null)throw new ArgumentNullException(profile==null?nameof(profile):nameof(landed));
            if(MotionProfile!=null)throw new InvalidOperationException("Forced motion is already configured.");
            MotionProfile=profile;MotionLanded=landed;MotionIceCoverage=iceCoverage;
        }
        public bool CanApplyImpulse(string id)=>MotionProfile!=null && TryGet(id,out var worker) && !worker.IsCarried && !worker.CapturedAway;
        public bool TryApplyImpulse(string id,double dx,double dy,double magnitude,double mass,double resistance) =>
            CanApplyImpulse(id) && TryGet(id,out var worker) && worker.Navigation.ApplyImpulse(dx,dy,magnitude,mass,resistance,MotionProfile);
        public bool TryReadMotion(string id,out ForcedMotionView view)
        {view=default;if(!TryGet(id,out var worker))return false;view=worker.Navigation.Motion.View;return true;}
        public bool HasCapturedResident(string id)=>byId.TryGetValue(id??"",out var worker)&&worker.CapturedAway;
        public bool CanBeHostileCaptureTarget(string id)=>TryGet(id,out var worker)&&worker.CanHostileTarget;
        public bool TryReserveHostileCarry(string captor,string victim,Func<DungeonStory.World.Industry.CaptorMotion> motion,bool restoring=false)
        {
            if(string.IsNullOrWhiteSpace(captor)||motion==null||!TryGet(victim,out var worker)||!worker.CanHostileCarry||worker.HostileCaptor!=null)return false;
            worker.ResetJob();worker.Navigation.SetPath(null);worker.HostileCaptor=captor;worker.HostileMotion=motion;return true;
        }
        public bool TryBeginHostileCarry(string captor,string victim)
        {
            if(!TryGet(victim,out var worker)||worker.HostileCaptor!=captor||!worker.CanHostileCarry||worker.Cell!=worker.HostileMotion().Cell)return false;
            worker.Navigation.TransferToExternalMovement();worker.HostileCarrying=true;return true;
        }
        public void MoveHostileCarry(string captor,string victim,CellCoord previous,CellCoord next)
        {
            if(!TryGet(victim,out var worker)||worker.HostileCaptor!=captor||!worker.HostileCarrying)throw new InvalidOperationException("Missing carried resident ownership.");
            worker.CarryStep(previous,next);
        }
        public void ReleaseHostileCarry(string captor,string victim)
        {
            if(!byId.TryGetValue(victim??"",out var worker)||worker.HostileCaptor!=captor)return;
            if(worker.HostileCarrying && !worker.CapturedAway)
            {var motion=worker.HostileMotion();worker.Navigation.Motion.BeginAt(motion.X,motion.Y,anchor=>{if(anchor!=worker.Cell)worker.CarryStep(worker.Cell,anchor);});}
            worker.HostileCaptor=null;worker.HostileMotion=null;worker.HostileCarrying=false;
        }
        public bool CanSendHostileCaptive(string captor,string victim) => byId.TryGetValue(victim??"",out var worker) &&
            worker.HostileCaptor==captor && worker.HostileCarrying && worker.CanHostileCarry && !worker.CapturedAway && actors.CanSendResidentCaptive(victim);
        public bool TrySendHostileCaptive(string captor,string victim)
        {
            if(!CanSendHostileCaptive(captor,victim)||!actors.TrySendResidentCaptive(victim))return false;
            var worker=byId[victim];workers.Remove(worker);ReleaseHostileCarry(captor,victim);System.MarkChanged();return true;
        }
        public bool RestoreHostileCaptiveAway(string victim)
        {
            if(!byId.TryGetValue(victim??"",out var worker)||!actors.TrySendResidentCaptive(victim))return false;
            workers.Remove(worker);return true;
        }
        public bool TryReadTraversalPolicy(string id, out TraversalPolicy policy)
        {
            policy = TryGet(id, out var worker) ? worker.Navigation.Policy : null;
            return policy != null;
        }

        public bool TryReadCarryLoad(string id, out long carriedGrams, out long limitGrams)
        {
            carriedGrams = limitGrams = 0;
            if (!TryGet(id, out var resident)) return false;
            var allowance = resident.CarryLoad();
            if (!allowance.LimitGrams.HasValue) return false;
            carriedGrams = allowance.CommittedGrams.Value;
            limitGrams = allowance.LimitGrams.Value;
            return true;
        }

        public bool TryReadHuntingTool(string id, out string item, out bool borrowed)
        {
            item = null;
            borrowed = false;
            if (!TryGet(id, out var worker) || worker.HuntingTool == null) return false;
            item = worker.HuntingTool;
            borrowed = worker.HoldsBorrowedBow;
            return true;
        }

        public bool TryReadWorker(string id, out ConstructionWorkerSnapshot worker)
        {
            worker = default;
            if (!TryGet(id, out var resident)) return false;
            worker = resident.Snapshot;
            return true;
        }

        internal bool TryReadRescueVisitor(string id, out WorldActor visitor) =>
            actors.TryFind(id, out visitor) && visitor.IsVisiting && visitor.IsDowned;

        internal bool TryReserveAvailableEscort(CellCoord pickup, out EscortWorker guard, Predicate<string> eligible = null,
            Predicate<TraversalPolicy> canDeliver = null, bool medical = false)
        {
            guard = null;
            ConstructionWorker nearest = null;
            long shortest = long.MaxValue;
            foreach (var worker in workers)
            {
                long distance = Math.Abs((long)worker.Cell.X - pickup.X) + Math.Abs((long)worker.Cell.Y - pickup.Y);
                if (distance >= shortest || !Available(worker)) continue;
                shortest = distance;
                nearest = worker;
                if (distance == 0) break;
            }
            if (nearest == null) return false;
            if (TryReserveTravel(nearest.Id, pickup, medical, out guard, canDeliver)) return true;
            foreach (var worker in workers)
                if (worker != nearest && Available(worker) && TryReserveTravel(worker.Id, pickup, medical, out guard, canDeliver))
                    return true;
            return false;

            bool Available(ConstructionWorker worker) => (!worker.ExternalDispatch || worker.RoutineControlled) &&
                worker.Duty.CanReserveEscort(false) && (eligible == null || eligible(worker.Id));
        }

        internal bool TryReserveEscort(string workerId, CellCoord pickup, out EscortWorker guard,
            Predicate<TraversalPolicy> canDeliver = null) =>
            TryReserveTravel(workerId, pickup, false, out guard, canDeliver);

        internal bool TryReserveMedicalTravel(string workerId, CellCoord destination, out EscortWorker traveler,
            bool patientTravel = false) =>
            TryReserveTravel(workerId, destination, true, out traveler, patientTravel: patientTravel);

        private bool TryReserveTravel(string workerId, CellCoord pickup, bool medical, out EscortWorker guard,
            Predicate<TraversalPolicy> canDeliver = null, bool patientTravel = false)
        {
            guard = null;
            if (!TryGet(workerId, out var worker) ||
                !(patientTravel ? worker.Duty.CanTravelForTreatment : worker.Duty.CanReserveEscort(false))) return false;
            var travelPolicy = worker.Navigation.Policy.WithCellAccess(TraversalAccessScope.Emergency);
            var route = System.Travel.Navigation.FindPath(worker.Cell, pickup, travelPolicy);
            if (route.Status != PathStatus.Success || canDeliver != null && !canDeliver(travelPolicy)) return false;
            guard = worker.Duty.ReserveEscort(route, pickup, medical);
            return true;
        }

        internal bool TryRestoreEscort(string workerId, CellCoord? joinedAt, bool allowObsoleteAssignment, out EscortWorker guard)
        {
            guard = null;
            if (!TryGet(workerId, out var worker) || (joinedAt.HasValue && worker.Cell != joinedAt.Value)) return false;
            if (!worker.Duty.CanReserveEscort(true))
            {
                const ResidentAutonomy escort = ResidentAutonomy.Move | ResidentAutonomy.Work;
                return allowObsoleteAssignment && (worker.Autonomy & escort) != escort && worker.Duty.FreeAtBedside;
            }
            guard = worker.Duty.ReserveEscort(null, default);
            return true;
        }

        internal bool TryRestoreMedicalTravel(string workerId, out EscortWorker guard, MedicalTravelRole role = MedicalTravelRole.Caregiver)
        {
            guard = null;
            if (!TryGet(workerId, out var worker)) return false;
            bool available = role switch
            {
                MedicalTravelRole.Patient => worker.Duty.CanResumeMedicalTravel,
                MedicalTravelRole.CaregiverWithCargo => worker.HasCargo && worker.Duty.CanResumeMedicalTravel,
                MedicalTravelRole.Caregiver => !worker.HasCargo && worker.Duty.CanResumeMedicalTravel,
                _ => false
            };
            if (!available) return false;
            guard = worker.Duty.ReserveEscort(null, default, true);
            return true;
        }

        internal bool TryReserveRescue(string rescuerId, string patientId, Predicate<TraversalPolicy> selectBed, out ResidentRescueCarry carry)
        {
            carry = null;
            if (rescuerId == patientId || !TryGet(patientId, out var patient) || !patient.Duty.CanReserveAsPatient(false)) return false;
            if (!TryReserveTravel(rescuerId, patient.Cell, true, out var carrier, selectBed)) return false;
            carry = patient.Duty.ReserveAsPatient(carrier, carrier.Cell == patient.Cell);
            return true;
        }

        internal bool TryCarryToRefuge(string guardian, string dependent, Predicate<CellCoord> isClear,
            Func<string, bool> interruptRoutine, out CellCoord destination, out ResidentRescueCarry carry)
        {
            destination = default;
            carry = null;
            if (guardian == dependent || !TryGet(guardian, out var worker) || !worker.CanTakeDependent ||
                !TryGet(dependent, out var child) || child.Paused || !child.Duty.CanReserveAsPatient(false)) return false;
            var nav = System.Travel.Navigation;
            var rescuePolicy = worker.Navigation.Policy.WithCellAccess(TraversalAccessScope.Emergency);
            var pickup = nav.FindPath(worker.Cell, child.Cell, rescuePolicy);
            if (pickup.Status != PathStatus.Success ||
                nav.FindNearest(child.Cell, rescuePolicy, isClear, out destination).Status != PathStatus.Success) return false;
            // Only interrupt ordinary duties after both legs of the rescue are reachable.
            if (!interruptRoutine(guardian) || !interruptRoutine(dependent)) return false;
            var carrier = worker.Duty.ReserveEscort(pickup, child.Cell, medical: true);
            carry = child.Duty.ReserveAsPatient(carrier, carrier.Cell == child.Cell);
            return true;
        }

        internal bool TryRestoreRescue(string rescuerId, string patientId, bool carrying, out ResidentRescueCarry carry, bool allowHeldCargo = false)
        {
            carry = null;
            if (rescuerId == patientId || !TryGet(patientId, out var patient) || !patient.Duty.CanReserveAsPatient(true) ||
                !TryGet(rescuerId, out var worker) || carrying && worker.Cell != patient.Cell ||
                !TryRestoreMedicalTravel(rescuerId, out var carrier, allowHeldCargo && worker.HasCargo ? MedicalTravelRole.CaregiverWithCargo : MedicalTravelRole.Caregiver)) return false;
            carry = patient.Duty.ReserveAsPatient(carrier, carrying);
            return true;
        }

        internal bool TryHoldMedicalRest(string patientId, bool restoring = false) =>
            TryGet(patientId, out var worker) && worker.Duty.TryHoldMedicalRest(restoring);

        internal void ReleaseMedicalRest(string patientId)
        {
            if (TryGet(patientId, out var worker)) worker.Duty.ReleaseMedicalRest();
        }

        public bool TryAdd(string id, CellCoord cell, int capacity, TraversalPolicy policy = null, BuilderQualifications qualifications = null, string bodyPlanId = null, CharacterOriginProfile origin = null)
        {
            policy ??= DefaultPolicy;
            if (capacity <= 0 || !System.Travel.SupportsTraversal(policy) ||
                !System.Travel.Navigation.CanOccupy(cell, policy) || !actors.TrySpawn(id, cell, bodyPlanId, out var actor, origin)) return false;
            Recruit(actor, CreateBag(capacity, default, false), policy, qualifications);
            return true;
        }

        public bool TryRecruit(string actorId, int capacity, TraversalPolicy policy = null, BuilderQualifications qualifications = null) =>
            TryRecruit(actorId, capacity, policy, qualifications, false);

        internal bool TryRecruitVisitor(string id, int capacity, BuilderQualifications qualifications = null) =>
            TryRecruit(id, capacity, null, qualifications, true);

        private bool TryRecruit(string actorId, int capacity, TraversalPolicy policy, BuilderQualifications qualifications, bool visitor)
        {
            policy ??= DefaultPolicy;
            if (capacity <= 0 || !actors.TryFind(actorId, out var actor) || actor.IsVisiting != visitor || byId.ContainsKey(actorId) ||
                !System.Travel.SupportsTraversal(policy) || !System.Travel.Navigation.CanOccupy(actor.Cell, policy)) return false;
            Recruit(actor, CreateBag(capacity, default, false), policy, qualifications);
            return true;
        }

        internal bool TryRegisterNewborn(string child, string parentId, Func<bool> welcome)
        {
            if (!TryGet(parentId, out var parent) || welcome == null ||
                !TryRecruit(child, parent.Bag.Capacity, parent.Navigation.Definition)) return false;
            // The child has not taken a turn or acquired any work when enrollment is declined.
            if (welcome()) return true;
            var worker = byId[child];
            if (individualItems != null && !individualItems.TryRetireContainer(IndividualContainerKey.Character(child)))
                throw new InvalidOperationException("Cannot release rejected newborn possessions: " + child);
            worker.ReleaseBagNotifications();
            workers.Remove(worker);
            byId.Remove(child);
            System.MarkChanged();
            return false;
        }

        internal bool TryRestoreWorker(string id, CellCoord cell, int capacity, ReadOnlySpan<InventoryStack> contents,
            TraversalPolicy policy, bool allowLegacyOverweight, BuilderQualifications qualifications, SavedBody savedBody, int saveVersion,
            SavedStockLot[] food = null)
        {
            policy ??= DefaultPolicy;
            if (capacity <= 0 || !System.Travel.Contains(cell) || !System.Travel.SupportsTraversal(policy)) return false;
            var bag = CreateBag(capacity, contents, allowLegacyOverweight, food);
            if (!actors.TryRestore(id, cell, savedBody, saveVersion, out var actor)) return false;
            Recruit(actor, bag, policy, qualifications, food);
            return true;
        }

        private StockInventory CreateBag(int capacity, ReadOnlySpan<InventoryStack> contents, bool allowLegacyOverweight, SavedStockLot[] food = null) =>
            StockInventory.FromSavedStock(capacity, contents, null, System.ItemRules.GetItemMassGrams,
                allowLegacyOverweight, System.ItemRules.RequiresIdentity, food);

        private void Recruit(WorldActor actor, StockInventory bag, TraversalPolicy policy, BuilderQualifications qualifications, SavedStockLot[] food = null)
        {
            System.BindBagStorage?.Invoke(bag, actor.Id, actor.Cell, food);
            BindPossessions(actor.Id, bag);
            var worker = new ConstructionWorker(actor, bag, this, policy, qualifications);
            byId.Add(actor.Id, worker);
            workers.Add(worker);
            System.MarkChanged();
        }

        // While externally dispatched, the workforce advances accepted orders but does not select the next one.
        public bool SetExternalDispatch(string id, bool external)
        {
            if (!TryGet(id, out var worker) || worker.RoutineControlled || worker.OnExternalDuty) return false;
            worker.UseExternalDispatch(external);
            return true;
        }

        public bool TryAssignSite(string workerId, string siteId) =>
            TryGet(workerId, out var worker) && System.TryGetSite(siteId, out var site) && worker.AcceptSite(site);

        public bool TryReturnCargo(string workerId) => TryGet(workerId, out var worker) && worker.ReturnCargoOnRequest();

        public void DetachRemovedTraversalLink(string id)
        {
            if(MotionProfile==null||id==null)return;
            foreach(var link in System.Travel.Navigation.Links)if(link.Id==id)return;
            foreach(var worker in workers)if(!worker.IsCarried&&!worker.CapturedAway)worker.Navigation.DetachRemovedLink(id);
        }
        public bool SetPaused(string id, bool paused)
        {
            if (!TryGet(id, out var worker)) return false;
            if (worker.Paused == paused) return true;
            if (paused && (worker.OnExternalDuty || !worker.AcceptsManualPause)) return false;
            worker.ChangePause(paused);
            return true;
        }

        internal void CancelSite(string id)
        {
            foreach (var worker in workers)
                if (worker.Stage != ConstructionWorkerStage.ToRecovery &&
                    (worker.Stage == ConstructionWorkerStage.Building || worker.DeliveryKind == ConstructionSite.DeliveryKind))
                    worker.CancelDestination(id);
        }

        internal void CancelRestockingAt(string id, bool storageUnavailable = false)
        {
            foreach (var worker in workers)
                if (storageUnavailable && worker.SourceId == id &&
                    (worker.Stage == ConstructionWorkerStage.GroundPickup || worker.Stage == ConstructionWorkerStage.GroundDeposit || worker.Stage == ConstructionWorkerStage.Returning))
                    worker.ResetJob();
                else
                worker.CancelDestination(id);
        }

        internal void CancelSource(IWorkStockSource source)
        {
            foreach (var worker in workers)
                if ((worker.Stage == ConstructionWorkerStage.ToSupply || worker.Stage == ConstructionWorkerStage.ToRestockSupply) && worker.SourceId == source.Id)
                    worker.ResetJob();
        }

        public int AssignedUnits(string siteId, string item) =>
            System.TryGetSite(siteId, out var site) ? site.AssignedUnits(item) : 0;

        internal void RecordAssignment(ConstructionWorker worker)
        {
            if (worker.Stage == ConstructionWorkerStage.Building && System.TryGetSite(worker.SiteId, out var site))
                site.AddBuilder();
        }

        internal void ReleaseAssignment(ConstructionWorker worker)
        {
            if (worker.Stage == ConstructionWorkerStage.Building && System.TryGetSite(worker.SiteId, out var site))
                site.RemoveBuilder();
        }

        internal int UnclaimedRecovery(ConstructionSite site, string item)
        {
            int quantity = site.Delivered.Available(item);
            foreach (var w in workers)
                if (w.Stage == ConstructionWorkerStage.ToRecovery && w.SiteId == site.Id && w.Item == item) quantity -= w.Units;
            return quantity;
        }

        // Index only the workers running a stock-return stage. Their current route and real bag own the quantities.
        private readonly HashSet<ConstructionWorker> storeTrips = new();
        internal void TrackStoreTrip(ConstructionWorker worker, bool active)
        {
            if (active) storeTrips.Add(worker);
            else storeTrips.Remove(worker);
        }

        internal (long matching, long total) ReadReturningLoads(string storeId, string item, string exceptWorker)
        {
            long matching = 0, total = 0;
            foreach (var worker in storeTrips)
            {
                if (worker.SourceId != storeId || worker.Id == exceptWorker) continue;
                var load = worker.IncomingLoad(item);
                matching += load.matching;
                total += load.total;
            }
            return (matching, total);
        }

        internal int FreeReturnSpace(ConstructionSupply store, ConstructionWorker except) =>
            System.Restocking.FreeReturnSpace(store.Id, store.RemainingCapacity, except.Id);

        internal void ForgetReturnDestination(string id)
        {
            foreach (var worker in workers)
                if (worker.SourceId == id && (worker.Stage == ConstructionWorkerStage.GroundPickup ||
                    worker.Stage == ConstructionWorkerStage.ToRestockSupply || worker.Stage == ConstructionWorkerStage.ToSupply ||
                    worker.Stage == ConstructionWorkerStage.GroundDeposit || worker.Stage == ConstructionWorkerStage.Returning ||
                    worker.Stage == ConstructionWorkerStage.ToRecovery)) worker.ResetJob();
        }

        internal void Advance(double seconds)
        {
            if (seconds <= 0) return;
            long startNodes = System.Travel.Navigation.ExpandedNodes;
            int resume = -1;
            // A door notification may add a resident during this step.
            int count = workers.Count;
            for (int i = 0; i < count; i++)
            {
                int index = (firstForDispatch + i) % count;
                bool canPlan = System.Travel.Navigation.ExpandedNodes - startNodes < DispatchNodeBudget;
                if (!workers[index].Advance(seconds, canPlan) && resume < 0) resume = index;
            }
            if (resume >= 0) firstForDispatch = resume;
        }

        internal bool RestoreJob(ConstructionWorker w, ConstructionWorkerStage stage, string siteId, string sourceId,
            string item, int units, bool paused, List<HaulLine> drops = null, CellCoord groundCell = default, bool usedGroundDetour = false, bool legacyCountCapacity = false, string destinationKind = null, bool legacyDestination = true)
        {
            return w != null && TryGet(w.Id, out var registered) && registered == w
                && w.RestoreJob(stage, siteId, sourceId, item, units, paused, drops, groundCell, usedGroundDetour, legacyCountCapacity, destinationKind, legacyDestination);
        }
    }
}
