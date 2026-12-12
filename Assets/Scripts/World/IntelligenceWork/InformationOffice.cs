using System;
using System.Collections.Generic;
using DungeonStory.World.Residents;
using DungeonStory.World.Spatial;
using DungeonStory.World.WorldMap;

namespace DungeonStory.World.Intelligence
{
    // Owns acquisition sessions. The archive owns knowledge; resident AI owns reaching a contact.
    public sealed class InformationOffice : IResidentStationWork, IResidentResumableStationWork
    {
        private readonly Func<bool> canEdit;
        private readonly Action<string, string> record;
        private readonly Dictionary<InformationChannel, IInformationSource> sources = new();
        private readonly Dictionary<string, InformationMethod> methods = new(StringComparer.Ordinal);
        private readonly List<InformationSession> sessions = new();
        private long nextId;
        public bool IsCompletingService { get; private set; }
        public IInformationOffice Access { get; }
        public KnowledgeArchive Knowledge { get; private set; } = new(null);
        public IReadOnlyList<InformationMethod> Methods { get; private set; } = Array.Empty<InformationMethod>();
        public IReadOnlyList<InformationRequestView> Requests => sessions.Count == 0
            ? Array.Empty<InformationRequestView>() : sessions.ConvertAll(s => new InformationRequestView(s)).AsReadOnly();
        public InformationOffice(Func<bool> canEdit, Action<string, string> record, params IInformationSource[] sources)
        {
            this.canEdit = canEdit ?? throw new ArgumentNullException(nameof(canEdit));
            this.record = record ?? throw new ArgumentNullException(nameof(record));
            Access = new AccessPort(this);
            foreach (var source in sources) this.sources.Add(source.Channel, source);
        }
        private sealed class AccessPort : IInformationOffice
        {
            private readonly InformationOffice owner;
            internal AccessPort(InformationOffice owner) => this.owner = owner;
            public IKnowledgeQuery Knowledge => owner.Knowledge.Query;
            public IReadOnlyList<InformationMethod> Methods => owner.Methods;
            public IReadOnlyList<InformationRequestView> Requests => owner.Requests;
            public IReadOnlyList<InformationOffer> Offers(string method) => owner.Offers(method);
            public bool TryRequest(string methodId, string sourceId, string subject, out string reason) => owner.TryRequest(methodId, sourceId, subject, out reason);
            public bool TryCancel(long id, out string reason) => owner.TryCancel(id, out reason);
            public bool IsInterviewing(string source) => owner.IsInterviewing(source);
        }
        public void ConnectSources(params IInformationSource[] providers)
        {
            if (sources.Count != 0) throw new InvalidOperationException("Information sources already connected.");
            foreach (var provider in providers) sources.Add(provider.Channel, provider);
        }
        public void Configure(HexWorld world, IReadOnlyList<InformationMethod> definitions, int initialRadius = 1)
        {
            if (methods.Count != 0 || sessions.Count != 0 || Knowledge.Now != 0) throw new InvalidOperationException("Information already configured.");
            var copy = new List<InformationMethod>(definitions);
            var staged = new Dictionary<string, InformationMethod>(StringComparer.Ordinal);
            foreach (var method in copy) if (method == null || !staged.TryAdd(method.Id, method)) throw new ArgumentException("Duplicate information method.");
            var archive = new KnowledgeArchive(world, initialRadius);
            foreach (var pair in staged) methods.Add(pair.Key, pair.Value);
            Methods = copy.AsReadOnly(); Knowledge = archive;
        }
        public IReadOnlyList<InformationOffer> Offers(string method) => methods.TryGetValue(method ?? "", out var rule) &&
            sources.TryGetValue(rule.Channel, out var source) ? source.Offers(rule) : Array.Empty<InformationOffer>();

        //////////////////////////////
        // API 영역
        //////////////////////////////
        public bool TryRequest(string methodId, string sourceId, string subject, out string reason)
        {
            reason = "현재 요청할 수 없는 정보입니다.";
            if (IsCompletingService || !canEdit() || !Knowledge.IsEnabled || !methods.TryGetValue(methodId ?? "", out var method) ||
                !sources.TryGetValue(method.Channel, out var source)) return false;
            if (!source.TryPrepare(method, sourceId, subject, Knowledge.Now, out var brief, out reason)) return false;
            string contact = brief.SourceId ?? sourceId;
            if (string.IsNullOrWhiteSpace(contact)) { reason = "정보원이 지정되지 않았습니다."; return false; }
            foreach (var session in sessions)
                if (session.Source == contact) { reason = "이 정보원은 이미 다른 탐문에 응하고 있습니다."; return false; }
            var sessionId = checked(nextId + 1);
            var pending = new InformationSession(sessionId, method, contact, brief, Knowledge.Now);
            if (!ValidateReport(pending, out reason)) return false;
            var proposed = pending.Report(Knowledge.Now);
            foreach (var report in Knowledge.Reports)
                if (report.Origin == brief.Origin && report.Subject == brief.Subject)
                {
                    bool betterForecast = proposed.EarliestArrival.HasValue && (!report.EarliestArrival.HasValue ||
                        proposed.LatestArrival.Value - proposed.EarliestArrival.Value < report.LatestArrival.Value - report.EarliestArrival.Value);
                    if (proposed.RevealRadius <= report.RevealRadius && !betterForecast)
                    { reason = "이미 받은 정보입니다. 더 자세한 보고나 새로운 출처가 필요합니다."; return false; }
                }
            if (method.RequiredWork > 0 && string.IsNullOrWhiteSpace(brief.StationId))
            { reason = "정보원을 만날 시설이 없습니다."; return false; }
            if (method.RequiredWork == 0)
            {
                // Source payment is performed after all evidence validation; no side effects on refusal.
                if (!ValidateReport(pending, out reason) || !TryCompleteSource(pending, out reason)) return false;
                Receive(pending, null);
            }
            else sessions.Add(pending);
            nextId = sessionId; reason = null; return true;
        }
        public bool TryCancel(long id, out string reason)
        {
            if (!canEdit()) { reason = "월드 처리 후 다시 시도하세요."; return false; }
            var session = sessions.Find(s => s.Id == id);
            if (session == null) { reason = "진행 중인 탐문이 없습니다."; return false; }
            sessions.Remove(session); reason = null; return true;
        }
        private bool ValidateReport(InformationSession session, out string reason)
        {
            return Knowledge.CanReceive(session.Report(Knowledge.Now), out reason);
        }
        private void Receive(InformationSession session, string worker)
        {
            if (!Knowledge.TryReceive(session.Report(Knowledge.Now), out var error)) throw new InvalidOperationException(error);
            if (worker != null) record(worker, session.Method.Label + " · " + session.Brief.Label);
        }
        private bool TryCompleteSource(InformationSession session, out string reason)
        {
            if (IsCompletingService) throw new InvalidOperationException("Information service completion cannot reenter.");
            IsCompletingService = true;
            try { return sources[session.Method.Channel].TryComplete(session.Source, session.Brief.StationId, session.Method.Price, out reason); }
            finally { IsCompletingService = false; }
        }
        public void Advance(double seconds)
        {
            Knowledge.Advance(seconds);
            for (int i = sessions.Count - 1; i >= 0; i--)
            {
                var session = sessions[i];
                if (Knowledge.Now - session.Observed > session.Method.Lifetime)
                { session.Problem = "대화 가능 시간이 지났습니다. 취소 후 새로 요청하세요."; session.Release(); continue; }
                if (!sources[session.Method.Channel].IsAvailable(session.Source, session.Brief.StationId))
                { session.Problem = "정보원이 자리를 떠났습니다. 취소하거나 돌아온 뒤 다시 요청하세요."; session.Release(); continue; }
                if (!session.Present) continue;
                session.Work = Math.Min(session.Method.RequiredWork, session.Work + seconds);
                if (session.Work < session.Method.RequiredWork) continue;
                string worker = session.Worker;
                if (!ValidateReport(session, out var reason)) { session.Problem = reason; session.Release(); continue; }
                if (!TryCompleteSource(session, out reason))
                { session.Problem = reason; session.Release(); continue; }
                Receive(session, worker); sessions.RemoveAt(i);
            }
        }
        public void ObserveTravel(HexCoord cell) => Knowledge.RevealTravelCell(cell);
        public void RecordReconnaissance(string site, string resident, HexCoord cell)
        {
            foreach (var method in Methods)
                if (method.Channel == InformationChannel.Reconnaissance)
                {
                    var report = new InformationReport("report:" + checked(++nextId), "scout:" + resident + ":" + nextId,
                        "site:" + site, "답사 · " + resident, Knowledge.Now, Knowledge.Now, Knowledge.Now + method.Lifetime,
                        cell, method.RevealRadius, site);
                    if (!Knowledge.TryReceive(report, out var reason)) throw new InvalidOperationException(reason);
                    record(resident, "답사 보고 · " + site); return;
                }
        }
        public void LearnStartingSite(string site, HexWorld world)
        {
            if (world == null || !world.TryGetSite(site, out var target)) throw new ArgumentException("Unknown starting intelligence site: " + site);
            if (!Knowledge.TryReceive(new InformationReport("starting:" + site, "starting-map", "site:" + site,
                "시작 지도 · " + target.Label, 0, 0, double.MaxValue, target.Cell, 0, site), out var reason)) throw new ArgumentException(reason);
        }
        public IEnumerable<string> AssignedResidents { get { foreach (var session in sessions) if (session.Worker != null) yield return session.Worker; } }
        public bool IsInterviewing(string source)
        {
            foreach (var s in sessions)
                if (s.Source == source && s.Problem == null && s.Method.Channel == InformationChannel.Guest &&
                    Knowledge.Now - s.Observed <= s.Method.Lifetime) return true;
            return false;
        }
        private InformationSession Assigned(string resident)
        {
            if (resident == null) return null;
            foreach (var session in sessions) if (session.Worker == resident) return session;
            return null;
        }
        public bool HoldsAssignment(string resident, string station)
        {
            var session = Assigned(resident);
            return session != null && (station == null || session.Brief.StationId == station);
        }
        private static readonly Footprint contactShape = new(new[] { new CellCoord(0, 0) }, OccupancyLayer.Utility, SupportRequirement.None);
        public bool TryReadApproach(string station, out WorkplaceApproach target)
        {
            target = default;
            if (station == null) return false;
            foreach (var session in sessions)
                if (session.Problem == null && session.Brief.StationId == station &&
                    sources[session.Method.Channel] is IInformationContactLocation location &&
                    sources[session.Method.Channel].IsAvailable(session.Source, station) &&
                    location.TryReadContactCell(session.Source, station, out var cell))
                { target = new WorkplaceApproach(station, session.Id, cell, contactShape); return true; }
            return false;
        }
        public bool IsCurrent(WorkplaceApproach target) => TryReadApproach(target.Id, out var current) &&
            target.Revision == current.Revision && target.Origin == current.Origin;
        private static readonly IReadOnlyList<(string kind, StationDutyOptions options)> duties = Array.AsReadOnly(new[]
        { (ResidentWorkKinds.Intelligence, new StationDutyOptions(false, true, "Gathering information")) });
        IReadOnlyList<(string kind, StationDutyOptions options)> IResidentStationWork.Duties => duties;
        bool IResidentStationWork.HasStationWork => sessions.Exists(s => s.Worker == null && s.Problem == null);
        bool IResidentStationWork.TryClaimStation(string resident, string kind, Func<string, bool> canReach)
        {
            if (kind != ResidentWorkKinds.Intelligence || string.IsNullOrWhiteSpace(resident) || canReach == null || HoldsAssignment(resident, null)) return false;
            foreach (var s in sessions)
                if (s.Worker == null && s.Problem == null && sources[s.Method.Channel].IsAvailable(s.Source, s.Brief.StationId) && canReach(s.Brief.StationId))
                { s.Worker = resident; return true; }
            return false;
        }
        bool IResidentStationWork.TryGetCommittedWorkKind(string resident, out string kind)
        { kind = HoldsAssignment(resident, null) ? ResidentWorkKinds.Intelligence : null; return kind != null; }
        bool IResidentStationWork.TryGetAssignedStation(string resident, out string station)
        { station = Assigned(resident)?.Brief.StationId; return station != null; }
        void IResidentStationWork.ReleaseStationClaim(string resident) => Assigned(resident)?.Release();
        void IResidentStationWork.ReportPresence(string resident, string station, CellCoord? stand)
        { var s = Assigned(resident); if (s != null && s.Brief.StationId == station) s.Present = stand.HasValue; }
        void IResidentStationWork.ReportUnreachable(string resident, string station)
        { var s = Assigned(resident); if (s?.Brief.StationId == station) { s.Problem = "정보원까지 이동할 수 없습니다."; s.Release(); } }

        bool IResidentResumableStationWork.TryCaptureWork(string resident, out ResidentStationWorkToken token)
        {
            token = default;
            var session = Assigned(resident);
            if (session == null || session.Problem != null) return false;
            token = new ResidentStationWorkToken(ResidentWorkKinds.Intelligence, session.Brief.StationId,
                session.WorkKey);
            return true;
        }
        private InformationSession FindWork(in ResidentStationWorkToken token)
        {
            if (token.Kind != ResidentWorkKinds.Intelligence || token.Work == null) return null;
            foreach (var session in sessions)
                if (session.Problem == null && session.Brief.StationId == token.Station &&
                    session.WorkKey == token.Work) return session;
            return null;
        }
        bool IResidentResumableStationWork.HasWork(string resident, in ResidentStationWorkToken token) => FindWork(token) != null;
        bool IResidentResumableStationWork.TryResumeWork(string resident, in ResidentStationWorkToken token, Func<string, bool> canReach)
        {
            var session = FindWork(token);
            if (string.IsNullOrWhiteSpace(resident) || canReach == null || session == null ||
                Knowledge.Now - session.Observed > session.Method.Lifetime ||
                !sources[session.Method.Channel].IsAvailable(session.Source, session.Brief.StationId)) return false;
            var assigned = Assigned(resident);
            if (assigned != null) return assigned == session && canReach(token.Station);
            if (session.Worker != null || !canReach(token.Station)) return false;
            session.Worker = resident;
            return true;
        }

        public InformationCheckpoint Capture()
        {
            var result = new InformationCheckpoint { nextId = nextId, knowledge = Knowledge.Capture(), sessions = new SavedInformationSession[sessions.Count] };
            for (int i = 0; i < sessions.Count; i++) result.sessions[i] = sessions[i].Capture();
            return result;
        }
        public void RestoreLegacy(HexWorld world) { Knowledge = new KnowledgeArchive(world, world?.Radius ?? 1); sessions.Clear(); nextId = 0; }
        public void Restore(InformationCheckpoint saved, HexWorld world)
        {
            if (saved == null || saved.nextId < 0 || saved.sessions == null) throw new ArgumentException("Missing information checkpoint.");
            var archive = new KnowledgeArchive(world); archive.Restore(saved.knowledge);
            var receipts = new HashSet<string>(StringComparer.Ordinal);
            foreach (var report in archive.Reports)
            {
                receipts.Add(report.Id);
                if (report.Id.StartsWith("report:",StringComparison.Ordinal) &&
                    (!long.TryParse(report.Id.AsSpan(7),out long reportId) || reportId <= 0 || reportId > saved.nextId))
                    throw new ArgumentException("Information receipt exceeds its saved sequence.");
            }
            var staged = new List<InformationSession>(); var ids = new HashSet<long>(); var contacts = new HashSet<string>(); var workers = new HashSet<string>();
            foreach (var row in saved.sessions)
            {
                if (row == null || row.id <= 0 || row.id > saved.nextId || receipts.Contains("report:" + row.id) || !ids.Add(row.id) || !contacts.Add(row.source) ||
                    !methods.TryGetValue(row.method ?? "", out var method) || !sources.ContainsKey(method.Channel) || method.RequiredWork <= 0 ||
                    !double.IsFinite(row.work) || row.work < 0 || row.work > method.RequiredWork ||
                    !double.IsFinite(row.observed) || row.observed < 0 || row.observed > archive.Now ||
                    string.IsNullOrWhiteSpace(row.source) || string.IsNullOrWhiteSpace(row.station) ||
                    !string.IsNullOrEmpty(row.worker) && !workers.Add(row.worker)) throw new ArgumentException("Invalid saved inquiry.");
                var s = new InformationSession(row.id, method, row.source,
                    new InformationBrief(row.origin, row.subject, row.label, row.station, new HexCoord(row.q,row.r),
                        string.IsNullOrEmpty(row.site) ? null : row.site, row.hasArrival ? (double?)row.arrival : null), row.observed);
                s.Work = row.work; s.Worker = string.IsNullOrEmpty(row.worker) ? null : row.worker; s.Problem = string.IsNullOrEmpty(row.problem) ? null : row.problem;
                var probe = new KnowledgeArchive(world); probe.Advance(archive.Now);
                if (!probe.TryReceive(s.Report(archive.Now), out var error)) throw new ArgumentException(error);
                staged.Add(s);
            }
            Knowledge = archive; nextId = saved.nextId; sessions.Clear(); sessions.AddRange(staged);
        }
    }
    internal sealed class InformationSession
    {
        internal readonly long Id; internal readonly string WorkKey; internal readonly InformationMethod Method; internal readonly string Source;
        internal readonly InformationBrief Brief; internal readonly double Observed;
        internal string Worker, Problem; internal bool Present; internal double Work;
        internal InformationSession(long id, InformationMethod method, string source, InformationBrief brief, double observed)
        { Id = id; WorkKey = id.ToString(System.Globalization.CultureInfo.InvariantCulture); Method = method; Source = source; Brief = brief; Observed = observed; }
        internal void Release() { Worker = null; Present = false; }
        internal InformationReport Report(double now) => new("report:" + Id, Brief.Origin, Brief.Subject, Method.Label + " · " + Brief.Label,
            Observed, now, Math.Max(now, Observed + Method.Lifetime), Brief.Center, Method.RevealRadius, Brief.SiteId,
            Brief.Arrival.HasValue ? Math.Max(Observed, Brief.Arrival.Value - Method.ForecastError) : (double?)null,
            Brief.Arrival.HasValue ? Brief.Arrival.Value + Method.ForecastError : (double?)null);
        internal SavedInformationSession Capture() => new() { id = Id, method = Method.Id, source = Source, origin = Brief.Origin,
            subject = Brief.Subject, label = Brief.Label, station = Brief.StationId, q = Brief.Center.Q, r = Brief.Center.R,
            site = Brief.SiteId, hasArrival = Brief.Arrival.HasValue, arrival = Brief.Arrival.GetValueOrDefault(), observed = Observed,
            worker = Worker, work = Work, problem = Problem };
    }
    public readonly struct InformationRequestView
    {
        public long Id { get; } public string Label { get; } public string Worker { get; } public string Problem { get; } public double Progress { get; }
        internal InformationRequestView(InformationSession s) { Id = s.Id; Label = s.Method.Label; Worker = s.Worker; Problem = s.Problem; Progress = s.Work/s.Method.RequiredWork; }
    }
    [Serializable] public sealed class InformationCheckpoint
    { public long nextId; public KnowledgeCheckpoint knowledge; public SavedInformationSession[] sessions; }
    [Serializable] public sealed class SavedInformationSession
    {
        public long id; public string method, source, origin, subject, label, station, site, worker, problem;
        public int q,r; public bool hasArrival; public double observed, arrival, work;
    }
}
