using System;
using System.Collections.Generic;
using DungeonStory.World.Travel;
using DungeonStory.World.WorldMap;

namespace DungeonStory.World.Expeditions
{
    public sealed class FortSupplyRouteDefinition
    {
        public string Id { get; }
        public string Source { get; }
        public string Destination { get; }
        public string TravelDefinition { get; }
        public string Item { get; }
        public int Units { get; }
        public double Interval { get; }
        public string EscortSpecies { get; }
        public FortSupplyRouteDefinition(string id, string source, string destination, string travelDefinition, string item, int units, double interval, string escortSpecies = null)
        {
            if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(source) || string.IsNullOrWhiteSpace(destination) || source == destination ||
                string.IsNullOrWhiteSpace(travelDefinition) || string.IsNullOrWhiteSpace(item) || units < 1 || !double.IsFinite(interval) || interval <= 0)
                throw new ArgumentException("Invalid fortress supply route.");
            Id = id; Source = source; Destination = destination; TravelDefinition = travelDefinition; Item = item; Units = units; Interval = interval; EscortSpecies = escortSpecies;
        }
    }
    public interface IFortSupplyTransport
    {
        bool TryDispatch(FortSupplyRouteDefinition route, string identity, HexCoord from, HexCoord to, out string party, out string reason);
        bool TryDeliver(FortSupplyRouteDefinition route, string party, out string reason);
        void ReleaseCaptured(string party);
        void ValidateRestored(FortSupplyRouteDefinition route, string party);
    }
    public readonly struct FortSupplyRouteView
    {
        public FortSupplyRouteDefinition Definition { get; }
        public string Party { get; }
        public bool Blocked { get; }
        public int Delivered { get; }
        public int Lost { get; }
        public string Reason { get; }
        public IReadOnlyList<HexCoord> Path { get; }
        internal FortSupplyRouteView(FortSupplyRoute route)
        { Definition = route.Definition; Party = route.Party; Blocked = route.Blocked; Delivered = route.Delivered; Lost = route.Lost; Reason = route.Reason; Path = route.Path; }
    }
    [Serializable] public sealed class SavedFortSupplyRoute
    {
        public string route, party;
        public long sequence;
        public double remaining;
        public int delivered, lost;
    }
    internal sealed class FortSupplyRoute
    {
        internal FortSupplyRouteDefinition Definition { get; }
        internal IReadOnlyList<HexCoord> Path { get; }
        internal string Party { get; private set; }
        internal bool Blocked { get; private set; }
        internal int Delivered { get; private set; }
        internal int Lost { get; private set; }
        internal string Reason { get; private set; }
        private readonly IFortSupplyTransport transport;
        private readonly TravelParties travel;
        private readonly HexCoord from, to;
        private long sequence;
        private double remaining;
        internal FortSupplyRoute(FortSupplyRouteDefinition definition, HexWorld region, TravelParties travel, IFortSupplyTransport transport, SavedFortSupplyRoute saved = null)
        {
            Definition = definition; this.travel = travel; this.transport = transport ?? throw new ArgumentException("Missing fortress supply transport.");
            if (region == null || !region.TryGetSite(definition.Source, out var origin) || !region.TryGetSite(definition.Destination, out var destination) ||
                !region.TryFindPath(origin.Cell, destination.Cell, out var path)) throw new ArgumentException("Unreachable fortress supply route: " + definition.Id);
            from = origin.Cell; to = destination.Cell; Path = path;
            if (saved == null) return;
            if (saved.sequence < 0 || saved.delivered < 0 || saved.lost < 0 || !double.IsFinite(saved.remaining) || saved.remaining < 0 || saved.remaining > definition.Interval ||
                !string.IsNullOrEmpty(saved.party) && saved.sequence == 0) throw new ArgumentException("Invalid fortress supply record.");
            sequence = saved.sequence; remaining = saved.remaining; Delivered = saved.delivered; Lost = saved.lost;
            Party = string.IsNullOrEmpty(saved.party) ? null : saved.party;
            if (Party != null)
            {
                if (!travel.TryRead(Party, out var view) || view.Origin != from || !view.IsCaptive && view.Destination != to)
                    throw new ArgumentException("Saved supply route and Travel disagree.");
                transport.ValidateRestored(definition, Party);
            }
        }
        internal void Advance(double seconds, bool sourceUnavailable, HexCoord? blockade)
        {
            Blocked = sourceUnavailable;
            if (blockade.HasValue) foreach (var cell in Path) if (cell == blockade.Value) { Blocked = true; break; }
            if (Party != null)
            {
                if (!travel.TryRead(Party, out var party)) throw new InvalidOperationException("Supply party disappeared: " + Party);
                if (party.IsCaptive)
                {
                    transport.ReleaseCaptured(Party); Lost = checked(Lost + Definition.Units); Party = null;
                    remaining = Definition.Interval; Reason = "보급대 포획 · 화물은 포로와 함께 유지"; return;
                }
                if (party.Held || !party.Arrived) { Reason = party.Held ? "보급대 조우 중" : "보급대 이동 중"; return; }
                if (!transport.TryDeliver(Definition, Party, out var failure)) { Reason = failure; return; }
                Delivered = checked(Delivered + Definition.Units); Party = null; remaining = Definition.Interval;
                Reason = "보급 입고 완료"; return;
            }
            if (Blocked) { Reason = "보급로 차단 · 출발 대기"; return; }
            remaining = Math.Max(0, remaining - seconds);
            if (remaining > 0) return;
            if (transport.TryDispatch(Definition, "fort-convoy:" + Definition.Id + ":" + checked(sequence + 1), from, to, out var departed, out var reason))
            { sequence++; Party = departed; Reason = "보급대 출발"; }
            else { remaining = Definition.Interval; Reason = reason; }
        }
        internal SavedFortSupplyRoute Capture() => new() { route = Definition.Id, party = Party, sequence = sequence, remaining = remaining, delivered = Delivered, lost = Lost };
    }
}
