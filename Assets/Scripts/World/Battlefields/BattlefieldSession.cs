using DungeonStory.World.Tactics;
using System;
using DungeonStory.World.Combat;
using DungeonStory.World.Residents;
using System.Collections.Generic;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Battlefields
{
    internal sealed class BattlefieldMember
    {
        internal readonly string Id;
        internal readonly int Side;
        internal readonly BattlefieldWalker Movement;
        internal readonly DungeonStory.World.Tactics.StrikeCadence Strikes = new();
        internal bool Withdrawn;
        internal bool ChoosesCombat;
        internal readonly EngagementPosition FiringPosition=new();
        internal BattlefieldMember(string id, int side, CellCoord cell) { Id = id; Side = side; Movement = new BattlefieldWalker(cell); }
    }
    internal sealed class BattlefieldSession
    {
        internal readonly string Id;
        internal readonly FieldBattleDefinition Definition;
        internal readonly BattlefieldMap Map;
        internal readonly List<BattlefieldMember> Members = new();
        internal FieldBattlePhase Phase;
        internal int WithdrawSide = -1;
        internal int WinningSide = -1;
        internal string Outcome = "교전 중";
        private readonly IBattlefieldCharacters characters;
        internal BattlefieldSession(string id, FieldBattleDefinition definition, IBattlefieldCharacters characters)
        { Id = id; Definition = definition; this.characters = characters; Map = new BattlefieldMap(definition.Layout); }
        internal BattlefieldCondition Read(string id) => characters.TryRead(id, out var state) ? state :
            throw new InvalidOperationException("Missing battlefield character: " + id);
        internal void Advance(double seconds)
        {
            if (Phase == FieldBattlePhase.Complete) return;
            foreach (var member in Members) characters.AdvanceNeeds(member.Id, seconds, !Read(member.Id).Down && !member.Withdrawn);
            bool leftFights = false, rightFights = false;
            foreach (var member in Members)
            {
                member.ChoosesCombat = !member.Withdrawn && !Read(member.Id).Down && characters.ChoosesCombat(member.Id);
                if (member.ChoosesCombat) { if (member.Side == 0) leftFights = true; else rightFights = true; }
            }
            if (WithdrawSide < 0)
            {
                if (!leftFights && Active(0)) WithdrawSide = 0;
                else if (!rightFights && Active(1)) WithdrawSide = 1;
                if (WithdrawSide >= 0) Phase = FieldBattlePhase.Withdrawing;
            }
            foreach (var member in Members)
            {
                var state = Read(member.Id);
                if (state.Down || member.Withdrawn) continue;
                if (member.Side == WithdrawSide)
                {
                    var exit = member.Side == 0 ? Definition.LeftEntry : Definition.RightEntry;
                    member.Movement.Advance(Map, exit, seconds, state.Walking, Definition.StepSeconds);
                    member.Withdrawn = member.Movement.Cell == exit;
                    continue;
                }
                if (!member.ChoosesCombat) continue;
                var opponent = NearestOpponent(member);
                if (opponent == null) continue;
                double dx=(double)member.Movement.Cell.X-opponent.Movement.Cell.X,dy=(double)member.Movement.Cell.Y-opponent.Movement.Cell.Y;
                if (characters is ICharacterWeaponUse use && use.TryReadEngagementWeapon(member.Id,Math.Sqrt(dx*dx+dy*dy),out var weapon))
                {
                    var from=member.Movement.Cell;var to=opponent.Movement.Cell;
                    var progress=EngagementExecutor.Advance(use,new WeaponEngagement(member.Id,opponent.Id,Id,from.X,from.Y,to.X,to.Y,Map.Grid.HasLineOfSight(from,to)),seconds);
                    bool Search(Predicate<CellCoord> matches,out CellCoord cell)=>Map.TryFindPosition(from,matches,out cell);
                    var position=member.FiringPosition.Resolve(from,to,weapon.EffectiveRange,weapon,Map.Grid.Revision,Search,Map.Grid.HasLineOfSight,out var firingCell);
                    if(position==EngagementPositionState.Travelling)member.Movement.Advance(Map,firingCell,seconds,state.Walking,Definition.StepSeconds);
                    continue;
                }
                CharacterAttack attack = default;
                bool armed = characters is ICharacterArmament arms && arms.TryReadAttack(member.Id, out attack);
                bool InReach() => armed ? WithinWeaponRange(member, opponent, attack.Range) : Contact(member, opponent);
                if (!InReach())
                    member.Movement.Advance(Map, opponent.Movement.Cell, seconds, state.Walking, Definition.StepSeconds);
                if (!InReach()) continue;
                member.Strikes.Advance(seconds);
                double interval = armed ? attack.Interval : Definition.StrikeInterval;
                while (member.Strikes.TryTake(interval, out uint seed))
                {
                    if (!characters.TryHit(opponent.Id, seed, armed ? attack.InjuryFraction : Definition.StrikeDamage))
                        throw new InvalidOperationException("Cannot apply field battle wound: " + opponent.Id);
                    if (!Read(opponent.Id).Down) continue;
                    member.Strikes.EndContact(interval); break;
                }
            }
            bool left = Active(0), right = Active(1);
            if (left && right) return;
            Phase = FieldBattlePhase.Complete;
            WinningSide = DetermineWinningSide();
            if (WithdrawSide >= 0)
            {
                int exited = 0, down = 0;
                foreach (var member in Members) if (member.Side == WithdrawSide) { if (member.Withdrawn) exited++; else if (Read(member.Id).Down) down++; }
                Outcome = $"철수 종료 · 출구 도달 {exited}명 · 전투 불능 {down}명";
            }
            else Outcome = left ? "상대 부대가 전투 불능이 됐다." : right ? "우리 부대가 전투 불능이 됐다." : "양측이 전투 불능이 됐다.";
            foreach (var member in Members) characters.Record(member.Id, Outcome, Id, member.Movement.Cell);
        }
        internal int DetermineWinningSide()
        {
            bool leftDown = true, rightDown = true;
            foreach (var member in Members)
            {
                if (member.Withdrawn) return -1;
                if (!Read(member.Id).Down)
                {
                    if (member.Side == 0) leftDown = false;
                    else rightDown = false;
                }
            }
            return leftDown == rightDown ? -1 : leftDown ? 1 : 0;
        }
        private bool Active(int side)
        { foreach (var member in Members) if (member.Side == side && !member.Withdrawn && !Read(member.Id).Down) return true; return false; }
        private bool Contact(BattlefieldMember a, BattlefieldMember b) => a.Movement.Cell == b.Movement.Cell || Map.CanStep(a.Movement.Cell, b.Movement.Cell);
        private bool WithinWeaponRange(BattlefieldMember a, BattlefieldMember b, double range)
        {
            long dx = (long)a.Movement.Cell.X - b.Movement.Cell.X, dy = (long)a.Movement.Cell.Y - b.Movement.Cell.Y;
            return dx * dx + dy * dy <= range * range && Map.Grid.HasLineOfSight(a.Movement.Cell, b.Movement.Cell);
        }
        private BattlefieldMember NearestOpponent(BattlefieldMember member)
        {
            BattlefieldMember best = null; long distance = long.MaxValue;
            foreach (var other in Members)
            {
                if (other.Side == member.Side || other.Withdrawn || Read(other.Id).Down) continue;
                long dx = (long)other.Movement.Cell.X - member.Movement.Cell.X, dy = (long)other.Movement.Cell.Y - member.Movement.Cell.Y;
                long score = dx * dx + dy * dy;
                if (score < distance || score == distance && string.CompareOrdinal(other.Id, best?.Id) < 0) { best = other; distance = score; }
            }
            return best;
        }
        internal BattlefieldView View()
        {
            var values = new BattlefieldMemberView[Members.Count];
            for (int i = 0; i < values.Length; i++) values[i] = new BattlefieldMemberView(Members[i], Read(Members[i].Id));
            return new BattlefieldView(this, values);
        }
    }
}
