using System;
using System.Collections.Generic;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Environment
{
    //////////////////////////////
    // 타입 정의 영역
    //////////////////////////////
    public static class EnvironmentChannels
    {
        public const string Flame = "flame";
        public const string Temperature = "temperature", Light = "light", Smoke = "gas.smoke", ToxicGas = "gas.toxic", Ventilation = "gas.ventilation", AirQuality = "air.quality";
    }
    public readonly struct EnvironmentSample
    {
        public float Temperature { get; }
        public float AirQuality { get; }
        public float Light { get; }
        internal EnvironmentSample(float temperature, float airQuality, float light)
        { Temperature = temperature; AirQuality = airQuality; Light = light; }
    }
    // An already produced amount, independent of the duration of the next environment step.
    public readonly struct EnvironmentEmission
    {
        public string Channel { get; }
        public CellCoord Cell { get; }
        public float Amount { get; }
        public EnvironmentEmission(string channel, CellCoord cell, float amount)
        {
            if (string.IsNullOrWhiteSpace(channel) || !EnvironmentSource.Finite(amount) || amount < 0)
                throw new ArgumentException("Invalid environment emission.");
            Channel = channel; Cell = cell; Amount = amount;
        }
    }

    public interface IEnvironmentEmissionSink
    {
        void Deposit(ReadOnlySpan<EnvironmentEmission> emissions);
    }

    // Only environment-owned modules can accept amounts into their unpublished step buffers.
    internal interface IEnvironmentEmissionReceiver
    {
        bool AcceptsEmission(string channel, CellCoord cell);
        void AccumulateEmission(string channel, CellCoord cell, float amount);
    }

    public readonly struct EnvironmentSource
    {
        // Null denotes a manually placed or legacy output. Facility IDs are stable across saves.
        public string ProducerId { get; }
        public CellCoord Cell { get; }
        public string Channel { get; }
        public float Value { get; }
        public int Radius { get; }
        public EnvironmentSource(CellCoord cell, string channel, float value, int radius = 0, string producerId = null)
        {
            if (string.IsNullOrWhiteSpace(channel) || !Finite(value) || radius < 0) throw new ArgumentException("Invalid environment source.");
            if (producerId != null && string.IsNullOrWhiteSpace(producerId)) throw new ArgumentException("Invalid producer ID.", nameof(producerId));
            Cell = cell; Channel = channel; Value = value; Radius = radius; ProducerId = producerId;
        }
        internal static bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
    }
    public readonly struct OutdoorGas
    {
        public string Channel { get; }
        public float Concentration { get; }

        public OutdoorGas(string channel, float concentration)
        {
            if (string.IsNullOrWhiteSpace(channel) || !EnvironmentSource.Finite(concentration)
                || concentration < 0 || concentration > 100)
                throw new ArgumentException("Invalid outdoor gas concentration.");
            Channel = channel;
            Concentration = concentration;
        }
    }
    public sealed class EnvironmentStepInputs
    {
        private readonly EnvironmentSource[] sources;
        public float OutdoorTemperature { get; }
        public float OutdoorLight { get; }
        public IReadOnlyList<OutdoorGas> OutdoorGases { get; }
        public EnvironmentStepInputs WithSources(IReadOnlyList<EnvironmentSource> replacement)
            => new EnvironmentStepInputs(this, replacement);
        public EnvironmentStepInputs WithOutdoorClimate(float temperature, float light)
        {
            if (!EnvironmentChannelDefinition.Temperature.Contains(temperature) || !EnvironmentSource.Finite(light) || light < 0 || light > 100)
                throw new ArgumentOutOfRangeException(nameof(temperature));
            return temperature == OutdoorTemperature && light == OutdoorLight ? this : new EnvironmentStepInputs(this, temperature, light);
        }
        public EnvironmentStepInputs WithOutdoorClimate(float temperature, float light, IReadOnlyList<OutdoorGas> gases)
        {
            if (!EnvironmentChannelDefinition.Temperature.Contains(temperature) || !EnvironmentSource.Finite(light) || light < 0 || light > 100)
                throw new ArgumentOutOfRangeException(nameof(temperature));
            if (ReferenceEquals(gases, OutdoorGases)) return WithOutdoorClimate(temperature, light);
            return new EnvironmentStepInputs(this, temperature, light, gases);
        }
        public int SourceCount => sources.Length;
        public EnvironmentSource GetSource(int index) => sources[index];
        public EnvironmentStepInputs(float outdoorTemperature, float outdoorLight, IReadOnlyList<EnvironmentSource> sources = null,
            IReadOnlyList<OutdoorGas> outdoorGases = null)
        {
            if (!EnvironmentChannelDefinition.Temperature.Contains(outdoorTemperature)
                || !EnvironmentSource.Finite(outdoorLight) || outdoorLight < 0 || outdoorLight > 100) throw new ArgumentOutOfRangeException(nameof(outdoorTemperature));
            OutdoorTemperature = outdoorTemperature; OutdoorLight = outdoorLight;
            if (outdoorGases == null || outdoorGases.Count == 0) OutdoorGases = Array.Empty<OutdoorGas>();
            else
            {
                int count = outdoorGases.Count;
                var copy = new List<OutdoorGas>(count);
                var seen = new HashSet<string>(StringComparer.Ordinal);
                for (int i = 0; i < count; i++)
                {
                    var entry = outdoorGases[i];
                    if (entry.Channel == null || !seen.Add(entry.Channel))
                        throw new ArgumentException("Missing or duplicate outdoor gas channel.", nameof(outdoorGases));
                    copy.Add(entry);
                }
                OutdoorGases = copy.AsReadOnly();
            }
            this.sources = CopySources(sources);
        }
        private EnvironmentStepInputs(EnvironmentStepInputs previous, IReadOnlyList<EnvironmentSource> replacement)
        {
            OutdoorTemperature = previous.OutdoorTemperature;
            OutdoorLight = previous.OutdoorLight;
            OutdoorGases = previous.OutdoorGases;
            sources = CopySources(replacement);
        }
        private EnvironmentStepInputs(EnvironmentStepInputs previous, float temperature, float light)
        {
            OutdoorTemperature = temperature; OutdoorLight = light;
            OutdoorGases = previous.OutdoorGases; sources = previous.sources;
        }
        private EnvironmentStepInputs(EnvironmentStepInputs previous, float temperature, float light, IReadOnlyList<OutdoorGas> gases)
        {
            OutdoorTemperature = temperature; OutdoorLight = light; sources = previous.sources;
            if (gases == null) throw new ArgumentNullException(nameof(gases));
            var copy = new List<OutdoorGas>(gases.Count);
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var gas in gases)
            {
                if (gas.Channel == null || !seen.Add(gas.Channel)) throw new ArgumentException("Missing or duplicate outdoor gas channel.");
                copy.Add(gas);
            }
            OutdoorGases = copy.AsReadOnly();
        }
        private static EnvironmentSource[] CopySources(IReadOnlyList<EnvironmentSource> sources)
        {
            if (sources == null || sources.Count == 0) return Array.Empty<EnvironmentSource>();
            var copy = new EnvironmentSource[sources.Count];
            for (int i = 0; i < copy.Length; i++) copy[i] = sources[i];
            return copy;
        }
    }
    // Optional bulk lookup. Read immediately, in row-major grid order; blocked cells have value zero.
    public interface ICellFieldReader
    {
        bool TryGetCellValues(string channel, out ReadOnlySpan<float> values);
    }

    // Optional gas queries. Species membership excludes derived air-quality and ventilation channels.
    public interface IGasFieldReader
    {
        IReadOnlyList<GasDefinition> Definitions { get; }
        bool HasSpecies(string channel);
        int GetActiveCellCount(string channel);
    }

    internal interface IEnvironmentConsumable
    {
        bool CanConsume(string channel, CellCoord cell, float amount);
        void Consume(string channel, CellCoord cell, float amount);
    }

    public delegate IEnvironmentModule EnvironmentModuleFactory(EnvironmentModuleContext context);

    public readonly struct EnvironmentModuleContext
    {
        public Grid Grid { get; }
        public RoomMap Rooms { get; }
        public EnvironmentQuery Fields { get; }
        internal EnvironmentModuleContext(Grid grid, RoomMap rooms, EnvironmentQuery fields)
        { Grid = grid; Rooms = rooms; Fields = fields; }
    }

    // Each implementation owns its state; the coordinator supplies validated intervals.
    public interface IEnvironmentModule
    {
        string Id { get; }
        IReadOnlyList<EnvironmentChannelDefinition> Channels { get; }
        BoundaryImpact TopologyDependencies { get; }
        long GetChannelRevision(string channel);
        double StepSeconds { get; }
        void ValidateSource(EnvironmentSource source);
        void Accumulate(double seconds, EnvironmentStepInputs inputs);
        void Step(double seconds);
        void TopologyChanged(GridChange change, RoomChange roomChange);
        bool TrySample(string channel, CellCoord cell, out float value);
    }

    // Stateless projections of an external query; no source inputs, work buffers, or checkpoint state.
    public interface IEnvironmentDerivedModule : IEnvironmentModule { }

    // ValidateSource depends only on the supplied value and immutable module configuration.
    internal interface IFixedSourceRules : IEnvironmentModule { }
}
