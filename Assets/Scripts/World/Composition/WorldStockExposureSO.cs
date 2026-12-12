using System;
using DungeonStory.World.Runtime;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Stock Exposure")]
    public sealed class WorldStockExposureSO : ScriptableObject
    {
        [SerializeField] private WorldItemSO item;
        [SerializeField] private EnvironmentChannelSO channel;
        [SerializeField, Min(0)] private double gasPerUnitPerSecond;
        [SerializeField, Min(0)] private double pollutionPerUnitPerSecond;

        internal WorldStockExposureDefinition Compile(Converter<WorldItemSO, string> resolveItem,
            Predicate<EnvironmentChannelSO> isRegisteredGas)
        {
            if (!item || resolveItem == null || !channel || !channel.IsGas || isRegisteredGas == null || !isRegisteredGas(channel))
                throw new ArgumentException("Stock exposure requires a registered counted item and gas channel: " + name);
            string itemId = resolveItem(item);
            if (string.IsNullOrWhiteSpace(itemId) || itemId != item.Id)
                throw new ArgumentException("Stock exposure resolver returned a different item identity: " + name);
            return new WorldStockExposureDefinition(itemId, channel.Id, gasPerUnitPerSecond, pollutionPerUnitPerSecond);
        }
    }
}
