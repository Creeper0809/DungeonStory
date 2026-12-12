using System;
using System.Collections.Generic;
using DungeonStory.World.WorldMap;

namespace DungeonStory.World.Intelligence
{
    public sealed class KnowledgeArchive
    {
        private readonly HexWorld world;
        private readonly HashSet<HexCoord> known = new HashSet<HexCoord>();
        private readonly HashSet<string> sites = new HashSet<string>(StringComparer.Ordinal);
        private readonly HashSet<string> receipts = new HashSet<string>(StringComparer.Ordinal);
        private readonly List<InformationReport> reports = new List<InformationReport>();
        private readonly Dictionary<string, PartySighting> parties = new(StringComparer.Ordinal);
        private IReadOnlyList<PartySighting> partySnapshot = Array.Empty<PartySighting>();
        private long shownParties = -1;
        public long PartyRevision { get; private set; }
        public IReadOnlyList<PartySighting> KnownParties
        {
            get
            {
                if (shownParties == PartyRevision) return partySnapshot;
                var rows = new List<PartySighting>(parties.Values); rows.Sort((a, b) => string.CompareOrdinal(a.Party, b.Party));
                partySnapshot = rows.AsReadOnly(); shownParties = PartyRevision; return partySnapshot;
            }
        }
        public bool IsEnabled => world != null;
        public double Now { get; private set; }
        public long Revision { get; private set; }
        public IReadOnlyList<InformationReport> Reports { get; }
        public IKnowledgeQuery Query { get; }
        public KnowledgeArchive(HexWorld world, int initialRadius = 1)
        {
            if (initialRadius < 0) throw new ArgumentOutOfRangeException(nameof(initialRadius));
            this.world = world; Reports = reports.AsReadOnly(); Query = new QueryPort(this);
            if (world == null) return;
            Reveal(world.Home, initialRadius);
            foreach (var site in world.Sites) if (known.Contains(site.Cell)) sites.Add(site.Id);
        }
        public bool IsKnown(HexCoord cell) => world == null || known.Contains(cell);
        public bool HasSite(string id) => !string.IsNullOrWhiteSpace(id) && (world == null || sites.Contains(id));
        public bool TryObserveParty(PartySighting sighting, out string reason)
        {
            if (!ValidSighting(sighting, Now)) { reason = "잘못된 부대 관측 보고입니다."; return false; }
            if (parties.TryGetValue(sighting.Party, out var previous) && previous.ObservedAt > sighting.ObservedAt)
            { reason = "이미 받은 보고보다 오래된 관측입니다."; return false; }
            parties[sighting.Party] = sighting; PartyRevision++;
            if (Reveal(sighting.Cell, 0)) Revision++;
            reason = null; return true;
        }
        private bool ValidSighting(PartySighting sighting, double now) => world != null && !string.IsNullOrWhiteSpace(sighting.Party) &&
            !string.IsNullOrWhiteSpace(sighting.Label) && !string.IsNullOrWhiteSpace(sighting.Faction) && world.TryGetCell(sighting.Cell, out _) &&
            Finite(sighting.ObservedAt) && Finite(sighting.ExpiresAt) && sighting.ObservedAt >= 0 && sighting.ObservedAt <= now && sighting.ExpiresAt >= sighting.ObservedAt;
        public void Advance(double seconds)
        {
            if (!Finite(seconds) || seconds < 0 || !Finite(Now + seconds)) throw new ArgumentOutOfRangeException(nameof(seconds));
            Now += seconds;
        }
        public void RevealTravelCell(HexCoord cell, int radius = 1)
        {
            if (world == null) return;
            if (radius < 0 || !world.TryGetCell(cell, out _)) throw new ArgumentException("Travel reveal requires a region cell and nonnegative radius.");
            bool changed = Reveal(cell, radius);
            foreach (var site in world.Sites) if (cell.DistanceTo(site.Cell) <= radius) changed |= sites.Add(site.Id);
            if (changed) Revision++;
        }
        public bool TryReceive(InformationReport report, out string reason)
        {
            if (!CanReceive(report, out reason)) return false;
            receipts.Add(report.Id);
            reports.Add(report); Reveal(report.Center, report.RevealRadius);
            if (report.SiteId != null) sites.Add(report.SiteId);
            Revision++; reason = null; return true;
        }
        public bool CanReceive(InformationReport report, out string reason)
        {
            if (!Validate(report, Now, out reason)) return false;
            if (receipts.Contains(report.Id)) { reason = "Report already received: " + report.Id; return false; }
            return true;
        }
        public bool TryReadForecast(string subject, out InformationForecast view)
        {
            var latest = new Dictionary<string, InformationReport>(StringComparer.Ordinal);
            foreach (var report in reports)
            {
                if (report.Subject != subject || !report.EarliestArrival.HasValue) continue;
                if (!latest.TryGetValue(report.Origin, out var previous) || report.ObservedAt > previous.ObservedAt ||
                    (report.ObservedAt == previous.ObservedAt && report.ReceivedAt >= previous.ReceivedAt)) latest[report.Origin] = report;
            }
            int active = 0;
            foreach (var report in latest.Values) if (report.ExpiresAt > Now) active++;
            bool stale = active == 0;
            double earliest = double.PositiveInfinity, latestTime = double.NegativeInfinity;
            double intersectionStart = double.NegativeInfinity, intersectionEnd = double.PositiveInfinity;
            int count = 0;
            foreach (var report in latest.Values)
            {
                if (!stale && report.ExpiresAt <= Now) continue;
                count++; double start = report.EarliestArrival.Value, end = report.LatestArrival.Value;
                earliest = Math.Min(earliest, start); latestTime = Math.Max(latestTime, end);
                intersectionStart = Math.Max(intersectionStart, start); intersectionEnd = Math.Min(intersectionEnd, end);
            }
            if (count == 0) { view = default; return false; }
            view = new InformationForecast(subject, earliest, latestTime, count, intersectionStart > intersectionEnd, stale); return true;
        }
        private bool Validate(InformationReport r, double time, out string reason)
        {
            reason = "Invalid information report.";
            if (world == null) { reason = "Information is disabled for a legacy world."; return false; }
            if (string.IsNullOrWhiteSpace(r.Id) || string.IsNullOrWhiteSpace(r.Origin) || string.IsNullOrWhiteSpace(r.Subject) ||
                string.IsNullOrWhiteSpace(r.SourceLabel) || !Finite(r.ObservedAt) || !Finite(r.ReceivedAt) || !Finite(r.ExpiresAt) ||
                r.ObservedAt < 0 || r.ReceivedAt < r.ObservedAt || r.ReceivedAt > time || r.ExpiresAt < r.ReceivedAt ||
                r.RevealRadius < 0 || !world.TryGetCell(r.Center, out _)) return false;
            if (r.EarliestArrival.HasValue != r.LatestArrival.HasValue) return false;
            if (r.EarliestArrival.HasValue && (!Finite(r.EarliestArrival.Value) || !Finite(r.LatestArrival.Value) ||
                r.EarliestArrival.Value < r.ObservedAt || r.LatestArrival.Value < r.EarliestArrival.Value)) return false;
            if (r.SiteId != null && (!world.TryGetSite(r.SiteId, out var site) || r.Center.DistanceTo(site.Cell) > r.RevealRadius))
            { reason = "Report site is missing or outside its revealed region: " + r.SiteId; return false; }
            reason = null; return true;
        }
        private bool Reveal(HexCoord center, int radius)
        {
            bool changed = false;
            int extent = Math.Min(radius, world.Radius * 2);
            for (int q = Math.Max(-world.Radius, center.Q - extent); q <= Math.Min(world.Radius, center.Q + extent); q++)
                for (int r = Math.Max(-world.Radius, center.R - extent); r <= Math.Min(world.Radius, center.R + extent); r++)
                {
                    var cell = new HexCoord(q,r);
                    if (center.DistanceTo(cell) <= extent && world.TryGetCell(cell,out _)) changed |= known.Add(cell);
                }
            return changed;
        }
        private sealed class QueryPort : IKnowledgeQuery
        {
            private readonly KnowledgeArchive owner;
            internal QueryPort(KnowledgeArchive owner) => this.owner = owner;
            public IReadOnlyList<InformationReport> Reports => owner.Reports;
            public IReadOnlyList<PartySighting> KnownParties => owner.KnownParties;
            public double Now => owner.Now;
            public long Revision => owner.Revision;
            public long PartyRevision => owner.PartyRevision;
            public bool IsEnabled => owner.IsEnabled;
            public bool IsKnown(HexCoord cell) => owner.IsKnown(cell);
            public bool HasSite(string id) => owner.HasSite(id);
            public bool TryReadForecast(string subject, out InformationForecast view) => owner.TryReadForecast(subject, out view);
        }
        private static bool Finite(double value) => !double.IsNaN(value) && !double.IsInfinity(value);
        public KnowledgeCheckpoint Capture()
        {
            var result = new KnowledgeCheckpoint { Enabled = IsEnabled, WorldSeed = world?.Seed ?? 0, WorldRadius = world?.Radius ?? 0,
                Version = 2, Now = Now, KnownCells = new KnowledgeCellRow[known.Count], KnownSites = new string[sites.Count], Reports = new InformationReportRow[reports.Count],
                Parties = new PartySightingRow[parties.Count] };
            int i = 0; foreach (var cell in known) result.KnownCells[i++] = new KnowledgeCellRow { Q = cell.Q, R = cell.R };
            sites.CopyTo(result.KnownSites);
            for (i = 0; i < reports.Count; i++) result.Reports[i] = InformationReportRow.From(reports[i]);
            i = 0; foreach (var party in parties.Values) result.Parties[i++] = PartySightingRow.From(party);
            return result;
        }
        public void Restore(KnowledgeCheckpoint saved)
        {
            if (saved == null || saved.Version < 1 || saved.Version > 2 || saved.Enabled != IsEnabled || saved.WorldSeed != (world?.Seed ?? 0) ||
                saved.WorldRadius != (world?.Radius ?? 0) || !Finite(saved.Now) || saved.Now < 0 ||
                saved.KnownCells == null || saved.KnownSites == null || saved.Reports == null || saved.Version >= 2 && saved.Parties == null) throw new ArgumentException("Invalid or mismatched knowledge checkpoint.");
            var restoredKnown = new HashSet<HexCoord>(); var restoredSites = new HashSet<string>(StringComparer.Ordinal);
            var restoredIds = new HashSet<string>(StringComparer.Ordinal); var restoredReports = new List<InformationReport>();
            foreach (var row in saved.KnownCells)
            {
                if (row == null) throw new ArgumentException("Null known cell.");
                var cell = new HexCoord(row.Q, row.R);
                if (world == null || !world.TryGetCell(cell, out _) || !restoredKnown.Add(cell)) throw new ArgumentException("Invalid or duplicate known cell.");
            }
            foreach (var id in saved.KnownSites)
                if (world == null || !world.TryGetSite(id, out var site) || !restoredKnown.Contains(site.Cell) || !restoredSites.Add(id))
                    throw new ArgumentException("Invalid or duplicate known site.");
            foreach (var row in saved.Reports)
            {
                if (row == null) throw new ArgumentException("Null information report.");
                var report = row.ToReport();
                if (!Validate(report, saved.Now, out var reason) || !restoredIds.Add(report.Id)) throw new ArgumentException(reason ?? "Duplicate saved report.");
                foreach (var cell in world.Cells)
                    if (report.Center.DistanceTo(cell.Cell) <= report.RevealRadius && !restoredKnown.Contains(cell.Cell)) throw new ArgumentException("Saved report reveal is missing.");
                if (report.SiteId != null && !restoredSites.Contains(report.SiteId)) throw new ArgumentException("Saved report site is missing.");
                restoredReports.Add(report);
            }
            if (world != null && !restoredKnown.Contains(world.Home)) throw new ArgumentException("Saved knowledge is missing its home cell.");
            var restoredParties = new Dictionary<string, PartySighting>(StringComparer.Ordinal);
            foreach (var row in saved.Version >= 2 ? saved.Parties : Array.Empty<PartySightingRow>())
                if (row == null || !ValidSighting(row.Value, saved.Now) || !restoredKnown.Contains(row.Value.Cell) || !restoredParties.TryAdd(row.party, row.Value))
                    throw new ArgumentException("Invalid or duplicate saved party sighting.");
            known.Clear(); known.UnionWith(restoredKnown); sites.Clear(); sites.UnionWith(restoredSites);
            receipts.Clear(); receipts.UnionWith(restoredIds); reports.Clear(); reports.AddRange(restoredReports); Now = saved.Now; Revision++;
            parties.Clear(); foreach (var row in restoredParties) parties.Add(row.Key, row.Value); PartyRevision++;
        }
    }
}
