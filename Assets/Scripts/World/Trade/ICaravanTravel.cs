using System;
using System.Collections.Generic;
using DungeonStory.World.Travel;

namespace DungeonStory.World.Trade
{
    public sealed class CaravanRouteDefinition
    {
        public string Caravan { get; }
        public JourneyOriginDefinition Origin { get; }
        public int People { get; }
        public IReadOnlyList<string> Equipment { get; }
        public CaravanRouteDefinition(string caravan, JourneyOriginDefinition origin, int people, IReadOnlyList<string> equipment)
        {
            if (string.IsNullOrWhiteSpace(caravan) || origin == null || people < 1 || equipment == null) throw new ArgumentException("Invalid caravan route.");
            Caravan = caravan; Origin = origin; People = people;
            var copy = new string[equipment.Count]; var seen = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < copy.Length; i++) if (string.IsNullOrWhiteSpace(equipment[i]) || !seen.Add(copy[i] = equipment[i])) throw new ArgumentException("Invalid caravan equipment.");
            Equipment = Array.AsReadOnly(copy);
        }
    }
    public interface ICaravanTravel
    {
        bool HasRoute(string caravan);
        bool TryDispatch(string caravan, long sequence, out string party, out string reason);
        bool HasArrived(string party);
        bool TryPark(string party, out string reason);
        bool TryReturn(string party, out string reason);
        bool TryEnd(string party, out string reason);
        bool TryRead(string party, out TravelPartyView view);
        bool HoldsEncounter(string caravan, string partner, string operation);
        void Validate(string caravan, string party, bool visiting, bool returning);
    }
}
