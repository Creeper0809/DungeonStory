using System;
using System.Collections.Generic;
using DungeonStory.World.Fire;
using DungeonStory.World.Spatial;
using DungeonStory.World.Construction;

namespace DungeonStory.World.Industry
{
    public readonly struct FacilityDurabilityMaterial
    {
        public string ItemId { get; }
        public int Units { get; }
        public int PointsPerUnit { get; }
        public int Contribution { get; }
        internal FacilityDurabilityMaterial(string itemId, int units, int pointsPerUnit, int contribution)
        { ItemId = itemId; Units = units; PointsPerUnit = pointsPerUnit; Contribution = contribution; }
    }

    public sealed class FacilityDurabilityCalculation
    {
        public int BaseCapacity { get; }
        public IReadOnlyList<FacilityDurabilityMaterial> Materials { get; }
        public int Capacity { get; }
        internal FacilityDurabilityCalculation(int baseCapacity, List<FacilityDurabilityMaterial> materials, int capacity)
        { BaseCapacity = baseCapacity; Materials = Array.AsReadOnly(materials.ToArray()); Capacity = capacity; }
    }

    public sealed class FacilityDurabilityDefinition
    {
        public FacilityDurabilityCalculation MaterialCalculation { get; }
        public double Capacity { get; }
        public double FireDamagePerFuel { get; }
        public BuildSpecification Repair { get; }
        public double DemolitionSeconds { get; }
        internal bool FromMaterials { get; }
        public bool UsesMaterialFuel { get; }

        internal FacilityDurabilityDefinition(int capacity, bool addedFuel, FacilityDurabilityCalculation calculation = null) : this(capacity, 1d)
        {
            MaterialCalculation = calculation;
            FromMaterials = true;
            UsesMaterialFuel = addedFuel;
        }

        public FacilityDurabilityDefinition(double capacity, double fireDamagePerFuel, BuildSpecification repair = null, double demolitionSeconds = 1)
        {
            if (!double.IsFinite(capacity) || capacity <= 0 || !double.IsFinite(fireDamagePerFuel) || fireDamagePerFuel < 0 ||
                !double.IsFinite(demolitionSeconds) || demolitionSeconds <= 0)
                throw new ArgumentException("Invalid facility durability.");
            Capacity = capacity; FireDamagePerFuel = fireDamagePerFuel; Repair = repair; DemolitionSeconds = demolitionSeconds;
        }
    }

    internal sealed class FacilityIntegrity
    {
        private readonly FacilityDurabilityDefinition definition;
        internal double Remaining { get; private set; }
        internal bool Ruined => Remaining == 0;
        internal bool AutomaticRepair { get; private set; }
        internal int RepairPriority { get; private set; } = 3;
        internal FacilityIntegrity(FacilityDurabilityDefinition definition)
        { this.definition = definition; Remaining = definition.Capacity; }
        internal bool Damage(double amount)
        {
            if (!double.IsFinite(amount) || amount <= 0 || Ruined) return false;
            Remaining = Math.Max(0, Remaining - amount); return true;
        }
        internal bool Repair(double points)
        {
            if (Ruined || !double.IsFinite(points) || points <= 0 || Remaining == definition.Capacity) return false;
            Remaining = Math.Min(definition.Capacity, Remaining + points); return true;
        }
        internal bool Reconstruct()
        {
            if (!Ruined) return false;
            Remaining = definition.Capacity; return true;
        }
        internal void ConfigureRepair(bool automatic, int priority)
        {
            if (priority < 1 || priority > 4) throw new ArgumentOutOfRangeException(nameof(priority));
            AutomaticRepair = automatic; RepairPriority = priority;
        }
        internal void Restore(double remaining)
        {
            if (!double.IsFinite(remaining) || remaining < 0 || remaining > definition.Capacity)
                throw new ArgumentException("Invalid saved facility durability.");
            Remaining = remaining;
        }
    }

    public sealed class FacilitySprinklerDefinition
    {
        public string Fluid { get; }
        public int Width { get; }
        public int Height { get; }
        public int Units { get; }
        public double Period { get; }
        public FacilitySprinklerDefinition(string fluid, int width, int height, int units, double period)
        {
            if (string.IsNullOrWhiteSpace(fluid) || width < 1 || height < 1 || units < 1 || !double.IsFinite(period) || period < .1)
                throw new ArgumentException("Invalid sprinkler definition (minimum pulse period: 0.1 game seconds).");
            Fluid = fluid; Width = width; Height = height; Units = units; Period = period;
        }
        internal bool Covers(CellCoord origin, CellCoord target) =>
            (long)target.X >= (long)origin.X - (Width - 1) / 2 && (long)target.X <= (long)origin.X + Width / 2 &&
            (long)target.Y >= (long)origin.Y - (Height - 1) / 2 && (long)target.Y <= (long)origin.Y + Height / 2;
    }

    internal sealed class FacilitySprinkler
    {
        private readonly FacilityNode node;
        private readonly FacilitySprinklerDefinition definition;
        private readonly Func<bool> suppress;
        private IFireResponse response;
        private FireView target;
        private CellCoord lastTarget;
        private double elapsed, lastPulse = double.NegativeInfinity;
        internal CellCoord? SprayTarget => node.SystemSeconds - lastPulse < .25 ? lastTarget : (CellCoord?)null;
        internal FacilitySprinkler(FacilityNode node, FacilitySprinklerDefinition definition)
        { this.node = node; this.definition = definition; suppress = () => response.TrySuppress(target.Id, target.Generation, definition.Units); }
        internal void Advance(double seconds, IFireQuery fires, IFireResponse response, Func<CellCoord, CellCoord, bool> sameRoom, bool newIncident)
        {
            if (newIncident) elapsed = 0;
            if (!node.Operational || node.WorkPowerFraction < 1) { elapsed = 0; return; }
            elapsed += seconds;
            while (elapsed + 1e-10 >= definition.Period && fires.BurningCount > 0)
            {
                target = default; long nearest = long.MaxValue;
                for (int i = 0; i < fires.BurningCount; i++)
                {
                    var candidate = fires.ReadBurningAt(i);
                    if (!definition.Covers(node.Cell, candidate.Cell) || !sameRoom(node.Cell, candidate.Cell)) continue;
                    long distance = Math.Abs((long)node.Cell.X - candidate.Cell.X) + Math.Abs((long)node.Cell.Y - candidate.Cell.Y);
                    if (distance < nearest) { nearest = distance; target = candidate; }
                }
                if (target.Id == null) { elapsed = 0; return; }
                this.response = response;
                if (!node.TryDrainFluidIf(definition.Fluid, definition.Units, suppress)) { elapsed = 0; return; }
                elapsed = Math.Max(0, elapsed - definition.Period); lastPulse = node.SystemSeconds; lastTarget = target.Cell;
            }
        }
    }
}
