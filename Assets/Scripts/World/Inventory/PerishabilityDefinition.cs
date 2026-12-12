using System;

namespace DungeonStory.World.Inventory
{
    public readonly struct TemperatureAgeRate
    {
        public double Temperature { get; }
        public double Rate { get; }
        public TemperatureAgeRate(double temperature, double rate)
        {
            if (!double.IsFinite(temperature) || !double.IsFinite(rate) || rate < 0)
                throw new ArgumentException("Invalid temperature ageing rate.");
            Temperature = temperature; Rate = rate;
        }
    }

    // Immutable, engine-independent content. Runtime ages belong to the physical inventory.
    public sealed class PerishabilityDefinition
    {
        private readonly TemperatureAgeRate[] rates;
        public string Id { get; }
        public double Lifetime { get; }
        public PerishabilityDefinition(string id, double lifetime, params TemperatureAgeRate[] rates)
        {
            if (string.IsNullOrWhiteSpace(id) || !double.IsFinite(lifetime) || lifetime <= 0 || rates == null || rates.Length == 0)
                throw new ArgumentException("A preservation profile needs an identity, positive lifetime and temperature rates.");
            for (int i = 0; i < rates.Length; i++)
                if (!double.IsFinite(rates[i].Temperature) || !double.IsFinite(rates[i].Rate) || rates[i].Rate < 0 ||
                    i > 0 && rates[i].Temperature <= rates[i - 1].Temperature)
                    throw new ArgumentException("Preservation temperatures must be strictly increasing with finite nonnegative rates.");
            Id = id; Lifetime = lifetime; this.rates = (TemperatureAgeRate[])rates.Clone();
        }
        public double RateAt(double temperature)
        {
            if (!double.IsFinite(temperature)) throw new ArgumentOutOfRangeException(nameof(temperature));
            if (temperature <= rates[0].Temperature) return rates[0].Rate;
            for (int i = 1; i < rates.Length; i++)
            {
                var right = rates[i];
                if (temperature > right.Temperature) continue;
                var left = rates[i - 1];
                return left.Rate + (right.Rate - left.Rate) * ((temperature - left.Temperature) / (right.Temperature - left.Temperature));
            }
            return rates[rates.Length - 1].Rate;
        }
    }

    public enum StockUse { Usable, Disposal }
    public enum StockReservationState { Closed, Held, Expired }

    public readonly struct StockLotSnapshot
    {
        public long Id { get; }
        public string Item { get; }
        public int Units { get; }
        public int ReservedUnits { get; }
        public bool Spoiled { get; }
        public double RemainingFraction { get; }
        public double RemainingSeconds { get; }
        internal StockLotSnapshot(long id, string item, int units, int reserved, bool spoiled, double fraction, double seconds)
        { Id = id; Item = item; Units = units; ReservedUnits = reserved; Spoiled = spoiled; RemainingFraction = fraction; RemainingSeconds = seconds; }
    }
}
