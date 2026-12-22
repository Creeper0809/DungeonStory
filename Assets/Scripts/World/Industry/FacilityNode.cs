using DungeonStory.World.Hauling;
using DungeonStory.World.Inventory;
using DungeonStory.World.Environment;
using System;
using System.Collections.Generic;
using DungeonStory.World.Construction;
using DungeonStory.World.Spatial;
using DungeonStory.World.Navigation;
using DungeonStory.World.Runtime;

namespace DungeonStory.World.Industry
{
    public readonly struct ShelfOfferView
    {
        public string StationId { get; }
        public string Key { get; }
        public string Item { get; }
        public int UnitPrice { get; }
        public double ServiceSeconds { get; }
        internal ShelfOfferView(ShopStation station, FacilityInteraction definition)
        { StationId = station.Id; Key = definition.Key; Item = station.Item; UnitPrice = definition.UnitPrice; ServiceSeconds = definition.ServiceSeconds; }
    }

    public readonly struct FacilitySnapshot
    {
        public string Id { get; }
        public FacilityDefinition Definition { get; }
        public CellCoord Cell { get; }
        public int Rotation { get; }
        public InventorySnapshot Inventory { get; }
        public string ShelfItem { get; }
        public IReadOnlyList<ShelfOfferView> ShelfOffers { get; }
        public int OccupiedSeats { get; }
        public bool IsTapOpen { get; }
        public int CoreHealth { get; }
        public double Durability { get; }
        public bool Ruined { get; }
        public bool Immersed { get; }
        public bool Operational { get; }
        public bool AutomaticRepair { get; }
        public int RepairPriority { get; }
        public bool UnderMaintenance { get; }
        public CellCoord? SprinklerSprayTarget { get; }
        public float PowerFraction { get; }
        public FacilityPowerAllocation? PowerAllocation { get; }
        public double WorkPowerFraction { get; }
        public int RequestedPowerDemand { get; }
        public int WorkPowerDemand { get; }
        public float OperatingFraction { get; }
        public bool HasPreparedServings { get; }
        public double FuelRemaining { get; }
        public int FluidUnits { get; }
        public string FluidKind { get; }
        public FluidLotSnapshot FluidLots { get; }
        public IReadOnlyList<FluidReservoirView> Reservoirs { get; }
        public double CapturedPollutionMass { get; }
        public string Filter { get; }
        public string DestinationId { get; }
        public string Item { get; }
        public int Target { get; }
        public float Rate { get; }
        public double Credit { get; }
        public double Progress { get; }
        public string ClaimId { get; }
        public long UnitsDispatched { get; }
        public long FluidUnitsTransferred { get; }
        public double FluidPollutionTransferred { get; }
        public int FluidTransferSide { get; }
        public long DisposedUnits { get; }
        public CoolingControlView? Cooling { get; }
        public DrainageControlView? Drainage { get; }
        public int FoodLotCount { get; }
        public int EntrySide { get; }
        public int? BeltOutputSide { get; }
        public long PlacementRevision { get; }
        private readonly string[] seats;

        internal FacilitySnapshot(FacilityNode node, string[] seats)
        {
            Id = node.Id; Definition = node.Definition; Cell = node.Cell; Rotation = node.Rotation;
            Inventory = node.Inventory; OccupiedSeats = node.OccupiedSeats; this.seats = seats;
            ShelfItem = node.ShelfItem;
            ShelfOffers = node.ShelfOffers;
            PowerAllocation = node.PowerAllocation;
            WorkPowerFraction = node.WorkPowerFraction;
            RequestedPowerDemand = node.CurrentPowerDemand;
            WorkPowerDemand = node.Definition.WorkDemand;
            OperatingFraction = node.Operational ? node.OperatingFraction : 0;
            HasPreparedServings = false;
            if(node.Definition.BuffetTarget>0)
                foreach(var menu in node.Definition.Kitchen.Menus)
                    if(node.ReadyServings(menu.Id)>0) {HasPreparedServings=true;break;}
            IsTapOpen = node.IsTapOpen;
            CoreHealth = node.CoreHealth;
            Durability = node.Durability; Ruined = node.Ruined; Immersed = node.Immersed; Operational = node.Operational; SprinklerSprayTarget = node.SprinklerSprayTarget;
            AutomaticRepair = node.AutomaticRepair; RepairPriority = node.RepairPriority; UnderMaintenance = node.UnderMaintenance;
            FuelRemaining = node.FuelRemaining; PowerFraction = node.Operational ? node.PowerFraction : 0; FluidKind = node.FluidKind; FluidUnits = node.FluidUnits;
            FluidLots = node.FluidLots; CapturedPollutionMass = node.CapturedPollutionMass;
            Reservoirs = node.ReservoirSnapshots;
            Filter = node.Filter; DestinationId = node.DestinationId; Item = node.Item; Target = node.Target;
            Rate = node.Rate; Credit = node.Credit; Progress = node.Progress; ClaimId = node.ClaimId;
            UnitsDispatched = node.UnitsDispatched; EntrySide = node.EntrySide; PlacementRevision = node.PlacementRevision;
            FluidUnitsTransferred = node.FluidUnitsTransferred;
            FluidPollutionTransferred = node.FluidPollutionTransferred;
            FluidTransferSide = node.FluidTransferSide;
            DisposedUnits = node.DisposedUnits;
            Cooling = node.Cooling;
            Drainage = node.Drainage;
            FoodLotCount = node.FoodLotCount;
            BeltOutputSide = node.IsBelt ? node.TransportOutputSide(node.FirstStockItem()) : null;
        }
        public bool TryGetPortCell(PortMedium medium, int side, out CellCoord cell)
        {
            cell = default;
            if (!Permits(medium, side, true) && !Permits(medium, side, false)) return false;
            cell = Definition.PortCell(Cell, Rotation, medium, side);
            return true;
        }
        public string SeatHolder(int slot) => seats[slot];
        public bool TryReadSeatPosition(int slot, out CellCoord cell, out float offsetX) =>
            Definition.TryReadSeatPosition(Cell, Rotation, slot, out cell, out offsetX);

        private bool Permits(PortMedium medium, int localDirection, bool output) =>
            (uint)medium <= (uint)PortMedium.Belt && (uint)localDirection < 4 &&
            (Definition.Ports(medium, output) & (1 << localDirection)) != 0;
    }

    [DungeonStory.World.Loading.PrepareOnWorldLoad(nameof(Process), nameof(TransportAllowance), nameof(ConnectedPort))]
    internal sealed partial class FacilityNode : FacilityNetworkNode<FacilityNode>, IDefenseEmplacement, IPrisonPlace
    {
        private WastePickup wastePickup;
        internal IWorkStockSource WasteSource => wastePickup ??= new WastePickup(this);
        // This port cannot be cast to the node's prison/defense capabilities.
        private sealed class WastePickup : IWorkStockSource
        {
            private readonly FacilityNode node;
            public string Id { get; }
            public WorkArea Area { get; }
            public InventorySnapshot Inventory => node.Inventory;
            internal WastePickup(FacilityNode node)
            {
                this.node = node; Id = "$facility:" + node.Id;
                Area = new WorkArea(node.Cell, node.Definition.ShapeAt(node.Rotation)).WithBodyHeightSideApproaches();
            }
            private bool Live => node.owner.TryGet(node.Id, out var live) && ReferenceEquals(node, live);
            public int Available(string item, StockUse use) => use == StockUse.Disposal && Live ? node.stock.Available(item, use) : 0;
            public bool TryReserve(string carrier, string item, int units, out PickupReservation ticket, StockUse use = StockUse.Usable)
            {
                ticket = default;
                return use == StockUse.Disposal && Live && node.stock.TryReservePickup(carrier, item, units, out ticket, use);
            }
        }
        IPrisonTerms IPrisonPlace.Terms => Definition.Prison;
        bool IPrisonPlace.IsOperational => Operational;
        bool IPrisonPlace.ContainsWorkCell(CellCoord cell) => ContainsWorkCell(cell);
        int IPrisonPlace.AdvancePrisonWork(double seconds, ref double fraction, out double workedSeconds) => AdvancePrisonWork(seconds, ref fraction, out workedSeconds);
        PathResult IPrisonPlace.FindApproach(CellCoord cell, NavigationService navigation, TraversalPolicy policy)
        {
            var shape = Definition.ShapeAt(Rotation);
            if (shape.Count != 1) return navigation.FindNearest(cell, policy, ContainsWorkCell, out _);
            var offset = shape.GetOffset(0);
            return navigation.FindPath(cell, new CellCoord(Cell.X + offset.X, Cell.Y + offset.Y), policy);
        }
        private RaidFacilityTarget raidTarget;
        internal RaidFacilityTarget RaidTarget => raidTarget ??= new RaidFacilityTarget(owner, this);
        private readonly FacilityIntegrity integrity;
        private readonly FacilitySprinkler sprinkler;
        private readonly Func<bool> acceptingDeliveries;
        internal double SystemSeconds => owner.SimulatedSeconds;
        internal double Durability => integrity?.Remaining ?? 0;
        internal bool Ruined => integrity?.Ruined == true;
        internal bool AutomaticRepair => integrity?.AutomaticRepair == true;
        internal int RepairPriority => integrity?.RepairPriority ?? 0;
        internal bool UnderMaintenance => owner.Maintenance.HasWork(Id);
        internal void ConfigureRepair(bool automatic, int priority)
        { integrity.ConfigureRepair(automatic, priority); owner.Maintenance.Changed(this); owner.OperationChanged(); }
        internal bool Repair(double points)
        {
            if (integrity?.Repair(points) != true) return false;
            owner.Maintenance.Changed(this); owner.OperationChanged(); return true;
        }
        internal bool Reconstruct()
        {
            if (integrity?.Reconstruct() != true) return false;
            // Unfuelled equipment is available immediately; fuelled generation is re-evaluated from real fuel next step.
            SuppliedFraction = Definition.FuelItem == null ? 1 : 0;
            return true;
        }
        internal bool RecoverRuinStock(Func<CellCoord, string, int, StockReservation, bool> recover)
        {
            if (recover == null || !Ruined) return false;
            var contents = Inventory;
            for (int i = 0; i < contents.StackCount; i++)
            {
                var row = contents.GetStack(i);
                for (int purpose = 0; purpose < 2; purpose++)
                {
                    var use = purpose == 0 ? StockUse.Usable : StockUse.Disposal;
                    int units = stock.Available(row.Item, use);
                    if (units == 0) continue;
                    if (!stock.TryReserve("salvage/" + Id, row.Item, units, use, out var claim)) return false;
                    if (recover(Cell, row.Item, units, claim)) continue;
                    if (!claim.Release()) throw new InvalidOperationException("Cannot release refused salvage: " + Id);
                    return false;
                }
            }
            return stock.Total == 0;
        }
        internal bool StockRecoveryUnreserved
        {
            get
            {
                var contents = Inventory;
                for (int i = 0; i < contents.StackCount; i++)
                {
                    var row = contents.GetStack(i);
                    if (stock.Available(row.Item, StockUse.Usable) + stock.Available(row.Item, StockUse.Disposal) != row.Count) return false;
                }
                return true;
            }
        }
        internal bool Operational => !Ruined && !Immersed;
        internal bool OffersHauling => Definition.OffersHauling || Ruined;
        internal CellCoord? SprinklerSprayTarget => Operational ? sprinkler?.SprayTarget : null;
        internal bool ApplyDamage(double damage)
        {
            if (integrity?.Damage(damage) != true) return false;
            if (Ruined)
            {
                SuppliedFraction = 0; OperatingFraction = 0; continuousProgress = 0;
                ClaimId = null; Credit = 0;
                pendingPrisonWorkSeconds = pendingActivitySeconds = pendingCoolingSeconds = 0;
                production?.StopForDestruction();
                ReleaseDefenseComponents();
                owner.Ruined(this);
            }
            owner.Maintenance.Changed(this); owner.OperationChanged(); return true;
        }
        internal void RestoreDurability(bool present, double value, int version)
        {
            if (version < 81) return;
            if ((integrity != null) != present || !present && value != 0) throw new ArgumentException("Invalid durability feature: " + Id);
            integrity?.Restore(value);
            if (Ruined) SuppliedFraction = 0;
        }
        internal void AdvanceSprinkler(double seconds, Fire.IFireQuery query, Fire.IFireResponse response, Func<CellCoord, CellCoord, bool> sameRoom, bool fresh) =>
            sprinkler?.Advance(seconds, query, response, sameRoom, fresh);
        DefenseWeapon IDefenseEmplacement.Weapon => Definition.Weapon;
        internal int CurrentPowerDemand => RequestedDemand;
        internal double WorkPowerFraction => !Operational ? 0 : Definition.WorkDemand == 0 ? 1 : PowerFraction;
        private readonly CoolingController cooling;
        protected override int RequestedDemand => !Operational ? 0 : Definition.Demand - (cooling != null && !cooling.Calling ? Definition.ThermalControl.PowerDemand : 0);
        internal CoolingControlView? Cooling => cooling == null ? null : new CoolingControlView(cooling, Definition.ThermalControl.PowerDemand == 0 ? 1 : PowerFraction);
        internal bool TrySetThermalTarget(double target) => cooling != null && cooling.TrySetTarget(target);
        internal bool PrepareCooling(IThermalEnvironment environment) => cooling?.Prepare(environment) == true;
        internal bool AdvanceCooling(double seconds, IThermalEnvironment environment)
        {
            if (cooling == null) return false;
            bool demandChanged = cooling.Advance(seconds, Definition.ThermalControl.PowerDemand == 0 ? 1 : PowerFraction, environment);
            if (Definition.UsesOperatingOutput) pendingCoolingSeconds += cooling.RemovedPerSecond * seconds / Definition.ThermalControl.CoolingPerSecond;
            return demandChanged;
        }
        internal void RestoreCooling(bool present, double target, int version)
        {
            if (cooling == null)
            {
                if (present || target != 0) throw new ArgumentException("Thermal settings on a facility without thermal control: " + Id);
            }
            else if (present ? !cooling.TrySetTarget(target) : version >= 79 || target != 0)
                throw new ArgumentException("Invalid or missing thermal settings: " + Id);
        }
        bool IDefenseEmplacement.Powered => WorkPowerFraction >= 1;
        private string[] seatHolders;
        private readonly bool[] flowingSeats;
        private int flowingSeatCount;
        internal bool IsTapOpen => flowingSeatCount > 0;
        private bool seatsPublished;
        private readonly StockInventory stock;
        private readonly StockExchange exchange;
        private FacilityProduction production;
        private long recipeStockRevision = -1;
        private int stockBatches;
        public string Id { get; }
        public FacilityDefinition Definition { get; }
        public InventorySnapshot Inventory => stock.Snapshot;
        internal SavedStockLot[] CaptureFood() => stock.CaptureLots();
        internal int FoodLotCount => stock.LotCount;
        internal int SpoiledUnits => stock.SpoiledUnits;
        internal StockLotSnapshot ReadFoodLot(int index) => stock.ReadLot(index);
        internal SupplyPickupAccess Pickup => new SupplyPickupAccess(stock, Definition.IsDispatchStorage, acceptingDeliveries, CanExportStock);
        internal bool TryReserveActivityPickup(string actor, string item, int units, out PickupReservation pickup) =>
            stock.TryReservePickup(actor, item, units, out pickup);
        public int OccupiedSeats { get; private set; }
        internal int CoreHealth { get; private set; }
        internal double FuelRemaining { get; private set; }
        internal float OperatingFraction { get; private set; }
        private readonly FacilityReplenishment replenishment;
        internal int RestockReserved => replenishment.Reserved;
        internal bool TryGetRestockDemand(string item, out RestockDemand demand, StockUse use = StockUse.Usable) => replenishment.TryGetRestockDemand(item, out demand, use);
        internal bool CanRequestStock(string owner, StockLoad load) => replenishment.CanRequireStock(owner, load, Definition.Capacity);
        internal void RequestStock(string owner, StockLoad load) => replenishment.RequireStock(owner, load);
        internal void ReleaseStockRequest(string owner) => replenishment.ReleaseStock(owner);
        internal int StockTarget(string item) => replenishment.StockTarget(item);
        internal void MergeLegacyTarget(string item, int target) => replenishment.MergeLegacyTarget(item, target);
        internal int IncomingByWorker(string item, StockUse use = StockUse.Usable) => replenishment.IncomingByWorker(item, use);
        internal void CopyStockTargets(List<KeyValuePair<string, int>> destination) => CopyTargetsWithFurnishings(destination);
        internal bool TryRestoreTarget(string item, int target) => replenishment.TryRestoreTarget(item, target);
        internal void AssignTarget(string item, int target) => AssignTargetWithFurnishings(item, target);
        internal void InitializeRestocking() => replenishment.Initialize();
        internal void ChangeShelfItem(ShopStation station, string item)
        {
            int index = shopStations.IndexOf(station);
            var interaction = FindShelfDefinition(station.Id);
            if (index < 0 || interaction == null) throw new InvalidOperationException("Shelf no longer belongs to this fixture.");
            shopStations[index] = ShopStation.Shelf(station.Id, Cell, Definition.ShapeAt(Rotation), item, interaction.UnitPrice, interaction.ServiceSeconds, Id);
            RefreshShelfOffers();
            replenishment.RetainIndependentDemand(station.Item);
            replenishment.EnsureShelfDemand(item);
        }
        internal bool AcceptsShipment(string item) => Operational && replenishment.AcceptsShipment(item);
        internal bool AcceptsStockPolicy(string item) => replenishment.AcceptsShipment(item);
        internal bool CanContainShelfStock(string item)
        {
            if (AcceptsStockPolicy(item) || Definition.OffersHauling) return true;
            foreach (var recipe in Definition.ProductionRecipes)
                foreach (var output in recipe.Outputs)
                    if (output.item == item) return true;
            foreach (var output in Definition.PrisonWorkOutputs)
                if (output.item == item) return true;
            return false;
        }

        internal void DetachRestockWork() => replenishment.Detach();
        internal void ReopenRestockWork() => replenishment.Reopen();
        internal void ResumeRestockAfterImmersion() => replenishment.Resume();
        internal long DisposedUnits { get; private set; }
        internal void RestoreDisposal(long units)
        {
            if (units < 0 || units > 0 && Definition.DisposalTargets.Count == 0) throw new ArgumentException("Invalid disposed quantity: " + Id);
            DisposedUnits = units;
        }
        internal bool AcceptDelivery(StockInventory.TransferPort bag, string item, int units, StockUse use = StockUse.Usable, Predicate<ItemInstanceView> filter=null)
        {
            if (!Operational || !(stock.IsIndividualProduct(item) ? use==StockUse.Usable && bag.TryDeliverHaul(stock.Transfers,item,units,filter) :
                bag.TryTransferTo(stock.Transfers, item, units, use: use))) return false;
            if (use == StockUse.Disposal) DisposeStored(item, units);
            return true;
        }
        private void DisposeStored(string item, int units)
        {
            if (!stock.TryReserve("disposal:" + Id, item, units, StockUse.Disposal, out var claim) || !claim.Consume())
                throw new InvalidOperationException("Accepted waste could not be processed: " + Id);
            DisposedUnits += units;
        }
        internal void ProcessStoredWaste()
        {
            foreach (var row in Definition.DisposalTargets)
            {
                int units = stock.Available(row.item, StockUse.Disposal);
                if (units > 0) DisposeStored(row.item, units);
            }
        }
        internal event Action StockAvailabilityChanged
        {
            add => stock.Changed += value;
            remove => stock.Changed -= value;
        }
        internal event Action StockContentsChanged
        {
            add => stock.ContentsChanged += value;
            remove => stock.ContentsChanged -= value;
        }
        internal void RestoreFuel(double remaining)
        {
            if (!double.IsFinite(remaining) || remaining < 0 || remaining > Definition.FuelSeconds)
                throw new ArgumentException("Invalid generator fuel remainder: " + Id);
            FuelRemaining = remaining;
        }
        internal bool SupplyFuel(double seconds)
        {
            double supplied = 0;
            if (seconds > 0)
            {
                double missing = seconds - FuelRemaining;
                if (missing > 0)
                {
                    int units = (int)Math.Min(stock.Available(Definition.FuelItem), Math.Ceiling(missing / Definition.FuelSeconds));
                    if (units > 0 && stock.TryTake(Definition.FuelItem, units)) FuelRemaining += units * Definition.FuelSeconds;
                }
                supplied = Math.Min(FuelRemaining, seconds);
                FuelRemaining -= supplied;
            }
            float fraction = seconds == 0 ? (FuelRemaining > 0 || stock.Available(Definition.FuelItem) > 0 ? 1f : 0f) : (float)(supplied / seconds);
            bool changed = fraction != SuppliedFraction;
            SuppliedFraction = fraction;
            return changed;
        }
        private readonly FluidStock fluids;
        private readonly FacilityReservoirs reservoirs;
        internal IReadOnlyList<FluidReservoirView> ReservoirSnapshots => reservoirs.Snapshot();
        internal bool HasFluidContents => reservoirs.HasContents;
        private double reservoirFlowCredit;
        private int reservoirFlowTurn;
        internal int FluidInputSpace(int side) => reservoirs.Input(side)?.AvailableSpace ?? 0;
        internal bool HasFluidInput(int side) => reservoirs.Input(side) != null;
        internal bool UsesNamedReservoirs => Definition.AdditionalReservoirs.Count > 0;
        internal void PrepareReservoirTransport(MaterialTransport network, double seconds)
        {
            double potential = reservoirFlowCredit + Rate * seconds;
            int budget = (int)Math.Min(reservoirs.TotalUnits, Math.Floor(potential));
            reservoirFlowCredit = potential - Math.Floor(potential);
            if (budget == 0) return;
            reservoirs.BeginFlow();
            int eligible = 0, eligibleMask = 0;
            for (int side = 0; side < 4; side++)
            {
                if (reservoirs.FlowAvailable(side) == 0 || fluids != null && ReferenceEquals(reservoirs.Output(side), fluids) &&
                    Definition.FilterMedium == PortMedium.Pipe && side != TransportOutputSide(fluids.Kind)) continue;
                var receiver = ConnectedPort(PortMedium.Pipe, side, true, out int entry);
                if (receiver == null || !receiver.HasFluidInput(entry)) continue;
                eligible++; eligibleMask |= 1 << side;
            }
            int start = reservoirFlowTurn;
            for (int offset = 0; offset < 4 && budget > 0; offset++)
            {
                int side = (start + offset) & 3;
                if ((eligibleMask & (1 << side)) == 0) continue;
                int units = Math.Min(reservoirs.FlowAvailable(side), Math.Max(1, budget / eligible)); eligible--;
                if (units <= 0 || !network.OfferFluid(this, side, units)) continue;
                reservoirs.Offered(side, units); budget -= units; reservoirFlowTurn = (side + 1) & 3;
            }
        }
        public int FluidUnits => fluids?.Units ?? 0;
        internal double CapturedPollutionMass => fluids?.CapturedPollutionMass ?? 0;
        public string FluidKind => fluids?.Kind;
        internal FluidLotSnapshot FluidLots => fluids?.Snapshot() ?? default;
        public string Filter { get; private set; }
        public string DestinationId { get; private set; }
        public string Item { get; private set; }
        private readonly FacilitySystem owner;
        private int fixedModeTarget;
        public int Target => DestinationId == null ? fixedModeTarget : owner.RequestedStock(DestinationId, Item);
        public float Rate { get; private set; }
        public double Credit { get; private set; }
        private double continuousProgress;
        public double Progress => production?.Progress ?? continuousProgress;
        public string ClaimId { get; private set; }
        private string beltHeadItem;
        private int beltHeadCount;
        public long UnitsDispatched { get; private set; }
        internal long FluidUnitsTransferred { get; private set; }
        internal double FluidPollutionTransferred { get; private set; }
        internal int FluidTransferSide { get; private set; }
        internal int EntrySide { get; private set; } = 2;
        internal long PlacementRevision { get; }

        private readonly List<ShopStation> shopStations = new();
        private Dictionary<string, FacilityInteraction> shelfDefinitions;
        internal IReadOnlyList<ShopStation> ShopStations => shopStations;
        internal ShopStation RetailStation
        {
            get
            {
                if (ShelfOffers.Count != 1) return null;
                foreach (var station in shopStations) if (station.Id == ShelfOffers[0].StationId) return station;
                return null;
            }
        }
        internal string ShelfItem => RetailStation?.Item;
        internal IReadOnlyList<ShelfOfferView> ShelfOffers { get; private set; } = Array.Empty<ShelfOfferView>();
        internal bool HasShelves => ShelfOffers.Count != 0;
        internal bool OffersItem(string item)
        {
            foreach (var offer in ShelfOffers) if (offer.Item == item) return true;
            return false;
        }
        internal bool TryResolveShelf(string id, out ShopStation result)
        {
            result = id == Id ? RetailStation : null;
            if (result != null) return true;
            if (FindShelfDefinition(id) == null) return false;
            foreach (var station in shopStations)
                if (station.Id == id) { result = station; return true; }
            return false;
        }
        private FacilityInteraction FindShelfDefinition(string stationId)
        {
            return stationId != null && shelfDefinitions != null && shelfDefinitions.TryGetValue(stationId, out var definition) ? definition : null;
        }
        private void RefreshShelfOffers()
        {
            if (shelfDefinitions == null) { ShelfOffers = Array.Empty<ShelfOfferView>(); return; }
            var offers = new List<ShelfOfferView>();
            foreach (var interaction in Definition.Interactions)
                if (interaction.Kind == FacilityInteractionKind.Shelf)
                {
                    string id = Definition.InteractionStationId(Id, interaction);
                    foreach (var station in shopStations)
                        if (station.Id == id) { offers.Add(new ShelfOfferView(station, interaction)); break; }
                }
            ShelfOffers = offers.AsReadOnly();
        }

        internal FacilityNode(string id, FacilityDefinition definition, CellCoord cell, int rotation, StockExchange exchange, FacilityReservoirs reservoirs, long placementRevision, FacilitySystem owner)
            : base(definition.Network, cell, rotation)
        {
            this.owner = owner; Id = id; Definition = definition;
            if (definition.DrainageControl != null) drainage = new DrainageController(definition.DrainageControl);
            if (definition.ThermalControl != null)
                cooling = new CoolingController(definition.ThermalControl,
                    definition.WorldCell(cell, rotation, definition.ThermalControl.Intake), definition.WorldCell(cell, rotation, definition.ThermalControl.Exhaust));
            foreach (var interaction in definition.Interactions)
            {
                string address = definition.InteractionStationId(id, interaction);
                if (interaction.Kind == FacilityInteractionKind.Shelf)
                {
                    (shelfDefinitions ??= new Dictionary<string, FacilityInteraction>(StringComparer.Ordinal)).Add(address, interaction);
                    shopStations.Add(ShopStation.Shelf(address, cell, definition.ShapeAt(rotation), interaction.Item, interaction.UnitPrice, interaction.ServiceSeconds, id));
                }
                else if (interaction.Kind == FacilityInteractionKind.Checkout)
                    shopStations.Add(ShopStation.Checkout(address, cell, definition.ShapeAt(rotation), interaction.ServiceSeconds, id));
            }
            if (definition.IsRestaurantKitchen)
                shopStations.Add(ShopStation.Kitchen(id, cell, definition.ShapeAt(rotation), definition.BuffetTarget, definition.RequiresProductionResident));
            else if (definition.IsDiningTable)
                shopStations.Add(ShopStation.DiningTable(definition.DiningStationId(id), cell, definition.ShapeAt(rotation), id));
            RefreshShelfOffers();
            CoreHealth = definition.CoreCapacity;
            this.exchange = exchange; stock = exchange.Inventory; PlacementRevision = placementRevision;
            if (definition.StockExport != null) stock.ContentsChanged += RefreshExportStock;
            integrity = definition.Durability == null ? null : new FacilityIntegrity(definition.Durability);
            sprinkler = definition.Sprinkler == null ? null : new FacilitySprinkler(this, definition.Sprinkler);
            acceptingDeliveries = () => Operational;
            replenishment = new FacilityReplenishment(this, owner.Restocking);
            if (definition.Recipe != null && (definition.RequiresProductionResident || definition.ProductionPlans.Count>0 || definition.Extraction!=null)) production = new FacilityProduction(this, exchange);
            if (IsBelt)
            {
                TrackBeltCargo();
                stock.ContentsChanged += TrackBeltCargo;
            }
            this.reservoirs = reservoirs; fluids = reservoirs.Primary;
            seatHolders = definition.Seats > 0 ? new string[definition.Seats] : Array.Empty<string>();
            if (definition.FindInteraction(FacilityInteractionKind.Tap) != null) flowingSeats = new bool[definition.Seats];
            Rate = definition.TransportStrategy.InitialRate;
            Filter = definition.TransportStrategy.InitialFilter;
            Item = definition.TransportStrategy.InitialDispatchItem;
        }

        internal bool TryDamageCore(int damage)
        {
            if (damage <= 0 || CoreHealth == 0) return false;
            CoreHealth = Math.Max(0, CoreHealth - damage);
            owner.OperationChanged();
            return true;
        }

        internal void RestoreCoreHealth(int health)
        {
            if (health < 0 || health > Definition.CoreCapacity)
                throw new ArgumentException("Invalid saved core health on " + Id);
            CoreHealth = health;
        }

        internal int StockTotal => stock.Total;
        internal int FreeStockSpace => stock.AvailableSpace;
        internal bool IsBelt => Definition.IsConveyor;
        internal bool MatchesItem(string item, string filter) => owner.MatchesItem(item, filter);
        internal int TransportOutputSide(string cargo) => Definition.TransportStrategy.OutputSide(this, cargo);
        internal FacilitySnapshot Snapshot()
        {
            seatsPublished = true;
            return new FacilitySnapshot(this, seatHolders);
        }
        private void PrepareSeatChange()
        {
            if (!seatsPublished) return;
            seatHolders = (string[])seatHolders.Clone();
            seatsPublished = false;
        }
        internal bool ReservePortion(string actor, string item, out StockReservation portion)
        { portion = default; return Operational && stock.TryReserve(actor, item, 1, out portion); }
        internal bool TryReserveMeal(string menu, string guest, out IMealReservation ingredients)
        {
            ingredients = null;
            var recipe = Definition.Kitchen?.Find(menu);
            if (!Operational || !Definition.PreparesMeals || Definition.BuffetTarget != 0 || recipe == null || !recipe.TryReserveMeal(exchange, guest, out var reserved)) return false;
            ingredients = new PreparedMeal(this, reserved, recipe.Product);
            (mealPreparations ??= new List<PreparedMeal>()).Add((PreparedMeal)ingredients);
            return true;
        }
        private List<PreparedMeal> mealPreparations;
        internal bool HasKitchenPreparation
        {
            get
            {
                if (mealPreparations != null) foreach (var meal in mealPreparations) if (meal.IsUsable) return true;
                return false;
            }
        }
        internal double CookingPowerFraction => !Definition.PreparesMeals || production?.HoldsProcessingPosition == true ? 0 : WorkPowerFraction;
        internal int ReadyServings(string menu) => Definition.Kitchen != null && Definition.Kitchen.TryFindBuffet(menu, out var entry)
            ? stock.UsableCount(entry.menu.Item) : 0;
        internal int AvailableServings(string menu) => Operational && Definition.Kitchen != null && Definition.Kitchen.TryFindBuffet(menu, out var entry)
            ? stock.Available(entry.menu.Item) : 0;
        internal bool TryReserveServing(string menu, string guest, out IMealReservation serving)
        {
            serving = null;
            if (!Operational || Definition.Kitchen == null || !Definition.Kitchen.TryFindBuffet(menu, out var entry) ||
                !stock.TryReserve(guest, entry.menu.Item, 1, out var portion)) return false;
            serving = new ReservedServing(portion);
            return true;
        }
        private sealed class PreparedMeal : IMealReservation
        {
            private readonly FacilityNode node;
            private readonly IMealReservation ingredients;
            private readonly string product;
            internal PreparedMeal(FacilityNode node, IMealReservation ingredients, string product)
            { this.node = node; this.ingredients = ingredients; this.product = product; }
            public bool IsUsable => ingredients.IsUsable;
            public void Release() { ingredients.Release(); node.mealPreparations.Remove(this); }
            public bool TryPrepare(StockInventory destination)
            {
                if (!ingredients.TryPrepare(destination)) return false;
                node.mealPreparations.Remove(this);
                // The meal contract identifies the guest, but does not supply the cook identity.
                node.FinishedProduction(null, product, 1);
                return true;
            }
        }
        private sealed class ReservedServing : IMealReservation
        {
            public bool AlreadyPrepared => true;
            private readonly StockReservation portion;
            internal ReservedServing(StockReservation portion) => this.portion = portion;
            public bool IsUsable => portion.State == StockReservationState.Held;

            public void Release()
            {
                if (!portion.Release()) throw new InvalidOperationException("The reserved serving has already been collected or released.");
            }

            public bool TryPrepare(StockInventory destination) => portion.Collect(destination);
        }

        internal bool TryGetPreparationInputs(string menu, out Production.ProductionBatchInputs inputs)
        {
            inputs = default;
            if (!Operational || !Definition.PreparesMeals || Definition.Kitchen == null || !Definition.Kitchen.TryFindBuffet(menu, out var entry) ||
                !HasProductionSpace(entry.recipe) || entry.recipe.PossibleBatches(exchange) <= 0) return false;
            inputs = new Production.ProductionBatchInputs(entry.recipe, exchange);
            return true;
        }
        internal int MaximumServings(string menu) =>
            Definition.Kitchen != null && Definition.Kitchen.TryFindBuffet(menu, out var entry)
                ? Definition.PreparesMeals ? Math.Min(Definition.Capacity, Definition.Capacity - entry.recipe.InputCount + 1) : Definition.Capacity : 0;
        internal bool ContainsWorkCell(CellCoord cell)
        {
            var shape = Definition.ShapeAt(Rotation);
            for (int i = 0; i < shape.Count; i++)
            {
                var offset = shape.GetOffset(i);
                if (Cell.X + offset.X == cell.X && Cell.Y + offset.Y == cell.Y) return true;
            }
            return false;
        }
        internal int AdvancePrisonWork(double seconds, ref double fraction, out double workedSeconds)
        {
            if (!double.IsFinite(seconds) || seconds < 0) throw new ArgumentOutOfRangeException(nameof(seconds));
            workedSeconds = 0;
            var recipe = Definition.Prison.Work;
            int possible = LimitBatchesToIncomingSpace(recipe, recipe.PossibleBatches(exchange));
            double power = WorkPowerFraction;
            if (possible == 0 || power <= 0) return 0;
            double work = Math.Min(possible, fraction + seconds * power / recipe.Seconds);
            workedSeconds = Math.Max(0, work - fraction) * recipe.Seconds;
            int done = (int)Math.Min(possible, Math.Floor(work + 1e-10));
            fraction = Math.Max(0, work - done);
            if (done > 0) recipe.Commit(exchange, done);
            if (Definition.UsesOperatingOutput) pendingPrisonWorkSeconds += workedSeconds;
            return done;
        }
        internal int CountItem(string item) => stock.Count(item);
        internal int UsableItemCount(string item) => stock.IsIndividualProduct(item) && TryGetRestockDemand(item,out var demand)
            ? stock.MatchingProductCount(item,demand.ProductFilter,availableOnly:false) : stock.UsableCount(item);
        internal string FindAvailableItem(string tag, Func<string, string, bool> matches) => stock.FindAvailableItem(tag, matches);
        internal int AvailableItem(string item) => stock.Available(item);
        internal string FirstStockItem() => IsBelt ? beltHeadItem : stock.FirstItem();
        internal bool TryDeposit(string item, int units) => AcceptsShipment(item) && stock.TryAdd(item, units);
        internal bool TryWithdraw(string item, int units) => stock.TryTake(item, units);
        internal bool TryTransferTo(StockInventory.TransferPort destination, string item, int units) => stock.Transfers.TryTransferTo(destination, item, units);
        internal bool TryTransferTo(FacilityNode receiver, string item, int units, int entrySide = 2, string claim = null)
        {
            string previousHead = receiver.beltHeadItem;
            if (!receiver.AcceptsShipment(item) || !stock.TryTransferTo(receiver.stock, item, units)) return false;
            if (receiver.beltHeadItem == item && previousHead != item)
            {
                receiver.EntrySide = entrySide;
                receiver.ClaimId = claim;
            }
            return true;
        }

        internal bool TryFillFluid(string kind, int units, string origin = null, string quality = null, double pollutionMass = 0)
        {
            if (!Operational || fluids == null || !fluids.TryFill(kind, new FluidLot(origin, quality, units, pollutionMass))) return false;
            owner.OperationChanged();
            ProductionSupplyChanged();
            return true;
        }
        internal bool TryFillReservoir(string key, string kind, FluidLot lot)
        {
            if (!Operational || !reservoirs.TryGet(key, out var reservoir) || !reservoir.TryFill(kind, lot)) return false;
            owner.OperationChanged(); ProductionSupplyChanged(); return true;
        }
        internal bool TryDrainReservoir(string key, string kind, int units)
        {
            if (!reservoirs.TryGet(key, out var reservoir) || !reservoir.TryDrain(kind, units)) return false;
            owner.OperationChanged(); ProductionSupplyChanged(); return true;
        }
        internal bool TryDrainFluid(string kind, int units)
        {
            if (fluids == null || !fluids.TryDrain(kind, units)) return false;
            owner.OperationChanged(); ProductionSupplyChanged();
            return true;
        }
        internal bool TryDrainFluidIf(string kind, int units, Func<bool> commit)
        {
            if (!Operational || fluids == null || !fluids.TryDrainIf(kind, units, commit)) return false;
            owner.OperationChanged(); ProductionSupplyChanged(); return true;
        }
        internal bool TryTransferFluidTo(FacilityNode receiver, int side, int entrySide, int units)
        {
            if (!Operational || receiver?.Operational != true || reservoirs.Output(side) is not { } source || receiver.reservoirs.Input(entrySide) is not { } destination) return false;
            if (!source.TransferTo(destination, units, out int moved, out double pollutionMass, Definition.MaximumOutputPollutionConcentration)) return false;
            FluidUnitsTransferred += moved; FluidPollutionTransferred += pollutionMass; FluidTransferSide = side;
            ProductionSupplyChanged(); receiver.ProductionSupplyChanged();
            return true;
        }

        internal string FirstDispatchableProduct()
        {
            var recipes = Definition.ProductionRecipes;
            for (int r = 0; r < recipes.Count; r++)
            {
                var outputs = recipes[r].Outputs;
                for (int i = 0; i < outputs.Count; i++) if (stock.Available(outputs[i].item) > 0) return outputs[i].item;
            }
            return null;
        }
        internal bool IsRecipeUnlocked(FacilityRecipe recipe)=>owner.AllowsRecipe(Definition.Id,recipe.Key);
        internal Production.ProductionSupply ReadProductionSupply(Production.ProductionStockScope scope,string product)=>owner.ReadProductionSupply(this,scope,product);
        internal void ProductionSupplyChanged()=>owner.InvalidateProductionSupply();
        internal Inventory.InventoryProductStock ProductStock(string product)=>exchange.ReadProductStock(product);
        internal int ProductionCapacity(FacilityRecipe recipe)
        {
            return Definition.ProductionCapacity(recipe);
        }
        internal long QueuedProductionNet(string product)=>production?.QueuedNet(product)??0;
        internal bool ConfigureProductionPlan(FacilityRecipe recipe,int start,int target,Production.ProductionStockScope scope)
        {
            if(!Operational || recipe==null || !IsRecipeUnlocked(recipe))return false;
            var queue=production??new FacilityProduction(this,exchange);
            if(!queue.Configure(recipe,start,target,scope))return false;
            production=queue;continuousProgress=0;owner.OperationChanged();return true;
        }
        internal bool PauseProductionPlan(string recipe)
        {if(production?.Pause(recipe)!=true)return false;owner.OperationChanged();return true;}
        internal bool ReadProductionPlan(string recipe,out Production.ProductionRefillSnapshot plan)
        {plan=default;return production?.ReadPlan(recipe,out plan)==true;}
        private bool CanUseProcessingPosition => production?.HoldsProcessingPosition == true || !HasKitchenPreparation;
        internal bool OffersProductionWork => Operational && CanUseProcessingPosition && production?.OffersWork == true;
        internal string ProductionWorker => production?.Worker;
        internal bool TryReadCurrentProductionRecipe(string resident, out string formula, out string product)
        {
            formula = product = null;
            return production != null && production.TryReadCurrentRecipe(resident, out formula, out product);
        }
        internal string CaptureProductionWork(string resident) => production?.CaptureWork(resident);
        internal bool HasProductionWork(string resident, string work) => production?.HasWork(resident, work) == true;
        internal bool ResumeProductionWork(string resident, string work) => Operational && CanUseProcessingPosition && production?.TryResumeWork(resident, work) == true;
        internal string IncomingProductionWorker => production?.IncomingWorker;
        internal bool OffersProductionClaim => Operational && CanUseProcessingPosition && production?.OffersClaim==true;
        internal bool HoldsProductionWorker(string resident) => production?.HoldsWorker(resident)==true;
        internal bool CanProductionWorkerOperate(string resident,Construction.WorkArea area,bool here) => owner.CanOperate(resident,area,here);
        internal bool CanAssignProductionWorker(string resident) => Operational && CanUseProcessingPosition && production?.CanAssign(resident)==true;
        internal bool TryAssignProductionWorker(string id) => Operational && CanUseProcessingPosition && production?.TryAssign(id) == true;
        internal void ReleaseProductionWorker(string id) => production?.Release(id);
        internal void SetProductionPresence(string id, CellCoord? stand) => production?.ReportPresence(id, CanUseProcessingPosition ? stand : null);
        internal double ProductionRate(string worker, string formula) => owner.ProductionRate(worker, formula);
        internal void CreditProduction(string worker, string formula, double units) => owner.CreditProduction(worker, formula, units);
        internal void FinishedProduction(string resident, string product, int units)
        { MarkProducedFood(resident, product, units); owner.ReportProduction(resident, Id, product, units); }

        internal bool HasProductionSpace(FacilityRecipe recipe)
        {
            return LimitBatchesToIncomingSpace(recipe, 1) > 0;
        }
        internal bool TryReserveWorkStock(string ownerId, StockLoad inputs, StockLoad outputs, string fluid, int fluidUnits,
            out StockExchange.Reservation reservation)
        {
            reservation = default;
            if (!Operational) return false;
            int growth = outputs.TotalUnits - inputs.TotalUnits;
            if (LimitBatchesToIncomingSpace(growth, 1) == 0) return false;
            return exchange.TryReserve(ownerId, inputs, outputs, out reservation, fluid, fluidUnits);
        }
        internal StockExchangeAvailability WorkStockAvailability(StockLoad inputs, StockLoad outputs, string fluid, int fluidUnits) =>
            LimitBatchesToIncomingSpace(outputs.TotalUnits - inputs.TotalUnits, 1) == 0 ? StockExchangeAvailability.NoSpace :
                exchange.Availability(inputs, outputs, fluid, fluidUnits);
        private int LimitBatchesToIncomingSpace(FacilityRecipe recipe, int batches)
            => LimitBatchesToIncomingSpace(recipe.OutputCount - recipe.InputCount, batches);
        private int LimitBatchesToIncomingSpace(int growth, int batches)
        {
            if (growth <= 0 || batches == 0) return batches;
            long free = FreeStockSpace - owner.Restocking.Incoming(this, null).total;
            return (int)Math.Min(batches, Math.Max(0L, free) / growth);
        }

        internal Production.ProductionOrderView ReadProduction() => production?.Read()
            ?? Production.ProductionOrderView.Continuous(Definition.Recipe, Definition.RequiresProductionResident);

        internal IReadOnlyList<Production.ProductionQueueEntry> ReadProductionQueue() =>
            production?.ReadQueue() ?? Array.Empty<Production.ProductionQueueEntry>();

        internal bool TryQueueProduction(FacilityRecipe recipe, int units)
        {
            if (!Operational || recipe == null || !owner.AllowsRecipe(Definition.Id, recipe.Key)) return false;
            var queue = production ?? new FacilityProduction(this, exchange);
            if (!queue.TryEnqueue(recipe, units)) return false;
            production = queue;
            double running = continuousProgress;
            if (running > 0 && recipe == Definition.Recipe) production.AdoptRunningBatch(running);
            continuousProgress = 0;
            owner.OperationChanged();
            return true;
        }
        internal bool ReadStoredProductionPlan(string recipe,out double progress)
        {
            progress=0;return production!=null && production.ReadStoredPlan(recipe,out progress);
        }
        internal bool PrioritizeProduction(long orderId)
        {
            if (!Operational || production?.Prioritize(orderId) != true) return false;
            owner.OperationChanged(); return true;
        }
        internal bool MoveProductionBefore(long orderId,long beforeId)
        {
            if(!Operational || production?.MoveBefore(orderId,beforeId)!=true)return false;
            owner.OperationChanged();return true;
        }
        internal bool SetProductionWorker(long orderId,string resident)
        {
            if(!Operational || !Definition.RequiresProductionResident || production?.AssignOrderWorker(orderId,resident)!=true)return false;
            owner.OperationChanged();return true;
        }
        internal bool CancelProduction(long orderId)
        {
            if (production?.Cancel(orderId) != true) return false;
            owner.OperationChanged(); return true;
        }
        internal bool CancelProduction()
        {
            if (production?.CancelHead() != true) return false;
            owner.OperationChanged();
            return true;
        }
        internal Persistence.SavedProductionQueue CaptureProduction() => production?.Capture();
        internal void RestoreProduction(Persistence.SavedProductionQueue saved, double progress, int version)
        {
            if (Definition.Recipe == null) throw new ArgumentException("Production orders require a processing facility.");
            production ??= new FacilityProduction(this, exchange);
            production.Restore(saved, progress, version);
            owner.InvalidateProductionSupply();
            continuousProgress = 0;
        }

        private double pendingActivitySeconds;
        private double pendingCoolingSeconds;
        private double pendingPrisonWorkSeconds;
        internal void ReportCookingWork(double seconds) => ReportOperatingWork(seconds);
        internal void ReportResearchWork(double seconds) => ReportOperatingWork(seconds);
        private void ReportOperatingWork(double seconds)
        {
            if (!double.IsFinite(seconds) || seconds < 0) throw new ArgumentOutOfRangeException(nameof(seconds));
            if (Definition.UsesOperatingOutput) pendingActivitySeconds += seconds;
        }

        private static float ConsumeOperatingTime(ref double pending, double seconds)
        {
            if (!(seconds > 0)) return 0;
            double accepted = Math.Min(seconds, pending);
            pending -= accepted;
            return (float)(accepted / seconds);
        }

        private double purificationCredit;
        private double ProcessPollutionCapture(double seconds)
        {
            var profile = Definition.PollutionCapture;
            if (profile == null || FluidKind != Definition.PollutionCaptureFluid || WorkPowerFraction <= 0 || seconds <= 0 || FluidUnits == 0) { purificationCredit = 0; return 0; }
            double offer = profile.WaterUnitsPerSecond * seconds * WorkPowerFraction + purificationCredit;
            int units = (int)Math.Min(FluidUnits, Math.Floor(offer));
            purificationCredit = offer - Math.Floor(offer);
            if (units <= 0 || !fluids.TryCapturePollution(units, profile.OutputQuality)) return 0;
            owner.OperationChanged();
            return Math.Min(seconds, units / profile.WaterUnitsPerSecond);
        }
        internal void RestoreCapturedPollution(double mass)
        {
            if (fluids == null ? mass != 0 : !fluids.TryRestoreCapturedPollution(mass))
                throw new ArgumentException("Invalid saved captured pollution on " + Id);
        }

        internal bool Process(double seconds)
        {
            if (!Operational) return false;
            float previous = OperatingFraction;
            OperatingFraction = seconds>0 ? (float)(Math.Max(ProcessLiquidTransfer(seconds), ProcessPollutionCapture(seconds))/seconds) : 0;
            OperatingFraction = Math.Max(OperatingFraction, ConsumeOperatingTime(ref pendingPrisonWorkSeconds, seconds));
            OperatingFraction = Math.Max(OperatingFraction, ConsumeOperatingTime(ref pendingCoolingSeconds, seconds));
            if (Definition.IsRestaurantKitchen || Definition.ResearchWorkRate > 0)
            {
                // Concurrent activities share the facility's operating output at the highest active fraction.
                OperatingFraction = Math.Max(OperatingFraction, ConsumeOperatingTime(ref pendingActivitySeconds, seconds));
            }
            var recipe = Definition.Recipe;
            if (recipe == null) return previous != OperatingFraction;
            if (production != null && !production.ReconsiderWorker()) return previous != OperatingFraction;
            double power = WorkPowerFraction;
            if (seconds <= 0 || power <= 0) return previous != OperatingFraction;
            if (production != null)
            {
                OperatingFraction = Math.Max(OperatingFraction, (float)(production.Advance(seconds * power,Definition.Extraction==null?double.PositiveInfinity:ExtractionUnits) / seconds));
                return previous != OperatingFraction;
            }
            // Progress advances between work ticks. Ingredient availability only changes on a stock or reservation mutation.
            if (recipe.Fluid != null || recipe.Fluids != null || recipeStockRevision != stock.Revision)
            {
                stockBatches = recipe.PossibleBatches(exchange);
                recipeStockRevision = stock.Revision;
            }
            int batches = LimitBatchesToIncomingSpace(recipe, stockBatches);
            if (batches <= 0) return previous != OperatingFraction;
            double poweredSeconds = seconds * power;
            // A restored, partially completed batch can finish even if its recipe now requires research.
            if ((continuousProgress == 0 || poweredSeconds > (1 - continuousProgress) * recipe.Seconds) &&
                !owner.AllowsRecipe(Definition.Id, recipe.Key))
            {
                if (continuousProgress == 0) return previous != OperatingFraction;
                batches = 1;
            }
            double work = Math.Min(poweredSeconds, (batches - continuousProgress) * recipe.Seconds);
            OperatingFraction = Math.Max(OperatingFraction, (float)(work / seconds));
            double next = Progress + work / recipe.Seconds;
            int completed = (int)Math.Min(batches, Math.Floor(next + 1e-10));
            continuousProgress = Math.Max(0, next - completed);
            if (completed > 0)
                recipe.Commit(exchange, completed);
            return previous != OperatingFraction;
        }

        internal bool TryConfigureEjector(string destination, string item, int target, float rate)
        {
            if (!Definition.CanConfigureDispatch || string.IsNullOrWhiteSpace(item)
                || destination != null && string.IsNullOrWhiteSpace(destination) || target < 0 || !(rate > 0) || float.IsInfinity(rate)) return false;
            DestinationId = destination; Item = item; fixedModeTarget = destination == null ? target : 0; Rate = rate; Credit = 0;
            owner.OperationChanged();
            return true;
        }
        internal bool TrySetFilter(string match)
        {
            if (!Definition.FilterMedium.HasValue ||
                string.IsNullOrWhiteSpace(match)) return false;
            Filter = match;
            owner.OperationChanged();
            return true;
        }
        internal void SetShipmentClaim(string destination) => ClaimId = destination;
        protected override void OnPowerChanged() => owner.PowerChanged(Definition);
        internal bool BeltReadyToMove(double seconds)
        {
            Credit = stock.Total == 0 ? 0 : Math.Min(1, Credit + Rate * seconds);
            return Credit >= 1;
        }
        internal int TransportAllowance(double seconds, int available)
        {
            double potential = Credit + Rate * seconds;
            double whole = Math.Floor(potential);
            // Pipes and ejectors discard unused whole units rather than banking a burst.
            Credit = potential - whole;
            return (int)Math.Min(available, whole);
        }
        // The moving unit is at the head of the belt. Adding buffered stock or
        // reserving a portion leaves that unit's travel and shipment intact.
        private void TrackBeltCargo()
        {
            string first = stock.Total == 0 ? null : stock.FirstItem();
            int count = stock.StackCount <= 1 ? stock.Total : stock.Count(first);
            if (first != beltHeadItem || count < beltHeadCount)
            {
                Credit = 0;
                ClaimId = null;
                EntrySide = 2;
            }
            beltHeadItem = first;
            beltHeadCount = count;
        }
        internal void RecordDispatch() => UnitsDispatched++;

        internal string SeatHolder(int slot) => seatHolders[slot];
        internal int FindSeat(string actor) => Array.IndexOf(seatHolders, actor);
        internal void OpenServiceTap(string actor)
        {
            if (flowingSeats == null) return;
            int slot = FindSeat(actor);
            if (slot < 0 || flowingSeats[slot]) throw new InvalidOperationException("Cannot open service tap for " + actor);
            flowingSeats[slot] = true;
            flowingSeatCount++;
            owner.OperationChanged();
        }
        internal bool TryOccupySeat(int slot, string actor)
        {
            if ((uint)slot >= (uint)seatHolders.Length || seatHolders[slot] != null || string.IsNullOrWhiteSpace(actor)) return false;
            PrepareSeatChange();
            seatHolders[slot] = actor;
            OccupiedSeats++;
            owner.StockOrSeatingChanged();
            return true;
        }
        internal bool TryVacateSeat(string actor)
        {
            int slot = FindSeat(actor);
            if (slot < 0 || actor == null) return false;
            if (flowingSeats != null && flowingSeats[slot])
            {
                flowingSeats[slot] = false;
                flowingSeatCount--;
            }
            PrepareSeatChange();
            seatHolders[slot] = null;
            OccupiedSeats--;
            owner.StockOrSeatingChanged();
            return true;
        }

        internal bool TryRestoreOperation(string item, string filter, string destination, int target, float rate,
            double credit, double progress)
        {
            if (!(progress >= 0 && progress < 1) || (Definition.Product == null && progress != 0) || !(credit >= 0 && credit <= 1)) return false;
            if (!IsBelt && (credit == 1 || credit > 0 && !Definition.TransportStrategy.Advances))
                return false;
            if (Definition.CanConfigureDispatch && item != null)
            {
                // The configured store might have been demolished since this ejector was set up.
                if (!TryConfigureEjector(destination, item, target, rate)) return false;
            }
            else if (rate != Rate || item != Item || destination != null || target != 0) return false;
            if (Definition.FilterMedium.HasValue)
            {
                if (!TrySetFilter(filter)) return false;
            }
            else if (filter != null) return false;
            // Older checkpoints could retain travel credit immediately after an empty belt was unloaded by hand.
            Credit = IsBelt && stock.Total == 0 ? 0 : credit;
            continuousProgress = progress;
            return true;
        }

        internal FacilityNode ConnectedPort(PortMedium medium, int side, bool output, out int opposite)
        {
            opposite = -1;
            if (!Permits(medium, side, output)) return null;
            var neighbour = Next(medium, side);
            if (neighbour == null) return null;
            opposite = (Rotation + side + 2 - neighbour.Rotation) & 3;
            return neighbour.Permits(medium, opposite, !output) ? neighbour : null;
        }
    }
}
