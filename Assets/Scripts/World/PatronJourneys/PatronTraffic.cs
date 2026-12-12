using System;
using System.Collections.Generic;
using DungeonStory.World.WorldMap;

namespace DungeonStory.World.PatronJourneys
{
    public enum PatronTripPhase { Outbound, Visiting, Returning }
    public readonly struct PatronTripView
    {
        public string Id { get; }
        public string RouteId { get; }
        public string PartyId { get; }
        public PatronTripPhase Phase { get; }
        public IReadOnlyList<string> Members { get; }
        public Travel.TravelPartyView? Travel { get; }
        internal PatronTripView(string id, string route, string party, PatronTripPhase phase, IReadOnlyList<string> members, Travel.TravelPartyView? travel)
        { Id = id; RouteId = route; PartyId = party; Phase = phase; Members = members; Travel = travel; }
    }
    public interface IPatronTraffic
    {
        bool Enabled { get; }
        long Revision { get; }
        int CompletedTrips { get; }
        IReadOnlyList<PatronRouteDefinition> Routes { get; }
        void CollectTrips(List<PatronTripView> destination);
    }
    // Admissions moves the original character between remote travel and the local shop role.
    public interface IPatronJourneyCharacters
    {
        bool ReceptionOpen { get; }
        bool TryPrepare(PatronRouteDefinition route, string identity, out IReadOnlyList<string> members, out string reason);
        void AbortPreparation(IReadOnlyList<string> members);
        bool TryDepart(PatronRouteDefinition route, IReadOnlyList<string> members, HexCoord from, HexCoord to, out string party, out string reason);
        bool TryAdmit(string member, int wallet, int maxItems);
        bool IsVisiting(string member);
        bool IsBooked(string member);
        bool IsRemote(string member);
        bool IsResident(string member);
        void AdvanceWaitingNeeds(string member, double seconds);
        void CompleteReturn(string member);
        void CompleteParty(string party);
    }
    [Serializable]
    public sealed class PatronTrafficSave
    {
        [Serializable] public sealed class Route { public string id; public double untilNext; }
        [Serializable] public sealed class Trip
        {
            public string id, route, party;
            public int phase;
            public double waited;
            public string[] members;
        }
        public bool enabled;
        public long nextTrip;
        public int completed;
        public Route[] routes;
        public Trip[] trips;
    }
}
