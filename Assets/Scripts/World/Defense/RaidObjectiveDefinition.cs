using System;
using DungeonStory.World.Construction;
using DungeonStory.World.Inventory;

namespace DungeonStory.World.Industry
{
    public enum RaidActivity { Marching, Working, Retreating }

    // A preview binds the displayed objective to this commissioned instance. Sending the
    // raid checks the binding again, including stock/health that changed after preview.
    public sealed class RaidNotice
    {
        internal RaidObjectiveDefinition Definition { get; }
        internal IRaidTarget Target { get; }
        internal WorkArea Perimeter { get; }
        public string ObjectiveId => Definition.Id;
        public string Label => Definition.Label;
        public string TargetId => Target.Id;
        internal RaidNotice(RaidObjectiveDefinition objective, IRaidTarget node)
        {
            Definition = objective; Target = node;
            Perimeter = node.Approach;
        }
    }

    internal enum RaidNextAction { Retreat, Continue, SeekAnother }

    internal readonly struct RaidWorkResult
    {
        internal readonly bool Struck, Destroyed;
        internal readonly int Taken;
        internal readonly RaidNextAction Next;
        internal RaidWorkResult(RaidNextAction next, bool struck = false, bool destroyed = false, int taken = 0)
        { Next = next; Struck = struck; Destroyed = destroyed; Taken = taken; }
    }

    public abstract class RaidObjectiveDefinition
    {
        internal string Id { get; }
        internal string Label { get; }
        internal double Windup { get; }
        internal string WorkTask { get; }
        internal string OutcomePerformance { get; }
        internal virtual bool IsScout => false;
        internal virtual string LootItem => null;
        internal virtual int CarryLimit => 0;
        internal virtual bool CanSeekAnother(int cargo) => false;
        internal abstract bool Accepts(IRaidTarget target);
        internal abstract bool HasWork(IRaidTarget target);
        internal abstract RaidWorkResult Perform(IRaidFacilities facilities, IRaidTarget target, double factor, int cargo, StockInventory.TransferPort bag);

        private RaidObjectiveDefinition(string id, string label, double windup, string workTask, string outcomePerformance)
        {
            if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(label) || !double.IsFinite(windup) || windup <= 0)
                throw new ArgumentException("A raid objective requires an identity, warning and positive preparation time.");
            Id = id; Label = label; Windup = windup; WorkTask = workTask; OutcomePerformance = outcomePerformance;
        }
        public static RaidObjectiveDefinition Core(string id, string label, double windup, int damage, string workTask, string formula = null) =>
            new Siege(id, label, windup, damage, workTask, formula);
        public static RaidObjectiveDefinition Scout(string id, string label, double windup, string workTask = null, string formula = null) =>
            new Reconnaissance(id, label, windup, workTask, formula);
        public static RaidObjectiveDefinition Plunder(string id, string label, double windup, string item, int units, string workTask, string formula = null, bool visitMoreTargets = false) =>
            new Theft(id, label, windup, item, units, workTask, formula, visitMoreTargets);

        private sealed class Reconnaissance : RaidObjectiveDefinition
        {
            internal Reconnaissance(string id, string label, double windup, string workTask, string formula) : base(id, label, windup, workTask, formula) { }
            internal override bool IsScout => true;
            internal override bool Accepts(IRaidTarget target) => target.HasCore;
            internal override bool HasWork(IRaidTarget target) => target.CoreHealth > 0;
            internal override RaidWorkResult Perform(IRaidFacilities facilities, IRaidTarget target, double factor, int cargo, StockInventory.TransferPort bag) =>
                new(RaidNextAction.Retreat);
        }

        private sealed class Siege : RaidObjectiveDefinition
        {
            private readonly int damage;
            internal Siege(string id, string label, double windup, int damage, string workTask, string formula) : base(id, label, windup, workTask, formula)
            {
                this.damage = damage > 0 ? damage : throw new ArgumentOutOfRangeException(nameof(damage));
            }
            internal override bool Accepts(IRaidTarget target) => target.HasCore;
            internal override bool HasWork(IRaidTarget target) => target.CoreHealth > 0;
            internal override RaidWorkResult Perform(IRaidFacilities facilities, IRaidTarget target, double factor, int cargo, StockInventory.TransferPort bag) =>
                factor > 0 && facilities.TryDamageCore(target, (int)Math.Clamp(Math.Round(damage * factor), 1, int.MaxValue))
                    ? new RaidWorkResult(target.CoreHealth == 0 ? RaidNextAction.Retreat : RaidNextAction.Continue,
                        struck: true, destroyed: target.CoreHealth == 0) : default;
        }

        private sealed class Theft : RaidObjectiveDefinition
        {
            internal override string LootItem { get; }
            internal override int CarryLimit { get; }
            private readonly bool visitMoreTargets;
            internal override bool CanSeekAnother(int cargo) => visitMoreTargets && cargo < CarryLimit;
            internal Theft(string id, string label, double windup, string item, int units, string workTask, string formula, bool visitMoreTargets) : base(id, label, windup, workTask, formula)
            {
                if (string.IsNullOrWhiteSpace(item) || units <= 0) throw new ArgumentException("Invalid raid cargo.");
                LootItem = item; CarryLimit = units; this.visitMoreTargets = visitMoreTargets;
            }
            internal override bool Accepts(IRaidTarget target) => target.OffersLoot;
            internal override bool HasWork(IRaidTarget target) => target.AvailableItem(LootItem) > 0;
            internal override RaidWorkResult Perform(IRaidFacilities facilities, IRaidTarget target, double factor, int cargo, StockInventory.TransferPort bag)
            {
                int take = Math.Min(CarryLimit - cargo, Math.Min((int)(CarryLimit * Math.Min(1, factor)), target.AvailableItem(LootItem)));
                if (take <= 0 || !target.TryTransferTo(bag, LootItem, take)) return default;
                return new RaidWorkResult(CanSeekAnother(cargo + take) ? RaidNextAction.SeekAnother : RaidNextAction.Retreat, taken: take);
            }
        }
    }
}
