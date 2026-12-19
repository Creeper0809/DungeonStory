using System;
using System.Collections.Generic;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Construction
{
    internal interface IHarvestNode
    {
        CellCoord Cell { get; }
        HarvestDefinition Definition { get; }
        WorkArea Area { get; }
        string Item { get; }
        int Units { get; }
        int OrderedUnits { get; }
        int ManualOrderedUnits { get; }
        string WorkerId { get; }
        double PartialYield { get; }
        double GrowthElapsed { get; }
        CellCoord PreviousCell { get; }
        double MovedAt { get; }
        double SwimDuration { get; }
        int PreviousHeading { get; }
        WildlifeState Wild { get; }
    }

    public sealed partial class GroundResourceField : DungeonStory.World.Industry.IRaidLootGround
    {
        private sealed class GroundResourceNode : IHarvestNode
        {
            public CellCoord Cell { get; private set; }
            public HarvestDefinition Definition { get; }
            public WorkArea Area { get; private set; }
            public string Item => Definition.Item;
            public int Units { get; private set; }
            public int OrderedUnits => clearingRequired && Wild == null ? Units : ManualOrderedUnits;
            public int ManualOrderedUnits { get; private set; }
            private bool clearingRequired;
            public string WorkerId { get; private set; }
            public double PartialYield { get; private set; }
            public double GrowthElapsed { get; set; }
            public CellCoord PreviousCell { get; set; }
            public double MovedAt { get; set; } = -1;
            public double SwimDuration { get; set; }
            public int PreviousHeading { get; set; }
            public WildlifeState Wild { get; private set; }
            internal void Spawn(long id)
            {
                if (Definition.Life?.Wildlife is WildlifeProfile profile)
                    Wild = new WildlifeState { Id = id, Health = profile.Health, Heading = id % 2 == 0 ? -1 : 1,
                        SenseSeconds = id % 5 * .05, Random = unchecked((uint)(id * 2654435761L)) };
            }
            internal bool Clearing => clearingRequired;
            internal double Waited;

            internal GroundResourceNode(CellCoord cell, HarvestDefinition definition, int units)
            {
                PreviousCell = cell; Cell = cell; Definition = definition; Units = units;
                Area = InteractionArea(cell);
            }
            private WorkArea InteractionArea(CellCoord cell)
            {
                WorkArea area = cell;
                if (Definition.ExcavatesTerrain || Definition.Life?.Swims == true)
                    area = area.WithUpperSideApproaches(requireIntermediateSupport: false);
                if (Definition.ExcavatesTerrain) area = area.ExcludingStand(new CellCoord(cell.X, cell.Y + 1));
                return area.WithBodyHeightSideApproaches();
            }
            internal bool CanOrder(int units) =>
                units > 0 && units <= Units - ManualOrderedUnits &&
                (!Definition.ExcavatesTerrain || units == Units && ManualOrderedUnits == 0);
            internal bool TryOrder(int units)
            {
                if (!CanOrder(units)) return false;
                ManualOrderedUnits += units;
                return true;
            }
            internal void CancelOrder()
            {
                ManualOrderedUnits = 0;
                // A released line remains in the hand until the last recovery, even after cancellation.
                if (Wild?.Busy == true && Definition.Life.Swims) return;
                if (Wild != null || !clearingRequired) { WorkerId = null; PartialYield = 0; }
            }
            internal bool SetClearingRequired(bool required)
            {
                if (clearingRequired == required) return false;
                clearingRequired = required;
                if (Wild != null) return true;
                if (OrderedUnits == 0) { WorkerId = null; PartialYield = 0; }
                else if (PartialYield >= Math.Min(Definition.YieldUnits, OrderedUnits)) PartialYield = 0;
                return true;
            }
            internal bool TryClaim(string workerId)
            {
                if (WorkerId != null || string.IsNullOrWhiteSpace(workerId)) return false;
                if (OrderedUnits <= 0 && !(Wild?.Busy == true && Wild.Hunter == workerId && Definition.Life.Swims)) return false;
                WorkerId = workerId;
                return true;
            }
            internal bool Release(string workerId)
            {
                if (WorkerId == null || WorkerId != workerId) return false;
                WorkerId = null;
                return true;
            }
            internal void Relocate(CellCoord cell)
            { MovedAt = -1; PreviousCell = cell; Cell = cell; Area = InteractionArea(cell); if (Wild == null) WorkerId = null; }
            internal void Harvested(int units)
            {
                Units -= units;
                ManualOrderedUnits = Math.Max(0, ManualOrderedUnits - units);
                if (OrderedUnits == 0) { WorkerId = null; PartialYield = 0; }
            }
            internal bool RestorePartialYield(double partialYield)
            {
                if (!double.IsFinite(partialYield) || partialYield < 0 ||
                    partialYield != 0 && partialYield >= Math.Min(Definition.YieldUnits, OrderedUnits)) return false;
                PartialYield = partialYield;
                return true;
            }
            internal void KeepFractionalWork(double remainder) => PartialYield = OrderedUnits == 0 ? 0 : Math.Max(0, remainder);
        }

        private readonly ConstructionSystem system;
        private readonly List<CellCoord> pendingExcavations = new();
        private readonly HashSet<CellCoord> pendingExcavationCells = new();
        private Predicate<CellCoord> excavationKnown, excavationWorkAllowed;
        public IReadOnlyList<CellCoord> PendingExcavationPlans { get; }
        public bool HasExcavationPlan(CellCoord cell) => pendingExcavationCells.Contains(cell);
        public void BindExcavationKnowledge(Predicate<CellCoord> isKnown, Predicate<CellCoord> workAllowed)
        {
            if (excavationKnown != null) throw new InvalidOperationException("Excavation knowledge is already bound.");
            excavationKnown = isKnown ?? throw new ArgumentNullException(nameof(isKnown));
            excavationWorkAllowed = workAllowed ?? throw new ArgumentNullException(nameof(workAllowed));
        }
        // Coordinates are the complete intent. Hidden terrain, resource type and quantity are never queried here.
        public bool TryRequestExcavationPlan(CellCoord cell)
        {
            if (!system.Travel.Contains(cell) || !pendingExcavationCells.Add(cell)) return false;
            pendingExcavations.Add(cell); Revision++; system.MarkChanged(); return true;
        }
        public bool TryCancelExcavationPlan(CellCoord cell)
        {
            if (!pendingExcavationCells.Remove(cell)) return false;
            pendingExcavations.Remove(cell); Revision++; system.MarkChanged(); return true;
        }
        public void RefreshExcavationPlans()
        {
            if (excavationKnown == null) return;
            for (int i = pendingExcavations.Count - 1; i >= 0; i--)
            {
                var cell = pendingExcavations[i];
                if (!excavationKnown(cell) || !excavationWorkAllowed(cell) || system.Excavation == null) continue;
                if (system.Excavation.ContainsExcavatableTerrain(cell))
                {
                    if (!FindNode(cell, out var node) || !node.Definition.ExcavatesTerrain ||
                        !system.Excavation.CanExcavate(cell)) continue;
                    if (node.ManualOrderedUnits == 0 && !TryOrderHarvest(cell, node.Units)) continue;
                }
                pendingExcavationCells.Remove(cell); pendingExcavations.RemoveAt(i);
                Revision++; system.MarkChanged();
            }
        }
        internal bool RestoreExcavationPlans(DungeonStory.World.Persistence.SavedCell[] cells)
        {
            if (cells == null || pendingExcavations.Count != 0) return false;
            var distinct = new HashSet<CellCoord>();
            foreach (var saved in cells)
                if (!system.Travel.Contains(saved.Coordinate) || !distinct.Add(saved.Coordinate)) return false;
            foreach (var saved in cells) { pendingExcavations.Add(saved.Coordinate); pendingExcavationCells.Add(saved.Coordinate); }
            return true;
        }
        private readonly Dictionary<string, HarvestDefinition> definitions = new Dictionary<string, HarvestDefinition>(StringComparer.Ordinal);
        private readonly List<HarvestDefinition> orderedDefinitions = new List<HarvestDefinition>();
        public IReadOnlyList<HarvestDefinition> HarvestDefinitions { get; }
        private readonly List<GroundResourceNode> nodes = new List<GroundResourceNode>();
        private readonly GroundStock stock;
        private readonly Dictionary<CellCoord, int> nodeSlots = new Dictionary<CellCoord, int>();
        private readonly Dictionary<CellCoord, int> animalSlots = new();
        private Dictionary<CellCoord, int> Slots(GroundResourceNode node) => node.Wild == null ? nodeSlots : animalSlots;
        private bool FindAnimal(CellCoord cell, out GroundResourceNode node)
        {
            if (animalSlots.TryGetValue(cell, out int slot)) { node = nodes[slot]; return true; }
            node = null; return false;
        }
        private bool FindSavedNode(CellCoord cell, string definition, out GroundResourceNode node) =>
            definition != null && definitions.TryGetValue(definition, out var source) && source.Life?.Wildlife != null
                ? FindAnimal(cell, out node) : FindNode(cell, out node);
        public IReadOnlyList<GroundNodeSnapshot> NodeSnapshots { get; }
        public IReadOnlyList<GroundPileSnapshot> PileSnapshots => stock.Snapshots;
        internal IGroundProduction Production => stock.Production;
        internal IReadOnlyList<IHarvestNode> Nodes { get; }
        internal IReadOnlyList<GroundResourcePile> Piles => stock.Piles;
        public long Revision { get; private set; }
        internal event Action<string, string, int, CellCoord> Harvested;
        public event Action<CellCoord, CellCoord, string, int> ItemSettled
        { add => stock.Settled += value; remove => stock.Settled -= value; }
        private long supportedGridRevision = -1, supportedStockRevision = -1;
        public void SettleUnsupported(Grid grid)
        {
            if (grid == null) throw new ArgumentNullException(nameof(grid));
            if (supportedGridRevision == grid.Revision && supportedStockRevision == Revision) return;
            stock.Settle(grid.FindDropLanding);
            for (int i = 0; supportedGridRevision != grid.Revision && i < nodes.Count; i++)
            {
                var node = nodes[i];
                if (node.Definition.ExcavatesTerrain || node.Definition.Life?.Swims == true) continue;
                var landing = grid.FindDropLanding(node.Cell);
                var slots = Slots(node);
                if (landing.Equals(node.Cell) || slots.ContainsKey(landing)) continue;
                slots.Remove(node.Cell); node.Relocate(landing); slots.Add(landing, i);
                Revision++; system.MarkChanged();
            }
            supportedGridRevision = grid.Revision; supportedStockRevision = Revision;
        }

        internal GroundResourceField(ConstructionSystem system)
        {
            this.system = system;
            PendingExcavationPlans = pendingExcavations.AsReadOnly();
            HarvestDefinitions = orderedDefinitions.AsReadOnly();
            Nodes = nodes.AsReadOnly();
            stock = new GroundStock(OnStockChanged, system.BindGroundStorage, CanProduceAt);
            NodeSnapshots = new SnapshotList<GroundResourceNode, GroundNodeSnapshot>(nodes, n => new GroundNodeSnapshot(n));
        }
        private void OnStockChanged(bool quantityChanged)
        {
            if (quantityChanged) Revision++;
            system.MarkChanged();
        }
        private bool CanProduceAt(CellCoord cell, string item) => system.ItemRules.AcceptsCountedItem(item) && system.Travel.Contains(cell);

        public IReadOnlyList<GroundPileSnapshot> ReadPilesAt(CellCoord cell) => stock.ReadAt(cell);
        public bool TryReserveConsumption(CellCoord cell, string item, string actor, out GroundPickup pickup)
        {
            pickup = default;
            return stock.TryGetPile(cell, item, out var pile) && pile.TryReserve(actor, 1, out pickup);
        }
        public bool TryReservePickup(CellCoord cell, string item, string actor, int units, out DungeonStory.World.Hauling.PickupReservation pickup)
        {
            pickup = default;
            return units > 0 && stock.TryGetPile(cell, item, out var pile) && pile.TryReservePickup(actor, units, out pickup);
        }

        public bool TryReadNode(CellCoord cell, out GroundNodeSnapshot snapshot)
        {
            if (FindNode(cell, out var node)) { snapshot = new GroundNodeSnapshot(node); return true; }
            snapshot = default; return false;
        }

        public bool AllowsPlacement(CellCoord origin, Footprint footprint)
        {
            if (footprint == null) return false;
            if (footprint.Layer != OccupancyLayer.Structure) return true;
            for (int i = 0; i < footprint.Count; i++)
            {
                var offset = footprint.GetOffset(i);
                var occupied = new CellCoord(checked(origin.X + offset.X), checked(origin.Y + offset.Y));
                if (nodeSlots.ContainsKey(occupied) || animalSlots.ContainsKey(occupied))
                    return false;
            }
            return true;
        }

        internal void SetConstructionClearance(CellCoord origin, Footprint footprint, bool required)
        {
            if (footprint.Layer != OccupancyLayer.Structure) return;
            bool changed = false;
            for (int i = 0; i < footprint.Count; i++)
            {
                var offset = footprint.GetOffset(i);
                var occupied = new CellCoord(origin.X + offset.X, origin.Y + offset.Y);
                if (nodeSlots.TryGetValue(occupied, out int slot)) changed |= nodes[slot].SetClearingRequired(required);
                if (FindAnimal(occupied, out var animal)) changed |= animal.SetClearingRequired(required);
            }
            if (changed) { Revision++; system.MarkChanged(); }
        }

        private bool FindNode(CellCoord cell, out GroundResourceNode node)
        {
            if (nodeSlots.TryGetValue(cell, out int slot)) { node = nodes[slot]; return true; }
            return FindAnimal(cell, out node);
        }
        internal bool TryGetNode(CellCoord cell, out IHarvestNode node)
        {
            bool found = FindNode(cell, out var current);
            node = current;
            return found;
        }

        internal bool TryGetAssignment(CellCoord cell, string worker, out IHarvestNode node)
        {
            if (FindAnimal(cell, out var prey) && prey.Wild.Hunter == worker) { node = prey; return true; }
            return TryGetNode(cell, out node);
        }

        internal bool RestorePartialYield(CellCoord cell, string definition, double partialYield) =>
            FindSavedNode(cell, definition, out var node) && node.RestorePartialYield(partialYield);

        internal bool TryGetPile(CellCoord cell, string item, out GroundResourcePile pile) => stock.TryGetPile(cell, item, out pile);
        internal IReadOnlyList<GroundResourcePile> At(CellCoord cell) => stock.At(cell);

        public bool TryDefineHarvest(string id, string item, int yieldUnits, double workSeconds, bool excavatesTerrain = false)
            => TryRegister(new HarvestDefinition(id, item, yieldUnits, workSeconds, null, excavatesTerrain));

        internal bool TryRegisterCatalogSource(HarvestDefinition source) => TryRegister(source);

        private bool TryRegister(HarvestDefinition definition)
        {
            if (string.IsNullOrWhiteSpace(definition.Id) || !system.ItemRules.AcceptsCountedItem(definition.Item) ||
                definition.YieldUnits <= 0 || !double.IsFinite(definition.WorkSeconds) || definition.WorkSeconds <= 0 ||
                !double.IsFinite(definition.YieldUnits / definition.WorkSeconds) || definitions.ContainsKey(definition.Id)) return false;
            orderedDefinitions.Add(definition);
            definitions[definition.Id] = definition;
            return true;
        }

        internal void CopyDefinitionsTo(GroundResourceField receiver)
        {
            foreach (var source in orderedDefinitions)
                if (!receiver.TryRegister(source))
                    throw new ArgumentException("Cannot restore harvest definition: " + source.Id);
        }

        internal bool CanHarvestItem(string item)
        {
            foreach (var definition in orderedDefinitions)
                if (definition.Item == item) return true;
            return false;
        }

        public bool TryAddNode(CellCoord cell, string item, int units)
        {
            if (units <= 0 || item == null || !definitions.TryGetValue(item, out var definition) || !system.Travel.Contains(cell) ||
                (definition.Life?.Wildlife == null ? nodeSlots : animalSlots).ContainsKey(cell)) return false;
            if (definition.ExcavatesTerrain && (units != definition.YieldUnits || system.Excavation == null || !system.Excavation.ContainsExcavatableTerrain(cell))) return false;
            var added = new GroundResourceNode(cell, definition, units);
            if (definition.Life?.Wildlife != null) added.Spawn(++lastWildId);
            RegisterNode(added);
            Revision++; system.MarkChanged(); return true;
        }
        // Construction clearance already covers the entire node, even with no manual order.
        public int OrderableHarvestUnits(CellCoord cell)
        {
            if (!FindNode(cell, out var node)) return 0;
            int remaining = node.Units - node.OrderedUnits;
            return node.CanOrder(remaining) && HarvestWaitReason(cell).Length == 0 ? remaining : 0;
        }
        public bool TryOrderHarvest(CellCoord cell, int units)
        {
            if (HarvestWaitReason(cell).Length > 0) return false;
            return RestoreOrder(cell, units);
        }
        internal bool RestoreOrder(CellCoord cell, int units, string definition = null)
        {
            return FindSavedNode(cell, definition, out var node) && OrderNode(node, units);
        }
        private bool OrderNode(GroundResourceNode node, int units)
        {
            if (node.Wild != null && (node.Wild.Busy || units != node.Units) ||
                !node.TryOrder(units)) return false;
            if (node.Wild != null) { node.Wild.LastSeen = node.Cell; node.Wild.Retry = 0; node.Wild.AwaitingChange = false; node.Wild.Reason = null; }
            Revision++; system.MarkChanged(); return true;
        }
        public bool CanCancelHarvest(CellCoord cell) => CanCancelHarvest(cell, true, true);
        public bool CanCancelHarvest(CellCoord cell, bool includeHarvest, bool includeExcavation) =>
            TryFindCancellableHarvest(cell, includeHarvest, includeExcavation, out _);
        private bool TryFindCancellableHarvest(CellCoord cell, bool includeHarvest, bool includeExcavation,
            out GroundResourceNode manualOrder)
        {
            manualOrder = null;
            if ((!includeHarvest && !includeExcavation) || siegeExcavations.ContainsKey(cell)) return false;
            if (FindNode(cell, out var node) && node.ManualOrderedUnits > 0 &&
                (node.Definition.ExcavatesTerrain ? includeExcavation : includeHarvest)) manualOrder = node;
            return manualOrder != null || (includeExcavation && HasExcavationPlan(cell));
        }
        public bool TryCancelHarvest(CellCoord cell) => TryCancelHarvest(cell, true, true);
        public bool TryCancelHarvest(CellCoord cell, bool includeHarvest, bool includeExcavation)
        {
            if (!TryFindCancellableHarvest(cell, includeHarvest, includeExcavation, out var manualOrder)) return false;
            if (includeExcavation && pendingExcavationCells.Remove(cell)) pendingExcavations.Remove(cell);
            if (manualOrder?.Wild is WildlifeState wild)
            {
                wild.Reason = null;
                if (!wild.Busy) wild.End();
            }
            manualOrder?.CancelOrder();
            Revision++; system.MarkChanged(); return true;
        }
        internal bool TryClaimHarvest(IHarvestNode target, string workerId) =>
            target is GroundResourceNode node && !siegeExcavations.ContainsKey(node.Cell) &&
            Slots(node).TryGetValue(node.Cell, out int slot) && nodes[slot] == node && node.TryClaim(workerId);
        internal bool TryGetOrderedExcavationAbove(IHarvestNode node, out IHarvestNode above)
        {
            above = null;
            if (!node.Definition.ExcavatesTerrain || !FindNode(new CellCoord(node.Cell.X, node.Cell.Y + 1), out var queued) ||
                !queued.Definition.ExcavatesTerrain || queued.OrderedUnits <= 0) return false;
            above = queued; return true;
        }
        internal bool CanWorkHarvest(IHarvestNode node, CellCoord? workerCell = null) =>
            HabitatWaitReason(node.Definition.Life, node.Cell).Length == 0 &&
            (!node.Definition.ExcavatesTerrain || system.Excavation != null && system.Excavation.CanExcavate(node.Cell)) &&
            (node.Wild != null && !workerCell.HasValue || node.Definition.Life?.Swims == true && !workerCell.HasValue ||
             stock.CanDrop(HarvestDestination(node, workerCell), node.Item, Math.Min(node.OrderedUnits, node.Definition.YieldUnits)));

        private static CellCoord HarvestDestination(IHarvestNode node, CellCoord? workerCell) =>
            node.Definition.Life?.Swims == true ? workerCell.Value : node.Cell;
        internal bool ReleaseHarvest(CellCoord cell, string workerId) =>
            FindNode(cell, out var node) && node.Release(workerId) || FindAnimal(cell, out var wild) && wild.Release(workerId);
        internal bool WorkHarvest(CellCoord cell, string workerId, double seconds, CellCoord? workerCell = null)
        {
            if (string.IsNullOrWhiteSpace(workerId) || !(seconds > 0) || double.IsInfinity(seconds)
                || !FindNode(cell, out var node) || node.WorkerId != workerId || node.OrderedUnits <= 0 || node.Definition.Life?.Swims == true && !workerCell.HasValue ||
                !CanWorkHarvest(node, workerCell) || TryGetOrderedExcavationAbove(node, out var above) && above.WorkerId != null) return false;
            int batch = node.Definition.YieldUnits;
            var destination = HarvestDestination(node, workerCell);
            int room = TryGetPile(destination, node.Item, out var pile) ? pile.Inventory.FreeUnitsFor(node.Item) : int.MaxValue;
            if (node.Wild != null || room < Math.Min(batch, node.OrderedUnits)) return false;
            double previous = node.PartialYield;
            double worked = Math.Min(node.OrderedUnits, previous + seconds * (batch / node.Definition.WorkSeconds));
            int ready = (int)Math.Min(Math.Min(room, node.OrderedUnits), Math.Floor(worked + 1e-10));
            // A completed cycle drops its whole yield. The last order may request less than a full cycle.
            int units = ready == node.OrderedUnits ? ready : ready - ready % batch;
            if (units > 0 && !HarvestToGround(node, units, destination)) return false;
            node.KeepFractionalWork(room - units < Math.Min(batch, node.OrderedUnits) ? 0 : worked - units);
            if (node.Definition.WorkSpeedFormula != null)
                system.Workforce.AwardHarvest(workerId, node.Definition.WorkSpeedFormula,
                    Math.Max(0, units + node.PartialYield - previous) / batch * node.Definition.WorkSeconds);
            if (units > 0)
            {
                Harvested?.Invoke(workerId, node.Item, units, cell);
                if (node.Units == 0 && !string.IsNullOrWhiteSpace(node.Definition.Life?.Discovery))
                    DiscoveryCompleted?.Invoke(workerId, node.Definition.Life.Discovery, node.Item, units, cell);
            }
            return true;
        }
        bool DungeonStory.World.Industry.IRaidLootGround.CanDrop(CellCoord cell, string item, int units) => CanDrop(cell, item, units);

        internal bool CanDrop(CellCoord cell, string item, int units) =>
            units > 0 && CanProduceAt(cell, item) &&
            stock.CanDrop(cell, item, units);

        public bool TryDrop(CellCoord cell, string item, int units)
        {
            if (units <= 0 || !CanProduceAt(cell, item)) return false;
            return stock.TryDrop(cell, item, units);
        }
        public bool TryDrop(CellCoord cell, string item, int units, Inventory.StockReservation contents)
        {
            if (!CanDrop(cell, item, units)) return false;
            return stock.TryDrop(cell, item, units, contents);
        }
        internal bool RestorePile(CellCoord cell, string item, int units, Inventory.SavedStockLot[] food) =>
            system.ItemRules.AcceptsCountedItem(item) && system.Travel.Contains(cell) && stock.TryRestore(cell, item, units, food);
        private void RemoveNode(GroundResourceNode node)
        {
            var slots = Slots(node);
            int slot = slots[node.Cell], last = nodes.Count - 1;
            nodes[slot] = nodes[last]; Slots(nodes[slot])[nodes[slot].Cell] = slot;
            nodes.RemoveAt(last); slots.Remove(node.Cell);
            if (Timed(node.Definition)) living.Remove(node);
        }
        private bool HarvestToGround(GroundResourceNode node, int units, CellCoord destination)
        {
            if (!stock.CanDrop(destination, node.Item, units)) return false;
            GridChange terrain = default;
            bool excavating = node.Definition.ExcavatesTerrain;
            if (excavating && (units != node.Units || system.Excavation == null || !system.Excavation.TryExcavate(node.Cell, out terrain))) return false;
            if (node.Wild != null && node.Wild.Carcass?.Count(node.Item) != node.Units) return false;
            node.Harvested(units);
            if (node.Units == 0)
            {
                RemoveNode(node);
                if (!node.Clearing && node.Definition.Life is { Remains: not null } life)
                    RegisterNode(new GroundResourceNode(node.Cell, definitions[life.Remains], life.RemainsUnits));
            }
            // The stock notification observes the completed change on both sides of the harvest.
            bool dropped = node.Wild == null ? stock.TryDrop(destination, node.Item, units) : DropCarcass(node, destination, units);
            if (!dropped) throw new InvalidOperationException("Validated harvest output could not be committed.");
            if (excavating) system.PublishTerrain(terrain);
            if (node.Definition.Life?.Remains != null || excavating) AlarmWildlife(node.Cell, 7);
            return true;
        }
    }
}
