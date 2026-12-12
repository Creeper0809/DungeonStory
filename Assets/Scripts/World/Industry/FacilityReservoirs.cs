using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using DungeonStory.World.Inventory;

namespace DungeonStory.World.Industry
{
    internal sealed class FacilityReservoirDefinition
    {
        internal readonly string Key, Label;
        internal readonly int Capacity, Inputs, Outputs;
        internal readonly FluidIntake Intake;
        internal FacilityReservoirDefinition(string key, string label, int capacity, int inputs, int outputs, FluidIntake intake)
        {
            if (string.IsNullOrWhiteSpace(key) || key == FluidExchange.PrimaryReservoir || string.IsNullOrWhiteSpace(label) ||
                capacity <= 0 || ((inputs | outputs) & ~15) != 0) throw new ArgumentException("Invalid named fluid reservoir.");
            Key = key; Label = label; Capacity = capacity; Inputs = inputs; Outputs = outputs; Intake = intake;
        }
    }

    public readonly struct FluidReservoirView
    {
        public string Key { get; }
        public string Label { get; }
        public int Capacity { get; }
        public string Kind { get; }
        public int Units { get; }
        public int AvailableSpace { get; }
        public FluidLotSnapshot Lots { get; }
        internal FluidReservoirView(FacilityReservoirDefinition definition, FluidStock stock)
        { Key = definition.Key; Label = definition.Label; Capacity = definition.Capacity; Kind = stock.Kind; Units = stock.Units; AvailableSpace = stock.AvailableSpace; Lots = stock.Snapshot(); }
    }

    // Each tank has independent homogeneous stock and explicit local inlet/outlet ownership.
    internal sealed class FacilityReservoirs
    {
        private readonly IReadOnlyList<FacilityReservoirDefinition> definitions;
        private readonly Dictionary<string, FluidStock> named = new(StringComparer.Ordinal);
        private readonly Dictionary<FluidStock, int> flowRemaining = new();
        private readonly FluidStock[] inputs = new FluidStock[4], outputs = new FluidStock[4];
        internal FluidStock Primary { get; }
        internal IReadOnlyDictionary<string, FluidStock> Named { get; }
        internal FacilityReservoirs(FacilityDefinition definition)
        {
            definitions = definition.AdditionalReservoirs; Primary = definition.CreateTank();
            if (Primary != null) flowRemaining.Add(Primary, 0);
            Assign(Primary, definition.PrimaryFluidInputs, definition.PrimaryFluidOutputs);
            foreach (var row in definitions)
            {
                var stock = new FluidStock(row.Capacity, intake: row.Intake);
                named.Add(row.Key, stock); Assign(stock, row.Inputs, row.Outputs);
                flowRemaining.Add(stock, 0);
            }
            Named = new ReadOnlyDictionary<string, FluidStock>(named);
        }
        private void Assign(FluidStock stock, int inMask, int outMask)
        {
            if (stock == null) return;
            for (int side = 0; side < 4; side++)
            {
                if ((inMask & (1 << side)) != 0) inputs[side] = stock;
                if ((outMask & (1 << side)) != 0) outputs[side] = stock;
            }
        }
        internal FluidStock Input(int side) => inputs[side];
        internal FluidStock Output(int side) => outputs[side];
        internal void BeginFlow()
        {
            if (Primary != null) flowRemaining[Primary] = Primary.Units;
            foreach (var stock in named.Values) flowRemaining[stock] = stock.Units;
        }
        internal int FlowAvailable(int side) => outputs[side] is { } stock ? flowRemaining[stock] : 0;
        internal void Offered(int side, int units) => flowRemaining[outputs[side]] -= units;
        internal bool TryGet(string key, out FluidStock stock)
        {
            if (key == FluidExchange.PrimaryReservoir) { stock = Primary; return stock != null; }
            return named.TryGetValue(key ?? "", out stock);
        }
        internal int TotalUnits
        {
            get { int total = Primary?.Units ?? 0; foreach (var row in named.Values) total = checked(total + row.Units); return total; }
        }
        internal bool HasContents
        {
            get
            {
                if ((Primary?.Units ?? 0) > 0 || (Primary?.CapturedPollutionMass ?? 0) > 0) return true;
                foreach (var stock in named.Values) if (stock.Units > 0 || stock.CapturedPollutionMass > 0) return true;
                return false;
            }
        }
        internal IReadOnlyList<FluidReservoirView> Snapshot()
        {
            if (definitions.Count == 0) return Array.Empty<FluidReservoirView>();
            var rows = new FluidReservoirView[definitions.Count];
            for (int i = 0; i < rows.Length; i++) rows[i] = new FluidReservoirView(definitions[i], named[definitions[i].Key]);
            return Array.AsReadOnly(rows);
        }
    }
}
