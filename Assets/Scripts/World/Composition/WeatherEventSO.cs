using System;
using DungeonStory.World.Environment;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Weather Event")]
    public sealed class WeatherEventSO : ScriptableObject
    {
        [SerializeField, WorldContentIdentity] private string id;
        [SerializeField] private string displayName;
        [SerializeField] private WeatherKind kind;
        [SerializeField, Range(0, 1)] private float lightMultiplier = 1;
        [SerializeField] private float temperatureOffset;
        [SerializeField, Range(0, 1)] private float fogOpacity;
        [SerializeField] private Color fogColor = Color.white;
        [SerializeField, Min(0)] private float windMultiplier = 1;
        [SerializeField] private OutdoorGasEntry[] outdoorGases = Array.Empty<OutdoorGasEntry>();

        [Serializable]
        private sealed class OutdoorGasEntry
        {
            [SerializeField] private EnvironmentChannelSO channel;
            [SerializeField, Range(0, 100)] private float concentration;
            internal OutdoorGas Compile(string owner, Predicate<EnvironmentChannelSO> isRegisteredGas)
            {
                if (!channel || !channel.IsGas) throw new ArgumentException("Missing or non-gas weather channel on " + owner);
                if (isRegisteredGas != null && !isRegisteredGas(channel))
                    throw new ArgumentException("Unregistered weather gas channel on " + owner + ": " + channel.name);
                return new OutdoorGas(channel.Id, concentration);
            }
        }

        public WeatherEventDefinition Compile(Predicate<EnvironmentChannelSO> isRegisteredGas = null)
        {
            if (outdoorGases == null) throw new ArgumentException("Missing weather gas list on " + name);
            var gases = new OutdoorGas[outdoorGases.Length];
            for (int i = 0; i < gases.Length; i++) gases[i] =
                (outdoorGases[i] ?? throw new ArgumentException("Missing weather gas entry on " + name)).Compile(name, isRegisteredGas);
            if (!float.IsFinite(fogColor.r) || !float.IsFinite(fogColor.g) || !float.IsFinite(fogColor.b) || !float.IsFinite(fogColor.a) ||
                fogColor.r < 0 || fogColor.r > 1 || fogColor.g < 0 || fogColor.g > 1 || fogColor.b < 0 || fogColor.b > 1 || fogColor.a < 0 || fogColor.a > 1)
                throw new ArgumentException("Invalid weather fog color on " + name);
            return new WeatherEventDefinition(WorldContentKey.Require(id, name), displayName, kind,
                lightMultiplier, temperatureOffset, fogOpacity, (Color32)fogColor, windMultiplier, gases);
        }
    }
}
