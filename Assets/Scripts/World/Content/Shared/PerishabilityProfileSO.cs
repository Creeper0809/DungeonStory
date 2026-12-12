using System;
using DungeonStory.World.Inventory;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Preservation Profile")]
    public sealed class PerishabilityProfileSO : ScriptableObject
    {
        [SerializeField, WorldContentIdentity] private string id;
        [SerializeField, Min(0.001f)] private double lifetimeSeconds = 600;
        [SerializeField] private TemperatureRateRow[] temperatureRates =
        {
            new TemperatureRateRow(-5, 0),
            new TemperatureRateRow(4, 0.1),
            new TemperatureRateRow(20, 1),
            new TemperatureRateRow(35, 2)
        };

        public string Id => WorldContentKey.Require(id, name);

        public PerishabilityDefinition Compile()
        {
            if (temperatureRates == null)
                throw new ArgumentException($"Missing preservation temperature rates on {name}.");
            var rates = new TemperatureAgeRate[temperatureRates.Length];
            for (int i = 0; i < rates.Length; i++)
                rates[i] = temperatureRates[i].Compile();
            return new PerishabilityDefinition(Id, lifetimeSeconds, rates);
        }

        [Serializable]
        private struct TemperatureRateRow
        {
            [SerializeField] private double temperature;
            [SerializeField, Min(0)] private double rate;

            public TemperatureRateRow(double temperature, double rate)
            {
                this.temperature = temperature;
                this.rate = rate;
            }

            public TemperatureAgeRate Compile() => new TemperatureAgeRate(temperature, rate);
        }
    }
}
