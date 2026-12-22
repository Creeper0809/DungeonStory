using DungeonStory.World.Inventory;
using System;
using DungeonStory.World.Hauling;
using System.Collections.Generic;
using DungeonStory.World.Industry;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Construction
{
    public enum ConstructionProjectKind { Build, Repair, Rebuild, Demolish }
    // A move prefers the previous location, but still needs real unreserved cargo and a route.
    public interface IPreferredPickup
    {
        string SourceId { get; }
    }

    // Delivery endpoints own space, acceptable quantities and transfer. Workforce owns routing.
    public interface IWorkDeliveryDestination : IHaulDestination
    {
        string DeliveryKind { get; }
        WorkArea Area { get; }
        bool IsResupply { get; }
        StockUse Use { get; }
        int Receivable(string item, int reservedUnits);
        int DeliverReserved(StockInventory.TransferPort bag, string item, int reservedUnits);
        void HandoffCompleted(string carrier, int units);
    }

    public sealed class ConstructionSite<TBlueprint> : IWorkDeliveryDestination, IWorkStockSource where TBlueprint : class, IConstructionBlueprint
    {
        private string wasteSourceId;
        string IWorkStockSource.Id => wasteSourceId ??= "$site:" + Id;
        InventorySnapshot IWorkStockSource.Inventory => delivered.Snapshot;
        int IWorkStockSource.Available(string item, StockUse use) => use == StockUse.Disposal ? delivered.Available(item, use) : 0;
        bool IHaulSource<PickupReservation>.TryReserve(string carrier, string item, int units, out PickupReservation ticket, StockUse use)
        {
            ticket = default;
            return use == StockUse.Disposal && delivered.TryReservePickup(carrier, item, units, out ticket, use);
        }
        public const string DeliveryKind = "construction";
        string IWorkDeliveryDestination.DeliveryKind => DeliveryKind;
        bool IWorkDeliveryDestination.IsResupply => false;
        StockUse IWorkDeliveryDestination.Use => StockUse.Usable;
        void IWorkDeliveryDestination.HandoffCompleted(string carrier, int units) { }
        int IWorkDeliveryDestination.Receivable(string item, int reservedUnits) => Math.Min(reservedUnits, RemainingNeed(item));
        int IWorkDeliveryDestination.DeliverReserved(StockInventory.TransferPort bag, string item, int reservedUnits)
        {
            int units = Math.Min(reservedUnits, Math.Min(AssignedUnits(item), RemainingNeed(item)));
            return units > 0 && TryDeliver(bag, item, units) ? units : 0;
        }
        public string Id { get; }
        public CellCoord Cell { get; }
        public WorkArea Area { get; }
        public TBlueprint Definition { get; }
        public BuildSpecification Specification { get; }
        public ConstructionProjectKind Kind { get; }
        public double RepairPoints { get; }
        public int Priority { get; private set; }
        public bool Reprioritize(int priority)
        {
            if (priority < 1 || priority > 4 || priority == Priority) return false;
            Priority = priority; return true;
        }
        public int Rotation { get; }
        public int AssignedBuilders { get; private set; }
        private readonly StockInventory delivered;
        private readonly Dictionary<string, int> outstanding;
        private long observedStockRevision = -1;
        private double observedWork = double.NaN;
        private bool readyForWork;
        private Dictionary<string, int> incoming;
        public int AssignedUnits(string item) =>
            incoming != null && item != null && incoming.TryGetValue(item, out int held) ? held : 0;
        public int UnclaimedDelivery(string item) => UnclaimedDelivery(item, out _);
        private int UnclaimedDelivery(string item, out int held)
        {
            held = AssignedUnits(item);
            return Math.Max(0, RemainingNeed(item) - held);
        }
        bool IHaulDestination.TryReserve(string item, int units, bool restoring)
        {
            if (units <= 0 || units > UnclaimedDelivery(item, out int held)) return false;
            (incoming ??= new Dictionary<string, int>(StringComparer.Ordinal))[item] = held + units;
            return true;
        }
        void IHaulDestination.Release(string item, int units)
        {
            int held = AssignedUnits(item);
            if (units <= 0 || units > held) throw new InvalidOperationException("Invalid site delivery release: " + Id);
            if (held == units) incoming.Remove(item);
            else incoming[item] = held - units;
        }

        private ConstructionStage stage;
        private double stageStart, stageEnd;
        public bool IsCancelled { get; private set; }
        public InventorySnapshot Delivered => delivered.Snapshot;
        public double WorkDone { get; private set; }
        public double WorkRequired => Specification.Seconds;
        public bool ReadyForWork { get { ObserveStock(); return readyForWork; } }
        public bool NeedsDelivery { get { ObserveStock(); return !IsCancelled && outstanding.Count != 0; } }
        public IReadOnlyList<string> MaterialItems => Specification.Items;
        public SavedStockLot[] CaptureFood() => delivered.CaptureLots();
        public ConstructionSite(string id, CellCoord cell, TBlueprint definition, int rotation, Action<StockInventory> bindStorage = null,
            BuildSpecification specification = null, ConstructionProjectKind kind = ConstructionProjectKind.Build, double repairPoints = 0, int priority = 3, WorkArea? workArea = null)
            : this(id, cell, definition, rotation,
                CreateStock(definition, specification, bindStorage), 0, false, specification, kind, repairPoints, priority, workArea) { }
        private static StockInventory CreateStock(TBlueprint definition, BuildSpecification specification, Action<StockInventory> bindStorage)
        {
            if (definition == null) throw new ArgumentNullException(nameof(definition));
            var stock = new StockInventory((specification ?? definition.Construction).Capacity);
            bindStorage?.Invoke(stock); return stock;
        }
        private ConstructionSite(string id, CellCoord cell, TBlueprint definition, int rotation, StockInventory stock,
            double work, bool cancelled, BuildSpecification specification, ConstructionProjectKind kind, double repairPoints, int priority, WorkArea? workArea)
        {
            if (string.IsNullOrWhiteSpace(id) || (uint)rotation >= 4 || (uint)kind > (uint)ConstructionProjectKind.Demolish ||
                priority < 1 || priority > 4 || !double.IsFinite(repairPoints) ||
                (kind == ConstructionProjectKind.Repair ? repairPoints <= 0 : repairPoints != 0)) throw new ArgumentException("Invalid construction site.");
            Id = id; Cell = cell; Definition = definition; Rotation = rotation;
            Specification = specification ?? definition.Construction; Kind = kind; RepairPoints = repairPoints; Priority = priority;
            var shape = definition.ShapeAt(rotation);
            Area = new WorkArea(cell, shape).WithBodyHeightSideApproaches();
            if (shape.Count == 1) Area = Area.WithUpperSideApproaches(requireIntermediateSupport: false);
            if (workArea.HasValue) Area = workArea.Value;
            delivered = stock;
            WorkDone = work;
            IsCancelled = cancelled;
            outstanding = new Dictionary<string, int>(MaterialItems.Count, StringComparer.Ordinal);
            foreach (string item in MaterialItems)
            {
                int needed = RemainingToConsume(item) - stock.UsableCount(item);
                if (needed > 0) outstanding.Add(item, needed);
            }
            EnterStage();
        }
        public static ConstructionSite<TBlueprint> FromSaved(string id, CellCoord cell, TBlueprint definition, int rotation,
            double work, bool cancelled, ReadOnlySpan<InventoryStack> contents, SavedStockLot[] food = null, Action<StockInventory> bindStorage = null,
            BuildSpecification specification = null, ConstructionProjectKind kind = ConstructionProjectKind.Build, double repairPoints = 0, int priority = 3, WorkArea? workArea = null)
        {
            specification ??= definition?.Construction;
            if (string.IsNullOrWhiteSpace(id) || definition == null || (uint)rotation >= 4 ||
                !(work >= 0 && (work < specification.Seconds || (kind != ConstructionProjectKind.Build || definition is BoundaryConstructionDefinition || definition is ISpatialConstructionBlueprint) && work == specification.Seconds))) throw new ArgumentException("Invalid saved construction site.");
            var stock = StockInventory.FromSavedStock(specification.Capacity, contents, food: food);
            bindStorage?.Invoke(stock);
            var site = new ConstructionSite<TBlueprint>(id, cell, definition, rotation, stock, work, cancelled, specification, kind, repairPoints, priority, workArea);
            var quantities = stock.Snapshot;
            for (int i = 0; i < quantities.StackCount; i++)
            {
                var entry = quantities.GetStack(i);
                if (specification.Quantity(entry.Item) == 0 || entry.Usable > site.RemainingToConsume(entry.Item))
                    throw new ArgumentException("Invalid staged material.");
            }
            // Disposal may have removed spoiled material from an unfinished stage.
            if (cancelled && stock.Total == 0) throw new ArgumentException("Empty cancelled construction site.");
            return site;
        }
        public bool TryRetireEmptyStorage() => (IsCancelled || WorkDone >= WorkRequired) && AssignedBuilders == 0 &&
            (incoming == null || incoming.Count == 0) && delivered.Total == 0 && delivered.TryRetire();
        public void Cancel()
        {
            IsCancelled = true;
            readyForWork = false;
        }
        public void AddBuilder() => AssignedBuilders++;
        public void RemoveBuilder()
        {
            if (AssignedBuilders <= 0) throw new InvalidOperationException("No builder assigned to this site.");
            AssignedBuilders--;
        }
        public bool TryDeliver(StockReservation reservation,string item,int units)
        {
            if(units<=0 || units>RemainingNeed(item) || !reservation.Holds(item,units) || !reservation.Collect(delivered))return false;
            ObserveStock();return true;
        }
        public bool TryDeliver(StockInventory.TransferPort bag, string item, int units)
        {
            int needed = RemainingNeed(item);
            if (units <= 0 || units > needed || !bag.TryTransferTo(delivered.Transfers, item, units)) return false;
            ObserveStock();
            return true;
        }
        public bool TryRecover(StockInventory.TransferPort bag, string item, int units, double capacityFactor) =>
            IsCancelled && delivered.Transfers.TryTransferTo(bag, item, units, capacityFactor);
        // Expired stock still occupies space but no longer satisfies a construction material requirement.
        public int RemainingNeed(string item)
        {
            ObserveStock();
            return !IsCancelled && item != null && outstanding.TryGetValue(item, out int needed) ? needed : 0;
        }
        public int Consumed(string item) => Specification.ConsumedAt(item, WorkDone);
        private int RemainingToConsume(string item) => Specification.Quantity(item) - Consumed(item);
        public bool CanWork(BuilderQualifications qualifications) =>
            ReadyForWork && stage.CanBeWorkedBy(qualifications);

        private void EnterStage()
        {
            stage = Specification.StageAt(WorkDone, out stageStart, out stageEnd);
            RefreshReadiness();
        }

        private void RefreshReadiness()
        {
            readyForWork = !IsCancelled && HasStageMaterials();
        }
        private void ObserveStock()
        {
            if (observedStockRevision == delivered.Revision && observedWork == WorkDone) return;
            observedStockRevision = delivered.Revision; observedWork = WorkDone;
            outstanding.Clear();
            foreach (var item in MaterialItems)
            {
                int need = RemainingToConsume(item) - delivered.UsableCount(item);
                if (need > 0) outstanding.Add(item, need);
            }
            RefreshReadiness();
        }
        private bool HasStageMaterials()
        {
            double fraction = (WorkDone - stageStart) / (stageEnd - stageStart);
            for (int i = 0; i < stage.Items.Count; i++)
            {
                string item = stage.Items[i];
                int units = stage.Quantity(item);
                if (delivered.UsableCount(item) < units - ConstructionStage.UnitsAt(units, fraction)) return false;
            }
            return true;
        }
        public bool TryApplyLabour(BuilderQualifications qualifications, double seconds, out bool finishedStage)
        {
            finishedStage = false;
            if (!CanWork(qualifications) || !double.IsFinite(seconds) || seconds <= 0 || WorkDone >= WorkRequired) return false;
            double next = Math.Min(stageEnd, WorkDone + seconds);
            if (stageEnd - next < 1e-9) next = stageEnd;
            double duration = stageEnd - stageStart;
            double before = (WorkDone - stageStart) / duration;
            double after = (next - stageStart) / duration;
            for (int i = 0; i < stage.Items.Count; i++)
            {
                string item = stage.Items[i];
                int units = stage.Quantity(item);
                int usage = ConstructionStage.UnitsAt(units, after) - ConstructionStage.UnitsAt(units, before);
                if (usage > 0 && !delivered.TryTake(item, usage)) throw new InvalidOperationException("Missing staged construction material.");
            }
            WorkDone = next;
            if (next != stageEnd) return true;
            finishedStage = true;
            if (next < WorkRequired) EnterStage();
            return true;
        }
    }
}

