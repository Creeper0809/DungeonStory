using System;
using System.Collections.Generic;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Battlefields
{
    public interface IBattlefieldQuery
    {
        bool TryRead(string id, out BattlefieldView view);
        bool TryReadGrid(string id, out Grid grid);
    }
    [Serializable] public sealed class BattlefieldCheckpoint
    {
        [Serializable] public sealed class Site { public string id, definition; }
        [Serializable] public sealed class Member { public string id; public int side, x, y, strikes; public double elapsed; public bool withdrawn; }
        [Serializable] public sealed class Session { public string id, definition, outcome; public FieldBattlePhase phase; public int withdrawSide; public int winningSide = -1; public Member[] members; }
        public Session[] sessions;
        public int version;
        public Site[] sites;
    }
    public sealed partial class BattlefieldSimulation : IBattlefieldQuery
    {
        private readonly IBattlefieldCharacters characters;
        private readonly Dictionary<string, FieldBattleDefinition> definitions = new(StringComparer.Ordinal);
        private readonly Dictionary<string, BattlefieldSession> sessions = new(StringComparer.Ordinal);
        private readonly Dictionary<string, FieldBattleDefinition> visitedSites = new(StringComparer.Ordinal);
        private readonly Dictionary<string, string> deployed = new(StringComparer.Ordinal);
        public BattlefieldSimulation(IBattlefieldCharacters characters) { this.characters = characters ?? throw new ArgumentNullException(nameof(characters)); }
        public void Configure(IReadOnlyList<FieldBattleDefinition> values)
        {
            if (sessions.Count > 0 || visitedSites.Count > 0) throw new InvalidOperationException("Field battle definitions are already in use.");
            var staged = new Dictionary<string, FieldBattleDefinition>(StringComparer.Ordinal);
            foreach (var value in values ?? throw new ArgumentNullException(nameof(values)))
                if (value == null || !staged.TryAdd(value.Id, value)) throw new ArgumentException("Duplicate field battle definition.");
            definitions.Clear(); foreach (var row in staged) definitions.Add(row.Key, row.Value);
        }
        public bool IsDeployed(string id) => id != null && deployed.TryGetValue(id, out var battle) && sessions[battle].Phase != FieldBattlePhase.Complete;
        public bool TryBegin(string id, string definition, IReadOnlyList<string> left, IReadOnlyList<string> right, out string reason)
        {
            if (string.IsNullOrWhiteSpace(id) || visitedSites.ContainsKey(id) || !definitions.TryGetValue(definition ?? "", out var profile) ||
                left == null || right == null || left.Count == 0 || right.Count == 0)
            { reason = "등록한 전장과 서로 다른 두 부대가 필요합니다."; return false; }
            var session = new BattlefieldSession(id, profile, characters); var ids = new HashSet<string>(StringComparer.Ordinal);
            for (int side = 0; side < 2; side++)
                foreach (var member in side == 0 ? left : right)
                {
                    if (string.IsNullOrWhiteSpace(member) || !ids.Add(member) || deployed.ContainsKey(member) || !characters.TryRead(member, out _))
                    { reason = "중복되거나 다른 전장에 있는 인물입니다: " + member; return false; }
                    session.Members.Add(new BattlefieldMember(member, side, side == 0 ? profile.LeftEntry : profile.RightEntry));
                }
            sessions.Add(id, session); visitedSites.Add(id, profile); foreach (string member in ids) deployed.Add(member, id);
            foreach (var member in session.Members) characters.Record(member.Id, "이동 중인 부대와 평지에서 교전했다.", id, member.Movement.Cell);
            reason = null; return true;
        }
        public bool TryWithdraw(string id, int side, out string reason)
        {
            if (!sessions.TryGetValue(id ?? "", out var session) || side < 0 || side > 1 || session.Phase == FieldBattlePhase.Complete ||
                session.WithdrawSide >= 0 && session.WithdrawSide != side)
            { reason = "현재 이 부대에 철수를 명령할 수 없습니다."; return false; }
            session.WithdrawSide = side; session.Phase = FieldBattlePhase.Withdrawing; reason = null; return true;
        }
        public bool TryRead(string id, out BattlefieldView view)
        { view = default; if (!sessions.TryGetValue(id ?? "", out var session)) return false; view = session.View(); return true; }
        public bool TryReadLocation(string actor, out string site, out CellCoord cell)
        {
            foreach (var pair in sessions) foreach (var member in pair.Value.Members) if (member.Id == actor) { site = pair.Key; cell = member.Movement.Cell; return true; }
            site = null; cell = default; return false;
        }
        public bool TryPull(string site, string actor, CellCoord toward)
        {
            if (!sessions.TryGetValue(site ?? "", out var session)) return false;
            foreach (var m in session.Members) if (m.Id == actor) {
                var from = m.Movement.Cell; var next = new CellCoord(from.X + Math.Sign(toward.X - from.X), from.Y);
                return m.Movement.TryForceStep(session.Map, next);
            }
            return false;
        }
        public bool TryReadGrid(string id, out Grid grid)
        { grid = null; if (!sessions.TryGetValue(id ?? "", out var session)) return false; grid = session.Map.Grid; return true; }
        public bool HasVisitedSite(string id) => id != null && visitedSites.ContainsKey(id);
        public bool TryAcknowledge(string id, out string reason)
        {
            if (!sessions.TryGetValue(id ?? "", out var session) || session.Phase != FieldBattlePhase.Complete)
            { reason = "끝난 전장만 인계할 수 있습니다."; return false; }
            foreach (var member in session.Members) deployed.Remove(member.Id);
            sessions.Remove(id); reason = null; return true;
        }
        public void Advance(double seconds)
        {
            if (!double.IsFinite(seconds) || seconds < 0) throw new ArgumentOutOfRangeException(nameof(seconds));
            foreach (var session in sessions.Values) session.Advance(seconds);
        }
        public BattlefieldCheckpoint Capture()
        {
            var saved = new BattlefieldCheckpoint { version = 2, sites = new BattlefieldCheckpoint.Site[visitedSites.Count],
                sessions = new BattlefieldCheckpoint.Session[sessions.Count] }; int index = 0;
            foreach (var site in visitedSites) saved.sites[index++] = new BattlefieldCheckpoint.Site { id = site.Key, definition = site.Value.Id };
            index = 0;
            foreach (var session in sessions.Values)
            {
                var row = new BattlefieldCheckpoint.Session { id = session.Id, definition = session.Definition.Id, phase = session.Phase,
                    withdrawSide = session.WithdrawSide, winningSide = session.WinningSide, outcome = session.Outcome, members = new BattlefieldCheckpoint.Member[session.Members.Count] };
                for (int i = 0; i < row.members.Length; i++)
                {
                    var m = session.Members[i]; row.members[i] = new BattlefieldCheckpoint.Member { id = m.Id, side = m.Side,
                        x = m.Movement.Cell.X, y = m.Movement.Cell.Y, strikes = m.Strikes.Count, elapsed = m.Strikes.Elapsed % session.Definition.StrikeInterval, withdrawn = m.Withdrawn };
                }
                saved.sessions[index++] = row;
            }
            return saved;
        }
        public void ValidateOperationOwnership(Predicate<string> ownsOperation)
        {
            if (ownsOperation == null) throw new ArgumentNullException(nameof(ownsOperation));
            foreach (var session in sessions.Values)
                if (!ownsOperation(session.Id)) throw new ArgumentException("Battlefield has no owning encounter: " + session.Id);
        }
        public void Restore(BattlefieldCheckpoint saved)
        {
            if (saved?.sessions == null) throw new ArgumentException("Missing battlefield sessions.");
            if (saved.version < 0 || saved.version > 2 || saved.version >= 1 && saved.sites == null) throw new ArgumentException("Invalid battlefield site records.");
            var sites = new Dictionary<string, FieldBattleDefinition>(StringComparer.Ordinal);
            if (saved.version == 0)
            {
                foreach (var row in saved.sessions)
                    if (row == null || string.IsNullOrWhiteSpace(row.id) || !definitions.TryGetValue(row.definition ?? "", out var definition) || !sites.TryAdd(row.id, definition))
                        throw new ArgumentException("Invalid legacy battlefield site.");
            }
            else foreach (var row in saved.sites)
                if (row == null || string.IsNullOrWhiteSpace(row.id) || !definitions.TryGetValue(row.definition ?? "", out var definition) || !sites.TryAdd(row.id, definition))
                    throw new ArgumentException("Invalid or duplicate saved battlefield site.");
            var staged = new Dictionary<string, BattlefieldSession>(StringComparer.Ordinal);
            var ids = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var row in saved.sessions)
            {
                if (row == null || string.IsNullOrWhiteSpace(row.id) || !definitions.TryGetValue(row.definition ?? "", out var definition) ||
                    !Enum.IsDefined(typeof(FieldBattlePhase), row.phase) || row.withdrawSide < -1 || row.withdrawSide > 1 ||
                    saved.version >= 2 && (row.winningSide < -1 || row.winningSide > 1 || row.phase != FieldBattlePhase.Complete && row.winningSide != -1) ||
                    row.phase == FieldBattlePhase.Fighting && row.withdrawSide != -1 || row.phase == FieldBattlePhase.Withdrawing && row.withdrawSide == -1 || row.members == null)
                    throw new ArgumentException("Invalid saved battlefield.");
                var session = new BattlefieldSession(row.id, definition, characters) { Phase = row.phase, WithdrawSide = row.withdrawSide, Outcome = row.outcome ?? "" };
                if (!sites.TryGetValue(row.id, out var site) || site != definition) throw new ArgumentException("Battlefield session has no matching site.");
                bool left = false, right = false;
                foreach (var m in row.members)
                {
                    if (m == null || string.IsNullOrWhiteSpace(m.id) || m.side < 0 || m.side > 1 || !ids.TryAdd(m.id, row.id) ||
                        !characters.TryRead(m.id, out _) || !session.Map.IsWalkable(new CellCoord(m.x, m.y)) ||
                        m.withdrawn && (m.side != row.withdrawSide || new CellCoord(m.x, m.y) != (m.side == 0 ? definition.LeftEntry : definition.RightEntry)))
                        throw new ArgumentException("Invalid or duplicate saved battlefield member.");
                    var member = new BattlefieldMember(m.id, m.side, new CellCoord(m.x, m.y)) { Withdrawn = m.withdrawn };
                    member.Strikes.Restore(m.elapsed, m.strikes, definition.StrikeInterval);
                    session.Members.Add(member); left |= m.side == 0; right |= m.side == 1;
                }
                if (!left || !right) throw new ArgumentException("Incomplete saved battlefield.");
                if (row.phase == FieldBattlePhase.Complete)
                {
                    session.WinningSide = saved.version >= 2 ? row.winningSide : session.DetermineWinningSide();
                    if (session.WinningSide >= 0)
                        foreach (var member in session.Members)
                            if (member.Withdrawn) throw new ArgumentException("A battlefield with escaped members cannot have a capture victory.");
                }
                if (!staged.TryAdd(row.id, session)) throw new ArgumentException("Duplicate saved battlefield.");
            }
            sessions.Clear(); deployed.Clear(); foreach (var row in staged) sessions.Add(row.Key, row.Value); foreach (var row in ids) deployed.Add(row.Key, row.Value);
            visitedSites.Clear(); foreach (var row in sites) visitedSites.Add(row.Key, row.Value);
        }
        public bool IsSavedLocationValid(BattlefieldCheckpoint saved, string site, CellCoord cell)
        {
            if (saved == null || string.IsNullOrWhiteSpace(site)) return false;
            string definition = null;
            if (saved.version == 0)
            { foreach (var row in saved.sessions ?? Array.Empty<BattlefieldCheckpoint.Session>()) if (row?.id == site) { definition = row.definition; break; } }
            else if (saved.version == 1 || saved.version == 2)
            { foreach (var row in saved.sites ?? Array.Empty<BattlefieldCheckpoint.Site>()) if (row?.id == site) { definition = row.definition; break; } }
            if (definition == null || !definitions.TryGetValue(definition, out var profile)) return false;
            foreach (var standing in profile.Layout.Standing) if (standing == cell) return true;
            return false;
        }
    }
}
