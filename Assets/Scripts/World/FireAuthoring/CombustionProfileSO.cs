using System;
using DungeonStory.World.Fire;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Combustion Profile")]
    public sealed class CombustionProfileSO : ScriptableObject
    {
        [SerializeField, WorldContentIdentity] private string id;
        [SerializeField, Min(0.001f)] private double fuel = 100;
        [SerializeField, Min(0.001f)] private double burnPerSecond = 1;
        [SerializeField, Min(0.001f)] private double ignitionDose = 1;
        [SerializeField, Min(0)] private float heatPerFuel = 1;
        [SerializeField, Min(0)] private float smokePerFuel = 1;
        [SerializeField] private EnvironmentChannelSO gasChannel;
        [SerializeField, Min(0.001f)] private double suppressionPerUnit = 1;
        [SerializeField, Min(0)] private double contactDamagePerSecond = .05;
        [SerializeField, Min(0.001f)] private double burningSeconds = 2;

        public FireMaterialDefinition Compile(Converter<EnvironmentChannelSO, string> resolveGas = null)
        {
            if (smokePerFuel > 0 && !gasChannel) throw new ArgumentException("Assign an emitted gas channel on " + name);
            string channel = null;
            if (gasChannel)
            {
                if (!gasChannel.IsGas) throw new ArgumentException("Combustion emission requires a gas channel on " + name);
                channel = resolveGas != null ? resolveGas(gasChannel) : gasChannel.Id;
            }
            return new FireMaterialDefinition(WorldContentKey.Require(id, name), fuel, ignitionDose, burnPerSecond,
                heatPerFuel, smokePerFuel, suppressionPerUnit, contactDamagePerSecond, burningSeconds, channel);
        }
    }
}
