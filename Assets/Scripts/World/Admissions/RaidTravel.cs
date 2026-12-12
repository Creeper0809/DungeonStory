using System;
using System.Collections.Generic;
using DungeonStory.World.Industry;
using DungeonStory.World.Residents;
using DungeonStory.World.Spatial;
using DungeonStory.World.Travel;
using DungeonStory.World.WorldMap;

namespace DungeonStory.World.Runtime
{
    public sealed partial class RaidTravel : IRaidTravel, IRaidRosterTravel
    {
        private readonly WorldAdmissions admissions;
        private readonly JourneyPopulation people;
        private readonly TravelParties travel;
        private readonly JourneyOriginDefinition definition;
        private readonly Func<HexWorld> region;
        public RaidTravel(WorldAdmissions admissions, JourneyPopulation people, TravelParties travel, JourneyOriginDefinition definition, Func<HexWorld> region)
        { this.admissions = admissions; this.people = people; this.travel = travel; this.definition = definition; this.region = region; }
        public bool TryDispatch(long planId, int count, IReadOnlyList<string> equipment, DungeonStory.World.Construction.BuilderQualifications training,
            string objective, string target, out string party, out string reason, string sourceId = null, string species = null)
        {
            if(sourceId!=null)return DispatchGarrison(sourceId,planId,count,objective,target,out party,out reason);
            party = null; var map = region();
            if (map == null || !map.TryGetSite(definition.Site, out var origin)) { reason = "습격대 출발 거점이 없습니다."; return false; }
            return people.TryDepart(definition.PartyDefinition, "raid-march:" + planId.ToString(System.Globalization.CultureInfo.InvariantCulture), count,
                CharacterAllegiance.Hostile, equipment, origin.Cell, map.Home, out party, out reason, training, objective, target, species);
        }
        public bool ContainsMember(string party,string character)
        { if(!travel.TryRead(party,out var view))return false;foreach(var member in view.Members)if(member==character)return true;return false; }
        public bool TryDispatchRoster(long planId,IReadOnlyList<RaidTroopRequest> roster,string objective,string target,
            out string party,out RaidMemberAssignment[] members,out string reason,string sourceId)
        {
            party=null;members=null;
            if(roster==null || roster.Count==0){reason="Missing raid roster.";return false;}
            if(sourceId==null)
            {
                foreach(var request in roster)foreach(var provision in request.Provisions)if(provision.InvaderKind==request.Entry.InvaderKind)
                {reason="Raid provisions require a real supply origin.";return false;}
                var map=region();
                if(map==null || !map.TryGetSite(definition.Site,out var origin)){reason="Missing raid origin.";return false;}
                return people.TryDepartRaidRoster(definition.PartyDefinition,"raid-march:"+planId.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    roster,origin.Cell,map.Home,objective,target,out party,out members,out reason);
            }
            return DispatchRosterGarrison(sourceId,planId,roster,objective,target,out party,out members,out reason);
        }
        public bool TryPeekArrival(string party, out string character)
        {
            character = null;
            if (!travel.TryRead(party, out var view) || view.CaptureSite != null || view.Held || !view.Arrived || view.Destination != region().Home) return false;
            character = view.Members[0]; return true;
        }
        public bool TryReceive(string party, string character, Func<CellCoord> location, out string reason)
        {
            bool received=travel.TryTransferArrivedMember(party, character, () => admissions.TryReceiveJourneyRaider(character, location), out reason);
            if(received&&!travel.TryRead(party,out _))people.CompleteTransferredParty(party);
            return received;
        }
        public bool IsApproaching(string party) => travel.TryRead(party, out var view) && (!view.Arrived || view.Held || view.Destination != region().Home);
        public bool TryEstimateArrival(string party, out double seconds, string sourceId = null)
        {
            seconds = 0;
            var definition = OriginFor(sourceId); if(definition==null)return false;
            var map = region();
            if (map == null || !map.TryGetSite(definition.Site, out var origin)) return false;
            if (party == null) return travel.TryEstimateTravel(definition.PartyDefinition, origin.Cell, map.Home, out seconds);
            if (!travel.TryRead(party, out var view) || view.Held || view.Destination != map.Home) return false;
            seconds = view.Remaining; return double.IsFinite(seconds);
        }
        public bool TryEndApproach(string party, out int returned)
        {
            returned = 0;
            if (!travel.TryRead(party, out var view)) return false;
            if (view.CaptureSite != null) { returned = view.Members.Count; return true; }
            if (view.Held || !view.Arrived || view.Destination != view.Origin) return false;
            int count = view.Members.Count;
            if(OwnsMusterParty(party)) {
                string destination=null;foreach(var site in region().Sites)if(site.Cell==view.Destination)destination=site.Id;
                foreach(var member in view.Members)if(!travel.TryTransferArrivedMember(party,member,()=>garrisons.TryReceiveReturn(member,destination,out _),out var problem))throw new InvalidOperationException(problem);
                people.CompleteTransferredParty(party);
            } else if (!people.TryEndJourney(party, out var reason)) throw new InvalidOperationException("Cannot end returned raid: " + reason);
            returned = count; return true;
        }
        public void Validate(string party, int remaining, string sourceId = null)
        {
            if (remaining == 0 && string.IsNullOrEmpty(party)) return;
            var definition = OriginFor(sourceId); if(definition==null)throw new ArgumentException("Unknown raid origin.");
            if (remaining < 1 || !travel.TryRead(party, out var view) || view.Definition.Id != definition.PartyDefinition ||
                view.Members.Count != remaining || region() == null || !region().TryGetSite(definition.Site, out var origin) ||
                view.Origin != origin.Cell || view.CaptureSite == null && view.Destination != region().Home && view.Destination != view.Origin)
                throw new ArgumentException("Raid plan does not match its travelling members.");
        }
    }
}
