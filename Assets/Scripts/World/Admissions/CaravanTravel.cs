using System;
using System.Collections.Generic;
using DungeonStory.World.Residents;
using DungeonStory.World.Trade;
using DungeonStory.World.Travel;
using DungeonStory.World.WorldMap;

namespace DungeonStory.World.Runtime
{
    public sealed class CaravanTravel : ICaravanTravel
    {
        private readonly JourneyPopulation people;
        private readonly TravelParties travel;
        private readonly Func<HexWorld> region;
        private readonly Dictionary<string, CaravanRouteDefinition> routes = new(StringComparer.Ordinal);
        public CaravanTravel(JourneyPopulation people, TravelParties travel, Func<HexWorld> region, IReadOnlyList<CaravanRouteDefinition> definitions)
        {
            this.people = people; this.travel = travel; this.region = region;
            foreach (var definition in definitions)
                if (definition == null || !routes.TryAdd(definition.Caravan, definition)) throw new ArgumentException("Duplicate caravan travel route.");
        }
        private static string Owner(string party) => "caravan:" + party;
        public bool HasRoute(string caravan) => caravan != null && routes.ContainsKey(caravan);
        public bool TryDispatch(string caravan, long sequence, out string party, out string reason)
        {
            party = null; var map = region();
            if (!routes.TryGetValue(caravan ?? "", out var route) || map == null || !map.TryGetSite(route.Origin.Site, out var origin) || !origin.AllowsCaravanOrigin)
            { reason = "상단이 출발할 거점이 없습니다."; return false; }
            return people.TryDepart(route.Origin.PartyDefinition, "caravan-march:" + sequence.ToString(System.Globalization.CultureInfo.InvariantCulture),
                route.People, CharacterAllegiance.Neutral, route.Equipment, origin.Cell, map.Home, out party, out reason);
        }
        public bool TryRead(string party, out TravelPartyView view) => travel.TryRead(party, out view);
        public bool HoldsEncounter(string caravan, string partner, string operation) => travel.TryReadHold(operation, out var hold) && travel.HoldsPair(hold, caravan, partner);
        public bool HasArrived(string party) => travel.TryRead(party, out var view) && view.CaptureSite == null && view.Arrived && !view.Held;
        public bool TryPark(string party, out string reason)
        {
            if (!travel.TryRead(party, out var view) || view.Destination != region().Home || !view.Arrived)
            { reason = "상단이 아직 본거지에 도착하지 않았습니다."; return false; }
            return travel.TryHoldParty(party, Owner(party), out _, out reason);
        }
        public bool TryReturn(string party, out string reason)
        {
            if (!travel.TryRead(party, out var view)) { reason = "귀환할 상단이 없습니다."; return false; }
            if (view.Held)
            {
                if (!travel.TryReadHold(Owner(party), out var hold) || !travel.HoldsParty(hold, party))
                { reason = "조우를 해결한 뒤 상단이 철수할 수 있습니다."; return false; }
                return travel.TryResume(hold, new[] { new TravelRedirect(party, view.Origin) }, out reason);
            }
            return travel.TryRedirect(party, view.Origin, out reason);
        }
        public bool TryEnd(string party, out string reason)
        {
            if (!travel.TryRead(party, out var view) || !view.Arrived || view.Destination != view.Origin)
            { reason = "상단이 아직 출발지로 돌아가지 않았습니다."; return false; }
            return people.TryEndJourney(party, out reason);
        }
        public void Validate(string caravan, string party, bool visiting, bool returning)
        {
            var map = region();
            if (!routes.TryGetValue(caravan ?? "", out var route) || map == null || !map.TryGetSite(route.Origin.Site, out var origin) || !origin.AllowsCaravanOrigin ||
                !travel.TryRead(party, out var view) || view.Definition.Id != route.Origin.PartyDefinition ||
                (view.CaptureSite == null ? view.Members.Count != route.People : view.Members.Count > route.People) ||
                view.Origin != origin.Cell || view.CaptureSite == null && view.Destination != (returning ? view.Origin : map.Home) ||
                visiting && (!view.Arrived || !travel.TryReadHold(Owner(party), out var hold) || !travel.HoldsParty(hold, party)))
                throw new ArgumentException("Caravan visit does not match its travelling characters.");
        }
    }
}
