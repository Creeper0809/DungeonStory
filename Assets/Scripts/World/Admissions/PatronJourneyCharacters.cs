using System;
using System.Collections.Generic;
using DungeonStory.World.PatronJourneys;
using DungeonStory.World.Residents;
using DungeonStory.World.WorldMap;
using DungeonStory.World.Industry;

namespace DungeonStory.World.Runtime
{
    // Role transfer adapter. Booking/favor belongs to Shops; bodies and needs keep their original owners.
    public sealed class PatronJourneyCharacters : IPatronJourneyCharacters
    {
        private readonly ActorPopulation actors;
        private readonly ResidentSimulation residents;
        private readonly PatronVisits patrons;
        private readonly WorldAdmissions admissions;
        private readonly ShopSystem shops;
        private readonly JourneyPopulation people;
        public PatronJourneyCharacters(ActorPopulation actors, ResidentSimulation residents, PatronVisits patrons,
            WorldAdmissions admissions, ShopSystem shops, JourneyPopulation people)
        { this.actors = actors; this.residents = residents; this.patrons = patrons; this.admissions = admissions; this.shops = shops; this.people = people; }
        public bool ReceptionOpen => admissions.Entrance.HasValue && !shops.IsEvacuating && shops.CanAdmitNewCustomers;
        public bool IsVisiting(string member) => patrons.TryRead(member, out var p) && p.IsVisiting;
        public bool IsBooked(string member) => patrons.IsJourneyBooked(member);
        public bool IsRemote(string member) => actors.TryFindRemote(member, out _);
        public bool IsResident(string member) => residents.Residents.TryReadAllegiance(member, out var side) && side == CharacterAllegiance.Ally;
        public bool TryPrepare(PatronRouteDefinition route, string identity, out IReadOnlyList<string> members, out string reason)
        {
            var prepared = new List<string>(); members = prepared.AsReadOnly();
            if (!ReceptionOpen || !patrons.IsValidBackground(route.Origin, null))
            { reason = "영업 중인 입구와 등록된 고객 출신지가 필요합니다."; return false; }
            try
            {
                for (int i = 0; i < route.PartySize; i++)
                {
                    string fresh = identity + ":guest:" + i.ToString(System.Globalization.CultureInfo.InvariantCulture);
                    while (actors.HasIdentity(fresh) || patrons.IsKnown(fresh)) fresh += "-";
                    string id = patrons.BookJourney(fresh, route.Origin, route.HomeSite);
                    prepared.Add(id);
                    if (!actors.TryResumeAbsentJourney(id))
                    {
                        if (!actors.TryRegisterRemote(id)) throw new InvalidOperationException("Cannot prepare patron body: " + id);
                        residents.RegisterVisitor(id, CharacterAllegiance.Neutral);
                    }
                }
                reason = null; return true;
            }
            catch { AbortPreparation(prepared); throw; }
        }
        public void AbortPreparation(IReadOnlyList<string> members)
        {
            foreach (string id in members)
            {
                admissions.CompletePatronJourney(id);
            }
        }
        public bool TryDepart(PatronRouteDefinition route, IReadOnlyList<string> members, HexCoord from, HexCoord to, out string party, out string reason)
        {
            if (!people.TryDepartExisting(route.PartyDefinition, members, from, to, out party, out reason)) return false;
            return true;
        }
        public bool TryAdmit(string member, int wallet, int maxItems) => ReceptionOpen &&
            shops.TryAdmitTraveller(member, admissions.Entrance.Value, wallet, maxItems);
        public void AdvanceWaitingNeeds(string member, double seconds) => residents.AdvanceVisitingNeeds(member, seconds, false);
        public void CompleteReturn(string member)
        {
            admissions.CompletePatronJourney(member);
        }
        public void CompleteParty(string party) => people.CompleteTransferredParty(party);
        public void BindWaitingAfterRestore(PatronTravel journeys)
        {
            foreach (string id in patrons.BookedIds)
                if (journeys.OwnsWaitingCharacter(id) && !residents.BindSavedVisit(id, CharacterAllegiance.Neutral))
                    throw new ArgumentException("Invalid waiting patron profile: " + id);
            journeys.ValidateBookings(patrons.BookedIds);
        }
    }
}
