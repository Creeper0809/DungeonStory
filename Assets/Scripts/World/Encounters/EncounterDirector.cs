using System;
using System.Collections.Generic;
using System.Globalization;
using DungeonStory.World.Travel;
using DungeonStory.World.WorldMap;

namespace DungeonStory.World.Encounters
{
    internal sealed class EncounterSession
    {
        internal readonly string Id, Decider, Other;
        internal readonly HexCoord Cell;
        internal readonly EncounterRule Rule;
        internal readonly TravelHold Hold;
        internal readonly bool VisibleToPlayer;
        internal EncounterPhase Phase;
        internal EncounterOption Chosen;
        internal string Operation, Summary = "", Problem;
        internal EncounterActionResult Pending;
        internal EncounterView LastView;
        internal EncounterSession(string id, EncounterFacts facts, EncounterRule rule, TravelHold hold)
        {
            Id = id; Decider = facts.Decider.Id; Other = facts.Other.Id; Cell = facts.Cell; Rule = rule; Hold = hold;
            VisibleToPlayer = facts.Decider.Definition.PlayerControlled || facts.Other.Definition.PlayerControlled;
        }
    }

    public sealed class EncounterDirector
    {
        private readonly IEncounterTravel travel;
        private readonly EncounterContacts contacts = new();
        private HexWorld world;
        private FactionRelations relations;
        private readonly Dictionary<string, EncounterPartyPolicy> policies = new(StringComparer.Ordinal);
        private readonly Dictionary<string, EncounterSession> sessions = new(StringComparer.Ordinal);
        private readonly Dictionary<(string first, string second), (HexCoord first, HexCoord second)> blocked = new();
        private readonly Dictionary<(string observer, string target), (HexCoord cell, double time)> observations = new();
        private readonly HashSet<(string observer, string target)> visibleNow = new();
        private readonly List<(string first, string second)> expired = new();
        private readonly List<string> sessionIds = new();
        private IReadOnlyList<EncounterView> view = Array.Empty<EncounterView>();
        private long shownRevision = -1, sequence;
        private bool advancing;
        public long Revision { get; private set; }
        public string Problem { get; private set; }
        public bool OwnsOperation(string id)
        {
            foreach (var session in sessions.Values)
                if (session.Phase != EncounterPhase.Complete && session.Operation == id) return true;
            return false;
        }
        public event Action<EncounterObservation> Observed;
        public event Action<EncounterContext, string> Resolved;
        public IReadOnlyList<EncounterView> Sessions
        {
            get
            {
                if (shownRevision == Revision) return view;
                var rows = new List<EncounterView>();
                foreach (var session in sessions.Values)
                {
                    if (!session.VisibleToPlayer) continue;
                    if (session.Phase != EncounterPhase.Complete && TryFacts(session.Decider, session.Other, session.Cell, out var facts))
                        session.LastView = new EncounterView(session, facts);
                    rows.Add(session.LastView);
                }
                view = rows.AsReadOnly(); shownRevision = Revision; return view;
            }
        }
        internal EncounterDirector(IEncounterTravel travel) { this.travel = travel ?? throw new ArgumentNullException(nameof(travel)); }

        internal void Configure(HexWorld map, FactionRelations factions, IReadOnlyList<EncounterPartyPolicy> definitions)
        {
            if (advancing || sessions.Count > 0) throw new InvalidOperationException("Encounters are active.");
            var pending = new Dictionary<string, EncounterPartyPolicy>(StringComparer.Ordinal);
            foreach (var policy in definitions ?? throw new ArgumentNullException(nameof(definitions)))
                if (policy == null || !pending.TryAdd(policy.PartyDefinition, policy)) throw new ArgumentException("Duplicate encounter party policy.");
            world = map; relations = factions ?? throw new ArgumentNullException(nameof(factions));
            policies.Clear(); foreach (var row in pending) policies.Add(row.Key, row.Value);
            blocked.Clear(); observations.Clear(); Revision++;
        }
        private bool TryFacts(string decider, string other, HexCoord? contact, out EncounterFacts facts)
        {
            facts = default;
            if (!travel.TryRead(decider, out var first) || !travel.TryRead(other, out var second) ||
                !policies.TryGetValue(first.Definition.Id, out var firstPolicy) || !policies.TryGetValue(second.Definition.Id, out var secondPolicy)) return false;
            facts = new EncounterFacts(first, second, relations.Between(first.Definition.Faction, second.Definition.Faction),
                firstPolicy.Visibility.CanObserve(world, first, second, contact), secondPolicy.Visibility.CanObserve(world, second, first, contact), contact ?? first.Cell);
            return true;
        }
        private static EncounterOption Choice(EncounterRule rule, string id)
        { foreach (var option in rule.Options) if (option.Id == id) return option; return null; }
        public bool TryChoose(string id, string choice, out string reason)
        {
            if (advancing || id == null || !sessions.TryGetValue(id, out var session) || session.Phase != EncounterPhase.Choosing ||
                !travel.TryRead(session.Decider, out var party) || !party.Definition.PlayerControlled)
                return Reject("플레이어가 결정할 수 있는 조우를 선택하세요.", out reason);
            return Start(session, choice, out reason);
        }
        private bool Start(EncounterSession session, string choice, out string reason)
        {
            if (!TryFacts(session.Decider, session.Other, session.Cell, out var facts) || !session.Rule.Matches(facts) ||
                Choice(session.Rule, choice) is not { } option)
                return Reject("현재 조우에 사용할 수 없는 선택입니다.", out reason);
            var context = new EncounterContext(session.Id, facts);
            if (!option.Action.TryStart(context, out var result, out reason)) { SetProblem(session, reason); return false; }
            session.Chosen = option; Accept(session, result, context); reason = session.Problem; return session.Problem == null;
        }
        public bool TryCancel(string id, out string reason)
        {
            if (advancing || id == null || !sessions.TryGetValue(id, out var session) || session.Phase != EncounterPhase.Running ||
                !TryFacts(session.Decider, session.Other, session.Cell, out var facts) || !session.VisibleToPlayer)
                return Reject("취소할 수 있는 진행 중 조우가 없습니다.", out reason);
            var context = new EncounterContext(session.Id, facts);
            if (!session.Chosen.Action.TryCancel(context, session.Operation, out var result, out reason)) { SetProblem(session, reason); return false; }
            Accept(session, result, context); reason = session.Problem; return session.Problem == null;
        }
        private void Accept(EncounterSession session, EncounterActionResult result, EncounterContext context)
        {
            if (result.Destinations == null || result.Captures == null || !result.Completed && string.IsNullOrWhiteSpace(result.OperationId))
                throw new InvalidOperationException("The encounter action returned an invalid result.");
            var nextPhase = result.Completed ? EncounterPhase.Completing : EncounterPhase.Running;
            bool changed = session.Operation != result.OperationId || session.Summary != result.Summary || session.Problem != null || session.Phase != nextPhase;
            session.Operation = result.OperationId; session.Summary = result.Summary;
            session.Pending = result; session.Problem = null;
            session.Phase = nextPhase; if (changed) Revision++;
            if (result.Completed) Commit(session, context);
        }
        private void Commit(EncounterSession session, EncounterContext context)
        {
            if (!travel.TryResolve(session.Hold, session.Pending.Destinations, session.Pending.Captures, out var reason)) { SetProblem(session, reason); return; }
            session.Phase = EncounterPhase.Complete; session.Problem = null;
            session.LastView = new EncounterView(session, context.Facts); Revision++;
            Resolved?.Invoke(context, session.Summary);
        }
        private void SetProblem(EncounterSession session, string reason)
        { if (session.Problem != reason) { session.Problem = reason; Revision++; } }
        private static bool Reject(string message, out string reason) { reason = message; return false; }

        internal void Advance()
        {
            if (world == null) return;
            if (advancing) throw new InvalidOperationException("Recursive encounter update.");
            advancing = true;
            try
            {
                sessionIds.Clear();
                foreach (var session in sessions.Values)
                {
                    if (session.Phase == EncounterPhase.Complete) continue;
                    if (!TryFacts(session.Decider, session.Other, session.Cell, out var facts)) throw new InvalidOperationException("Active encounter lost its participants.");
                    if (session.Phase == EncounterPhase.Choosing)
                    {
                        if (!facts.Decider.Definition.PlayerControlled) sessionIds.Add(session.Id);
                        continue;
                    }
                    var context = new EncounterContext(session.Id, facts);
                    if (session.Phase == EncounterPhase.Completing) Commit(session, context);
                    else if (session.Phase == EncounterPhase.Running)
                    {
                        if (!session.Chosen.Action.TryRead(context, session.Operation, out var result, out var reason)) SetProblem(session, reason);
                        else Accept(session, result, context);
                    }
                }
                foreach (var id in sessionIds) RetryAutomaticStart(sessions[id]);
                contacts.Scan(world, travel, policies); visibleNow.Clear(); expired.Clear();
                foreach (var row in blocked)
                {
                    var pair = row.Key;
                    if (!contacts.TryRead(pair.first, out var first) || !contacts.TryRead(pair.second, out var second) ||
                        !first.Held && !second.Held && (first.Cell != row.Value.first || second.Cell != row.Value.second) &&
                        !contacts.TryContact(first, second, out _)) expired.Add(pair);
                }
                foreach (var pair in expired) blocked.Remove(pair);
                foreach (var pair in contacts.Pairs)
                {
                    if (!travel.TryRead(pair.first, out var first) || !travel.TryRead(pair.second, out var second)) continue;
                    bool contact = contacts.TryContact(first, second, out var cell);
                    if (!TryFacts(first.Id, second.Id, contact ? cell : null, out var forward)) continue;
                    if (forward.SawOther) Report(forward);
                    if (forward.SeenByOther && TryFacts(second.Id, first.Id, contact ? cell : null, out var reverse)) Report(reverse);
                    if (!contact || first.Held || second.Held || blocked.ContainsKey(pair) || !forward.SawOther && !forward.SeenByOther) continue;
                    var facts = forward;
                    if (!(first.Definition.PlayerControlled && forward.SawOther) &&
                        (second.Definition.PlayerControlled && forward.SeenByOther || !forward.SawOther))
                    { if (!TryFacts(second.Id, first.Id, cell, out facts)) continue; }
                    Begin(facts);
                }
                expired.Clear();
                foreach (var pair in observations.Keys) if (!visibleNow.Contains(pair)) expired.Add(pair);
                foreach (var pair in expired) observations.Remove(pair);
                sessionIds.Clear();
                foreach (var session in sessions.Values) if (session.Phase == EncounterPhase.Complete) sessionIds.Add(session.Id);
                for (int i = 0; i < sessionIds.Count - 20; i++) { sessions.Remove(sessionIds[i]); Revision++; }
            }
            finally { advancing = false; }
        }
        private void Report(EncounterFacts facts)
        {
            var key = (facts.Decider.Id, facts.Other.Id); visibleNow.Add(key);
            if (observations.TryGetValue(key, out var previous) && previous.cell == facts.Other.Cell && travel.Clock - previous.time < 1) return;
            observations[key] = (facts.Other.Cell, travel.Clock);
            Observed?.Invoke(new EncounterObservation(facts, travel.Clock));
        }
        private void Begin(EncounterFacts facts)
        {
            EncounterRule selected = null;
            foreach (var rule in policies[facts.Decider.Definition.Id].Rules) if (rule.Matches(facts)) { selected = rule; break; }
            if (selected == null) { SetGlobalProblem("적용 가능한 조우 규칙이 없습니다: " + facts.Decider.Definition.Id); return; }
            if (!facts.Decider.Definition.PlayerControlled && string.IsNullOrWhiteSpace(selected.AutomaticChoice))
            { SetGlobalProblem("자동 부대의 조우 선택이 설정되지 않았습니다: " + selected.Id); return; }
            if (sequence == long.MaxValue) { SetGlobalProblem("조우 식별자 한도에 도달했습니다."); return; }
            string id = "encounter:" + (sequence + 1).ToString(CultureInfo.InvariantCulture);
            if (!travel.TryHoldPair(facts.Decider.Id, facts.Other.Id, id, out var hold, out var reason)) { SetGlobalProblem(reason); return; }
            sequence++; var session = new EncounterSession(id, facts, selected, hold);
            sessions.Add(id, session);
            var pair = EncounterContacts.Pair(session.Decider, session.Other);
            blocked.Add(pair, pair.Item1 == facts.Decider.Id ? (facts.Decider.Cell, facts.Other.Cell) : (facts.Other.Cell, facts.Decider.Cell));
            session.LastView = new EncounterView(session, facts); Revision++;
            if (!facts.Decider.Definition.PlayerControlled && !Start(session, selected.AutomaticChoice, out reason))
                SetProblem(session, reason);
        }
        private void RetryAutomaticStart(EncounterSession session)
        {
            // 자동 조우의 Choosing은 첫 시작이 거절된 상태다. 복원 후에도 다음 틱에서 한 번만 재시도한다.
            if (Start(session, session.Rule.AutomaticChoice, out var reason) || session.Phase != EncounterPhase.Choosing) return;
            if (!travel.TryRelease(session.Hold, out var releaseFailure))
                throw new InvalidOperationException($"Cannot release rejected encounter {session.Id}: {releaseFailure}");
            // 두 부대가 다시 떨어질 때까지 같은 접촉을 새 조우로 처리하지 않는다.
            sessions.Remove(session.Id); Revision++;
            SetGlobalProblem($"자동 조우를 시작하지 못했습니다. ({session.Id}) {reason}");
        }
        private void SetGlobalProblem(string reason) { if (Problem != reason) { Problem = reason; Revision++; } }

        internal EncounterCheckpoint Capture()
        {
            if (advancing) throw new InvalidOperationException("Cannot save during an encounter update.");
            var saved = new EncounterCheckpoint { sequence = sequence }; var rows = new List<SavedEncounter>();
            foreach (var session in sessions.Values)
            {
                if (session.Phase == EncounterPhase.Complete) continue;
                var row = new SavedEncounter { id = session.Id, decider = session.Decider, other = session.Other, rule = session.Rule.Id,
                    option = session.Chosen?.Id, operation = session.Operation, phase = (int)session.Phase, q = session.Cell.Q, r = session.Cell.R,
                    summary = session.Summary, problem = session.Problem, redirects = Array.Empty<SavedEncounterRedirect>(), captures = Array.Empty<SavedEncounterCapture>() };
                if (session.Phase == EncounterPhase.Completing)
                {
                    row.redirects = new SavedEncounterRedirect[session.Pending.Destinations.Count];
                    for (int i = 0; i < row.redirects.Length; i++)
                    { var target = session.Pending.Destinations[i]; row.redirects[i] = new SavedEncounterRedirect { party = target.PartyId, q = target.Destination.Q, r = target.Destination.R }; }
                    row.captures = new SavedEncounterCapture[session.Pending.Captures.Count];
                    for (int i = 0; i < row.captures.Length; i++)
                    { var capture = session.Pending.Captures[i]; row.captures[i] = new SavedEncounterCapture { winner = capture.Winner, loser = capture.Loser, site = capture.Site }; }
                }
                rows.Add(row);
            }
            saved.sessions = rows.ToArray(); var pairs = new List<SavedEncounterPair>();
            foreach (var row in blocked) if (travel.TryRead(row.Key.first, out _) && travel.TryRead(row.Key.second, out _))
                pairs.Add(new SavedEncounterPair { first = row.Key.first, second = row.Key.second,
                    firstQ = row.Value.first.Q, firstR = row.Value.first.R, secondQ = row.Value.second.Q, secondR = row.Value.second.R });
            saved.blocked = pairs.ToArray(); return saved;
        }
        internal void Restore(EncounterCheckpoint saved, HexWorld map)
        {
            if (advancing || saved == null || saved.version < 1 || saved.version > 2 || saved.sequence < 0 || saved.sessions == null || saved.blocked == null)
                throw new ArgumentException("Invalid encounter checkpoint.");
            var staged = new Dictionary<string, EncounterSession>(StringComparer.Ordinal);
            var pairs = new Dictionary<(string, string), (HexCoord, HexCoord)>();
            foreach (var pair in saved.blocked)
            {
                if (pair == null || pair.first == null || pair.second == null || pair.first == pair.second || !travel.TryRead(pair.first, out _) ||
                    !travel.TryRead(pair.second, out _)) throw new ArgumentException("Invalid saved encounter contact.");
                var first = new HexCoord(pair.firstQ, pair.firstR); var second = new HexCoord(pair.secondQ, pair.secondR);
                var key = EncounterContacts.Pair(pair.first, pair.second);
                if (map == null || !map.TryGetCell(first, out _) || !map.TryGetCell(second, out _) ||
                    !pairs.TryAdd(key, key.Item1 == pair.first ? (first, second) : (second, first))) throw new ArgumentException("Invalid saved encounter location.");
            }
            foreach (var row in saved.sessions)
            {
                if (row == null || row.id == null || !row.id.StartsWith("encounter:", StringComparison.Ordinal) ||
                    !long.TryParse(row.id.Substring(10), NumberStyles.None, CultureInfo.InvariantCulture, out long serial) || serial <= 0 || serial > saved.sequence ||
                    row.decider == null || row.other == null || row.decider == row.other || !travel.TryRead(row.decider, out var first) ||
                    !travel.TryRead(row.other, out var second) || !policies.TryGetValue(first.Definition.Id, out var policy) ||
                    !policies.ContainsKey(second.Definition.Id) || !Enum.IsDefined(typeof(EncounterPhase), row.phase) || row.phase == (int)EncounterPhase.Complete ||
                    !travel.TryReadHold(row.id, out var hold) || !travel.HoldsPair(hold, row.decider, row.other) || !pairs.ContainsKey(EncounterContacts.Pair(row.decider, row.other)))
                    throw new ArgumentException("Invalid saved encounter session.");
                var cell = new HexCoord(row.q, row.r);
                if (map == null || !map.TryGetCell(cell, out _)) throw new ArgumentException("Saved encounter is outside its world.");
                EncounterRule rule = null;
                foreach (var candidate in policy.Rules) if (candidate.Id == row.rule) { rule = candidate; break; }
                if (rule == null) throw new ArgumentException("Saved encounter rule is no longer registered.");
                var facts = new EncounterFacts(first, second, relations.Between(first.Definition.Faction, second.Definition.Faction),
                    policy.Visibility.CanObserve(map, first, second, cell), policies[second.Definition.Id].Visibility.CanObserve(map, second, first, cell), cell);
                var session = new EncounterSession(row.id, facts, rule, hold) { Phase = (EncounterPhase)row.phase, Operation = row.operation, Summary = row.summary ?? "", Problem = row.problem };
                if (session.Phase == EncounterPhase.Choosing)
                { if (!string.IsNullOrEmpty(row.option) || !string.IsNullOrEmpty(row.operation)) throw new ArgumentException("Unchosen encounter has a running action."); }
                else
                {
                    session.Chosen = Choice(rule, row.option);
                    if (session.Chosen == null || session.Phase == EncounterPhase.Running && string.IsNullOrWhiteSpace(row.operation)) throw new ArgumentException("Saved encounter action is missing.");
                    if (session.Phase == EncounterPhase.Running && !session.Chosen.Action.TryRead(new EncounterContext(session.Id, facts), session.Operation, out _, out var operationFailure))
                        throw new ArgumentException("Saved encounter operation is missing: " + operationFailure);
                    if (session.Phase == EncounterPhase.Completing)
                    {
                        if (row.redirects == null) throw new ArgumentException("Missing prepared encounter result.");
                        var redirects = new TravelRedirect[row.redirects.Length];
                        var redirected = new HashSet<string>(StringComparer.Ordinal);
                        for (int i = 0; i < redirects.Length; i++)
                        {
                            var redirect = row.redirects[i] ?? throw new ArgumentException("Null prepared travel redirect.");
                            var destination = new HexCoord(redirect.q, redirect.r);
                            if (redirect.party != first.Id && redirect.party != second.Id || !redirected.Add(redirect.party) ||
                                !map.TryGetCell(destination, out var tile) || !tile.Terrain.Passable)
                                throw new ArgumentException("Prepared encounter redirect is not owned or passable.");
                            redirects[i] = new TravelRedirect(redirect.party, destination);
                        }
                        var captures = row.captures ?? (saved.version == 1 ? Array.Empty<SavedEncounterCapture>() : throw new ArgumentException("Missing prepared capture result."));
                        if (captures.Length > 1) throw new ArgumentException("Invalid two-party capture result.");
                        var prepared = new TravelCapture[captures.Length];
                        for (int i = 0; i < prepared.Length; i++)
                        {
                            var capture = captures[i] ?? throw new ArgumentException("Missing prepared capture.");
                            if (capture.site != session.Id || capture.winner == capture.loser ||
                                capture.winner != first.Id && capture.winner != second.Id || capture.loser != first.Id && capture.loser != second.Id ||
                                redirected.Contains(capture.loser)) throw new ArgumentException("Prepared capture is not owned by this encounter.");
                            prepared[i] = new TravelCapture(capture.winner, capture.loser, capture.site);
                        }
                        session.Pending = new EncounterActionResult(true, row.operation, row.summary, redirects, prepared);
                    }
                }
                session.LastView = new EncounterView(session, facts);
                if (!staged.TryAdd(session.Id, session)) throw new ArgumentException("Duplicate saved encounter.");
            }
            sessions.Clear(); foreach (var row in staged) sessions.Add(row.Key, row.Value);
            blocked.Clear(); foreach (var pair in pairs) blocked.Add(pair.Key, pair.Value);
            world = map; sequence = saved.sequence; observations.Clear(); Problem = null; Revision++;
        }
    }

    public sealed class EncounterSimulation
    {
        public EncounterDirector Encounters { get; }
        public EncounterSimulation(IEncounterTravel travel) { Encounters = new EncounterDirector(travel); }
        public void Configure(HexWorld world, FactionRelations relations, IReadOnlyList<EncounterPartyPolicy> policies) => Encounters.Configure(world, relations, policies);
        public void Advance() => Encounters.Advance();
        public EncounterCheckpoint Capture() => Encounters.Capture();
        public void Restore(EncounterCheckpoint saved, HexWorld world) => Encounters.Restore(saved, world);
    }
}
