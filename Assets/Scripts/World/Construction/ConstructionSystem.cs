using DungeonStory.World.Hauling;
using ConstructionSite = DungeonStory.World.Construction.ConstructionSite<DungeonStory.World.Construction.IConstructionBlueprint>;
using DungeonStory.World.Inventory;
using System;
using System.Collections.Generic;
using DungeonStory.World.Industry;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Construction
{
    public readonly struct ConstructionCompletion
    {
        public string Actor { get; }
        public string TargetId { get; }
        public CellCoord Cell { get; }
        public ConstructionProjectKind Kind { get; }
        public string BoundaryName { get; }
        public bool IsBoundary => BoundaryName != null;
        internal ConstructionCompletion(string actor, string target, CellCoord cell, ConstructionProjectKind kind, string boundaryName)
        { Actor = actor; TargetId = target; Cell = cell; Kind = kind; BoundaryName = boundaryName; }
    }

    [DungeonStory.World.Loading.PrepareOnWorldLoad(nameof(Advance), nameof(HasWorkForResidents))]
    public sealed class ConstructionSystem
    {
        public static readonly Footprint StockpileShape = new Footprint(new[] { new CellCoord(0, 0) }, OccupancyLayer.Structure);
        private readonly List<ConstructionSite> sites = new List<ConstructionSite>();
        private readonly Dictionary<string, ConstructionSite> byId = new Dictionary<string, ConstructionSite>(StringComparer.Ordinal);
        private readonly List<ConstructionSupply> supplies = new List<ConstructionSupply>();
        private readonly Dictionary<string, ConstructionSupply> supplyIndex = new Dictionary<string, ConstructionSupply>(StringComparer.Ordinal);
        private readonly IConstructionSpace space;
        private readonly IConstructionSites facilitySites;
        internal IActorTravelWorld Travel { get; }
        internal IExcavationTerrain Excavation { get; }
        internal void PublishTerrain(GridChange change) => space.Publish(change);
        internal IReplenishmentWork Restocking { get; }
        internal IWorkSupplyDirectory CollectionSources { get; private set; }
        internal void BindCollectionSources(IWorkSupplyDirectory sources)
        {
            if (CollectionSources != null || HasActors) throw new InvalidOperationException("Collection sources must be bound before workers.");
            CollectionSources = sources ?? throw new ArgumentNullException(nameof(sources));
            MarkChanged();
        }
        internal event Action<string> GroundHaulCompleted;
        internal event Action<string, string, int, StockUse, CellCoord> MaterialCollected;
        internal void RecordMaterialCollected(string actor, string item, int units, StockUse use, CellCoord cell)
        { if (units > 0) MaterialCollected?.Invoke(actor, item, units, use, cell); }
        internal void RecordGroundHaulCompleted(string actor) => GroundHaulCompleted?.Invoke(actor);
        internal event Action<string, string, string, int> Replenished;
        internal void RecordReplenishment(string worker, string destination, string item, int units) =>
            Replenished?.Invoke(worker, destination, item, units);
        private readonly IConstructionStock stock;
        internal ConstructionMaintenance Maintenance { get; }
        internal BoundaryConstruction Boundaries { get; }
        public bool TryPlanBoundaries(IReadOnlyList<BoundaryEdit> edits, out string reason) => Boundaries.TryPlan(edits, out reason);
        public IReadOnlyList<BoundaryConstructionDefinition> BoundaryDefinitions => Boundaries.Definitions;
        public bool TryPlanBoundaries(string definitionId, IReadOnlyList<BoundaryEdit> edits, out string reason)
        {
            if (string.IsNullOrWhiteSpace(definitionId)) { reason = "경계 건설 정의를 선택하세요."; return false; }
            return Boundaries.TryPlan(edits, out reason, definitionId);
        }
        public bool TryGetBoundarySite(BoundaryCoord edge, out string id) => Boundaries.TryGetSite(edge, out id);
        public long BoundaryIntegrityRevision=>Boundaries.Integrity.Revision;
        public bool TryReadBoundaryIntegrity(BoundaryCoord edge,out BoundaryIntegrityView view)=>Boundaries.Integrity.TryRead(edge,out view);
        public bool CanBreakBoundary(BoundaryCoord edge,out string reason)=>Boundaries.Integrity.CanBreak(edge,out reason);
        public bool TryDamageBoundary(BoundaryCoord edge,double amount,out bool destroyed,out string reason)=>Boundaries.Integrity.TryDamage(edge,amount,out destroyed,out reason);
        public bool TrySetBoundaryAutomaticRepair(BoundaryCoord edge,bool enabled,out string reason)=>Boundaries.Integrity.TrySetAutomatic(edge,enabled,out reason);
        public bool TryRequestBoundaryRepair(BoundaryCoord edge,out string reason)=>Boundaries.TryPlanMaintenance(edge,ConstructionProjectKind.Repair,out reason);
        public bool TryRequestBoundaryRebuild(BoundaryCoord edge,out string reason)=>Boundaries.TryPlanMaintenance(edge,ConstructionProjectKind.Rebuild,out reason);
        private Action<ConstructionCompletion> projectCompleted;
        private Delegate[] projectObservers = Array.Empty<Delegate>();
        public event Action<ConstructionCompletion> ProjectCompleted
        {
            add { projectCompleted += value; projectObservers = projectCompleted?.GetInvocationList() ?? Array.Empty<Delegate>(); }
            remove { projectCompleted -= value; projectObservers = projectCompleted?.GetInvocationList() ?? Array.Empty<Delegate>(); }
        }
        public bool TryRequestRepair(string id, out string reason) => Maintenance.TryRequest(id, ConstructionProjectKind.Repair, out reason);
        public bool TryRequestRebuild(string id, out string reason) => Maintenance.TryRequest(id, ConstructionProjectKind.Rebuild, out reason);
        public bool TryRequestDemolition(string id, out string reason) => Maintenance.TryRequest(id, ConstructionProjectKind.Demolish, out reason);
        private readonly WorkDeliveryDirectory deliveries = new();
        internal IConstructionItemRules ItemRules => stock;
        public IReadOnlyList<ConstructionSiteSnapshot> SiteSnapshots { get; }
        public IReadOnlyList<ConstructionSupplySnapshot> SupplySnapshots { get; }

        // Optional requests only compete for surplus after existing delivery orders and pickup claims.
        public int UncommittedStock(string item)
        {
            if (string.IsNullOrEmpty(item)) return 0;
            long total = 0;
            foreach (var source in supplies)
            {
                int available = source.Available(item);
                if (available > 0) total += Math.Max(0, available - Restocking.RetainedStock(source.Id, item));
            }
            for (int i = 0; i < Ground.Piles.Count; i++)
                total += ((IWorkStockSource)Ground.Piles[i]).Available(item, StockUse.Usable);
            for (int i = 0; total > 0 && i < Restocking.DemandCount; i++)
            {
                var offer = Restocking.ReadDemand(i);
                if (offer.Item == item && offer.Destination.Use == StockUse.Usable) total -= offer.Available;
            }
            return (int)Math.Clamp(total, 0, int.MaxValue);
        }
        internal IReadOnlyList<ConstructionSite> Sites { get; }
        internal IReadOnlyList<ConstructionSupply> Supplies { get; }
        public GroundResourceField Ground { get; }
        public ConstructionWorkforce Workforce { get; }
        internal OutboundShipments Shipments { get; }
        public long Revision { get; private set; }
        internal long WorkRevision { get; private set; }
        // Placement or cancellation of construction sites and placement or removal of stockpiles.
        public long LayoutRevision { get; private set; }
        internal bool HasActors => Workforce.AllWorkers.Count != 0;
        internal bool CanIntroduceItem(string item, bool individual)
        {
            if (HasActors) return false;
            if (!individual) return true;
            if (Ground.CanHarvestItem(item)) return false;
            foreach (var store in supplies) if (store.Inventory.Count(item) > 0) return false;
            foreach (var pile in Ground.Piles) if (pile.Item == item) return false;
            return true;
        }

        internal bool HasWorkForResidents()
        {
            if (Shipments.Count != 0 || sites.Count != 0 || Boundaries.Integrity.HasAutomaticWork || Ground.Piles.Count != 0 || supplies.Count != 0 && Restocking.DemandCount != 0) return true;
            var nodes = Ground.Nodes;
            for (int i = 0; i < nodes.Count; i++)
                if (nodes[i].OrderedUnits > 0) return true;
            return false;
        }
        internal ConstructionSystem(IConstructionSpace space, IConstructionSites facilitySites,
            IActorTravelWorld travel, IConstructionStock stock, Residents.ActorPopulation actors, IReplenishmentWork restocking,
            Action<StockInventory, string, CellCoord, SavedStockLot[]> bindStorage,
            Action<StockInventory, string, CellCoord, SavedStockLot[]> bindBagStorage, IFacilityMaintenance maintenance = null,
            IExcavationTerrain excavation = null)
        {
            Maintenance = new ConstructionMaintenance(this, maintenance);
            Boundaries = new BoundaryConstruction(this, space as IBoundaryConstructionSpace);
            BindStorage = bindStorage; BindBagStorage = bindBagStorage;
            this.space = space;
            Excavation = excavation;
            this.facilitySites = facilitySites;
            Travel = travel;
            Restocking = restocking;
            Restocking.Changed += MarkChanged;
            deliveries.Register(ConstructionSite.DeliveryKind, (id, item) =>
                TryGetSite(id, out var site) && !site.IsCancelled
                    ? new DeliveryWorkOffer(site, item, IsSiteCleared(site) ? site.UnclaimedDelivery(item) : 0) : (DeliveryWorkOffer?)null);
            foreach (var row in Restocking.DeliveryKinds)
            {
                var use = row.use;
                deliveries.Register(row.kind, (id, item) => Restocking.FindOffer(id, item, use));
            }
            this.stock = stock;
            Sites = sites.AsReadOnly(); Supplies = supplies.AsReadOnly();
            SiteSnapshots = new SnapshotList<ConstructionSite, ConstructionSiteSnapshot>(sites, site => new ConstructionSiteSnapshot(site, Boundaries.Edge(site.Id)));
            SupplySnapshots = new SnapshotList<ConstructionSupply, ConstructionSupplySnapshot>(supplies, supply => new ConstructionSupplySnapshot(supply));
            Shipments = new OutboundShipments(this);
            Ground = new GroundResourceField(this);
            Workforce = new ConstructionWorkforce(this, actors);
            Restocking.BindReturningLoads(Workforce.ReadReturningLoads);
        }

        internal readonly Action<StockInventory, string, CellCoord, SavedStockLot[]> BindStorage, BindBagStorage;
        internal void BindGroundStorage(StockInventory pile, CellCoord cell, SavedStockLot[] food) => BindStorage?.Invoke(pile, null, cell, food);

        ///////////////////////////
        // 착공 · 취소 · 완공
        ///////////////////////////
        internal bool OwnsSiteId(string id) => id != null && byId.ContainsKey(id);
        internal bool HasActiveSite(string id) => TryGetSite(id, out var site) && !site.IsCancelled;
        internal bool TryGetSite(string id, out ConstructionSite site)
        { site = null; return id != null && byId.TryGetValue(id, out site); }
        public bool CanStart(string id, string definitionId, CellCoord cell, int rotation, out string error) =>
            CanStart(id, definitionId, cell, rotation, null, out error);

        public bool CanStart(string id, string definitionId, CellCoord cell, int rotation, string materialId, out string error) =>
            CanStartDefinition(id, definitionId, cell, rotation, materialId, out var definition, out error) &&
            facilitySites.CanPlaceSite(id, definition, cell, rotation, out error);

        private bool CanStartDefinition(string id, string definitionId, CellCoord cell, int rotation, string materialId, out FacilityDefinition definition, out string error)
        {
            definition = null;
            if (string.IsNullOrWhiteSpace(id) || byId.ContainsKey(id) || (uint)rotation > 3 ||
                !facilitySites.TryGetDefinition(definitionId, out var blueprint))
            { error = "Invalid facility, orientation or existing site ID."; return false; }
            if (!blueprint.TrySelectMaterial(materialId, out definition))
            { error = "이 시설에 사용할 수 없는 구조재입니다."; return false; }
            if (!facilitySites.AllowsConstruction(definition)) { error = "이 시설을 건설하려면 연구가 필요합니다."; return false; }
            return definition.Construction.Allows(space, cell, definition.Network, rotation, out error);
        }

        public bool TryStart(string id, string definitionId, CellCoord cell, int rotation, out string error) =>
            TryStart(id, definitionId, cell, rotation, null, out error);

        public bool TryStart(string id, string definitionId, CellCoord cell, int rotation, string materialId, out string error)
        {
            if (!CanStartDefinition(id, definitionId, cell, rotation, materialId, out var definition, out error) ||
                !facilitySites.TryReserveSite(id, definition, cell, rotation, out var change, out error)) return false;
            RegisterSite(new ConstructionSite(id, cell, definition, rotation,
                inventory => BindStorage?.Invoke(inventory, id, cell, null)));
            space.Publish(change);
            return true;
        }
        internal void RegisterSite(ConstructionSite site)
        {
            byId.Add(site.Id, site);
            int at = sites.FindIndex(existing => existing.Priority > site.Priority);
            if (at < 0) sites.Add(site); else sites.Insert(at, site);
            if (site.Kind == ConstructionProjectKind.Build && !site.IsCancelled)
                Ground.SetConstructionClearance(site.Cell, site.Definition.ShapeAt(site.Rotation), true);
            MarkLayoutChanged();
        }
        internal void Reprioritize(ConstructionSite site, int priority)
        {
            if (!Current(site) || !site.Reprioritize(priority)) return;
            sites.Remove(site);
            int at = sites.FindIndex(existing => existing.Priority > priority);
            if (at < 0) sites.Add(site); else sites.Insert(at, site);
            MarkChanged();
        }
        private void ForgetSite(ConstructionSite site)
        {
            if (!site.TryRetireEmptyStorage()) throw new InvalidOperationException("Cannot remove construction storage with physical cargo or reservations: " + site.Id);
#if DUNGEONSTORY_GRID_RENDERED_QA
            if (site.Kind != ConstructionProjectKind.Build)
            {
                retiredMaintenanceWorkUnits += site.WorkDone;
                foreach (var item in site.MaterialItems)
                {
                    int used = site.Consumed(item);
                    if (used > 0) { retiredMaintenanceCost.TryGetValue(item, out long previous); retiredMaintenanceCost[item] = previous + used; }
                }
            }
#endif
            if (site.Kind != ConstructionProjectKind.Build && site.Definition is FacilityDefinition) Maintenance.Forget(site);
            Boundaries.Forget(site.Id);
            byId.Remove(site.Id); sites.Remove(site); MarkLayoutChanged();
        }
        public bool TryCancel(string id, out string error)
        {
            if (!HasActiveSite(id)) { error = "No active site."; return false; }
            bool spatial = byId[id].Kind == ConstructionProjectKind.Build && byId[id].Definition is FacilityDefinition;
            if (!CancelPlacement(id, out var change, out var failure)) { error = failure.ToString(); return false; }
            if (spatial) space.Publish(change);
            error = null;
            return true;
        }
        internal bool CancelPlacement(string id, out GridChange change, out GridFailure failure)
        {
            if (!TryGetSite(id, out var site) || site.IsCancelled) { change = default; failure = GridFailure.NotFound; return false; }
            change = default; failure = default;
            if (site.Kind == ConstructionProjectKind.Build && site.Definition is FacilityDefinition facility &&
                !facilitySites.TryReleaseSite(site.Id, facility, site.Cell, site.Rotation, out change, out failure)) return false;
            Boundaries.Cancel(site.Id);
            site.Cancel();
            if (site.Kind == ConstructionProjectKind.Build)
                RefreshCancelledClearance(site);
            Workforce.CancelSite(site.Id);
            if (site.Kind != ConstructionProjectKind.Build && site.Definition is FacilityDefinition) Maintenance.Forget(site);
            if (site.Delivered.Total == 0) ForgetSite(site); else MarkLayoutChanged();
            return true;
        }
        private void RefreshCancelledClearance(ConstructionSite cancelled)
        {
            var shape = cancelled.Definition.ShapeAt(cancelled.Rotation);
            if (shape.Layer != OccupancyLayer.Structure) return;
            for (int i = 0; i < shape.Count; i++)
            {
                var offset = shape.GetOffset(i);
                var cell = new CellCoord(cancelled.Cell.X + offset.X, cancelled.Cell.Y + offset.Y);
                bool required = false;
                foreach (var other in sites)
                {
                    if (other.IsCancelled || other.Kind != ConstructionProjectKind.Build) continue;
                    var footprint = other.Definition.ShapeAt(other.Rotation);
                    if (footprint.Layer != OccupancyLayer.Structure) continue;
                    for (int j = 0; j < footprint.Count; j++)
                    {
                        var point = footprint.GetOffset(j);
                        if (other.Cell.X + point.X == cell.X && other.Cell.Y + point.Y == cell.Y) { required = true; break; }
                    }
                    if (required) break;
                }
                Ground.SetConstructionClearance(cell, StockpileShape, required);
            }
        }
        internal IWorkDeliveryDestination FindDelivery(string kind, string id, string item) => deliveries.Find(kind, id, item);
        internal DeliveryWorkOffer? FindDeliveryAt(string id, string item, StockUse use = StockUse.Usable) => deliveries.FindAt(id, item, use);
        internal int WasteSourceCount => supplies.Count + stock.WasteSourceCount + sites.Count + Ground.Piles.Count;
        internal IWorkStockSource ReadWasteSource(int index)
        {
            if (index < supplies.Count) return supplies[index];
            index -= supplies.Count;
            if (index < stock.WasteSourceCount) return stock.ReadWasteSource(index);
            index -= stock.WasteSourceCount;
            if (index < sites.Count) return sites[index];
            return Ground.Piles[index - sites.Count];
        }
        internal bool TryGetWorkSource(string id, out IWorkStockSource source)
        {
            if (TryGetSupply(id, out var supply)) { source = supply; return true; }
            if (CollectionSources != null && CollectionSources.TryGet(id, out source)) return true;
            for (int i = supplies.Count; i < WasteSourceCount; i++)
            {
                var candidate = ReadWasteSource(i);
                if (candidate != null && candidate.Id == id) { source = candidate; return true; }
            }
            source = null; return false;
        }
        internal bool TryRecover(ConstructionSite site, StockInventory.TransferPort bag, string item, int units, double capacityFactor)
        {
            if (!Current(site) || !site.TryRecover(bag, item, units, capacityFactor)) return false;
            if (site.Delivered.Total == 0) ForgetSite(site); else MarkChanged();
            return true;
        }
        internal bool IsSiteCleared(ConstructionSite site) => site.Kind != ConstructionProjectKind.Build ||
            Ground.AllowsPlacement(site.Cell, site.Definition.ShapeAt(site.Rotation));
        internal bool CanWorkOnSite(ConstructionSite site) => IsSiteCleared(site) &&
            (site.Definition is BoundaryConstructionDefinition?Boundaries.CanProgress(site):Maintenance.CanProgress(site));
        internal bool Work(ConstructionSite site, double seconds, BuilderQualifications qualifications = null, string actor = null)
        {
            if (site != null && site.WorkDone + seconds >= site.WorkRequired && !CanDropSiteWaste(site)) return false;
            if (!Current(site) || !CanWorkOnSite(site)) return false;
            bool finishedStage = false;
            if (site.WorkDone < site.WorkRequired && !site.TryApplyLabour(qualifications, seconds, out finishedStage)) return false;
            if (site.WorkDone < site.WorkRequired)
            {
                if (finishedStage) MarkChanged();
                return true;
            }
            if (site.Kind != ConstructionProjectKind.Build && site.Definition is FacilityDefinition && !Maintenance.TryFinish(site)) return true;
            if (site.Definition is BoundaryConstructionDefinition && !Boundaries.TryFinish(site)) return true;
            Workforce.CancelSite(site.Id);
            Workforce.CancelSource((IWorkStockSource)site);
            foreach (var item in site.MaterialItems)
            {
                int units = site.Delivered.SpoiledCount(item);
                if (units == 0) continue;
                if (!((IWorkStockSource)site).TryReserve("completed/" + site.Id, item, units, out var pickup, StockUse.Disposal))
                    throw new InvalidOperationException("Cannot reserve completed site waste: " + site.Id);
                if (!Ground.TryDrop(site.Cell, item, units, pickup.StockClaim))
                { pickup.Release(); throw new InvalidOperationException("Cannot release completed site waste: " + site.Id); }
            }
            if (site.Kind == ConstructionProjectKind.Build && site.Definition is FacilityDefinition completed)
                facilitySites.CommissionReservedSite(site.Id, completed, site.Cell, site.Rotation);
            ForgetSite(site);
            var completion = new ConstructionCompletion(actor, site.Id, site.Cell, site.Kind,
                (site.Definition as BoundaryConstructionDefinition)?.DisplayName);
            foreach (Action<ConstructionCompletion> observer in projectObservers)
                try { observer(completion); }
                catch (Exception error) { Console.Error.WriteLine("Construction notification failed: " + error); }
            return true;
        }
        private bool CanDropSiteWaste(ConstructionSite site)
        {
            foreach (var item in site.MaterialItems)
            {
                int waste = site.Delivered.SpoiledCount(item);
                if (waste > 0 && !Ground.CanDrop(site.Cell, item, waste)) return false;
            }
            return true;
        }
        internal void StockPickupCompleted(string source)
        {
            if (TryGetWorkSource(source, out var found) && found is ConstructionSite site && site.IsCancelled && site.Delivered.Total == 0)
                ForgetSite(site);
        }
        private bool Current(ConstructionSite site) => site != null && TryGetSite(site.Id, out var found) && ReferenceEquals(site, found);

        ///////////////////////////
        // 자재 공급과 시뮬레이션
        ///////////////////////////
        public bool TryAddSupply(string id, CellCoord cell, int capacity, out string error)
        {
            if (capacity < 1 || string.IsNullOrWhiteSpace(id) || byId.ContainsKey(id) || supplyIndex.ContainsKey(id))
            { error = "Invalid stockpile capacity or ID."; return false; }
            if (!space.TryPlaceStockpile(id, cell, out var change, out var reason))
            { error = reason.ToString(); return false; }
            RegisterStockpile(id, cell, capacity);
            space.Publish(change);
            error = null; return true;
        }
        public bool TryDepositSupply(string id, string item, int units) =>
            TryGetSupply(id, out var supply) && (supply.IsStockpile
                ? supply.TryDeposit(item, units) : stock.TryDepositItem(id, item, units));
        public bool TryWithdrawSupply(string id, string item, int units) =>
            TryGetSupply(id, out var supply) && (supply.IsStockpile
                ? supply.TryWithdraw(item, units) : stock.TryWithdrawItem(id, item, units));

        public bool TryReadStockpileApproach(string id, out WorkplaceApproach approach)
        {
            bool found = TryGetSupply(id, out var supply) && supply.IsStockpile;
            approach = found ? new WorkplaceApproach(supply.Id, Math.Max(1, LayoutRevision), supply.Cell, supply.Shape) : default;
            return found;
        }

        public bool IsCurrentStockpileApproach(WorkplaceApproach approach) =>
            TryReadStockpileApproach(approach.Id, out var current) && current.Revision == approach.Revision && current.Origin == approach.Origin;

        internal ConstructionSupply RegisterStockpile(string id, CellCoord cell, int capacity, ReadOnlySpan<InventoryStack> contents = default, SavedStockLot[] food = null)
        {
            var inventory = StockInventory.FromSavedStock(capacity, contents, requiresIdentity: stock.RequiresIdentity, food: food);
            BindStorage?.Invoke(inventory, id, cell, food);
            var supply = new ConstructionSupply(id, cell, inventory);
            RegisterSupply(supply);
            return supply;
        }
        internal void RegisterWarehouse(string id, CellCoord cell, SupplyPickupAccess pickup, Footprint shape) =>
            RegisterSupply(new ConstructionSupply(id, cell, pickup, shape));
        private void RegisterSupply(ConstructionSupply supply)
        {
            supplyIndex.Add(supply.Id, supply); supplies.Add(supply);
            supply.Changed += MarkChanged;
            if (supply.IsStockpile) MarkLayoutChanged(); else MarkChanged();
        }
        internal bool CanRemoveSupply(string id) => id == null || !supplyIndex.TryGetValue(id, out var supply) || supply.Inventory.Total == 0;
        internal bool TryGetSupply(string id, out ConstructionSupply supply)
        {
            supply = null;
            return id != null && supplyIndex.TryGetValue(id, out supply);
        }
        internal bool HasSupply(string id) => id != null && supplyIndex.ContainsKey(id);
        internal void ForgetSupply(string id)
        {
            if (id == null || !supplyIndex.TryGetValue(id, out var supply)) return;
            Workforce.ForgetReturnDestination(id);
            supply.Changed -= MarkChanged;
            supplies.Remove(supply); supplyIndex.Remove(id);
            if (supply.IsStockpile) MarkLayoutChanged(); else MarkChanged();
        }
        private void MarkLayoutChanged() { LayoutRevision++; MarkChanged(); }
        internal void MarkChanged() { WorkRevision++; Revision++; }
#if DUNGEONSTORY_GRID_RENDERED_QA
        private readonly Dictionary<string, long> retiredMaintenanceCost = new(StringComparer.Ordinal);
        private double retiredMaintenanceWorkUnits;
        public double RetiredMaintenanceWorkUnitsForQa => retiredMaintenanceWorkUnits;
        public long RetiredMaintenanceCostForQa(string item) => retiredMaintenanceCost.TryGetValue(item, out long used) ? used : 0;
        private bool measureCpu;
        private long jobSelectionTicks, jobRouteTicks;
        public (long Ticks, long RouteTicks) JobSelectionCpu => (jobSelectionTicks, jobRouteTicks);
        internal void RecordJobSelection(long elapsed, long search)
        {
            jobSelectionTicks += elapsed;
            jobRouteTicks += search;
        }
        private long cpuTicks;
        public void MeasureCpuForQa(bool enabled) { measureCpu = enabled; cpuTicks = 0; }
        public long TakeCpuTicksForQa()
        {
            long sample = cpuTicks;
            cpuTicks = 0;
            return sample;
        }
#endif
        internal void Advance(double seconds)
        {
#if DUNGEONSTORY_GRID_RENDERED_QA
            long start = measureCpu ? System.Diagnostics.Stopwatch.GetTimestamp() : -1;
            try
            {
#endif
                Shipments.ReconcileExpired();
                Maintenance.Advance();
                Boundaries.Integrity.Reconcile();
                if (Workforce.Workers.Count == 0) return;
                Workforce.Advance(seconds);
                Revision++;
#if DUNGEONSTORY_GRID_RENDERED_QA
            }
            finally
            {
                if (start >= 0) cpuTicks += System.Diagnostics.Stopwatch.GetTimestamp() - start;
            }
#endif
        }
    }
}

