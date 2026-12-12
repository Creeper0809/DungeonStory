using System;
using System.Collections.Generic;
using UnityEngine;

namespace DungeonStory.World.Environment
{
    // Physical precipitation only; weather identity and other outputs are data.
    public enum WeatherKind { Clear, Rain, Snow }

    public sealed class WeatherEventDefinition
    {
        public string Id { get; }
        public string DisplayName { get; }
        public WeatherKind Kind { get; }
        public float LightMultiplier { get; }
        public float TemperatureOffset { get; }
        public float FogOpacity { get; }
        public Color32 FogColor { get; }
        public float WindMultiplier { get; }
        // Peak concentrations. Consumers multiply by WeatherReading.Intensity.
        public IReadOnlyList<OutdoorGas> OutdoorGases { get; }

        public WeatherEventDefinition(string id, string displayName, WeatherKind kind,
            float lightMultiplier = 1, float temperatureOffset = 0, float fogOpacity = 0,
            Color32? fogColor = null, float windMultiplier = 1, IReadOnlyList<OutdoorGas> outdoorGases = null)
        {
            RequireId(id);
            if (string.IsNullOrWhiteSpace(displayName)) throw new ArgumentException("Missing weather display name: " + id);
            if (kind != WeatherKind.Clear && kind != WeatherKind.Rain && kind != WeatherKind.Snow)
                throw new ArgumentOutOfRangeException(nameof(kind));
            RequireUnit(lightMultiplier, nameof(lightMultiplier));
            RequireUnit(fogOpacity, nameof(fogOpacity));
            if (!Finite(temperatureOffset)) throw new ArgumentOutOfRangeException(nameof(temperatureOffset));
            if (!Finite(windMultiplier) || windMultiplier < 0) throw new ArgumentOutOfRangeException(nameof(windMultiplier));
            var gases = new OutdoorGas[outdoorGases?.Count ?? 0];
            var channels = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < gases.Length; i++)
            {
                var gas = outdoorGases[i];
                RequireId(gas.Channel);
                if (!channels.Add(gas.Channel)) throw new ArgumentException("Duplicate weather gas channel on " + id + ": " + gas.Channel);
                gases[i] = new OutdoorGas(gas.Channel, gas.Concentration);
            }
            Id = id; DisplayName = displayName; Kind = kind; LightMultiplier = lightMultiplier;
            TemperatureOffset = temperatureOffset; FogOpacity = fogOpacity;
            FogColor = fogColor ?? new Color32(255, 255, 255, 255); WindMultiplier = windMultiplier;
            OutdoorGases = Array.AsReadOnly(gases);
        }
        internal static bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
        internal static void RequireUnit(float value, string name)
        { if (!Finite(value) || value < 0 || value > 1) throw new ArgumentOutOfRangeException(name); }
        internal static void RequireId(string id)
        { if (string.IsNullOrWhiteSpace(id) || id.Trim() != id || id[0] == '#') throw new ArgumentException("Invalid weather identity: " + id); }
    }

    public readonly struct WeatherWeightedChoice
    {
        public WeatherEventDefinition Warm { get; }
        public WeatherEventDefinition Cold { get; }
        public double Weight { get; }
        public WeatherWeightedChoice(WeatherEventDefinition warm, WeatherEventDefinition cold, double weight = 1)
        {
            Warm = warm ?? throw new ArgumentNullException(nameof(warm));
            Cold = cold ?? throw new ArgumentNullException(nameof(cold));
            if (!double.IsFinite(weight) || weight <= 0) throw new ArgumentOutOfRangeException(nameof(weight));
            Weight = weight;
        }
    }

    public readonly struct WeatherReading
    {
        private static readonly WeatherEventDefinition clear = new WeatherEventDefinition("weather:clear", "맑음", WeatherKind.Clear);
        public static WeatherReading Clear { get; } = new WeatherReading(clear, 0);
        private readonly WeatherEventDefinition definition;
        private WeatherEventDefinition Definition => definition ?? clear;
        public string Id => Definition.Id;
        public string DisplayName => Definition.DisplayName;
        public WeatherKind Kind => Definition.Kind;
        public float Intensity { get; }
        public float PrecipitationIntensity => Kind == WeatherKind.Clear ? 0 : Intensity;
        public float LightMultiplier => 1f - (1f - Definition.LightMultiplier) * Intensity;
        public float TemperatureOffset => Definition.TemperatureOffset * Intensity;
        public float FogOpacity => Definition.FogOpacity * Intensity;
        public Color32 FogColor => Definition.FogColor;
        public float WindMultiplier => 1f + (Definition.WindMultiplier - 1f) * Intensity;
        public IReadOnlyList<OutdoorGas> OutdoorGases => Definition.OutdoorGases;
        internal WeatherReading(WeatherEventDefinition definition, float intensity)
        { this.definition = definition; Intensity = intensity; }
    }

    /// <summary>Immutable climate parameters. A cycle contains at most one selected event.</summary>
    public sealed class WeatherDefinition
    {
        public int Seed { get; }
        public int CycleMinutes { get; }
        public int MinimumPrecipitationMinutes { get; }
        public int MaximumPrecipitationMinutes { get; }
        public int TransitionMinutes { get; }
        public float PrecipitationProbability { get; }
        public float MinimumIntensity { get; }
        public float MaximumIntensity { get; }
        // Legacy summary; event definitions own each light multiplier.
        public float OvercastLightMultiplier => Choices[0].Warm.LightMultiplier;
        public float SnowTemperature { get; }
        public WeatherEventDefinition ClearWeather { get; }
        public IReadOnlyList<WeatherWeightedChoice> Choices { get; }
        public IReadOnlyList<WeatherEventDefinition> Events { get; }
        internal double TotalWeight { get; }

        // Explicit compatibility construction for existing direct C# callers.
        public WeatherDefinition(int seed, int cycleMinutes = 1440, int minimumPrecipitationMinutes = 120,
            int maximumPrecipitationMinutes = 360, int transitionMinutes = 30,
            float precipitationProbability = .35f, float minimumIntensity = .35f,
            float maximumIntensity = 1f, float overcastLightMultiplier = .55f, float snowTemperature = 0f)
            : this(seed, new WeatherEventDefinition("weather:clear", "맑음", WeatherKind.Clear),
                new[] { new WeatherWeightedChoice(
                    new WeatherEventDefinition("weather:rain", "비", WeatherKind.Rain, overcastLightMultiplier),
                    new WeatherEventDefinition("weather:snow", "눈", WeatherKind.Snow, overcastLightMultiplier)) },
                cycleMinutes, minimumPrecipitationMinutes, maximumPrecipitationMinutes, transitionMinutes,
                precipitationProbability, minimumIntensity, maximumIntensity, snowTemperature) { }

        public WeatherDefinition(int seed, WeatherEventDefinition clearWeather, IReadOnlyList<WeatherWeightedChoice> choices,
            int cycleMinutes = 1440, int minimumPrecipitationMinutes = 120, int maximumPrecipitationMinutes = 360,
            int transitionMinutes = 30, float precipitationProbability = .35f, float minimumIntensity = .35f,
            float maximumIntensity = 1f, float snowTemperature = 0f)
        {
            if (cycleMinutes < 2) throw new ArgumentOutOfRangeException(nameof(cycleMinutes));
            if (minimumPrecipitationMinutes < 2 || minimumPrecipitationMinutes > maximumPrecipitationMinutes || maximumPrecipitationMinutes > cycleMinutes)
                throw new ArgumentOutOfRangeException(nameof(minimumPrecipitationMinutes));
            if (transitionMinutes < 1 || transitionMinutes > minimumPrecipitationMinutes / 2)
                throw new ArgumentOutOfRangeException(nameof(transitionMinutes));
            WeatherEventDefinition.RequireUnit(precipitationProbability, nameof(precipitationProbability));
            WeatherEventDefinition.RequireUnit(minimumIntensity, nameof(minimumIntensity));
            WeatherEventDefinition.RequireUnit(maximumIntensity, nameof(maximumIntensity));
            if (minimumIntensity > maximumIntensity) throw new ArgumentOutOfRangeException(nameof(minimumIntensity));
            if (!WeatherEventDefinition.Finite(snowTemperature)) throw new ArgumentOutOfRangeException(nameof(snowTemperature));
            ClearWeather = clearWeather ?? throw new ArgumentNullException(nameof(clearWeather));
            if (clearWeather.Kind != WeatherKind.Clear || clearWeather.LightMultiplier != 1 || clearWeather.TemperatureOffset != 0 ||
                clearWeather.FogOpacity != 0 || clearWeather.WindMultiplier != 1 || clearWeather.OutdoorGases.Count != 0)
                throw new ArgumentException("The clear baseline must have no precipitation or active weather outputs.", nameof(clearWeather));
            if (choices == null || choices.Count == 0) throw new ArgumentException("Weather requires weighted choices.", nameof(choices));
            var copied = new WeatherWeightedChoice[choices.Count];
            var known = new Dictionary<string, WeatherEventDefinition>(StringComparer.Ordinal);
            var events = new List<WeatherEventDefinition>();
            Register(clearWeather);
            double total = 0;
            for (int i = 0; i < copied.Length; i++)
            {
                var entry = choices[i];
                copied[i] = new WeatherWeightedChoice(entry.Warm, entry.Cold, entry.Weight);
                Register(entry.Warm); Register(entry.Cold);
                total += entry.Weight;
                if (!double.IsFinite(total)) throw new ArgumentException("Weather choice weights overflow.", nameof(choices));
            }
            Seed = seed; CycleMinutes = cycleMinutes; MinimumPrecipitationMinutes = minimumPrecipitationMinutes;
            MaximumPrecipitationMinutes = maximumPrecipitationMinutes; TransitionMinutes = transitionMinutes;
            PrecipitationProbability = precipitationProbability; MinimumIntensity = minimumIntensity; MaximumIntensity = maximumIntensity;
            SnowTemperature = snowTemperature; TotalWeight = total; Choices = Array.AsReadOnly(copied); Events = events.AsReadOnly();

            void Register(WeatherEventDefinition entry)
            {
                if (known.TryGetValue(entry.Id, out var previous))
                {
                    if (!ReferenceEquals(previous, entry)) throw new ArgumentException("Duplicate weather ID: " + entry.Id);
                    return;
                }
                known.Add(entry.Id, entry); events.Add(entry);
            }
        }
    }

    /// <summary>Stateless sampling from absolute calendar minutes; no tick state needs saving.</summary>
    public sealed class WeatherPattern
    {
        public WeatherDefinition Definition { get; }
        public WeatherPattern(WeatherDefinition definition)
        { Definition = definition ?? throw new ArgumentNullException(nameof(definition)); }

        public WeatherReading Read(long calendarMinute, float outdoorTemperature)
        {
            if (calendarMinute < 0) throw new ArgumentOutOfRangeException(nameof(calendarMinute));
            if (!WeatherEventDefinition.Finite(outdoorTemperature)) throw new ArgumentOutOfRangeException(nameof(outdoorTemperature));
            var d = Definition;
            ulong cycle = (ulong)(calendarMinute / d.CycleMinutes);
            if (Unit(cycle, 0) >= d.PrecipitationProbability) return new WeatherReading(d.ClearWeather, 0);
            int duration = d.MinimumPrecipitationMinutes + (int)(Unit(cycle, 1) *
                ((long)d.MaximumPrecipitationMinutes - d.MinimumPrecipitationMinutes + 1));
            int start = (int)(Unit(cycle, 2) * ((long)d.CycleMinutes - duration + 1));
            long offset = calendarMinute % d.CycleMinutes - start;
            if (offset <= 0 || offset >= duration) return new WeatherReading(d.ClearWeather, 0);
            float edge = (float)Math.Min(offset, duration - offset) / d.TransitionMinutes;
            edge = Math.Min(1f, edge);
            float envelope = edge * edge * (3f - 2f * edge);
            float peak = d.MinimumIntensity + (d.MaximumIntensity - d.MinimumIntensity) * (float)Unit(cycle, 3);
            float intensity = peak * envelope;
            if (intensity <= 0) return new WeatherReading(d.ClearWeather, 0);
            // A separate hash channel preserves the original occurrence, duration and intensity sequence.
            double target = Unit(cycle, 4) * d.TotalWeight;
            var selected = d.Choices[d.Choices.Count - 1];
            for (int i = 0; i < d.Choices.Count; i++)
            {
                var entry = d.Choices[i];
                target -= entry.Weight;
                if (target < 0) { selected = entry; break; }
            }
            return new WeatherReading(outdoorTemperature <= d.SnowTemperature ? selected.Cold : selected.Warm, intensity);
        }
        public SavedWeatherProfile Capture() => SavedWeatherProfile.Capture(Definition);
        private double Unit(ulong cycle, ulong channel)
        {
            unchecked
            {
                ulong x = cycle * 0x9E3779B97F4A7C15UL + (uint)Definition.Seed + channel * 0xD1B54A32D192ED03UL;
                x = (x ^ (x >> 30)) * 0xBF58476D1CE4E5B9UL;
                x = (x ^ (x >> 27)) * 0x94D049BB133111EBUL;
                x ^= x >> 31;
                return (x >> 11) * (1.0 / 9007199254740992.0);
            }
        }
    }

    [Serializable]
    public sealed class SavedWeatherGas
    {
        public string channel;
        public float concentration;
    }
    [Serializable]
    public sealed class SavedWeatherEvent
    {
        public string id, displayName;
        public WeatherKind kind;
        public float lightMultiplier, temperatureOffset, fogOpacity, windMultiplier;
        public byte fogR, fogG, fogB, fogA;
        public SavedWeatherGas[] outdoorGases;
        internal static SavedWeatherEvent Capture(WeatherEventDefinition value)
        {
            var gases = new SavedWeatherGas[value.OutdoorGases.Count];
            for (int i = 0; i < gases.Length; i++) gases[i] = new SavedWeatherGas
                { channel = value.OutdoorGases[i].Channel, concentration = value.OutdoorGases[i].Concentration };
            return new SavedWeatherEvent { id = value.Id, displayName = value.DisplayName, kind = value.Kind,
                lightMultiplier = value.LightMultiplier, temperatureOffset = value.TemperatureOffset, fogOpacity = value.FogOpacity,
                windMultiplier = value.WindMultiplier, fogR = value.FogColor.r, fogG = value.FogColor.g,
                fogB = value.FogColor.b, fogA = value.FogColor.a, outdoorGases = gases };
        }
        internal WeatherEventDefinition Restore()
        {
            if (outdoorGases == null) throw new ArgumentException("Missing saved weather gas list: " + id);
            var gases = new OutdoorGas[outdoorGases.Length];
            for (int i = 0; i < gases.Length; i++)
            {
                var row = outdoorGases[i] ?? throw new ArgumentException("Missing saved weather gas on " + id);
                gases[i] = new OutdoorGas(row.channel, row.concentration);
            }
            return new WeatherEventDefinition(id, displayName, kind, lightMultiplier, temperatureOffset, fogOpacity,
                new Color32(fogR, fogG, fogB, fogA), windMultiplier, gases);
        }
    }
    [Serializable]
    public sealed class SavedWeatherChoice
    {
        public string warmWeatherId, coldWeatherId;
        public double weight;
    }
    [Serializable]
    public sealed class SavedWeatherProfile
    {
        public bool enabled;
        public int seed, cycleMinutes, minimumPrecipitationMinutes, maximumPrecipitationMinutes, transitionMinutes;
        public float precipitationProbability, minimumIntensity, maximumIntensity, snowTemperature;
        public string clearWeatherId;
        public SavedWeatherEvent[] events;
        public SavedWeatherChoice[] choices;
        public static SavedWeatherProfile Capture(WeatherDefinition definition)
        {
            if (definition == null) throw new ArgumentNullException(nameof(definition));
            var events = new SavedWeatherEvent[definition.Events.Count];
            for (int i = 0; i < events.Length; i++) events[i] = SavedWeatherEvent.Capture(definition.Events[i]);
            var choices = new SavedWeatherChoice[definition.Choices.Count];
            for (int i = 0; i < choices.Length; i++) choices[i] = new SavedWeatherChoice
                { warmWeatherId = definition.Choices[i].Warm.Id, coldWeatherId = definition.Choices[i].Cold.Id, weight = definition.Choices[i].Weight };
            return new SavedWeatherProfile { enabled = true, seed = definition.Seed, cycleMinutes = definition.CycleMinutes,
                minimumPrecipitationMinutes = definition.MinimumPrecipitationMinutes,
                maximumPrecipitationMinutes = definition.MaximumPrecipitationMinutes, transitionMinutes = definition.TransitionMinutes,
                precipitationProbability = definition.PrecipitationProbability, minimumIntensity = definition.MinimumIntensity,
                maximumIntensity = definition.MaximumIntensity, snowTemperature = definition.SnowTemperature,
                clearWeatherId = definition.ClearWeather.Id, events = events, choices = choices };
        }
        public WeatherDefinition Restore()
        {
            if (!enabled) throw new ArgumentException("Weather profile is disabled.");
            if (events == null || events.Length == 0 || choices == null || choices.Length == 0)
                throw new ArgumentException("Missing saved weather definitions or choices.");
            var known = new Dictionary<string, WeatherEventDefinition>(StringComparer.Ordinal);
            foreach (var row in events)
            {
                if (row == null) throw new ArgumentException("Missing saved weather definition.");
                var value = row.Restore();
                if (!known.TryAdd(value.Id, value)) throw new ArgumentException("Duplicate saved weather ID: " + value.Id);
            }
            var resolved = new WeatherWeightedChoice[choices.Length];
            for (int i = 0; i < resolved.Length; i++)
            {
                var row = choices[i] ?? throw new ArgumentException("Missing saved weather choice.");
                resolved[i] = new WeatherWeightedChoice(Resolve(row.warmWeatherId), Resolve(row.coldWeatherId), row.weight);
            }
            var result = new WeatherDefinition(seed, Resolve(clearWeatherId), resolved, cycleMinutes, minimumPrecipitationMinutes,
                maximumPrecipitationMinutes, transitionMinutes, precipitationProbability, minimumIntensity, maximumIntensity, snowTemperature);
            if (result.Events.Count != known.Count) throw new ArgumentException("Unreferenced saved weather definition.");
            return result;

            WeatherEventDefinition Resolve(string id) => id != null && known.TryGetValue(id, out var value)
                ? value : throw new ArgumentException("Missing saved weather relationship: " + id);
        }
    }
}
