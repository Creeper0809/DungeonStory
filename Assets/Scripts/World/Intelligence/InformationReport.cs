using System;
using DungeonStory.World.WorldMap;

namespace DungeonStory.World.Intelligence
{
    public readonly struct InformationReport
    {
        public string Id { get; }
        public string Origin { get; }
        public string Subject { get; }
        public string SourceLabel { get; }
        public double ObservedAt { get; }
        public double ReceivedAt { get; }
        public double ExpiresAt { get; }
        public HexCoord Center { get; }
        public int RevealRadius { get; }
        public string SiteId { get; }
        public double? EarliestArrival { get; }
        public double? LatestArrival { get; }
        public InformationReport(string id, string origin, string subject, string sourceLabel, double observedAt,
            double receivedAt, double expiresAt, HexCoord center, int revealRadius, string siteId = null,
            double? earliestArrival = null, double? latestArrival = null)
        {
            Id = id; Origin = origin; Subject = subject; SourceLabel = sourceLabel; ObservedAt = observedAt;
            ReceivedAt = receivedAt; ExpiresAt = expiresAt; Center = center; RevealRadius = revealRadius;
            SiteId = siteId; EarliestArrival = earliestArrival; LatestArrival = latestArrival;
        }
    }

    public readonly struct InformationForecast
    {
        public string Subject { get; }
        public double EarliestArrival { get; }
        public double LatestArrival { get; }
        public int IndependentSources { get; }
        public bool Conflicting { get; }
        public bool IsStale { get; }
        internal InformationForecast(string subject, double earliest, double latest, int sources, bool conflicting, bool stale)
        { Subject = subject; EarliestArrival = earliest; LatestArrival = latest; IndependentSources = sources; Conflicting = conflicting; IsStale = stale; }
    }

    [Serializable]
    public sealed class KnowledgeCheckpoint
    {
        public int Version = 1;
        public bool Enabled;
        public int WorldSeed;
        public int WorldRadius;
        public double Now;
        public KnowledgeCellRow[] KnownCells;
        public string[] KnownSites;
        public InformationReportRow[] Reports;
        public PartySightingRow[] Parties;
    }
    [Serializable]
    public sealed class KnowledgeCellRow { public int Q; public int R; }
    [Serializable]
    public sealed class InformationReportRow
    {
        public string Id, Origin, Subject, SourceLabel, SiteId;
        public double ObservedAt, ReceivedAt, ExpiresAt;
        public int Q, R, RevealRadius;
        public bool HasArrival;
        public double EarliestArrival, LatestArrival;
        internal InformationReport ToReport() => new InformationReport(Id, Origin, Subject, SourceLabel, ObservedAt,
            ReceivedAt, ExpiresAt, new HexCoord(Q, R), RevealRadius, string.IsNullOrEmpty(SiteId) ? null : SiteId,
            HasArrival ? (double?)EarliestArrival : null, HasArrival ? (double?)LatestArrival : null);
        internal static InformationReportRow From(InformationReport r) => new InformationReportRow
        { Id = r.Id, Origin = r.Origin, Subject = r.Subject, SourceLabel = r.SourceLabel, SiteId = r.SiteId,
            ObservedAt = r.ObservedAt, ReceivedAt = r.ReceivedAt, ExpiresAt = r.ExpiresAt, Q = r.Center.Q, R = r.Center.R,
            RevealRadius = r.RevealRadius, HasArrival = r.EarliestArrival.HasValue,
            EarliestArrival = r.EarliestArrival.GetValueOrDefault(), LatestArrival = r.LatestArrival.GetValueOrDefault() };
    }
}
