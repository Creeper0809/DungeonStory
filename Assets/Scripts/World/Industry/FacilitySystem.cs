using DungeonStory.World.Hauling;
using DungeonStory.World.Inventory;
using DungeonStory.World.Persistence;
using System;
using System.Collections.Generic;
using DungeonStory.World.Runtime;
using DungeonStory.World.Environment;
using DungeonStory.World.Residents;
using DungeonStory.World.Spatial;

#if UNITY_EDITOR
[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("DungeonStory.World.Verification.Editor")]
#endif

namespace DungeonStory.World.Industry
{
    public interface IFacilityWorld
    {
        double WorkStepRemainder { get; }
        double SimulatedWorkSeconds { get; }
        bool CanIntroduceItem(string item, bool individual);
        bool HasEnvironmentChannel(string channel);
        bool RemoveRegisteredPlacement(string id, out GridChange change, out GridFailure failure);
        bool CanPlace(PlacementRequest request, out GridFailure failure, bool allowResourceClearance = false);
        bool TryPlaceFootprint(PlacementRequest request, out GridChange change, out GridFailure failure, bool allowResourceClearance = false);
        void Publish(GridChange change);
    }

    [DungeonStory.World.Loading.PrepareOnWorldLoad(nameof(Step))]
    public sealed partial class FacilitySystem
    {
        internal FacilityMaintenance Maintenance { get; }
        internal bool IsBurning(string id) => fireQuery != null && fireQuery.TryRead(id, out var fire) && fire.Burning;
        internal bool CanRecoverRuin(FacilityNode node) => node.Ruined && !node.HasFluidContents && node.StockRecoveryUnreserved &&
            node.FreeStockSpace == node.Definition.Capacity - node.StockTotal && node.RestockReserved == 0 &&
            (individualItems == null || individualItems.CanRemoveContainer(IndividualContainerKey.Facility(node.Id)));
        internal bool RemoveEmptyRuin(string id) => world.RemoveRegisteredPlacement(id, out _, out _);
        internal bool CanRecommission(FacilityNode node) => connections.Fits(node.Cell, node.Definition.Network, node.Rotation);
        public bool TryConfigureRepair(string id, bool automatic, int priority, out string reason)
        {
            if (!TryGet(id, out var node) || node.Definition.Durability == null || priority < 1 || priority > 4)
            { reason = "복구 가능한 시설과 1~4 우선순위가 필요합니다."; return false; }
            if (node.AutomaticRepair != automatic || node.RepairPriority != priority) node.ConfigureRepair(automatic, priority);
            reason = null; return true;
        }
        internal event Action<string, CellCoord, SupplyPickupAccess, Footprint> WarehousePlaced;
        private Action<string, CellCoord, SupplyPickupAccess, Footprint> registerWarehouse;
        private Action<string> unregisterWarehouse;
        private Action<IDefenseEmplacement> registerDefense, unregisterDefense;
        private Action<string, string> registerWorkplace;
        private Action<string> unregisterWorkplace;
        private Action<string, CellCoord, Fire.FireMaterialDefinition> registerCombustion;
        private Action<string> unregisterCombustion;
        private Action<string, double> exposeCombustion;
        private Fire.IFireQuery fireQuery;
        private Fire.IFireResponse fireResponse;
        private Func<CellCoord, CellCoord, bool> sameSprayRoom;
        private Action<string> unavailable;
        private readonly List<FacilityNode> sprinklerNodes = new();
        private bool sprinklerIncident;
        internal void BindFireSafety(Fire.IFireQuery query, Fire.IFireResponse response, Func<CellCoord, CellCoord, bool> sameRoom, Action<string> unavailable)
        {
            if (fireQuery != null || nodes.Count != 0) throw new InvalidOperationException("Fire safety must bind before installation.");
            fireQuery = query ?? throw new ArgumentNullException(nameof(query));
            fireResponse = response ?? throw new ArgumentNullException(nameof(response));
            sameSprayRoom = sameRoom ?? throw new ArgumentNullException(nameof(sameRoom));
            this.unavailable = unavailable ?? throw new ArgumentNullException(nameof(unavailable));
        }
        internal void ApplyBurnedFuel(string id, double fuel)
        {
            if (!double.IsFinite(fuel) || fuel <= 0) throw new ArgumentOutOfRangeException(nameof(fuel));
            if (TryGet(id, out var node) && node.Definition.Durability is { FireDamagePerFuel: > 0 } durability)
                node.ApplyDamage(Math.Min(node.Durability, fuel * durability.FireDamagePerFuel));
        }
        internal bool TryApplyEnvironmentalDamage(string id, double damage)
        {
            if (!double.IsFinite(damage) || damage <= 0 || !TryGet(id, out var node) ||
                node.Definition.Durability == null || node.Ruined || node.Durability <= 0)
                return false;
            node.ApplyDamage(Math.Min(node.Durability, damage));
            return true;
        }
        internal void AdvanceSprinklers(double seconds)
        {
            if (sprinklerNodes.Count == 0) return;
            bool burning = fireQuery?.BurningCount > 0;
            if (!burning) { sprinklerIncident = false; return; }
            foreach (var node in sprinklerNodes) node.AdvanceSprinkler(seconds, fireQuery, fireResponse, sameSprayRoom, !sprinklerIncident);
            sprinklerIncident = true;
        }
        internal void Ruined(FacilityNode node)
        {
            DeactivateOperations(node);
            if(!ReleaseImmersionPorts(node) && !node.Immersed)connections.Detach(node);
            transport.Changed(node, false);
            node.DetachRestockWork();
            node.ReleaseDefenseComponents();
            LayoutRevision++; StockOrSeatingChanged(); InvalidateProductionSupply(); environmentInputs.Invalidate();
            unregisterWorkplace?.Invoke(node.Id);
            if (node.Definition.HasDefense) unregisterDefense?.Invoke(node);
            if (!node.Definition.OffersHauling)
                registerWarehouse?.Invoke(node.Id, node.Cell, node.Pickup, node.Definition.ShapeAt(node.Rotation));
            unavailable?.Invoke(node.Id);
            foreach (var station in node.ShopStations) if (station.Id != node.Id) unavailable?.Invoke(station.Id);
        }
        private void DeactivateOperations(FacilityNode node)
        {
            coolingNodes.Remove(node); disposalNodes.Remove(node); researchStations.Remove(node);
            sprinklerNodes.Remove(node); emissionNodes.Remove(node); fuelled.Remove(node); staffedProcessors.Remove(node);
            if (processors.Remove(node) && node.Definition.UsesOperatingOutput) operatingOutputs--;
        }
        internal void BindCombustion(Action<string, CellCoord, Fire.FireMaterialDefinition> register, Action<string> remove, Action<string, double> expose)
        {
            if (registerCombustion != null || nodes.Count != 0) throw new InvalidOperationException("Combustion must bind before installing facilities.");
            registerCombustion = register ?? throw new ArgumentNullException(nameof(register));
            unregisterCombustion = remove ?? throw new ArgumentNullException(nameof(remove));
            exposeCombustion = expose ?? throw new ArgumentNullException(nameof(expose));
        }
        internal void BindWorkplaces(Action<string, string> register, Action<string> unregister)
        {
            if (register == null || unregister == null) throw new ArgumentNullException(nameof(register));
            if (registerWorkplace != null || nodes.Count != 0) throw new InvalidOperationException("Workplace registration is already active.");
            registerWorkplace = register; unregisterWorkplace = unregister;
        }

        internal void BindWarehouses(Action<string, CellCoord, SupplyPickupAccess, Footprint> register, Action<string> unregister)
        {
            if (register == null || unregister == null) throw new ArgumentNullException(nameof(register));
            if (registerWarehouse != null || nodes.Count != 0) throw new InvalidOperationException("Warehouse registration is already active.");
            registerWarehouse = register; unregisterWarehouse = unregister;
        }
        internal void BindDefense(Action<IDefenseEmplacement> register, Action<IDefenseEmplacement> unregister)
        {
            if (register == null || unregister == null) throw new ArgumentNullException(nameof(register));
            if (registerDefense != null || nodes.Count != 0) throw new InvalidOperationException("Defense registration is already active.");
            registerDefense = register; unregisterDefense = unregister;
        }
        private readonly IFacilityWorld world;
        private readonly Action<StockInventory, string, CellCoord, SavedStockLot[]> bindStorage;
        private readonly Action<Exception> reportObserverError;
        private readonly FacilityEnvironmentInputs environmentInputs = new FacilityEnvironmentInputs();
        private readonly FacilityConnections<FacilityNode> connections = new();
        private readonly List<FacilityNode> nodes = new List<FacilityNode>();
        private readonly List<FacilityNode> fuelled = new List<FacilityNode>();
        private readonly List<FacilityNode> emissionNodes = new();
        private readonly List<FacilityNode> coolingNodes = new();
        private int operatingOutputs;
        internal bool HasContinuousOperations => immersionNodes.Count > 0 || operatingOutputs > 0 || fuelled.Count > 0 || coolingNodes.Count > 0 || processors.Exists(node => node.Definition.LiquidTransfer != null || node.Definition.Extraction != null);
        private readonly List<FacilityNode> processors = new List<FacilityNode>();
        private readonly List<FacilityNode> disposalNodes = new();
        private readonly List<FacilityNode> staffedProcessors = new();
        private readonly List<FacilityNode> researchStations = new();
        public int ResearchStationCount => researchStations.Count;
        public FacilityResearchStation ReadResearchStation(int index)
        {
            var node = researchStations[index];
            double availableRate = node.Definition.ResearchWorkRate * node.WorkPowerFraction;
            return new FacilityResearchStation(node.Id, availableRate, node.Definition.ResearchTags);
        }

        public void ReportResearchWork(string station, double seconds)
        {
            if (!byId.TryGetValue(station, out var node) || !(node.Definition.ResearchWorkRate > 0))
                throw new InvalidOperationException("Research station no longer exists: " + station);
            node.ReportResearchWork(seconds);
        }

        private readonly Predicate<string> canBuildDefinition;
        private readonly Func<string, string, bool> canQueueRecipe;
        private readonly Dictionary<string, FacilityNode> byId = new Dictionary<string, FacilityNode>(StringComparer.Ordinal);
        private readonly FacilitySeating seating;
        internal IResidentServices ResidentServices => seating;
        private readonly Func<string, bool> residentControlsServiceAccess, productionWorkerExists;
        internal readonly Func<string, Construction.WorkArea, bool, bool> CanOperate;
        private readonly FacilityCatalog catalog;
        public int GetItemMassGrams(string item) => catalog.GetItemMassGrams(item);
        public Predicate<string> RequiresIdentity => catalog.RequiresIdentity;
        public bool AcceptsCountedItem(string item) => catalog.AcceptsCountedItem(item);
        public IReadOnlyList<string> ItemIds => catalog.ItemIds;
        internal bool IsRegisteredCountedItem(string item) => catalog.IsRegisteredCountedItem(item);
        public bool MatchesItem(string item, string filter) => catalog.MatchesItem(item, filter);
        internal bool TryRegisterItem(string item, IReadOnlyList<string> tags, int unitMassGrams, bool requiresIdentity) =>
            catalog.TryRegisterItem(item, tags, unitMassGrams, requiresIdentity);
        private readonly MaterialTransport transport;
        internal FacilityRestocking Restocking { get; }
        internal event Action<IDefenseEmplacement> DefenseInstalled, DefenseRemoved;
        public double SecondsSinceLastStep => world.WorkStepRemainder;
        public long LayoutRevision { get; private set; }
        // Physical stock, its selected shelf item, and seat occupancy can change between work steps.
        public long StockAndSeatingRevision { get; private set; }
        internal void StockOrSeatingChanged() => StockAndSeatingRevision++;
        // Transport steps and operational commands can change what a facility displays independently of inventory.
        public long OperationRevision { get; private set; }
        internal void OperationChanged() => OperationRevision++;
        internal void PowerChanged(FacilityDefinition definition)
        {
            OperationChanged();
            if (definition.Emissions.Count > 0) environmentInputs.Invalidate();
        }
        private long shelfOfferRevision;
        internal long ShopLayoutRevision => LayoutRevision + shelfOfferRevision;
        public double SimulatedSeconds => world.SimulatedWorkSeconds;
        internal IReadOnlyList<FacilityNode> Nodes { get; }
        internal IReadOnlyList<FacilityNode> StaffedProcessors => staffedProcessors;
        public IReadOnlyList<FacilitySnapshot> Snapshots { get; }
        private readonly FacilityPreservationIssues preservationIssues = new();
        public IReadOnlyList<FacilityPreservationIssue> PreservationIssues => preservationIssues.Read(Nodes);
        public bool TryGetSnapshot(string id, out FacilitySnapshot snapshot)
        {
            if (TryGet(id, out var node)) { snapshot = node.Snapshot(); return true; }
            snapshot = default;
            return false;
        }
        public bool TryGetServiceSnapshot(string stationId, out FacilitySnapshot snapshot)
        {
            if (TryGetShopNode(stationId, out var node)) { snapshot = node.Snapshot(); return true; }
            snapshot = default;
            return false;
        }
        public bool IsOutputConnected(string id, PortMedium medium, int localDirection) =>
            (uint)medium <= (uint)PortMedium.Belt && (uint)localDirection < 4 && TryGet(id, out var node) &&
            node.ConnectedPort(medium, localDirection, true, out _) != null;
        public bool TryGetConnectedSnapshot(string id, PortMedium medium, int localDirection, out FacilitySnapshot snapshot)
        {
            snapshot = default;
            if ((uint)medium > (uint)PortMedium.Belt || (uint)localDirection >= 4 || !TryGet(id, out var node)) return false;
            var neighbour = node.Next(medium, localDirection);
            if (neighbour == null) return false;
            snapshot = neighbour.Snapshot();
            return true;
        }
        public IReadOnlyList<FacilityDefinition> Definitions => catalog.Definitions;

        internal FacilitySystem(IFacilityWorld world, Func<string, bool> residentControlsServiceAccess,
            Func<string, Construction.WorkArea, bool, bool> canOperate, Predicate<string> canBuildDefinition,
            Func<string, string, bool> canQueueRecipe, Action<Exception> reportObserverError,
            Action<StockInventory, string, CellCoord, SavedStockLot[]> bindStorage, Func<string,bool> productionWorkerExists)
        {
            this.world = world;
            this.productionWorkerExists=productionWorkerExists;
            Maintenance = new FacilityMaintenance(this);
            this.bindStorage = bindStorage;
            this.reportObserverError = reportObserverError ?? UnityEngine.Debug.LogException;
            this.canBuildDefinition = canBuildDefinition;
            this.canQueueRecipe = canQueueRecipe;
            this.residentControlsServiceAccess = residentControlsServiceAccess;
            CanOperate = canOperate;
            catalog = new FacilityCatalog((id, individual) => nodes.Count == 0 && world.CanIntroduceItem(id, individual),
                world.HasEnvironmentChannel);
            Nodes = nodes.AsReadOnly();
            Snapshots = new SnapshotList<FacilityNode, FacilitySnapshot>(nodes, node => node.Snapshot());
            seating = new FacilitySeating(Nodes, byId, () => LayoutRevision, () => StockAndSeatingRevision, MatchesItem);
            transport = new MaterialTransport(byId, (node, item, targeted) => Restocking.CanDispatch(node, item, targeted));
            Restocking = new FacilityRestocking(this, transport);
            transport.IncomingChanged += Restocking.BeltCargoChanged;
        }

        //////////////////////////////
        // 배치와 철거 API 영역
        //////////////////////////////
        internal bool TryReadApproach(string id, out WorkplaceApproach target)
        {
            target = default;
            if (!TryGetShopNode(id, out var node) || !node.Operational) return false;
            target = new WorkplaceApproach(node.Id, node.PlacementRevision, node.Cell,
                node.Definition.ShapeAt(node.Rotation), InteractionStand(node));
            return true;
        }

        // Work and direct pickup share the bank. A dry facility still allows pickup from its perimeter.
        private static CellCoord? InteractionStand(FacilityNode node) =>
            node.Definition.RequiresWaterBank && node.TryGetWaterBank(out var stand) ? stand : (CellCoord?)null;

        internal bool IsCurrent(WorkplaceApproach target) =>
            TryGet(target.Id, out var node) && node.Operational && node.PlacementRevision == target.Revision &&
            target.StandingCell == InteractionStand(node);

        public bool Contains(string id) => id != null && byId.ContainsKey(id);
        internal bool AllowsConstruction(string definitionId) => canBuildDefinition == null || canBuildDefinition(definitionId);
        public bool IsConstructionUnlocked(string definitionId) => TryGetDefinition(definitionId, out _) && AllowsConstruction(definitionId);
        public bool IsRecipeUnlocked(string definitionId, string recipeKey) => TryGetDefinition(definitionId, out var definition) &&
            (definition.FindProductionRecipe(recipeKey) != null || definition.Kitchen?.ContainsRecipe(recipeKey) == true) && AllowsRecipe(definitionId, recipeKey);
        internal bool AllowsRecipe(string definitionId, string recipeKey) => canQueueRecipe == null || canQueueRecipe(definitionId, recipeKey);
        internal bool HasRestockRequests(string id) => TryGet(id, out var node) && node.Operational &&
            (node.HasShelves || node.Definition.ReplenishmentTargets.Count != 0);

        private readonly Dictionary<string, FacilityNode> serviceOwners = new(StringComparer.Ordinal);
        internal bool TryGetShopNode(string id, out FacilityNode node)
        {
            if (TryGet(id, out node)) return true;
            return id != null && serviceOwners.TryGetValue(id, out node);
        }

        internal bool TryGet(string id, out FacilityNode node)
        {
            node = null;
            return id != null && byId.TryGetValue(id, out node);
        }

        internal bool TryDamageCore(FacilityNode node, int damage) =>
            node != null && TryGet(node.Id, out var current) && current == node && current.TryDamageCore(damage);

#if UNITY_EDITOR || DUNGEONSTORY_GRID_RENDERED_QA
        public bool TryPlaceForSetup(string id, string definitionId, CellCoord cell, int rotation, out string error)
            => TryInstallInitial(id, definitionId, cell, rotation, out error);
#endif
        internal bool TryInstallInitial(string id, string definitionId, CellCoord cell, int rotation, out string error)
        {
            if (!TryGetDefinition(definitionId, out var definition) || (uint)rotation > 3)
            { error = "Invalid facility definition or orientation."; return false; }
            if (!TryPlaceFootprint(id, definition, cell, rotation, out var change, out error)) return false;
            Attach(id, definition, cell, rotation);
            world.Publish(change);
            return true;
        }

        internal bool HasBuildConnection(FacilityNetworkLayout definition, CellCoord cell, int rotation, PortMedium medium) =>
            connections.HasBuildConnection(definition, cell, rotation, medium);
        internal bool CanPlaceSite(string id, FacilityDefinition definition, CellCoord cell, int rotation, out string error)
        {
            if (!TryPreparePlacement(id, definition, cell, rotation, out var request, out error)) return false;
            if (!world.CanPlace(request, out var failure, allowResourceClearance: true))
            { error = failure.ToString(); return false; }
            return true;
        }
        internal bool TryReserveSite(string id, FacilityDefinition definition, CellCoord cell, int rotation, out GridChange change, out string error)
        {
            if (!TryPlaceFootprint(id, definition, cell, rotation, out change, out error, allowResourceClearance: true)) return false;
            connections.Reserve(cell, definition.Network, rotation);
            return true;
        }
        internal bool RestoreSiteReservation(CellCoord cell, FacilityDefinition definition, int rotation)
        {
            if (!connections.Fits(cell, definition.Network, rotation)) return false;
            connections.Reserve(cell, definition.Network, rotation);
            return true;
        }
        internal bool TryReleaseSite(string id, FacilityDefinition definition, CellCoord cell, int rotation,
            out GridChange change, out GridFailure failure)
        {
            if (!world.RemoveRegisteredPlacement(id, out change, out failure)) return false;
            connections.Release(cell, definition.Network, rotation);
            return true;
        }
        private bool TryPlaceFootprint(string id, FacilityDefinition definition, CellCoord cell, int rotation, out GridChange change, out string error, bool allowResourceClearance = false)
        {
            change = default;
            if (!TryPreparePlacement(id, definition, cell, rotation, out var request, out error)) return false;
            if (!world.TryPlaceFootprint(request, out change, out var reason, allowResourceClearance))
            { error = reason.ToString(); return false; }
            return true;
        }

        private bool TryPreparePlacement(string id, FacilityDefinition definition, CellCoord cell, int rotation,
            out PlacementRequest request, out string error)
        {
            request = default;
            if (!AllowsRemoval(id, out error)) return false;
            if (id != null && id.StartsWith("service:", StringComparison.Ordinal))
            { error = "The service: namespace is reserved for facility interaction addresses."; return false; }
            if (!ServiceAddressesAvailable(id, definition))
            { error = "A facility interaction address is already in use."; return false; }
            if (!connections.Fits(cell, definition.Network, rotation))
            { error = "A port of the same network already occupies this cell."; return false; }
            if (definition.RequiresWaterBank && !TryGetWaterBank(definition, cell, rotation, out _))
            { error = "물가에 지어야 합니다."; return false; }
            if(definition.Extraction is { } extraction)
            {
                var source=definition.WorldCell(cell,rotation,extraction.SourceOffset);
                if(naturalResources==null || !naturalResources.TryFind(source,extraction.SiteDefinition,out _))
                {error="No compatible resource site at the extraction port.";return false;}
            }
            request = new PlacementRequest(id, cell, definition.ShapeAt(rotation), definition.AllowsWaterPlacement);
            error = null;
            return true;
        }


        internal bool TryGetDefinition(string id, out FacilityDefinition definition) => catalog.TryGetDefinition(id, out definition);

        public bool TryDefineTable(string id, int seats, int capacity, Construction.BuildSpecification build, IReadOnlyList<string> mealTags = null)
        {
            if (string.IsNullOrWhiteSpace(id) || seats <= 0 || capacity <= 0 || build == null || TryGetDefinition(id, out _)) return false;
            var definition = new FacilityDefinition(id, TransportRole.Storage, capacity: capacity, seats: seats,
                beltIn: FacilityDefinition.AllPorts, beltOut: FacilityDefinition.AllPorts, build: build, mealTags: mealTags, diningService: true);
            return TryRegisterDefinition(definition);
        }
        public bool TryDefineTable(string id, int seats, int capacity, double buildSeconds,
            IReadOnlyList<Construction.ConstructionMaterial> materials, bool requiresEnclosedRoom)
        {
            Construction.BuildSpecification build;
            try { build = new Construction.BuildSpecification(buildSeconds, materials,
                requiresEnclosedRoom ? new Construction.IBuildCondition[] { new Construction.IndoorBuildCondition() } : Array.Empty<Construction.IBuildCondition>()); }
            catch (Exception ex) when (ex is ArgumentException || ex is OverflowException) { return false; }
            return TryDefineTable(id, seats, capacity, build);
        }
        internal bool TryRegisterDefinition(FacilityDefinition definition) => catalog.TryRegisterDefinition(definition);
        internal void CopyDefinitionsTo(FacilitySystem other) => catalog.CopyDefinitionsTo(other.catalog);

        internal void CommissionReservedSite(string id, FacilityDefinition definition, CellCoord cell, int rotation)
        {
            connections.Release(cell, definition.Network, rotation);
            Attach(id, definition, cell, rotation);
        }

        private void Attach(string id, FacilityDefinition definition, CellCoord cell, int rotation)
        {
            var reservoirs = new FacilityReservoirs(definition);
            var tank = reservoirs.Primary;
            var exchange = new StockExchange(definition.Capacity, definition.AllowsItem, RequiresIdentity, tank: tank, reservoirs: reservoirs.Named);
            bindStorage?.Invoke(exchange.Inventory, id, cell, null);
            Attach(new FacilityNode(id, definition, cell, rotation, exchange, reservoirs, LayoutRevision + 1, this));
        }

        private bool ServiceAddressesAvailable(string id, FacilityDefinition definition)
        {
            if (id == null || serviceOwners.ContainsKey(id)) return false;
            foreach (var interaction in definition.Interactions)
            {
                string address = definition.InteractionStationId(id, interaction);
                if (address != id && (byId.ContainsKey(address) || serviceOwners.ContainsKey(address))) return false;
            }
            string dining = definition.DiningStationId(id);
            return dining == id || !byId.ContainsKey(dining) && !serviceOwners.ContainsKey(dining);
        }

        private void Attach(FacilityNode node, bool complete = true)
        {
            var definition = node.Definition;
            var cell = node.Cell;
            if (!ServiceAddressesAvailable(node.Id, definition))
                throw new ArgumentException("Conflicting facility service address: " + node.Id);
            if (!connections.Fits(cell, definition.Network, node.Rotation)) throw new ArgumentException("Incompatible facility overlap.");
            node.BindIndividualItems(individualItems);
            byId.Add(node.Id, node);
            nodes.Add(node);
            if(definition.Immersion!=null)immersionNodes.Add(node);
            Maintenance.Changed(node);
            foreach (var station in node.ShopStations)
                if (station.Id != node.Id) serviceOwners.Add(station.Id, node);
            node.StockContentsChanged += StockContentsChanged;
            node.StockAvailabilityChanged += InvalidateProductionSupply;
            node.InitializeRestocking();
            ActivateOperations(node);
            LayoutRevision++;
            if (complete) CompleteInstallation(node);
        }

        private void ActivateOperations(FacilityNode node)
        {
            if (!node.Operational) return;
            var definition = node.Definition;
            if (definition.ThermalControl != null) coolingNodes.Add(node);
            if (definition.DisposalTargets.Count > 0) disposalNodes.Add(node);
            if (definition.Sprinkler != null) sprinklerNodes.Add(node);
            if (definition.ResearchWorkRate > 0) researchStations.Add(node);
            if (definition.Product != null || definition.UsesOperatingOutput || definition.LiquidTransfer != null)
            {
                processors.Add(node);
                if (definition.Product != null && definition.RequiresProductionResident) staffedProcessors.Add(node);
            }
            if (node.Operational && definition.FuelItem != null) fuelled.Add(node);
            if (node.Operational && definition.UsesOperatingOutput) operatingOutputs++;
            if (node.Operational) connections.Attach(node);
            if (node.Operational && definition.Emissions.Count > 0) { emissionNodes.Add(node); environmentInputs.Invalidate(); }
            if (node.Operational) transport.Changed(node, true);
        }

        internal void Recommission(FacilityNode node)
        {
            node.ReopenRestockWork();
            if(node.Immersed)
            {node.DetachRestockWork();connections.Reserve(node.Cell,node.Definition.Network,node.Rotation);node.ImmersionPortsReserved=true;}
            else ActivateOperations(node);
            if (node.Definition.Combustion is { } combustion)
            {
                unregisterCombustion?.Invoke(node.Id);
                registerCombustion?.Invoke(node.Id, node.Definition.WorldCell(node.Cell, node.Rotation, combustion.LocalCell), combustion.Material);
            }
            if(node.Operational)registerWorkplace?.Invoke(node.Id, node.Definition.Id);
            if (node.Operational && node.Definition.HasDefense) registerDefense?.Invoke(node);
            if (!node.Definition.OffersHauling) unregisterWarehouse?.Invoke(node.Id);
            LayoutRevision++; StockOrSeatingChanged(); OperationChanged(); InvalidateProductionSupply(); environmentInputs.Invalidate();
        }

        private void CompleteInstallation(FacilityNode node, bool notify = true)
        {
            if (node.Definition.Combustion is { } combustion)
                registerCombustion?.Invoke(node.Id, node.Definition.WorldCell(node.Cell, node.Rotation, combustion.LocalCell), combustion.Material);
            if (node.Operational) registerWorkplace?.Invoke(node.Id, node.Definition.Id);
            if (node.Operational && node.Definition.HasDefense) registerDefense?.Invoke(node);
            if (node.OffersHauling)
                registerWarehouse?.Invoke(node.Id, node.Cell, node.Pickup, node.Definition.ShapeAt(node.Rotation));
            if (notify) NotifyInstalled(node);
        }

        private void NotifyInstalled(FacilityNode node)
        {
            if (node.Definition.HasDefense) NotifyObservers(DefenseInstalled, node);
            if (node.Definition.OffersHauling && WarehousePlaced != null)
                foreach (Action<string, CellCoord, SupplyPickupAccess, Footprint> observer in WarehousePlaced.GetInvocationList())
                    try { observer(node.Id, node.Cell, node.Pickup, node.Definition.ShapeAt(node.Rotation)); }
                    catch (Exception error) { reportObserverError(error); }
        }

        internal void NotifyRestoredInstallations()
        {
            foreach (var node in nodes.ToArray()) NotifyInstalled(node);
        }

        private void NotifyObservers(Action<IDefenseEmplacement> observers, IDefenseEmplacement node)
        {
            if (observers == null) return;
            foreach (Action<IDefenseEmplacement> observer in observers.GetInvocationList())
                try { observer(node); }
                catch (Exception error) { reportObserverError(error); }
        }

        internal void RestoreFacility(string id, FacilityDefinition definition, CellCoord cell, int rotation,
            ReadOnlySpan<InventoryStack> stock, ReadOnlySpan<string> seats, (string kind, int units) fluid,
            (string item, string filter, string destination, int target, float rate, double credit, double progress) operation,
            FluidLot[] fluidLots, double fuelRemaining, int coreHealth, SavedStockLot[] food = null,
            bool hasDurability = false, double durability = 0, int version = 80, SavedFacilityReservoir[] savedReservoirs = null)
        {
            if ((uint)rotation >= 4 || seats.Length != definition.Seats) throw new ArgumentException("Invalid facility orientation or seats.");
            if(definition.Extraction is { } extraction &&
                (naturalResources==null || !naturalResources.TryFind(definition.WorldCell(cell,rotation,extraction.SourceOffset),extraction.SiteDefinition,out _)))
                throw new ArgumentException("Saved extractor has no compatible resource site: "+id);
            var reservoirs = new FacilityReservoirs(definition);
            var tank = reservoirs.Primary;
            var exchange = new StockExchange(definition.Capacity, definition.AllowsItem, RequiresIdentity, stock, tank: tank, food: food, reservoirs: reservoirs.Named);
            bindStorage?.Invoke(exchange.Inventory, id, cell, food);
            var node = new FacilityNode(id, definition, cell, rotation, exchange, reservoirs, LayoutRevision + 1, this);
            node.RestoreCoreHealth(coreHealth);
            if (!string.IsNullOrEmpty(fluid.kind) && !AcceptsCountedItem(fluid.kind)) throw new ArgumentException("Individual item stored as fluid.");
            if (fluid.units != 0)
            {
                if (fluidLots is { Length: > 0 }) throw new ArgumentException("Fluid stock recorded twice: " + id);
                fluidLots = new[] { new FluidLot(null, null, fluid.units) };
            }
            // Internal processing can change the quality after intake. Restore the stored lots as a unit.
            if (fluidLots is { Length: > 0 }
                ? tank == null || !tank.TryRestoreContents(fluid.kind, fluidLots)
                : !string.IsNullOrEmpty(fluid.kind))
                throw new ArgumentException("Invalid primary reservoir contents: " + id);
            if (version >= 118 && savedReservoirs == null || savedReservoirs != null && savedReservoirs.Length != definition.AdditionalReservoirs.Count)
                throw new ArgumentException("Missing or unexpected saved fluid reservoirs: " + id);
            var restoredKeys = new HashSet<string>(StringComparer.Ordinal);
            foreach (var saved in savedReservoirs ?? Array.Empty<SavedFacilityReservoir>())
            {
                if (saved == null || string.IsNullOrWhiteSpace(saved.key) || saved.key == FluidExchange.PrimaryReservoir ||
                    !restoredKeys.Add(saved.key) || !reservoirs.TryGet(saved.key, out var destination))
                    throw new ArgumentException("Invalid or duplicate saved fluid reservoir: " + id);
                if (saved.lots == null) throw new ArgumentException("Missing saved reservoir lots: " + id);
                var lots = SavedFluidLot.Decode(saved.lots) ?? Array.Empty<FluidLot>();
                if (lots.Length == 0 ? !string.IsNullOrEmpty(saved.fluid) : !AcceptsCountedItem(saved.fluid))
                    throw new ArgumentException("Invalid saved reservoir fluid kind: " + id);
                if (!destination.TryRestoreContents(saved.fluid, lots)) throw new ArgumentException("Invalid saved reservoir lots: " + id + "/" + saved.key);
            }
            if (operation.item != null && !AcceptsCountedItem(operation.item) || !node.TryRestoreOperation(operation.item, operation.filter, operation.destination, operation.target,
                    operation.rate, operation.credit, operation.progress)) throw new ArgumentException("Invalid facility operation.");
            node.RestoreFuel(fuelRemaining);
            node.RestoreDurability(hasDurability, durability, version);
            if (node.Ruined && (operation.progress != 0 || Array.Exists(seats.ToArray(), seat => !string.IsNullOrEmpty(seat))))
                throw new ArgumentException("Ruined facility has an active operation or occupant: " + id);
            Attach(node, false);
            for (int slot = 0; slot < seats.Length; slot++)
                if (!string.IsNullOrEmpty(seats[slot]) && !seating.TryOccupy(node, slot, seats[slot]))
                    throw new ArgumentException("Invalid or duplicate seat reservation.");
            CompleteInstallation(node, false);
        }

        internal void RestoreShipmentClaims(ReadOnlySpan<string> claims, bool allowBlockedDestination)
        {
            if (claims.Length != nodes.Count) throw new ArgumentException("Invalid facility claim count.");
            for (int i = 0; i < claims.Length; i++)
                if (!transport.TryRestoreClaim(nodes[i], claims[i], allowBlockedDestination))
                    throw new ArgumentException("Invalid in-transit facility claim.");
        }

        private string protectedPlacementId, protectedPlacementReason;
        internal void ProtectPlacement(string id, string reason)
        {
            if (string.IsNullOrWhiteSpace(id) || !TryGet(id, out _))
                throw new ArgumentException("Removal protection requires an installed facility.", nameof(id));
            if (string.IsNullOrWhiteSpace(reason)) throw new ArgumentException("Removal protection requires a reason.", nameof(reason));
            if (protectedPlacementId != null)
            {
                if (protectedPlacementId == id && protectedPlacementReason == reason) return;
                throw new InvalidOperationException("A required facility placement is already protected.");
            }
            protectedPlacementId = id; protectedPlacementReason = reason;
        }
        internal bool AllowsRemoval(string id, out string reason)
        {
            if (protectedPlacementId != null && string.Equals(protectedPlacementId, id, StringComparison.Ordinal))
            { reason = protectedPlacementReason; return false; }
            reason = null; return true;
        }
        internal bool CanRemove(string id) => CanRemove(id, out _);
        public bool CanRemove(string id, out string reason)
        {
            if (!AllowsRemoval(id, out reason)) return false;
            if (!TryGet(id, out var node)) return true;
            if (node.StockTotal != 0 || node.HasFluidContents || node.OccupiedSeats != 0 ||
                node.FreeStockSpace != node.Definition.Capacity || node.RestockReserved != 0 ||
                fireQuery != null && fireQuery.TryRead(id, out var burning) && burning.Burning ||
                individualItems != null && !individualItems.CanRemoveContainer(IndividualContainerKey.Facility(id)))
            { reason = "시설의 물품·유체·예약·사용자와 화재를 먼저 정리하세요."; return false; }
            return true;
        }

        internal void Removed(string id)
        {
            if (!TryGet(id, out var node)) return;
            if (individualItems != null && !individualItems.TryRemoveContainer(IndividualContainerKey.Facility(id)))
                throw new InvalidOperationException("Cannot remove a facility with physical items or inbound reservations.");
            unregisterWorkplace?.Invoke(id);
            if (node.Definition.Combustion != null) unregisterCombustion?.Invoke(id);
            node.DetachRestockWork();
            furnishingWork.Remove(node);
            if (node.Definition.ThermalControl != null) coolingNodes.Remove(node);
            node.StockContentsChanged -= StockContentsChanged;
            node.StockAvailabilityChanged -= InvalidateProductionSupply;
            if(node.ImmersionPortsReserved)ReleaseImmersionPorts(node);
            else if (node.Operational) connections.Detach(node);
            byId.Remove(id);
            nodes.Remove(node);
            immersionNodes.Remove(node);
            Maintenance.Removed(node);
            if (node.Definition.DisposalTargets.Count > 0) disposalNodes.Remove(node);
            foreach (var station in node.ShopStations)
                if (station.Id != node.Id) serviceOwners.Remove(station.Id);
            if (node.Definition.ResearchWorkRate > 0) researchStations.Remove(node);
            if (node.Definition.Emissions.Count > 0) { emissionNodes.Remove(node); environmentInputs.Invalidate(); }
            DeactivateOperations(node);
            if (node.Operational) transport.Changed(node, false);
            LayoutRevision++;
            if (node.Operational && node.Definition.HasDefense) unregisterDefense?.Invoke(node);
            if (node.OffersHauling) unregisterWarehouse?.Invoke(node.Id);
            if (node.Definition.HasDefense) NotifyObservers(DefenseRemoved, node);
        }

        //////////////////////////////
        // 운영 API 영역
        //////////////////////////////
        private Action<string, string, string, int> productionCompleted;
        private Action<string, string, string, int>[] productionObservers = Array.Empty<Action<string, string, string, int>>();
        private Func<string, string, double> productionRate;
        private Action<string, string, double> creditProduction;
        internal void BindProductionPerformance(Func<string, string, double> rate, Action<string, string, double> credit)
        {
            if (rate == null || credit == null) throw new ArgumentNullException(rate == null ? nameof(rate) : nameof(credit));
            if (productionRate != null) throw new InvalidOperationException("Production performance is already bound.");
            productionRate = rate;
            creditProduction = credit;
        }
        internal double ProductionRate(string worker, string formula)
        {
            if (productionRate == null) throw new InvalidOperationException("No production performance provider for " + formula);
            double rate = productionRate(worker, formula);
            if (!double.IsFinite(rate) || rate < 0) throw new InvalidOperationException("Invalid production speed for " + formula);
            return rate;
        }
        internal void CreditProduction(string worker, string formula, double units) => creditProduction(worker, formula, units);

        internal event Action<string, string, string, int> ProductionCompleted
        {
            add { productionCompleted += value; RefreshProductionObservers(); }
            remove { productionCompleted -= value; RefreshProductionObservers(); }
        }
        private void RefreshProductionObservers() => productionObservers = productionCompleted == null
            ? Array.Empty<Action<string, string, string, int>>()
            : Array.ConvertAll(productionCompleted.GetInvocationList(), observer => (Action<string, string, string, int>)observer);
        internal void ReportProduction(string actor, string facility, string product, int units)
        {
            var observers = productionObservers;
            foreach (var observer in observers)
                try { observer(actor, facility, product, units); }
                catch (Exception error) { reportObserverError(error); }
        }

        public bool TryQueueProduction(string facilityId, int units) => TryGet(facilityId, out var node) && node.TryQueueProduction(node.Definition.Recipe, units);
        public bool TryQueueProduction(string facilityId, string recipeKey, int units) =>
            TryGet(facilityId, out var node) && node.TryQueueProduction(node.Definition.FindProductionRecipe(recipeKey), units);
        public IReadOnlyList<Production.ProductionQueueEntry> ReadProductionQueue(string facilityId) =>
            TryGet(facilityId, out var node) ? node.ReadProductionQueue() : Array.Empty<Production.ProductionQueueEntry>();
        public bool TryReadStoredProductionPlan(string facilityId,string recipeKey,out double progress)
        {
            progress=0;return TryGet(facilityId,out var node) && node.ReadStoredProductionPlan(recipeKey,out progress);
        }
        public bool TryMoveProductionBefore(string facilityId,long orderId,long beforeId) =>
            TryGet(facilityId,out var node) && node.MoveProductionBefore(orderId,beforeId);
        public bool TrySetProductionWorker(string facilityId,long orderId,string resident) =>
            (resident==null || productionWorkerExists?.Invoke(resident)==true) && TryGet(facilityId,out var node) && node.SetProductionWorker(orderId,resident);
        public bool TryPrioritizeProduction(string facilityId, long orderId) =>
            TryGet(facilityId, out var node) && node.PrioritizeProduction(orderId);
        public bool TryCancelProduction(string facilityId, long orderId) =>
            TryGet(facilityId, out var node) && node.CancelProduction(orderId);
        public bool TryCancelProduction(string facilityId) => TryGet(facilityId, out var node) && node.CancelProduction();
        public bool TryReadProduction(string facilityId, out Production.ProductionOrderView order)
        {
            order = default;
            if (!TryGet(facilityId, out var node) || node.Definition.Recipe == null) return false;
            order = node.ReadProduction();
            return true;
        }

        public bool TryDepositItem(string id, string item, int units) =>
            TryGet(id, out var node) && node.TryDeposit(item, units);
        public bool TryWithdrawItem(string id, string item, int units) =>
            TryGet(id, out var node) && node.TryWithdraw(item, units);
#if UNITY_EDITOR || DUNGEONSTORY_GRID_RENDERED_QA
        public bool TryTransferItemForSetup(string fromId, string toId, string item, int units) =>
            TryGet(fromId, out var from) && TryGet(toId, out var to) && from.TryTransferTo(to, item, units);
#endif

        public bool TryFillFluid(string id, string kind, int units) =>
            AcceptsCountedItem(kind) && TryGet(id, out var node) && node.TryFillFluid(kind, units);
        public bool TryFillFluid(string id, string kind, int units, string origin, string quality) =>
            AcceptsCountedItem(kind) && TryGet(id, out var node) && node.TryFillFluid(kind, units, origin, quality);
        public bool TryDrainFluid(string id, string kind, int units) =>
            TryGet(id, out var node) && node.TryDrainFluid(kind, units);
        public bool TryFillReservoir(string id, string reservoir, string kind, int units, string origin = null, string quality = null, double pollutionMass = 0) =>
            units > 0 && double.IsFinite(pollutionMass) && pollutionMass >= 0 && AcceptsCountedItem(kind) &&
            TryGet(id, out var node) && node.TryFillReservoir(reservoir, kind, new FluidLot(origin, quality, units, pollutionMass));
        public bool TryDrainReservoir(string id, string reservoir, string kind, int units) =>
            TryGet(id, out var node) && node.TryDrainReservoir(reservoir, kind, units);
        public bool ConfigureEjector(string id, string destinationId, string item, int target, float rate)
        {
            if (!AcceptsCountedItem(item) || !TryGet(id, out var node)) return false;
            FacilityNode dest = null;
            if (destinationId != null && !TryFindStockTarget(destinationId, item, target, out dest)) return false;
            if (!node.TryConfigureEjector(destinationId, item, target, rate)) return false;
            dest?.AssignTarget(item, target);
            return true;
        }
        public bool TryRouteEjector(string id, string destinationId, string item, float rate)
        {
            if (!AcceptsCountedItem(item) || !TryGet(id, out var sender)) return false;
            if (destinationId != null && !CanRequestStock(destinationId, item, 0)) return false;
            return sender.TryConfigureEjector(destinationId, item, 0, rate);
        }
        private bool CanRequest(FacilityNode node, string item, int target) =>
            IsStockTargetItem(item) && node.Definition.AcceptsStockTarget(item, target) && node.AcceptsShipment(item);
        private bool IsStockTargetItem(string item) => !string.IsNullOrEmpty(item) && (AcceptsCountedItem(item) || RequiresIdentity(item));
        public bool TryReadShelfOffer(string id, out string item, out int target)
        {
            item = TryGetShopNode(id, out var node) && node.TryResolveShelf(id, out var shelf) ? shelf.Item : null;
            target = item == null ? 0 : node.StockTarget(item);
            return item != null;
        }
        public IReadOnlyList<ShelfOfferView> ReadShelfOffers(string facilityId) =>
            TryGet(facilityId, out var node) ? node.ShelfOffers : Array.Empty<ShelfOfferView>();
        public bool CanOfferOnShelf(string id, string item) =>
            TryGetShopNode(id, out var node) && node.TryResolveShelf(id, out _) && (IsRegisteredCountedItem(item) || RequiresIdentity(item)) && node.Definition.AcceptsStockTarget(item, 0);

        public bool TryConfigureShelf(string id, string item, int target, out string error)
        {
            if (!CanOfferOnShelf(id, item))
            {
                error = "이 진열대에서 판매할 수 있는 품목을 선택하세요.";
                return false;
            }
            TryGetShopNode(id, out var node);
            node.TryResolveShelf(id, out var shelf);
            if (target < 0 || target > node.Definition.Capacity)
            {
                error = $"목표 수량은 0~{node.Definition.Capacity}개로 설정하세요.";
                return false;
            }
            if (shelf.Item != item)
            {
                transport.ReadIncoming(node, shelf.Item, out _, out long incoming);
                // A second face for the same SKU keeps the physical stock and its one replenishment demand.
                bool retained = false;
                foreach (var other in node.ShelfOffers)
                    if (other.StationId != shelf.Id && other.Item == shelf.Item) retained = true;
                if (!retained && (node.Inventory.Count(shelf.Item) > 0 || node.IncomingByWorker(shelf.Item) > 0 || incoming > 0))
                {
                    error = "품목을 바꾸려면 기존 목표를 0으로 낮추고, 배송과 재고 정리를 마치세요.";
                    return false;
                }
                ReplaceShelfItem(node, shelf, item);
            }
            node.AssignTarget(item, target);
            error = null;
            return true;
        }

        internal bool TryRestoreShelfOffers(string id, SavedShelfOffer[] offers)
        {
            if (!TryGet(id, out var node) || offers == null || offers.Length != node.ShelfOffers.Count) return false;
            var changes = new List<(ShopStation shelf, string item)>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var offer in offers)
            {
                if (offer == null || !seen.Add(offer.key)) return false;
                ShopStation shelf = null;
                foreach (var definition in node.Definition.Interactions)
                    if (definition.Kind == FacilityInteractionKind.Shelf && definition.Key == offer.key)
                        node.TryResolveShelf(node.Definition.InteractionStationId(id, definition), out shelf);
                if (shelf == null || !CanOfferOnShelf(shelf.Id, offer.item)) return false;
                changes.Add((shelf, offer.item));
            }
            foreach (var change in changes)
                if (change.shelf.Item != change.item) ReplaceShelfItem(node, change.shelf, change.item);
            var inventory = node.Inventory;
            for (int i = 0; i < inventory.StackCount; i++)
            {
                var stack = inventory.GetStack(i);
                if (!node.CanContainShelfStock(stack.Item))
                    throw new ArgumentException($"Invalid saved stock '{stack.Item}' for shelf '{id}'.");
            }
            return true;
        }
        private void ReplaceShelfItem(FacilityNode node, ShopStation shelf, string item)
        {
            node.ChangeShelfItem(shelf, item);
            StockOrSeatingChanged();
            transport.InvalidateRoutes();
            shelfOfferRevision++;
        }
        private bool TryFindStockTarget(string id, string item, int target, out FacilityNode node) =>
            TryGet(id, out node) && CanRequest(node, item, target);
        public bool CanRequestStock(string destinationId, string item, int target) =>
            TryFindStockTarget(destinationId, item, target, out _);
        public bool TryRequestStock(string destinationId, string item, int target)
        {
            if (!TryFindStockTarget(destinationId, item, target, out var node)) return false;
            node.AssignTarget(item, target);
            return true;
        }
        public int RequestedStock(string destinationId, string item) =>
            item != null && TryGet(destinationId, out var node) ? node.StockTarget(item) : 0;
        internal void CopyStockTargets(string id, List<KeyValuePair<string, int>> targets) =>
            byId[id].CopyStockTargets(targets);

        internal bool TryRestoreStockTarget(string id, string item, int count) =>
            TryGet(id, out var node) && IsStockTargetItem(item) && node.Definition.AcceptsStockTarget(item, count) &&
            node.AcceptsStockPolicy(item) && node.TryRestoreTarget(item, count);

        internal void RestoreLegacyEjectorTarget(string id, string item, int target)
        {
            if (TryFindStockTarget(id, item, target, out var node)) node.MergeLegacyTarget(item, target);
        }

        public bool ConfigureFilter(string id, string match)
        {
            if (!TryGet(id, out var node) || !node.TrySetFilter(match)) return false;
            if (node.Definition.FilterMedium == PortMedium.Belt) transport.InvalidateRoutes();
            return true;
        }

        internal bool TryBookDiningSeat(FacilityNode table, string actor, bool restoring) => seating.BookDining(table, actor, restoring);
        internal void ReleaseDiningSeat(string table, string actor) => seating.ReleaseDining(table, actor);
        internal bool TryBookMedicalBed(string id, string patient, bool restoring) => seating.BookMedicalBed(id, patient, restoring);
        internal bool ReleaseMedicalBed(string id, string patient) => seating.ReleaseMedicalBed(id, patient);

        public bool TryReserveSeat(string id, string actor, out int slot)
        {
            slot = -1;
            if (residentControlsServiceAccess(actor)) return false;
            TryGet(id, out var node);
            return seating.TryReserve(node, actor, out slot);
        }
        public bool TryReleaseSeat(string id, string actor) => seating.TryRelease(id, actor);
        internal void ReleaseManualVisitorSeat(string actor) => seating.ReleaseManualVisitorSeat(actor);
        public bool TryEat(string id, string actor, string item) =>
            !residentControlsServiceAccess(actor) && seating.TryEat(id, actor, item);
        public long IncomingUnits(string destinationId, string item)
        {
            if (item == null || !TryGet(destinationId, out var node)) return 0;
            return Restocking.Incoming(node, item).matching;
        }

        internal EnvironmentStepInputs AdvanceOperatingSources(double seconds, EnvironmentStepInputs inputs)
        {
            RefreshImmersion();
            foreach (var node in fuelled) if (node.SupplyFuel(seconds)) connections.MarkPowerChanged(node);
            connections.RefreshPower();
            PrepareNaturalResources(seconds);
            foreach (var node in processors)
                if (ProcessWithIgnition(node, seconds) && node.Definition.UsesOperatingOutput) environmentInputs.Invalidate();
            return environmentInputs.Combine(emissionNodes, inputs);
        }
        internal void Step(double seconds, bool operationsAdvanced = false)
        {
            if(!operationsAdvanced)RefreshImmersion();
            AdvanceFurnishings();
            foreach (var node in disposalNodes) node.ProcessStoredWaste();
            if (!operationsAdvanced)
            {
                PrepareNaturalResources(seconds);
                foreach (var node in processors) ProcessWithIgnition(node, seconds);
            }
            transport.Step(seconds);
            OperationChanged();
        }
        internal bool NeedsPowerRefresh => connections.NeedsPowerRefresh;
        public bool TrySetThermalTarget(string id, double target)
        {
            if (!TryGet(id, out var node) || !node.TrySetThermalTarget(target)) return false;
            OperationChanged(); return true;
        }
        public bool TryReadFoodLot(string id, int index, out StockLotSnapshot lot)
        {
            lot = default;
            if (!TryGet(id, out var node) || (uint)index >= (uint)node.FoodLotCount) return false;
            lot = node.ReadFoodLot(index); return true;
        }
        internal void PrepareThermal(IThermalEnvironment environment)
        {
            foreach (var node in coolingNodes) if (node.PrepareCooling(environment)) connections.MarkPowerChanged(node);
        }
        internal void ApplyThermal(double seconds, IThermalEnvironment environment)
        {
            foreach (var node in coolingNodes) if (node.AdvanceCooling(seconds, environment)) connections.MarkPowerChanged(node);
            connections.RefreshPower();
        }
        internal EnvironmentStepInputs ReadEnvironmentSources(EnvironmentStepInputs inputs)
        {
            connections.RefreshPower();
            return environmentInputs.Combine(emissionNodes, inputs);
        }
        private bool ProcessWithIgnition(FacilityNode node, double seconds)
        {
            bool changed = node.Process(seconds);
            if (node.Definition.Combustion is { OperatingExposurePerSecond: > 0 } combustion && node.OperatingFraction > 0)
                exposeCombustion?.Invoke(node.Id, seconds * node.OperatingFraction * combustion.OperatingExposurePerSecond);
            return changed;
        }
    }
}

