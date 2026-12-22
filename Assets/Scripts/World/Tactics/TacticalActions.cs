using System;
using System.Collections.Generic;
using DungeonStory.World.Combat;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Tactics
{
    public enum TacticalMoveResult { Moving, Arrived, Unreachable, Interrupted }
    public enum EngagementProgress { Engaging, NeedsApproach, Unarmed }
    public enum TacticalActionKind { Move, Attack, Retreat }
    public readonly struct TacticalGoal
    {
        public TacticalActionKind Kind { get; }
        public CellCoord Cell { get; }
        public string Target { get; }
        public TacticalGoal(TacticalActionKind kind,CellCoord cell,string target=null)
        {if(!Enum.IsDefined(typeof(TacticalActionKind),kind) || kind==TacticalActionKind.Attack && string.IsNullOrWhiteSpace(target))throw new ArgumentException("Invalid tactical goal.");Kind=kind;Cell=cell;Target=target;}
    }
    public sealed class TacticalPolicy
    {
        public double UnarmedReach { get; }
        public double UnarmedInterval { get; }
        public double UnarmedInjury { get; }
        public TacticalPolicy(double unarmedReach,double unarmedInterval,double unarmedInjury)
        {if(!double.IsFinite(unarmedReach) || unarmedReach<0 || !double.IsFinite(unarmedInterval) || unarmedInterval<=0 || !double.IsFinite(unarmedInjury) || unarmedInjury<=0 || unarmedInjury>1)throw new ArgumentException("Invalid tactical policy.");UnarmedReach=unarmedReach;UnarmedInterval=unarmedInterval;UnarmedInjury=unarmedInjury;}
    }
    // Weapon generation, cooldown, ammunition, hit and damage stay in Equipment/Combat.
    public delegate bool FiringPositionSearch(Predicate<CellCoord> matches,out CellCoord cell);
    public static class EngagementExecutor
    {
        public static bool Reaches(CellCoord from,CellCoord to,double range,bool sight,WeaponSpec weapon=null)
        {long dx=(long)from.X-to.X,dy=(long)from.Y-to.Y;double squared=dx*dx+dy*dy;return sight && squared<=range*range && (weapon==null || weapon.TryReadRange(Math.Sqrt(squared),out _));}
        // The highest authored accuracy*damage band is a preference; every accepted cell remains legal.
        public static bool TryFindPosition(CellCoord target,double reach,WeaponSpec weapon,FiringPositionSearch search,Func<CellCoord,CellCoord,bool> sight,out CellCoord result)
        {
            double best=-1;
            if(weapon!=null)
                foreach(var range in weapon.Ranges)
                    if(range.Accuracy>0 && range.Damage>0)
                        best=Math.Max(best,range.Accuracy*range.Damage);
            bool Valid(CellCoord cell)=>Reaches(cell,target,reach,true,weapon) && sight(cell,target);
            bool Preferred(CellCoord cell)
            {
                if(!Valid(cell))return false;
                long dx=(long)cell.X-target.X,dy=(long)cell.Y-target.Y;
                return weapon.TryReadRange(Math.Sqrt(dx*dx+dy*dy),out var range) && range.Accuracy*range.Damage==best;
            }
            if(weapon!=null && best>=0 && search(Preferred,out result))return true;
            return search(Valid,out result);
        }
        public static EngagementProgress Advance(ICharacterWeaponUse weapons,WeaponEngagement context,double seconds)
        {
            if(!double.IsFinite(seconds) || seconds<0)throw new ArgumentOutOfRangeException(nameof(seconds));
            if(weapons==null || !weapons.TryReadEngagementWeapon(context.Attacker,context.Distance,out var weapon))return EngagementProgress.Unarmed;
            weapons.AdvanceWeapon(context,seconds);
            return !context.HasLineOfSight || !weapon.TryReadRange(context.Distance,out _)?EngagementProgress.NeedsApproach:EngagementProgress.Engaging;
        }
    }
    public enum EngagementPositionState { Ready, Travelling, Blocked }
    // Retain a chosen firing position until arrival; do not stop at its first valid intermediate cell.
    public sealed class EngagementPosition
    {
        private CellCoord? destination;
        private WeaponSpec weapon;
        private long revision;
        public EngagementPositionState Resolve(CellCoord from,CellCoord target,double reach,WeaponSpec spec,long geometryRevision,FiringPositionSearch search,Func<CellCoord,CellCoord,bool> sight,out CellCoord goal)
        {
            if(destination==from)destination=null;
            goal=from;
            if(!destination.HasValue && EngagementExecutor.Reaches(from,target,reach,sight(from,target),spec))return EngagementPositionState.Ready;
            if(!destination.HasValue || !ReferenceEquals(weapon,spec) || revision!=geometryRevision || !EngagementExecutor.Reaches(destination.Value,target,reach,sight(destination.Value,target),spec))
            {
                if(!EngagementExecutor.TryFindPosition(target,reach,spec,search,sight,out goal)){destination=null;return EngagementPositionState.Blocked;}
                destination=goal;weapon=spec;revision=geometryRevision;
            }
            goal=destination.Value;return EngagementPositionState.Travelling;
        }
    }
    public interface ITacticalWorld
    {
        bool TryReadPosition(string actor,out CellCoord cell);
        bool CanReach(string actor,CellCoord cell);
        bool TryReadEngagement(string actor,string target,out WeaponEngagement context);
        EngagementPositionState ResolveApproach(string actor,string target,double range,WeaponSpec weapon,EngagementPosition plan,out CellCoord cell);
        TacticalMoveResult Move(string actor,CellCoord cell,double seconds);
        bool TryHitUnarmed(string actor,string target,uint seed,double injury);
        void Stop(string actor);
        void Finished(string actor,string reason);
        void Failed(string actor,string reason);
    }
    // Transient execution state. Durable goals are restored from CharacterOrders.
    public sealed class TacticalActions
    {
        private sealed class ActionState
        {
            internal readonly TacticalGoal Goal;
            internal readonly EngagementPosition Position=new();
            internal readonly StrikeCadence Strikes=new();
            internal ActionState(TacticalGoal goal)=>Goal=goal;
        }
        private readonly Dictionary<string,ActionState> actions=new(StringComparer.Ordinal);
        private readonly ITacticalWorld world;
        private readonly ICharacterWeaponUse weapons;
        private readonly IAttackPractice practice;
        private TacticalPolicy policy;
        public TacticalActions(ITacticalWorld world,ICharacterWeaponUse weapons,TacticalPolicy policy,IAttackPractice practice = null)
        {this.world=world??throw new ArgumentNullException(nameof(world));this.weapons=weapons??throw new ArgumentNullException(nameof(weapons));this.policy=policy??throw new ArgumentNullException(nameof(policy));this.practice=practice;}
        public void Configure(TacticalPolicy value){if(actions.Count!=0)throw new InvalidOperationException("Cannot change active tactical policy.");policy=value??throw new ArgumentNullException(nameof(value));}
        public bool Validate(string actor,TacticalGoal goal,out string reason)
        {
            if(!world.TryReadPosition(actor,out _))reason="이 인물은 현재 전술 행동을 수행할 수 없습니다.";
            else if(goal.Kind==TacticalActionKind.Attack && !world.TryReadEngagement(actor,goal.Target,out _))reason="현재 공격할 수 있는 적이 아닙니다.";
            else if(goal.Kind!=TacticalActionKind.Attack && !world.CanReach(actor,goal.Cell))reason="이 위치로 이동할 수 없습니다.";
            else reason=null;
            return reason==null;
        }
        public bool TryStart(string actor,TacticalGoal goal,out string reason)
        {if(!Validate(actor,goal,out reason))return false;Stop(actor);actions[actor]=new ActionState(goal);return true;}
        public bool IsActive(string actor)=>actions.ContainsKey(actor);
        public void Pause(string actor){world.Stop(actor);weapons.InterruptWeapon(actor);}
        public void Stop(string actor)
        {if(actions.Remove(actor,out var state) && state.Goal.Kind==TacticalActionKind.Attack)weapons.InterruptWeapon(actor);world.Stop(actor);}
        private void End(string actor,string reason,bool failed=false)
        {Stop(actor);if(failed)world.Failed(actor,reason);else world.Finished(actor,reason);}
        public void Advance(string actor,double seconds)
        {
            if(!double.IsFinite(seconds) || seconds<0)throw new ArgumentOutOfRangeException(nameof(seconds));
            if(!actions.TryGetValue(actor,out var state))return;
            var goal=state.Goal;
            if(goal.Kind!=TacticalActionKind.Attack)
            {
                var movement=world.Move(actor,goal.Cell,seconds);
                if(movement==TacticalMoveResult.Arrived)End(actor,goal.Kind==TacticalActionKind.Retreat?"후퇴 위치 도착":"이동 위치 도착");
                else if(movement==TacticalMoveResult.Unreachable)End(actor,"지시한 위치까지의 경로가 끊겼습니다.",true);
                return;
            }
            if(!world.TryReadEngagement(actor,goal.Target,out var contact)){End(actor,"대상이 쓰러졌거나 적대 관계가 끝났습니다.");return;}
            var progress=EngagementExecutor.Advance(weapons,contact,seconds);
            if(!world.TryReadEngagement(actor,goal.Target,out _)){End(actor,"공격 대상 전투 불능");return;}
            double reach=weapons.TryReadEngagementWeapon(actor,contact.Distance,out var weapon)?weapon.EffectiveRange:policy.UnarmedReach;
            bool unarmed=progress==EngagementProgress.Unarmed;
            var position=world.ResolveApproach(actor,goal.Target,reach,unarmed?null:weapon,state.Position,out var firingCell);
            if(position==EngagementPositionState.Blocked){End(actor,"공격 가능한 위치까지 접근할 수 없습니다.",true);return;}
            if(position==EngagementPositionState.Travelling)
            {
                var movement=world.Move(actor,firingCell,seconds);
                if(movement==TacticalMoveResult.Unreachable)End(actor,"교전 접근 경로가 끊겼습니다.",true);
                return;
            }
            world.Stop(actor);
            if(!unarmed)return;
            state.Strikes.Advance(seconds);
            double interval = practice?.AttackInterval(actor, WeaponAttackKind.Melee, policy.UnarmedInterval) ?? policy.UnarmedInterval;
            while(state.Strikes.TryTake(interval,out uint seed))
            {
                if(!world.TryHitUnarmed(actor,goal.Target,seed,policy.UnarmedInjury)){End(actor,"비무장 공격을 적용할 수 없습니다.",true);return;}
                practice?.CreditAttack(actor, WeaponAttackKind.Melee, interval);
                if(!world.TryReadEngagement(actor,goal.Target,out _)){End(actor,"공격 대상 전투 불능");return;}
            }
        }
    }
}
