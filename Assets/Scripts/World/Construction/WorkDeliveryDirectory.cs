using System;
using System.Collections.Generic;
using DungeonStory.World.Inventory;

namespace DungeonStory.World.Construction
{
    // Registration resolves both live candidate discovery and durable destination keys.
    internal sealed class WorkDeliveryDirectory
    {
        private readonly Dictionary<string, Func<string, string, DeliveryWorkOffer?>> providers = new(StringComparer.Ordinal);
        internal void Register(string kind, Func<string, string, DeliveryWorkOffer?> find) => providers.Add(kind, find);
        internal IWorkDeliveryDestination Find(string kind, string id, string item) =>
            kind != null && providers.TryGetValue(kind, out var find) ? find(id, item)?.Destination : null;
        internal DeliveryWorkOffer? FindAt(string id, string item, StockUse use)
        {
            foreach (var find in providers.Values)
            {
                var offer = find(id, item);
                if (offer.HasValue && offer.Value.Destination.Use == use) return offer;
            }
            return null;
        }
    }
}
