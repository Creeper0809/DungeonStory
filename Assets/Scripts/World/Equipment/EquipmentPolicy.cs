using System;
using System.Collections.Generic;
using DungeonStory.World.Inventory;

namespace DungeonStory.World.Equipment
{
    public enum EquipmentDuty { Any, Peace, War }

    public readonly struct EquipmentOutfitContext
    {
        public bool Wartime { get; }
        public double OutdoorTemperature { get; }
        public EquipmentOutfitContext(bool wartime, double outdoorTemperature)
        {
            if (!double.IsFinite(outdoorTemperature)) throw new ArgumentOutOfRangeException(nameof(outdoorTemperature));
            Wartime = wartime;
            OutdoorTemperature = outdoorTemperature;
        }
    }

    public readonly struct EquipmentPolicyCondition
    {
        public EquipmentDuty Duty { get; }
        public double? MinimumTemperature { get; }
        public double? MaximumTemperature { get; }
        public EquipmentPolicyCondition(EquipmentDuty duty, double? minimumTemperature = null, double? maximumTemperature = null)
        {
            if (duty < EquipmentDuty.Any || duty > EquipmentDuty.War ||
                minimumTemperature.HasValue && !double.IsFinite(minimumTemperature.Value) ||
                maximumTemperature.HasValue && !double.IsFinite(maximumTemperature.Value) ||
                minimumTemperature >= maximumTemperature) throw new ArgumentException("Invalid equipment policy condition.");
            Duty = duty;
            MinimumTemperature = minimumTemperature;
            MaximumTemperature = maximumTemperature;
        }
        internal bool Applies(bool wartime, double temperature) =>
            (Duty == EquipmentDuty.Any || (Duty == EquipmentDuty.War) == wartime) &&
            !(temperature < MinimumTemperature || temperature >= MaximumTemperature);
    }

    public sealed class EquipmentPolicyRule
    {
        public string Label { get; }
        public IReadOnlyList<string> Items { get; }
        public EquipmentPolicyCondition Condition { get; }
        public EquipmentPolicyRule(string label, params string[] items) : this(label, default, items) { }
        public EquipmentPolicyRule(string label, EquipmentPolicyCondition condition, params string[] items)
        {
            if(string.IsNullOrWhiteSpace(label) || items==null || items.Length==0)throw new ArgumentException("An equipment policy rule needs a label and choices.");
            var ids=new HashSet<string>(StringComparer.Ordinal);
            foreach(var id in items)if(string.IsNullOrWhiteSpace(id) || !ids.Add(id))throw new ArgumentException("Missing or duplicate policy item.");
            Label=label;Condition=condition;Items=Array.AsReadOnly((string[])items.Clone());
        }
    }
    public sealed class EquipmentPolicyDefinition
    {
        public string Id { get; }
        public string Label { get; }
        public double MinimumCondition { get; }
        public IReadOnlyList<EquipmentPolicyRule> Rules { get; }
        private readonly double[] temperatureBoundaries;
        internal bool UsesContext { get; }
        internal int TemperatureBand(double temperature)
        {
            int index = Array.BinarySearch(temperatureBoundaries, temperature);
            return index < 0 ? ~index : index + 1;
        }
        public EquipmentPolicyDefinition(string id,string label,double minimumCondition,params EquipmentPolicyRule[] rules)
        {
            if(string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(label) || !double.IsFinite(minimumCondition) || minimumCondition<0 || minimumCondition>1 || rules==null || rules.Length==0)throw new ArgumentException("Invalid equipment policy.");
            var items=new HashSet<string>(StringComparer.Ordinal);
            var boundaries = new SortedSet<double>();
            foreach(var rule in rules)
            {
                if(rule==null)throw new ArgumentException("Missing equipment policy rule.");
                if (rule.Condition.MinimumTemperature is double min) boundaries.Add(min);
                if (rule.Condition.MaximumTemperature is double max) boundaries.Add(max);
                if (rule.Condition.Duty != EquipmentDuty.Any) UsesContext = true;
                foreach(var item in rule.Items)if(!items.Add(item))throw new ArgumentException("An item belongs to multiple policy rules: "+item);
            }
            if (boundaries.Count != 0) UsesContext = true;
            temperatureBoundaries = new double[boundaries.Count];
            boundaries.CopyTo(temperatureBoundaries);
            Id=id;Label=label;MinimumCondition=minimumCondition;Rules=Array.AsReadOnly((EquipmentPolicyRule[])rules.Clone());
        }
    }
    public readonly struct EquipmentPolicyAssignment
    {
        public string PolicyId { get; }
        public double MinimumCondition { get; }
        public bool ManualOverride { get; }
        public string Status { get; }
        internal EquipmentPolicyAssignment(string policy,double minimum,bool manual,string status)
        {PolicyId=policy;MinimumCondition=minimum;ManualOverride=manual;Status=status;}
    }
    // Supplies location and route cost; inventory remains the authority for the actual claim.
    public interface IEquipmentSupplyRoutes
    {
        (long World,long Position) Revision(string actor);
        bool TryPickupCost(string actor,string container,out long cost);
        bool TryFindStorage(string actor,string item,out string container,out long cost);
        bool TryFindStorage(string actor, ItemInstanceView item, out string container, out long cost) => TryFindStorage(actor, item.Item, out container, out cost);
    }
    [Serializable] public sealed class SavedEquipmentPolicy { public string actor,policy; public double minimum; public bool manual; }
    [Serializable] public sealed class SavedEquipmentReturn
    { public string actor,instance,destination; public long task; }
}
