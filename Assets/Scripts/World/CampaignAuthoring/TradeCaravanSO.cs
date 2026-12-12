using System;
using DungeonStory.World.Trade;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Trade Caravan")]
    public sealed class TradeCaravanSO : ScriptableObject
    {
        [Serializable]
        private struct Offer
        {
            public WorldItemSO item;
            [Tooltip("Buy purchases from the caravan. Sell delivers goods from a settlement warehouse.")]
            public TradeDirection direction;
            [Min(1)] public int units, unitPrice;
        }

        [SerializeField, WorldContentIdentity] private string id;
        [SerializeField] private string label;
        [SerializeField] private Offer[] offers = Array.Empty<Offer>();
        public string Id => WorldContentKey.Require(id, name);

        internal CaravanDefinition Compile(Func<WorldItemSO, string> requireItem)
        {
            if (offers == null) throw new ArgumentException($"Missing trade offers on {name}.");
            return new CaravanDefinition(Id, label, Array.ConvertAll(offers, offer =>
                new CaravanOffer(requireItem(offer.item), offer.direction, offer.units, offer.unitPrice)));
        }
    }
}
