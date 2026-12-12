using System;
using System.Collections.Generic;

namespace DungeonStory.World.Inventory
{
    public readonly struct FluidLot
    {
        public string Origin { get; }
        public string Quality { get; }
        public int Units { get; }
        public double PollutionMass { get; }
        public FluidLot(string origin, string quality, int units, double pollutionMass = 0)
        {
            if (double.IsNaN(pollutionMass) || double.IsInfinity(pollutionMass) || pollutionMass < 0 || units <= 0 && pollutionMass != 0)
                throw new ArgumentOutOfRangeException(nameof(pollutionMass));
            Origin = origin; Quality = quality; Units = units; PollutionMass = pollutionMass;
        }
        internal bool SameAs(FluidLot other) => Origin == other.Origin && Quality == other.Quality;
        internal FluidLot WithUnits(int units) => new FluidLot(Origin, Quality, units, Units > 0 ? PollutionMass * ((double)units / Units) : 0);
    }

    public readonly struct FluidLotSnapshot
    {
        private readonly FluidLot first;
        private readonly FluidLot[] rest;
        internal FluidLotSnapshot(FluidLot first, FluidLot[] rest)
        { this.first = first; this.rest = rest; }
        public int Count => first.Units == 0 ? 0 : 1 + (rest?.Length ?? 0);
        public FluidLot this[int index] => index == 0 && first.Units > 0 ? first :
            (uint)(index - 1) < (uint)(rest?.Length ?? 0) ? rest[index - 1] : throw new ArgumentOutOfRangeException(nameof(index));
    }

    public sealed class FluidIntake
    {
        private readonly HashSet<string> kinds, origins, qualities;
        private readonly double maximumPollutionConcentration;
        public FluidIntake(IEnumerable<string> kinds, IEnumerable<string> origins, IEnumerable<string> qualities, double maximumPollutionConcentration = double.PositiveInfinity)
        {
            if (double.IsNaN(maximumPollutionConcentration) || maximumPollutionConcentration < 0) throw new ArgumentOutOfRangeException(nameof(maximumPollutionConcentration));
            this.maximumPollutionConcentration = maximumPollutionConcentration;
            this.kinds = new HashSet<string>(kinds, StringComparer.Ordinal);
            this.origins = new HashSet<string>(origins, StringComparer.Ordinal);
            this.qualities = new HashSet<string>(qualities, StringComparer.Ordinal);
        }
        public bool AllowsKind(string kind) => kinds.Count == 0 || kinds.Contains(kind);
        internal bool Allows(string kind, FluidLot lot) =>
            lot.PollutionMass <= maximumPollutionConcentration * lot.Units && AllowsKind(kind) && (origins.Count == 0 || origins.Contains(lot.Origin))
            && (qualities.Count == 0 || qualities.Contains(lot.Quality));
    }

    public sealed class FluidStock
    {
        private readonly int capacity;
        private readonly string requiredKind;
        private readonly Predicate<string> acceptsKind;
        private readonly FluidIntake intake;
        private FluidLot first;
        // The common single-lot case only touches the inline record. Retain a list when distinct lots share a tank.
        private List<FluidLot> additional;
        private int start;
        private FluidLot[] publishedTail;
        public string Kind { get; private set; }
        public int Units { get; private set; }
        private int reserved;
        private int reservedGrowth, outputReservations, reservedOutputUnits;
        private string reservedOutputKind;
        public int AvailableSpace => capacity - Units - reservedGrowth;
        internal int PossibleProduction(string inputKind, int inputUnits, FluidProduct output)
        {
            if (committingPollutionDrain || treatment != null || inputUnits > 0 && Kind != inputKind ||
                output.Units > 0 && !CanProduce(output.Kind)) return 0;
            int possible = inputUnits == 0 ? int.MaxValue : Available(inputKind) / inputUnits;
            int growth = output.Units - inputUnits;
            return growth > 0 ? Math.Min(possible, AvailableSpace / growth) : possible;
        }
        private bool CanProduce(string kind) => (Kind == null || Kind == kind) &&
            (reservedOutputKind == null || reservedOutputKind == kind) && (requiredKind == null || requiredKind == kind) &&
            (acceptsKind == null || acceptsKind(kind)) && (intake == null || intake.AllowsKind(kind));
        internal bool HoldProduction(string inputKind, int inputUnits, FluidProduct output)
        {
            if (PossibleProduction(inputKind, inputUnits, output) == 0) return false;
            if (inputUnits > 0 && !Hold(inputKind, inputUnits)) return false;
            if (output.Units > 0)
            {
                reservedGrowth += Math.Max(0, output.Units - inputUnits);
                reservedOutputUnits += output.Units;
                reservedOutputKind = output.Kind; outputReservations++;
            }
            return true;
        }
        internal void SettleProductionOutput(int inputUnits, FluidProduct output, bool consume, double pollution)
        {
            int growth = Math.Max(0, output.Units - inputUnits);
            if (outputReservations <= 0 || reservedOutputKind != output.Kind || growth > reservedGrowth)
                throw new InvalidOperationException("Lost reserved fluid output space.");
            reservedGrowth -= growth;
            reservedOutputUnits -= output.Units;
            if (--outputReservations == 0) reservedOutputKind = null;
            if (consume)
            {
                if (output.Units > capacity - Units || !CanProduce(output.Kind)) throw new InvalidOperationException("Reserved fluid output no longer fits.");
                Append(output.Kind, new FluidLot(output.Origin, output.Quality, output.Units, pollution));
            }
        }
        internal int IncomingProduction(string kind) => reservedOutputKind == kind ? reservedOutputUnits : 0;
        private bool committingPollutionDrain;
        private FluidTreatment treatment;
        private readonly double pollutionCapacity;
        private double reservedCapturedPollution;
        public double CapturedPollutionMass { get; private set; }
        public int Available(string kind) => treatment == null && Kind == kind ? Units - reserved : 0;
        internal bool Hold(string kind, int units)
        {
            if (committingPollutionDrain || treatment != null || units <= 0 || units > Available(kind)) return false;
            reserved += units;
            return true;
        }
        internal bool Settle(int units, bool consume)
        {
            if (units <= 0 || units > reserved) return false;
            reserved -= units;
            if (consume && !TryDrain(Kind, units)) throw new InvalidOperationException("Missing reserved fluid.");
            return true;
        }
        internal double OpeningPollution(int units)
        {
            if (units <= 0 || units > Units) return 0;
            double mass = first.WithUnits(Math.Min(units, first.Units)).PollutionMass;
            int remaining = units - Math.Min(units, first.Units);
            for (int i = start; remaining > 0; i++)
            {
                var lot = additional[i]; int take = Math.Min(remaining, lot.Units);
                mass += lot.WithUnits(take).PollutionMass; remaining -= take;
            }
            return mass;
        }
        internal bool CanTreat(string kind, int units, FluidTreatment change) => change != null &&
            (change.Buffered ? units == 0 && change.PollutionMass <= CapturedPollutionMass - reservedCapturedPollution :
            reserved == 0 && units > 0 && units <= Available(kind) && OpeningPollution(units) >= change.PollutionMass);
        internal bool HoldTreatment(string kind, int units, FluidTreatment change)
        {
            if (!CanTreat(kind, units, change)) return false;
            if (change.Buffered) { reservedCapturedPollution += change.PollutionMass; return true; }
            if (!Hold(kind, units)) return false;
            treatment = change; return true;
        }
        internal bool SettleTreatment(int units, bool consume, FluidTreatment expected = null)
        {
            if (expected?.Buffered == true)
            {
                if (units != 0 || expected.PollutionMass > reservedCapturedPollution) return false;
                reservedCapturedPollution -= expected.PollutionMass;
                if (consume) CapturedPollutionMass -= expected.PollutionMass;
                return true;
            }
            var change = treatment;
            if (change == null || reserved != units) return false;
            treatment = null;
            if (!consume) return Settle(units, false);
            string kind = Kind;
            double removal = change.PollutionMass;
            var settled = new List<FluidLot>();
            int remaining = units, index = start - 1;
            while (remaining > 0)
            {
                var lot = index < start ? first : additional[index];
                int take = Math.Min(remaining, lot.Units);
                var portion = lot.WithUnits(take);
                double captured = Math.Min(removal, portion.PollutionMass);
                removal -= captured;
                settled.Add(new FluidLot(portion.Origin, change.OutputQuality ?? portion.Quality, take, portion.PollutionMass - captured));
                remaining -= take; index++;
            }
            if (removal > 0 || !Settle(units, true)) throw new InvalidOperationException("Lost treatment water or pollution.");
            // The same held volume returns to its tank; preserve source lots and require no additional space.
            foreach (var lot in settled) Append(kind, lot);
            return true;
        }
        public FluidStock(int capacity, string requiredKind = null, FluidIntake intake = null, Predicate<string> acceptsKind = null, double pollutionCapacity = 0)
        {
            if (!double.IsFinite(pollutionCapacity) || pollutionCapacity < 0) throw new ArgumentOutOfRangeException(nameof(pollutionCapacity));
            this.pollutionCapacity = pollutionCapacity;
            if (capacity < 0) throw new ArgumentOutOfRangeException(nameof(capacity));
            if (requiredKind != null && string.IsNullOrWhiteSpace(requiredKind))
                throw new ArgumentException("Invalid fluid kind.", nameof(requiredKind));
            this.capacity = capacity;
            this.requiredKind = requiredKind;
            this.acceptsKind = acceptsKind;
            this.intake = intake;
        }

        public bool TryRestoreCapturedPollution(double mass)
        {
            if (!double.IsFinite(mass) || mass < 0 || mass > pollutionCapacity || CapturedPollutionMass != 0 || reservedCapturedPollution != 0) return false;
            CapturedPollutionMass = mass; return true;
        }
        public bool TryRestoreContents(string kind, IReadOnlyList<FluidLot> lots)
        {
            if (lots == null || Units != 0 || reserved != 0 || outputReservations != 0 || treatment != null || committingPollutionDrain) return false;
            if (lots.Count == 0) return string.IsNullOrEmpty(kind);
            if (string.IsNullOrWhiteSpace(kind) || !CanProduce(kind)) return false;
            long total = 0;
            foreach (var lot in lots)
            {
                if (lot.Units <= 0 || lot.Origin != null && string.IsNullOrWhiteSpace(lot.Origin) || lot.Quality != null && string.IsNullOrWhiteSpace(lot.Quality)) return false;
                total += lot.Units;
            }
            if (total > capacity) return false;
            foreach (var lot in lots) Append(kind, lot);
            return true;
        }
        public bool TryCapturePollution(int units, string outputQuality)
        {
            if (committingPollutionDrain || treatment != null || reserved != 0 || units <= 0 || units > Units ||
                string.IsNullOrWhiteSpace(outputQuality) || CapturedPollutionMass >= pollutionCapacity || OpeningPollution(units) <= 0) return false;
            double room = pollutionCapacity - CapturedPollutionMass, captured = 0;
            int remaining = units, index = start - 1;
            var settled = new List<FluidLot>();
            while (remaining > 0)
            {
                var lot = index < start ? first : additional[index];
                int take = Math.Min(remaining, lot.Units);
                var portion = lot.WithUnits(take);
                double mass = Math.Min(Math.Max(0, room - captured), portion.PollutionMass);
                captured += mass;
                settled.Add(new FluidLot(portion.Origin, outputQuality, take, portion.PollutionMass - mass));
                remaining -= take; index++;
            }
            string kind = Kind;
            if (!TryDrain(kind, units)) throw new InvalidOperationException("Lost purification water.");
            foreach (var lot in settled) Append(kind, lot);
            CapturedPollutionMass += captured;
            return true;
        }

        public FluidLotSnapshot Snapshot()
        {
            if (additional != null && additional.Count > start && publishedTail == null)
            {
                publishedTail = new FluidLot[additional.Count - start];
                additional.CopyTo(start, publishedTail, 0, publishedTail.Length);
            }
            return new FluidLotSnapshot(first, publishedTail);
        }

        public bool TryFill(string kind, FluidLot lot)
        {
            if (!CanFill(kind, lot)) return false;
            Append(kind, lot);
            return true;
        }

        public bool CanFill(string kind, FluidLot lot) =>
            !committingPollutionDrain && treatment == null && !string.IsNullOrWhiteSpace(kind) && lot.Units > 0 && lot.Units <= AvailableSpace &&
            (lot.Origin == null || !string.IsNullOrWhiteSpace(lot.Origin)) &&
            (lot.Quality == null || !string.IsNullOrWhiteSpace(lot.Quality)) && Accepts(kind, lot);

        public bool TryReadDrainPollution(string kind, int units, out double mass)
        {
            mass = 0;
            if (committingPollutionDrain || units <= 0 || units > Available(kind)) return false;
            mass = OpeningPollution(units);
            return true;
        }

        private bool Accepts(string kind, FluidLot lot) =>
            (Kind == null || Kind == kind) && (reservedOutputKind == null || reservedOutputKind == kind) && (requiredKind == null || requiredKind == kind) &&
            (acceptsKind == null || acceptsKind(kind)) && (intake == null || intake.Allows(kind, lot));

        private void Append(string kind, FluidLot lot)
        {
            if (Units == 0) first = lot;
            else if ((additional == null || additional.Count == 0) && first.SameAs(lot))
                first = new FluidLot(first.Origin, first.Quality, first.Units + lot.Units, first.PollutionMass + lot.PollutionMass);
            else
            {
                additional ??= new List<FluidLot>();
                int last = additional.Count - 1;
                if (last >= start && additional[last].SameAs(lot))
                    additional[last] = new FluidLot(lot.Origin, lot.Quality, additional[last].Units + lot.Units, additional[last].PollutionMass + lot.PollutionMass);
                else additional.Add(lot);
                publishedTail = null;
            }
            Units += lot.Units;
            Kind = kind;
        }

        public bool TryDrainIf(string kind, int units, Func<bool> commit)
        {
            if (commit == null || !Hold(kind, units)) return false;
            bool consume = false;
            try
            {
                consume = commit();
                return consume;
            }
            finally
            {
                if (!Settle(units, consume)) throw new InvalidOperationException("Lost conditional fluid hold.");
            }
        }

        public bool TryDrainIf(string kind, int units, Func<double, bool> commit)
        {
            if (commit == null || !Hold(kind, units)) return false;
            bool consume = false;
            try
            {
                double mass = OpeningPollution(units);
                committingPollutionDrain = true;
                consume = commit(mass);
                return consume;
            }
            finally
            {
                committingPollutionDrain = false;
                if (!Settle(units, consume)) throw new InvalidOperationException("Lost conditional fluid hold.");
            }
        }

        public bool TryDrain(string kind, int units)
        {
            if (committingPollutionDrain || treatment != null || units <= 0 || units > Units - reserved || Kind != kind) return false;
            while (units > 0)
            {
                int take = Math.Min(units, first.Units);
                RemoveFirst(take);
                units -= take;
            }
            return true;
        }

        // Only accepted opening stock can move. A rejected lot remains at the head of the pipe.
        public bool TransferTo(FluidStock receiver, int units, double maximumPollutionConcentration = double.PositiveInfinity) =>
            TransferTo(receiver, units, out _, out _, maximumPollutionConcentration);
        public bool TransferTo(FluidStock receiver, int units, out int transferredUnits, out double transferredPollutionMass,
            double maximumPollutionConcentration = double.PositiveInfinity)
        {
            transferredUnits = 0; transferredPollutionMass = 0;
            if (double.IsNaN(maximumPollutionConcentration) || maximumPollutionConcentration < 0) return false;
            if (reserved > 0) units = Math.Min(units, Units - reserved);
            if (committingPollutionDrain || treatment != null || receiver == null || receiver.committingPollutionDrain || receiver.treatment != null || treatment != null || ReferenceEquals(this, receiver) || units <= 0 || units > Units ||
                units > receiver.AvailableSpace) return false;
            int remaining = units;
            while (remaining > 0 && receiver.Accepts(Kind, first) && first.PollutionMass <= maximumPollutionConcentration * first.Units)
            {
                int take = Math.Min(first.Units, remaining);
                var portion = first.WithUnits(take);
                receiver.Append(Kind, portion);
                transferredUnits += take; transferredPollutionMass += portion.PollutionMass;
                RemoveFirst(take);
                remaining -= take;
            }
            return remaining < units;
        }

        private void RemoveFirst(int take)
        {
            Units -= take;
            first = first.WithUnits(first.Units - take);
            if (first.Units > 0) return;
            if (Units == 0)
            {
                first = default; Kind = null; return;
            }
            first = additional[start++];
            publishedTail = null;
            if (start == additional.Count) { additional.Clear(); start = 0; }
            else if (start >= 64 && start >= additional.Count / 2) { additional.RemoveRange(0, start); start = 0; }
        }
    }
}
