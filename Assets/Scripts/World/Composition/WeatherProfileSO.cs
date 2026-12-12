using DungeonStory.World.Environment;
using System;
using System.Collections.Generic;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Weather")]
    public sealed class WeatherProfileSO : ScriptableObject
    {
        [SerializeField, Min(2)] private int cycleMinutes = 1440;
        [SerializeField, Min(2)] private int minimumPrecipitationMinutes = 120, maximumPrecipitationMinutes = 360;
        [SerializeField, Min(1)] private int transitionMinutes = 30;
        [SerializeField, Range(0, 1)] private float precipitationProbability = .35f;
        [SerializeField, Range(0, 1)] private float minimumIntensity = .35f, maximumIntensity = 1f;
        // Retained only for the explicit editor migration of existing profiles.
        [SerializeField, HideInInspector, Range(0, 1)] private float overcastLightMultiplier = .55f;
        [SerializeField] private float snowTemperature;
        [SerializeField] private WeatherEventSO clearWeather;
        [SerializeField] private WeightedChoice[] choices = Array.Empty<WeightedChoice>();

        [Serializable]
        private sealed class WeightedChoice
        {
            [SerializeField] private WeatherEventSO warmWeather, coldWeather;
            [SerializeField, Min(.000001f)] private double weight = 1;
            internal WeatherWeightedChoice Compile(Func<WeatherEventSO, WeatherEventDefinition> resolve, string owner)
            {
                if (!warmWeather || !coldWeather) throw new ArgumentException("Missing warm/cold weather reference on " + owner);
                return new WeatherWeightedChoice(resolve(warmWeather), resolve(coldWeather), weight);
            }
        }

        public WeatherDefinition Compile(int seed, Predicate<EnvironmentChannelSO> isRegisteredGas = null)
        {
            if (choices == null || choices.Length == 0) throw new ArgumentException("Missing weather choices on " + name);
            var compiled = new Dictionary<WeatherEventSO, WeatherEventDefinition>();
            var entries = new WeatherWeightedChoice[choices.Length];
            var clear = Resolve(clearWeather);
            for (int i = 0; i < entries.Length; i++) entries[i] =
                (choices[i] ?? throw new ArgumentException("Missing weather choice " + i + " on " + name)).Compile(Resolve, name + " choice " + i);
            return new WeatherDefinition(seed, clear, entries, cycleMinutes, minimumPrecipitationMinutes,
                maximumPrecipitationMinutes, transitionMinutes, precipitationProbability, minimumIntensity, maximumIntensity, snowTemperature);

            WeatherEventDefinition Resolve(WeatherEventSO source)
            {
                if (!source) throw new ArgumentException("Missing weather event reference on " + name);
                if (!compiled.TryGetValue(source, out var value)) compiled.Add(source, value = source.Compile(isRegisteredGas));
                return value;
            }
        }
    }
}
