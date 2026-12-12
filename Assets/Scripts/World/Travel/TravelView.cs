using System.Collections.Generic;
using DungeonStory.World.WorldMap;

namespace DungeonStory.World.Travel
{
    public readonly struct TravelPartyView
    {
        public string Id { get; }
        public TravelPartyDefinition Definition { get; }
        public IReadOnlyList<string> Members { get; }
        public HexCoord Cell { get; }
        public HexCoord Origin { get; }
        public HexCoord Next { get; }
        public HexCoord Destination { get; }
        public double Fraction { get; }
        public double Remaining { get; }
        public bool Arrived { get; }
        public bool Held { get; }
        public bool Resting { get; }
        public bool IsCaptive { get; }
        public string Following { get; }
        public string CaptorFaction { get; }
        public string CaptureSite { get; }
        public IReadOnlyList<HexCoord> Path { get; }
        internal TravelPartyView(TravelParty party, TravelParty carrier)
        {
            Id = party.Id; Definition = party.Definition; Members = party.Members;
            var journey = carrier.Journey;
            Cell = journey.Cell; Next = journey.Next; Destination = journey.Destination;
            Origin = party.Origin;
            Fraction = journey.Fraction; Remaining = journey.Arrived ? 0 : carrier.Pace > 0 ? journey.Remaining / carrier.Pace : double.PositiveInfinity; Arrived = journey.Arrived;
            Held = party.Hold != null || carrier.Hold != null; Resting = carrier.Resting; Path = journey.Path;
            IsCaptive = party.Captured; Following = party.Following; CaptorFaction = party.CaptorFaction; CaptureSite = party.CaptureSite;
        }
    }

    public readonly struct TravelRedirect
    {
        public string PartyId { get; }
        public HexCoord Destination { get; }
        public TravelRedirect(string partyId, HexCoord destination) { PartyId = partyId; Destination = destination; }
    }

    // The world-time interval and fractional endpoints allow opposing traffic to meet on an edge.
    public readonly struct TravelMotion
    {
        public string PartyId { get; }
        public HexCoord From { get; }
        public HexCoord To { get; }
        public double Start { get; }
        public double End { get; }
        public double FromFraction { get; }
        public double ToFraction { get; }
        internal TravelMotion(string id, HexCoord from, HexCoord to, double start, double end, double first, double last)
        { PartyId = id; From = from; To = to; Start = start; End = end; FromFraction = first; ToFraction = last; }
    }

    public readonly struct TravelArrival
    {
        public string PartyId { get; }
        public string CharacterId { get; }
        public HexCoord Cell { get; }
        internal TravelArrival(string party, string character, HexCoord cell)
        { PartyId = party; CharacterId = character; Cell = cell; }
    }
}
