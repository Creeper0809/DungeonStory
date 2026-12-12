using System;
using System.Collections.Generic;
using DungeonStory.World.Inventory;
using DungeonStory.World.Production;
using DungeonStory.World.Persistence;

namespace DungeonStory.World.Industry
{
    public readonly struct HeldItemServiceView
    {
        public string Instance { get; }
        public string Rule { get; }
        public string Item { get; }
        public bool Dismantle { get; }
        public double Progress { get; }
        internal HeldItemServiceView(string instance, ItemServiceRule rule, double progress)
        { Instance = instance; Rule = rule.Id; Item = rule.Item; Dismantle = rule.Dismantle; Progress = progress; }
    }
    public sealed class ItemServiceRule
    {
        public string Id { get; }
        public string Item { get; }
        public bool Dismantle { get; }
        public double BelowCondition { get; }
        public double RestoredCondition { get; }
        public double Seconds { get; }
        internal readonly StockLoad Inputs, Outputs;
        public ItemServiceRule(string id, string item, bool dismantle, double belowCondition, double restoredCondition,
            double seconds, StockLoad inputs, StockLoad outputs)
        {
            if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(item) || !double.IsFinite(belowCondition) || belowCondition <= 0 || belowCondition > 1 ||
                !double.IsFinite(restoredCondition) || restoredCondition <= belowCondition || restoredCondition > 1 || !double.IsFinite(seconds) || seconds <= 0 ||
                !dismantle && outputs.StackCount != 0 || dismantle && outputs.StackCount == 0)
                throw new ArgumentException("Invalid item service rule.");
            Id = id; Item = item; Dismantle = dismantle; BelowCondition = belowCondition;
            RestoredCondition = restoredCondition; Seconds = seconds; Inputs = inputs; Outputs = outputs;
        }
        public bool Accepts(ItemInstanceView item) => item.Item == Item && item.Condition < BelowCondition && !item.Reserved;
    }

    // Uses the workstation's existing worker and presence. Only the individual workpiece
    // and its generic ProductionOrder live here; Inventory owns every physical claim.
    internal sealed class ItemServiceWork : IProductionBatchSource
    {
        private readonly FacilityNode node;
        private readonly StockExchange stock;
        private readonly ItemInstances items;
        private readonly List<ItemInstanceView> candidates = new();
        private readonly string reservationOwner;
        private readonly string container;
        private ItemServiceRule rule;
        private string instance;
        private ProductionOrder batch;
        private long scannedItems = -1;
        private string candidateInstance;
        private ItemServiceRule candidateRule;
        private long scannedStock = -1;
        private readonly Dictionary<string,(ItemServiceRule rule,double progress,bool resumed)> held = new(StringComparer.Ordinal);
        private readonly List<string> departed = new();
        private bool restoring;
        internal double Progress { get; private set; }
        internal bool Active => batch?.InProgress > 0;
        internal string Identity => instance == null ? null : "service/" + instance;
        internal string Product => rule?.Item;
        internal string RuleId => rule?.Id;
        internal bool Dismantle => rule?.Dismantle == true;
        internal bool OwnsClaim(string id, string owner) => Active && instance == id && reservationOwner == owner;
        internal ItemServiceWork(FacilityNode node, StockExchange stock, ItemInstances items)
        { this.node = node; this.stock = stock; this.items = items; reservationOwner = "item-service/" + node.Id; container = IndividualContainerKey.Facility(node.Id); }
        public int UnitsPerBatch => 1;
        public bool TryReserve(string owner, out IStockOperation reservation) => restoring
            ? items.TryRestoreMaintenance(instance, owner, stock, rule.Inputs, rule.Outputs, rule.Dismantle, rule.RestoredCondition, out reservation)
            : items.TryReserveMaintenance(instance, owner, stock, rule.Inputs, rule.Outputs, rule.Dismantle, rule.RestoredCondition, out reservation);
        internal bool Available
        {
            get
            {
                if (Active) return true;
                SelectCandidate();
                return candidateRule != null && items.CanReserveMaintenance(candidateInstance, stock, candidateRule.Inputs, candidateRule.Outputs,
                    candidateRule.Dismantle, candidateRule.RestoredCondition);
            }
        }
        internal bool TryStart()
        {
            if (Active) return true;
            if (!Available) return false;
            instance = candidateInstance; rule = candidateRule;
            var pending = new ProductionOrder(1);
            if (pending.TryStart(0, new ProductionBatchInputs(this), reservationOwner))
            {
                batch = pending;
                Progress = held.TryGetValue(instance, out var previous) ? previous.progress : 0;
                held.Remove(instance);
                return true;
            }
            instance = null; rule = null; return false;
        }
        private void SelectCandidate()
        {
            if (scannedItems == items.Revision && scannedStock == stock.Inventory.Revision) return;
            RemoveDepartedHolds();
            items.Collect(container, candidates);
            string selected = null; ItemServiceRule choice = null;
            foreach (var candidate in candidates)
            {
                bool wasHeld = held.TryGetValue(candidate.Id, out var previous);
                if (wasHeld && !previous.resumed) continue;
                bool ready = false;
                foreach (var definition in node.Definition.ItemServices)
                {
                    if (!definition.Accepts(candidate) || wasHeld && previous.rule != definition) continue;
                    ready = items.CanReserveMaintenance(candidate.Id, stock, definition.Inputs, definition.Outputs,
                        definition.Dismantle, definition.RestoredCondition);
                    if (ready || choice == null) { selected = candidate.Id; choice = definition; }
                    // The first matching rule owns this item. Missing repair supplies cannot trigger its destruction.
                    break;
                }
                if (ready) break;
            }
            if (candidateInstance != selected || candidateRule != choice)
            {
                if (choice == null) node.ReleaseItemServiceStock(reservationOwner);
                else node.RequireItemServiceStock(reservationOwner, choice.Inputs);
                candidateInstance = selected; candidateRule = choice;
            }
            scannedItems = items.Revision;
            scannedStock = stock.Inventory.Revision;
        }
        internal bool Hold(bool keepProgress)
        {
            if (!Active) return false;
            var intent = (rule, keepProgress ? Progress : 0, false);
            string target = instance;
            Cancel();
            held.Add(target, intent);
            return true;
        }
        internal bool Resume(string target)
        {
            if (target == null || !held.TryGetValue(target, out var state) || state.resumed ||
                !items.TryRead(target, out var item) || item.Container != container ||
                !state.rule.Accepts(item)) return false;
            held[target] = (state.rule, state.progress, true);
            scannedItems = -1;
            return true;
        }
        private void RemoveDepartedHolds()
        {
            foreach (var pair in held)
                if (!items.TryRead(pair.Key, out var item) || item.Container != container ||
                    item.Condition >= pair.Value.rule.BelowCondition) departed.Add(pair.Key);
            foreach (var id in departed) held.Remove(id);
            departed.Clear();
        }
        internal SavedHeldItemService[] CaptureHolds()
        {
            RemoveDepartedHolds();
            if (held.Count == 0) return null;
            var rows = new SavedHeldItemService[held.Count]; int i = 0;
            foreach (var pair in held)
                rows[i++] = new SavedHeldItemService { instance = pair.Key, rule = pair.Value.rule.Id,
                    progress = pair.Value.progress, resumed = pair.Value.resumed };
            return rows;
        }
        internal IReadOnlyList<HeldItemServiceView> ReadHolds()
        {
            if (held.Count == 0) return Array.Empty<HeldItemServiceView>();
            var rows = new List<HeldItemServiceView>(held.Count);
            foreach (var pair in held)
                if (!pair.Value.resumed && items.TryRead(pair.Key, out var item) && item.Container == container &&
                    item.Condition < pair.Value.rule.BelowCondition)
                    rows.Add(new HeldItemServiceView(pair.Key, pair.Value.rule, pair.Value.progress));
            return rows.AsReadOnly();
        }
        internal void RestoreHolds(SavedHeldItemService[] rows)
        {
            foreach (var row in rows)
            {
                if (row == null || string.IsNullOrWhiteSpace(row.instance) || row.instance == instance ||
                    !double.IsFinite(row.progress) || row.progress < 0 || row.progress >= 1 ||
                    !items.TryRead(row.instance, out var item) || item.Container != container)
                    throw new ArgumentException("Invalid held item service at " + node.Id);
                ItemServiceRule definition = null;
                foreach (var possible in node.Definition.ItemServices) if (possible.Id == row.rule) { definition = possible; break; }
                if (definition == null || item.Item != definition.Item || item.Condition >= definition.BelowCondition ||
                    !held.TryAdd(row.instance, (definition, row.progress, row.resumed)))
                    throw new ArgumentException("Invalid held item service rule or duplicate workpiece: " + row.instance);
            }
        }
        internal bool Advance(double seconds, out double used)
        {
            used = 0;
            if (!Active || seconds <= 0) return false;
            if (batch.InputsExpired) { Cancel(); return false; }
            used = Math.Min(seconds, (1 - Progress) * rule.Seconds);
            double next = Math.Min(1, Progress + used / rule.Seconds);
            if (next < 1 - 1e-12) { Progress = next; return false; }
            if (!batch.TryFinish()) return false;
            node.ReleaseItemServiceStock(reservationOwner); batch = null; Progress = 0; instance = null; rule = null;
            candidateInstance = null; candidateRule = null; scannedItems = -1;
            return true;
        }
        internal void Cancel()
        {
            if (Active) batch.Cancel();
            node.ReleaseItemServiceStock(reservationOwner); batch = null; rule = null; instance = null; Progress = 0;
            candidateInstance = null; candidateRule = null; scannedItems = -1;
        }
        internal SavedItemService Capture(string worker) => Active ? new SavedItemService
        { rule = rule.Id, instance = instance, progress = Progress, worker = worker } : null;
        internal void Restore(SavedItemService saved)
        {
            if (saved == null) return;
            if (!double.IsFinite(saved.progress) || saved.progress < 0 || saved.progress >= 1 ||
                !items.TryRead(saved.instance, out var item) || item.Container != container)
                throw new ArgumentException("Invalid saved item service: " + node.Id);
            foreach (var definition in node.Definition.ItemServices) if (definition.Id == saved.rule) rule = definition;
            if (rule == null || item.Item != rule.Item || item.Condition >= rule.BelowCondition)
                throw new ArgumentException("Invalid item service rule or target: " + node.Id);
            instance = saved.instance;
            node.RequireItemServiceStock(reservationOwner, rule.Inputs);
            batch = new ProductionOrder(1);
            restoring = true;
            try { if (!batch.TryStart(0, new ProductionBatchInputs(this), reservationOwner)) throw new ArgumentException("Unavailable saved item service materials: " + node.Id); }
            finally { restoring = false; }
            Progress = saved.progress;
        }
    }
}
