using System;
using System.Collections.Generic;

namespace DungeonStory.World.Trade
{
    // Prices and directions are from the settlement's point of view.
    public enum TradeDirection { Buy, Sell }

    public readonly struct CaravanOrderQuote
    {
        public int MaximumUnits { get; }
        public bool CanOrder { get; }
        public string Reason { get; }
        internal CaravanOrderQuote(int maximumUnits, bool canOrder, string reason)
        { MaximumUnits = maximumUnits; CanOrder = canOrder; Reason = reason; }
    }

    public readonly struct CaravanOffer
    {
        public string Item { get; }
        public TradeDirection Direction { get; }
        public int Units { get; }
        public int UnitPrice { get; }

        public CaravanOffer(string item, TradeDirection direction, int units, int unitPrice)
        {
            if (string.IsNullOrWhiteSpace(item) || (direction != TradeDirection.Buy && direction != TradeDirection.Sell) ||
                units <= 0 || unitPrice <= 0) throw new ArgumentException("Invalid caravan offer: " + item);
            Item = item;
            Direction = direction;
            Units = units;
            UnitPrice = unitPrice;
        }
    }

    public sealed class CaravanDefinition
    {
        public string Id { get; }
        public string Label { get; }
        public IReadOnlyList<CaravanOffer> Offers { get; }

        public CaravanDefinition(string id, string label, IReadOnlyList<CaravanOffer> offers)
        {
            if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(label) || offers == null || offers.Count == 0)
                throw new ArgumentException("Missing caravan or offers: " + id);
            var seen = new HashSet<(string, TradeDirection)>();
            var copy = new CaravanOffer[offers.Count];
            for (int i = 0; i < copy.Length; i++)
            {
                var offer = offers[i];
                if (offer.Item == null || !seen.Add((offer.Item, offer.Direction)))
                    throw new ArgumentException($"Missing or duplicate {offer.Direction} offer in {id}: {offer.Item}");
                copy[i] = offer;
            }
            Id = id;
            Label = label;
            Offers = Array.AsReadOnly(copy);
        }
    }
}
