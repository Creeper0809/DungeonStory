using System;
using System.Collections.Generic;

namespace DungeonStory.World.Inventory
{
    public readonly struct FluidIngredient
    {
        public string Reservoir { get; }
        public string Kind { get; }
        public int Units { get; }
        public FluidIngredient(string reservoir, string kind, int units)
        {
            if (string.IsNullOrWhiteSpace(reservoir) || string.IsNullOrWhiteSpace(kind) || units <= 0)
                throw new ArgumentException("Invalid fluid ingredient.");
            Reservoir = reservoir; Kind = kind; Units = units;
        }
    }

    public readonly struct FluidProduct
    {
        public string Reservoir { get; }
        public string Kind { get; }
        public int Units { get; }
        public string Origin { get; }
        public string Quality { get; }
        public FluidProduct(string reservoir, string kind, int units, string origin = null, string quality = null)
        {
            if (string.IsNullOrWhiteSpace(reservoir) || string.IsNullOrWhiteSpace(kind) || units <= 0 ||
                origin != null && string.IsNullOrWhiteSpace(origin) || quality != null && string.IsNullOrWhiteSpace(quality))
                throw new ArgumentException("Invalid fluid product.");
            Reservoir = reservoir; Kind = kind; Units = units; Origin = origin; Quality = quality;
        }
    }

    // One reservoir contains one fluid kind. A recipe may read and replenish that same kind.
    public sealed class FluidExchange
    {
        public const string PrimaryReservoir = "main";
        public IReadOnlyList<FluidIngredient> Inputs { get; }
        public IReadOnlyList<FluidProduct> Outputs { get; }
        internal readonly Row[] Rows;
        internal readonly int OutputUnits;
        internal readonly struct Row
        {
            internal readonly string Reservoir, InputKind;
            internal readonly int InputUnits;
            internal readonly FluidProduct Output;
            internal Row(string reservoir, string inputKind, int inputUnits, FluidProduct output)
            { Reservoir = reservoir; InputKind = inputKind; InputUnits = inputUnits; Output = output; }
        }
        public FluidExchange(IReadOnlyList<FluidIngredient> inputs, IReadOnlyList<FluidProduct> outputs)
        {
            var incoming = inputs == null ? Array.Empty<FluidIngredient>() : new FluidIngredient[inputs.Count];
            var outgoing = outputs == null ? Array.Empty<FluidProduct>() : new FluidProduct[outputs.Count];
            var indices = new Dictionary<string, int>(StringComparer.Ordinal);
            var rows = new List<Row>(); var outputKeys = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < incoming.Length; i++)
            {
                var row = inputs[i];
                if (string.IsNullOrWhiteSpace(row.Reservoir) || string.IsNullOrWhiteSpace(row.Kind) || row.Units <= 0 || !indices.TryAdd(row.Reservoir, rows.Count))
                    throw new ArgumentException("Invalid or repeated fluid input reservoir.");
                incoming[i] = row; rows.Add(new Row(row.Reservoir, row.Kind, row.Units, default));
            }
            for (int i = 0; i < outgoing.Length; i++)
            {
                var row = outputs[i];
                if (string.IsNullOrWhiteSpace(row.Reservoir) || string.IsNullOrWhiteSpace(row.Kind) || row.Units <= 0 || !outputKeys.Add(row.Reservoir))
                    throw new ArgumentException("Invalid or repeated fluid output reservoir.");
                outgoing[i] = row; OutputUnits = checked(OutputUnits + row.Units);
                if (indices.TryGetValue(row.Reservoir, out int index))
                {
                    var before = rows[index];
                    if (before.InputKind != row.Kind) throw new ArgumentException("A different output fluid needs a separate reservoir.");
                    rows[index] = new Row(row.Reservoir, before.InputKind, before.InputUnits, row);
                }
                else { indices.Add(row.Reservoir, rows.Count); rows.Add(new Row(row.Reservoir, null, 0, row)); }
            }
            if (rows.Count == 0) throw new ArgumentException("Fluid exchange has no inputs or outputs.");
            Rows = rows.ToArray(); Inputs = Array.AsReadOnly(incoming); Outputs = Array.AsReadOnly(outgoing);
        }
    }

    // Lifetime is owned by the same stock ticket as solids, food lots and output space.
    internal sealed class FluidBatchReservation
    {
        private readonly FluidExchange plan;
        private readonly FluidStock[] tanks;
        internal FluidBatchReservation(FluidExchange plan, FluidStock[] tanks) { this.plan = plan; this.tanks = tanks; }
        internal void Settle(bool consume)
        {
            double pollution = 0;
            if (consume)
                for (int i = 0; i < tanks.Length; i++) pollution += tanks[i].OpeningPollution(plan.Rows[i].InputUnits);
            for (int i = 0; i < tanks.Length; i++)
            {
                int units = plan.Rows[i].InputUnits;
                if (units > 0 && !tanks[i].Settle(units, consume)) throw new InvalidOperationException("Lost reserved production fluid input.");
            }
            double remaining = pollution; int remainingUnits = plan.OutputUnits;
            for (int i = 0; i < tanks.Length; i++)
            {
                var row = plan.Rows[i]; var output = row.Output;
                if (output.Units == 0) continue;
                double mass = consume && remainingUnits > 0 ? remaining * ((double)output.Units / remainingUnits) : 0;
                remaining -= mass; remainingUnits -= output.Units;
                tanks[i].SettleProductionOutput(row.InputUnits, output, consume, mass);
            }
        }
    }
}
