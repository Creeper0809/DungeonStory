using System;
using System.Collections.Generic;
using DungeonStory.World.WorldMap;

namespace DungeonStory.World.Travel
{
    internal sealed class TravelParty
    {
        internal readonly string Id;
        internal readonly TravelPartyDefinition Definition;
        internal IReadOnlyList<string> Members;
        internal readonly HexCoord Origin;
        internal HexJourney Journey;
        internal TravelHold Hold;
        internal double Pace;
        internal bool Captured;
        internal bool Resting;
        internal string Following, CaptorFaction, CaptureSite;
        internal TravelParty(string id, TravelPartyDefinition definition, IReadOnlyList<string> members, HexJourney journey, HexCoord origin)
        {
            Id = id; Definition = definition; Journey = journey; Origin = origin; Pace = definition.Profile.Speed;
            var copy = new string[members.Count]; for (int i = 0; i < copy.Length; i++) copy[i] = members[i];
            Members = Array.AsReadOnly(copy);
        }
    }

    public sealed class TravelHold
    {
        internal readonly TravelParties Source;
        internal readonly long Id;
        internal readonly string Owner;
        internal readonly IReadOnlyList<string> Parties;
        internal TravelHold(TravelParties source, long id, string owner, string[] parties)
        { Source = source; Id = id; Owner = owner; Parties = Array.AsReadOnly((string[])parties.Clone()); }
    }

    public interface IEncounterTravel
    {
        double Clock { get; }
        long Revision { get; }
        IReadOnlyList<TravelMotion> Motions { get; }
        bool TryRead(string id, out TravelPartyView party);
        void CollectAt(HexCoord cell, List<TravelPartyView> results);
        void CollectParties(List<TravelPartyView> results);
        bool TryHoldPair(string first, string second, string owner, out TravelHold hold, out string reason);
        bool TryRelease(TravelHold hold, out string reason);
        bool TryResume(TravelHold hold, IReadOnlyList<TravelRedirect> destinations, out string reason);
        bool TryResolve(TravelHold hold, IReadOnlyList<TravelRedirect> destinations, IReadOnlyList<TravelCapture> captures, out string reason);
        bool TryReadHold(string owner, out TravelHold hold);
        bool HoldsPair(TravelHold hold, string first, string second);
    }

    public sealed partial class TravelParties : IEncounterTravel
    {
        private readonly Func<string, double> movement;
        private readonly Predicate<HexCoord> transferPoint;
        private readonly Dictionary<string, TravelPartyDefinition> definitions = new(StringComparer.Ordinal);
        private readonly Dictionary<string, TravelParty> parties = new(StringComparer.Ordinal);
        private readonly Dictionary<string, string> membership = new(StringComparer.Ordinal);
        private readonly Dictionary<HexCoord, HashSet<string>> occupancy = new();
        private readonly Dictionary<long, TravelHold> holds = new();
        private readonly List<TravelMotion> motions = new();
        private readonly List<TravelArrival> arrivals = new();
        private readonly Action<TravelParty, HexCoord, HexCoord> reachedCell;
        private long nextParty, nextHold;
        private bool advancing, notifying;
        private HexWorld world;
        internal bool HasParties => parties.Count > 0;
        public double Clock { get; private set; }
        public long Revision { get; private set; }
        public IReadOnlyList<TravelMotion> Motions { get; }
        public event Action<TravelArrival> CellReached;
        public bool TryReadDefinition(string id, out TravelPartyDefinition definition)
        { definition = null; return id != null && definitions.TryGetValue(id, out definition); }

        internal TravelParties(Func<string, double> movement, Predicate<HexCoord> transferPoint)
        { this.movement = movement ?? throw new ArgumentNullException(nameof(movement)); this.transferPoint = transferPoint; Motions = motions.AsReadOnly(); reachedCell = OnCellReached; }

        internal void Configure(HexWorld region, IReadOnlyList<TravelPartyDefinition> values)
        {
            if (parties.Count > 0 || holds.Count > 0 || advancing || notifying) throw new InvalidOperationException("Travel is active.");
            var pending = new Dictionary<string, TravelPartyDefinition>(StringComparer.Ordinal);
            foreach (var value in values ?? throw new ArgumentNullException(nameof(values)))
                if (value == null || !pending.TryAdd(value.Id, value)) throw new ArgumentException("Invalid travel party definitions.");
            definitions.Clear(); foreach (var row in pending) definitions.Add(row.Key, row.Value);
            world = region;
        }

        public bool TryStart(string definition, IReadOnlyList<string> members, HexCoord from, HexCoord target,
            out string id, out string reason)
        {
            id = null;
            if (advancing || notifying || world == null || !definitions.TryGetValue(definition ?? "", out var kind))
                return Reject("지역 지도와 등록된 여행 정의가 필요합니다.", out reason);
            if (members == null || members.Count == 0 || nextParty == long.MaxValue)
                return Reject("여행에 참여할 인원을 지정하세요.", out reason);
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (string member in members)
                if (string.IsNullOrWhiteSpace(member) || !seen.Add(member) || membership.ContainsKey(member))
                    return Reject("다른 부대에 속한 인원이나 중복 인원은 출발할 수 없습니다.", out reason);
            if (!HexJourney.TryCreate(world, from, target, out var journey)) return Reject("목적지까지 이동할 수 없습니다.", out reason);
            id = "party:" + (++nextParty).ToString(System.Globalization.CultureInfo.InvariantCulture);
            var party = new TravelParty(id, kind, members, journey, from);
            parties.Add(id, party); foreach (var member in members) membership.Add(member, id);
            AddCell(from, id); Revision++; reason = null; return true;
        }

        public bool TryRead(string id, out TravelPartyView party)
        {
            party = default;
            if (id == null || !parties.TryGetValue(id, out var value)) return false;
            party = View(value); return true;
        }
        public bool TryEstimateTravel(string definition, HexCoord from, HexCoord destination, out double seconds)
        {
            seconds = 0;
            if (world == null || !definitions.TryGetValue(definition ?? "", out var profile) || !HexJourney.TryCreate(world, from, destination, out var journey)) return false;
            seconds = journey.Remaining / profile.Profile.Speed; return double.IsFinite(seconds);
        }
        public void CollectAt(HexCoord cell, List<TravelPartyView> results)
        {
            if (results == null) throw new ArgumentNullException(nameof(results));
            if (occupancy.TryGetValue(cell, out var ids)) foreach (var id in ids) results.Add(View(parties[id]));
        }
        public void CollectParties(List<TravelPartyView> results)
        {
            if (results == null) throw new ArgumentNullException(nameof(results));
            foreach (var party in parties.Values) results.Add(View(party));
        }
        public bool TryRedirect(string id, HexCoord destination, out string reason)
        {
            if (advancing || notifying || id == null || !parties.TryGetValue(id, out var party) || party.Hold != null || party.CaptureSite != null)
                return Reject("현재 부대의 여행 경로를 바꿀 수 없습니다.", out reason);
            if (!party.Journey.TryRedirect(world, destination, out var journey)) return Reject("새 목적지로 갈 수 없습니다.", out reason);
            if (party.Journey.Cell != journey.Cell) { RemoveCell(party.Journey.Cell, id); AddCell(journey.Cell, id); }
            party.Journey = journey;
            Revision++; reason = null; return true;
        }
        public bool TryFinish(string id, out string reason)
        {
            if (advancing || notifying || id == null || !parties.TryGetValue(id, out var party) || party.Hold != null || party.Captured || party.Following != null || !party.Journey.Arrived)
                return Reject("목적지에 도착하고 점유가 해제돼야 여행을 인계할 수 있습니다.", out reason);
            foreach (var member in party.Members) membership.Remove(member);
            SettleFollowers(party);
            if (party.CaptureSite == null) RemoveCell(party.Journey.Cell, id);
            parties.Remove(id); Revision++; reason = null; return true;
        }
        public bool TryTransferArrivedMember(string id, string member, Func<bool> accept, out string reason)
            => TryTransferMember(id, member, accept, false, out reason);
        public bool TryReceiveCaptive(string id, string member, Func<bool> accept, out string reason)
            => TryTransferMember(id, member, accept, true, out reason);
        private bool TryTransferMember(string id, string member, Func<bool> accept, bool captive, out string reason)
        {
            if (advancing || notifying || accept == null || id == null || member == null || !parties.TryGetValue(id, out var party) ||
                party.Hold != null || party.Following != null || party.Captured != captive || !party.Journey.Arrived || !membership.TryGetValue(member, out var owner) || owner != id)
                return Reject("도착한 부대의 인원만 목적지에 인계할 수 있습니다.", out reason);
            var remaining = new List<string>(party.Members.Count - 1);
            foreach (string other in party.Members) if (other != member) remaining.Add(other);
            notifying = true;
            bool accepted;
            try { accepted = accept(); }
            finally { notifying = false; }
            if (!accepted) return Reject("목적지가 인원 인계를 거절했습니다.", out reason);
            membership.Remove(member);
            if (remaining.Count == 0)
            { SettleFollowers(party); if (party.CaptureSite == null) RemoveCell(party.Journey.Cell, id); parties.Remove(id); }
            else party.Members = remaining.AsReadOnly();
            Revision++; reason = null; return true;
        }
        public bool TryHoldPair(string first, string second, string owner, out TravelHold hold, out string reason)
        {
            if (first == null || second == null || first == second)
            { hold = null; return Reject("서로 다른 두 부대가 필요합니다.", out reason); }
            return TryHold(new[] { first, second }, owner, out hold, out reason);
        }
        public bool TryHoldParty(string id, string owner, out TravelHold hold, out string reason)
        { return TryHold(new[] { id }, owner, out hold, out reason); }
        private bool TryHold(string[] ids, string owner, out TravelHold hold, out string reason)
        {
            hold = null;
            if (advancing || notifying || string.IsNullOrWhiteSpace(owner) || nextHold == long.MaxValue)
                return Reject("현재 여행을 확보할 수 없습니다.", out reason);
            foreach (var id in ids)
                if (id == null || !parties.TryGetValue(id, out var party) || party.Hold != null || party.CaptureSite != null)
                    return Reject("이미 다른 활동이 확보한 부대입니다.", out reason);
            foreach (var claim in holds.Values) if (claim.Owner == owner) return Reject("이미 점유 중인 조우입니다.", out reason);
            hold = new TravelHold(this, ++nextHold, owner, ids);
            holds.Add(hold.Id, hold); foreach (var id in ids) parties[id].Hold = hold;
            Revision++; reason = null; return true;
        }
        public bool TryRelease(TravelHold hold, out string reason)
        {
            if (advancing || notifying || hold == null || hold.Source != this || !holds.TryGetValue(hold.Id, out var current) || current != hold)
                return Reject("유효한 여행 점유가 아닙니다.", out reason);
            foreach (var id in hold.Parties)
                if (!parties.TryGetValue(id, out var party) || party.Hold != hold)
                    throw new InvalidOperationException("Travel hold ownership disagrees with its party.");
            foreach (var id in hold.Parties) parties[id].Hold = null;
            holds.Remove(hold.Id); Revision++; reason = null; return true;
        }
        public bool TryReadHold(string owner, out TravelHold hold)
        {
            foreach (var claim in holds.Values) if (claim.Owner == owner) { hold = claim; return true; }
            hold = null; return false;
        }
        public bool HoldsPair(TravelHold hold, string first, string second) => hold != null && hold.Source == this &&
            holds.TryGetValue(hold.Id, out var current) && current == hold && hold.Parties.Count == 2 &&
            (hold.Parties[0] == first && hold.Parties[1] == second || hold.Parties[0] == second && hold.Parties[1] == first);
        public bool HoldsParty(TravelHold hold, string party) => hold != null && hold.Source == this &&
            holds.TryGetValue(hold.Id, out var current) && current == hold && hold.Parties.Count == 1 && hold.Parties[0] == party;
        public bool TryResume(TravelHold hold, IReadOnlyList<TravelRedirect> destinations, out string reason)
            => TryResolve(hold, destinations, Array.Empty<TravelCapture>(), out reason);
        public bool TryResolve(TravelHold hold, IReadOnlyList<TravelRedirect> destinations, IReadOnlyList<TravelCapture> captures, out string reason)
        {
            if (advancing || notifying || hold == null || hold.Source != this || !holds.TryGetValue(hold.Id, out var current) || current != hold || destinations == null)
                return Reject("유효한 여행 점유와 재개 경로가 필요합니다.", out reason);
            if (!ValidateCapture(hold, captures, out reason)) return false;
            var staged = new Dictionary<string, HexJourney>(StringComparer.Ordinal);
            foreach (var destination in destinations)
            {
                foreach (var capture in captures)
                    if (capture.Loser == destination.PartyId) return Reject("포로가 된 부대에 독립 이동을 지시할 수 없습니다.", out reason);
                if (destination.PartyId == null || !parties.TryGetValue(destination.PartyId, out var party) || party.Hold != hold ||
                    staged.ContainsKey(destination.PartyId) || !party.Journey.TryRedirect(world, destination.Destination, out var route))
                    return Reject("확보한 부대의 새 경로를 지정할 수 없습니다.", out reason);
                staged.Add(party.Id, route);
            }
            foreach (var row in staged)
            {
                var party = parties[row.Key];
                if (party.Journey.Cell != row.Value.Cell) { RemoveCell(party.Journey.Cell, party.Id); AddCell(row.Value.Cell, party.Id); }
                party.Journey = row.Value;
            }
            foreach (var capture in captures) ApplyCapture(capture);
            if (!TryRelease(hold, out reason)) throw new InvalidOperationException("Travel resolution lost its prepared hold: " + reason);
            return true;
        }
        private void AddCell(HexCoord cell, string id)
        {
            if (!occupancy.TryGetValue(cell, out var ids)) occupancy.Add(cell, ids = new HashSet<string>(StringComparer.Ordinal));
            ids.Add(id);
        }
        private void RemoveCell(HexCoord cell, string id)
        {
            var ids = occupancy[cell]; ids.Remove(id); if (ids.Count == 0) occupancy.Remove(cell);
        }
        private static bool Reject(string message, out string reason) { reason = message; return false; }

        internal void Advance(double seconds)
        {
            if (!double.IsFinite(seconds) || seconds < 0 || !double.IsFinite(Clock + seconds)) throw new ArgumentOutOfRangeException(nameof(seconds));
            if (advancing || notifying) throw new InvalidOperationException("Recursive travel tick.");
            motions.Clear(); arrivals.Clear(); advancing = true;
            try
            {
                foreach (var party in parties.Values)
                {
                    if (party.Hold != null || party.Resting || party.Journey.Arrived || party.CaptureSite != null) continue;
                    double pace = double.PositiveInfinity;
                    int mobile = 0, assisted = AssistedPeople(party);
                    foreach (var id in party.Members)
                    {
                        double value = movement(id);
                        if (!double.IsFinite(value) || value < 0) throw new InvalidOperationException("Invalid travel walking rate: " + id);
                        if (value > 0) { pace = Math.Min(pace, value); mobile++; } else assisted++;
                    }
                    pace = party.Definition.Profile.Pace(pace, mobile, assisted);
                    if (!double.IsFinite(pace)) throw new InvalidOperationException("Travel pace overflow.");
                    party.Pace = pace;
                    party.Journey.Advance(party, seconds, pace, Clock, motions, reachedCell);
                }
                Clock += seconds;
            }
            finally { advancing = false; }
            notifying = true;
            try { foreach (var arrival in arrivals) CellReached?.Invoke(arrival); }
            finally { notifying = false; }
        }
        private void OnCellReached(TravelParty party, HexCoord from, HexCoord to)
        {
            RemoveCell(from, party.Id); AddCell(to, party.Id);
            foreach (var member in party.Members) arrivals.Add(new TravelArrival(party.Id, member, to));
            Revision++;
        }

        internal TravelCheckpoint Capture()
        {
            if (advancing || notifying) throw new InvalidOperationException("Cannot save during travel advancement.");
            var saved = new TravelCheckpoint { version = 3, clock = Clock, nextParty = nextParty, nextHold = nextHold,
                parties = new SavedTravelParty[parties.Count], holds = new SavedTravelHold[holds.Count] };
            int i = 0;
            foreach (var party in parties.Values)
            {
                var members = new string[party.Members.Count]; for (int m = 0; m < members.Length; m++) members[m] = party.Members[m];
                var at = View(party);
                saved.parties[i++] = new SavedTravelParty { id = party.Id, definition = party.Definition.Id, members = members,
                    q = at.Cell.Q, r = at.Cell.R, targetQ = at.Destination.Q, targetR = at.Destination.R,
                    originQ = party.Origin.Q, originR = party.Origin.R, captured = party.Captured,
                    following = party.Following, captorFaction = party.CaptorFaction, captureSite = party.CaptureSite, resting = party.Resting };
            }
            i = 0;
            foreach (var hold in holds.Values)
            {
                var ids = new string[hold.Parties.Count]; for (int p = 0; p < ids.Length; p++) ids[p] = hold.Parties[p];
                saved.holds[i++] = new SavedTravelHold { id = hold.Id, owner = hold.Owner, parties = ids };
            }
            return saved;
        }

        internal void Restore(TravelCheckpoint saved, HexWorld region)
        {
            if (advancing || notifying || saved == null || saved.version < 1 || saved.version > 3 || saved.parties == null || saved.holds == null ||
                !double.IsFinite(saved.clock) || saved.clock < 0 || saved.nextParty < 0 || saved.nextHold < 0 || region == null && saved.parties.Length != 0)
                throw new ArgumentException("Invalid travel checkpoint.");
            var staged = new Dictionary<string, TravelParty>(StringComparer.Ordinal);
            var people = new Dictionary<string, string>(StringComparer.Ordinal);
            var claims = new Dictionary<long, TravelHold>();
            foreach (var row in saved.parties)
            {
                if (row == null || row.id == null || !row.id.StartsWith("party:", StringComparison.Ordinal) ||
                    !long.TryParse(row.id.Substring(6), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out long sequence) ||
                    sequence <= 0 || sequence > saved.nextParty || row.definition == null || !definitions.TryGetValue(row.definition, out var kind) ||
                    row.members == null || row.members.Length == 0 || staged.ContainsKey(row.id)) throw new ArgumentException("Invalid saved travel party.");
                foreach (string member in row.members)
                    if (string.IsNullOrWhiteSpace(member) || !people.TryAdd(member, row.id)) throw new ArgumentException("Duplicate travel participant.");
                if (!HexJourney.TryCreate(region, new HexCoord(row.q, row.r), new HexCoord(row.targetQ, row.targetR), out var journey))
                    throw new ArgumentException("Invalid saved travel route.");
                var origin = new HexCoord(row.originQ, row.originR);
                if (!region.TryGetCell(origin, out var source) || !source.Terrain.Passable) throw new ArgumentException("Invalid saved travel origin.");
                if (saved.version == 1 && (row.captured || !string.IsNullOrEmpty(row.following) || !string.IsNullOrEmpty(row.captorFaction) || !string.IsNullOrEmpty(row.captureSite)))
                    throw new ArgumentException("Version-one travel has unsupported captivity metadata.");
                if (row.resting && (saved.version < 3 || row.captured || !string.IsNullOrEmpty(row.following))) throw new ArgumentException("Invalid resting travel party.");
                staged.Add(row.id, new TravelParty(row.id, kind, row.members, journey, origin) { Captured = row.captured,
                    Following = string.IsNullOrEmpty(row.following) ? null : row.following, CaptorFaction = string.IsNullOrEmpty(row.captorFaction) ? null : row.captorFaction,
                    CaptureSite = string.IsNullOrEmpty(row.captureSite) ? null : row.captureSite, Resting = row.resting });
            }
            var owners = new HashSet<string>(StringComparer.Ordinal);
            foreach (var row in saved.holds)
            {
                if (row == null || row.id <= 0 || row.id > saved.nextHold || string.IsNullOrWhiteSpace(row.owner) || !owners.Add(row.owner) ||
                    claims.ContainsKey(row.id) || row.parties == null || row.parties.Length < 1 || row.parties.Length > 2 ||
                    row.parties.Length == 2 && row.parties[0] == row.parties[1])
                    throw new ArgumentException("Invalid saved travel hold.");
                var hold = new TravelHold(this, row.id, row.owner, row.parties);
                foreach (var id in row.parties)
                {
                    if (id == null || !staged.TryGetValue(id, out var party) || party.Hold != null) throw new ArgumentException("Travel hold has no unique party.");
                    party.Hold = hold;
                }
                claims.Add(row.id, hold);
            }
            ValidateCaptivity(staged, definitions);
            parties.Clear(); membership.Clear(); occupancy.Clear(); holds.Clear(); followers.Clear(); motions.Clear(); arrivals.Clear();
            foreach (var row in staged) { parties.Add(row.Key, row.Value); if (row.Value.CaptureSite == null) AddCell(row.Value.Journey.Cell, row.Key); }
            foreach (var party in parties.Values)
                if (party.Following != null)
                {
                    if (!followers.TryGetValue(party.Following, out var related)) followers.Add(party.Following, related = new HashSet<string>(StringComparer.Ordinal));
                    related.Add(party.Id);
                }
            foreach (var row in people) membership.Add(row.Key, row.Value);
            foreach (var row in claims) holds.Add(row.Key, row.Value);
            world = region; Clock = saved.clock; nextParty = saved.nextParty; nextHold = saved.nextHold; Revision++;
        }
        internal void Restore(TravelCheckpoint saved) => Restore(saved, world);
        internal void BindWorld(HexWorld region)
        {
            if (advancing || notifying || parties.Count > 0) throw new InvalidOperationException("Cannot replace an active travel map.");
            world = region;
        }
    }

    public sealed class TravelSimulation
    {
        public TravelParties Parties { get; }
        public bool HasParties => Parties.HasParties;
        public TravelSimulation(Func<string, double> movement, Predicate<HexCoord> transferPoint = null) { Parties = new TravelParties(movement, transferPoint); }
        public void Configure(HexWorld region, IReadOnlyList<TravelPartyDefinition> definitions) => Parties.Configure(region, definitions);
        public void Advance(double seconds) => Parties.Advance(seconds);
        public TravelCheckpoint Capture() => Parties.Capture();
        public void Restore(TravelCheckpoint checkpoint) => Parties.Restore(checkpoint);
        public void Restore(TravelCheckpoint checkpoint, HexWorld region) => Parties.Restore(checkpoint, region);
        public void BindWorld(HexWorld region) => Parties.BindWorld(region);
    }
}
