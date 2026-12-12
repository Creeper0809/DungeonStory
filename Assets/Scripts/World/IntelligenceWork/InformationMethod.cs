using System;
using DungeonStory.World.WorldMap;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Intelligence
{
    public enum InformationChannel { Guest, Prisoner, Purchase, Reconnaissance }

    public sealed class InformationMethod
    {
        public string Id { get; }
        public string Label { get; }
        public InformationChannel Channel { get; }
        public double RequiredWork { get; }
        public int Price { get; }
        public int RevealRadius { get; }
        public double ForecastError { get; }
        public double Lifetime { get; }
        public double MinimumFavor { get; }
        public InformationMethod(string id, string label, InformationChannel channel, double work, int price,
            int radius, double error, double lifetime, double minimumFavor = 0)
        {
            if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(label) || !Enum.IsDefined(typeof(InformationChannel), channel) ||
                !double.IsFinite(work) || work < 0 || price < 0 || radius < 0 || !double.IsFinite(error) || error < 0 ||
                !double.IsFinite(lifetime) || lifetime <= work || !double.IsFinite(minimumFavor) || minimumFavor < 0 ||
                (channel != InformationChannel.Purchase && price != 0))
                throw new ArgumentException("Invalid information method: " + id);
            Id = id; Label = label; Channel = channel; RequiredWork = work; Price = price;
            RevealRadius = radius; ForecastError = error; Lifetime = lifetime; MinimumFavor = minimumFavor;
        }
    }

    public readonly struct InformationOffer
    {
        public string SourceId { get; }
        public string SourceLabel { get; }
        public string Subject { get; }
        public string SubjectLabel { get; }
        public InformationOffer(string sourceId, string sourceLabel, string subject, string subjectLabel)
        { SourceId = sourceId; SourceLabel = sourceLabel; Subject = subject; SubjectLabel = subjectLabel; }
    }

    // A source supplies only what it knows, frozen at the start of the conversation.
    public readonly struct InformationBrief
    {
        public string Origin { get; }
        public string Subject { get; }
        public string Label { get; }
        public string StationId { get; }
        public HexCoord Center { get; }
        public string SiteId { get; }
        public double? Arrival { get; }
        public string SourceId { get; }
        public InformationBrief(string origin, string subject, string label, string stationId, HexCoord center,
            string siteId = null, double? arrival = null, string sourceId = null)
        { Origin = origin; Subject = subject; Label = label; StationId = stationId; Center = center; SiteId = siteId; Arrival = arrival; SourceId = sourceId; }
    }
    public interface IInformationSource
    {
        InformationChannel Channel { get; }
        System.Collections.Generic.IReadOnlyList<InformationOffer> Offers(InformationMethod method);
        bool TryPrepare(InformationMethod method, string source, string subject, double now, out InformationBrief brief, out string reason);
        bool IsAvailable(string source, string station);
        bool TryComplete(string source, string station, int price, out string reason);
    }
    public interface IInformationContactLocation
    {
        bool TryReadContactCell(string source, string station, out CellCoord cell);
    }
}
