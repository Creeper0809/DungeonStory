using System;
using System.Collections.Generic;
using System.Globalization;
using DungeonStory.World.CharacterOrders;
using DungeonStory.World.Combat;
using DungeonStory.World.Industry;
using DungeonStory.World.Navigation;
using DungeonStory.World.Residents;
using DungeonStory.World.Spatial;
using DungeonStory.World.Tactics;

namespace DungeonStory.World.Runtime
{
    public sealed partial class GridWorld
    {
        private HomeTacticalSpace tacticalSpace;
        internal IAttackPractice AttackPractice { get; }
        internal void ConfigureTactics(TacticalPolicy policy)=>tacticalSpace.Configure(policy);
        private bool PullHomeCombatant(string actor,WeaponEngagement context)=>context.Site==WorldSites.Local &&
            equipment.WeaponUse.TryReadWeapon(context.Attacker, out var weapon) &&
            TryImpulse(actor, context.Attacker, context.FromX-context.ToX, context.FromY-context.ToY, weapon.Definition.TraitTuning.PullImpulse);
        private void ObserveHomeWeapon(WeaponOutcome outcome)
        {
            if(outcome.Engagement.Site!=WorldSites.Local) { PublishCombatImpact(outcome); return; }
            if(outcome.Engagement.Defender==null)return;
            if (ObserveRuneAttack(outcome) || TryReadTrainingDummy(outcome.Engagement.Defender, out _)) return;
            PublishCombatImpact(outcome);
            if(outcome.Kind==WeaponOutcomeKind.Hit || outcome.Kind==WeaponOutcomeKind.Miss || outcome.Kind==WeaponOutcomeKind.Evaded || outcome.Kind==WeaponOutcomeKind.Covered || outcome.Kind==WeaponOutcomeKind.Blocked)
                DefenseSimulation.ReportAggression(outcome.Engagement.Defender,outcome.Actor);
        }
    }
    internal sealed class HomeTacticalSpace : ITacticalWorld,IResidentTacticalWork,IRaidEngagement
    {
        private readonly GridWorld world;
        private readonly ActorPopulation actors;
        private readonly IResidentWork travel;
        private readonly ICharacterWeaponUse weapons;
        private readonly Action<string,string,bool> complete;
        private TacticalActions actions;
        private TacticalPolicy policy;
        internal HomeTacticalSpace(GridWorld world,ActorPopulation actors,IResidentWork travel,ICharacterWeaponUse weapons,Action<string,string,bool> complete)
        {this.world=world;this.actors=actors;this.travel=travel;this.weapons=weapons;this.complete=complete;}
        internal bool IsDummy(string id) => world.TryReadTrainingDummy(id, out _);
        internal void Configure(TacticalPolicy value)
        {policy=value??throw new ArgumentNullException(nameof(value));if(actions==null)actions=new TacticalActions(this,weapons,value,world.AttackPractice);else actions.Configure(value);}
        internal void CopyTo(HomeTacticalSpace other){if(policy!=null)other.Configure(policy);}
        private bool Resident(string actor)=>actor!=null && world.Residents.TryRead(actor,out _) && actors.TryFind(actor,out var person) && !person.OnExpedition && !person.IsDowned;
        public bool TryReadPosition(string actor,out CellCoord cell)
        {
            if(world.TryReadTrainingDummy(actor,out cell))return true;
            if(world.TryReadSiegeStructure(actor,out var structure)){cell=structure.Cell;return true;}
            if(Resident(actor) && travel.TryObserveForRoutine(actor,out var view)){cell=view.Cell;return true;}
            return world.DefenseSimulation.TryReadCombatPosition(actor,out cell);
        }
        public bool CanReach(string actor,CellCoord cell)
        {
            if(!world.Grid.Contains(cell))return false;
            return Resident(actor)?travel is IResidentManualControl control && control.CanStandForControl(actor,cell) && control.TryFindControlPosition(actor,c=>c==cell,out _)
                :world.DefenseSimulation.CanStandForCombat(actor,cell) && world.DefenseSimulation.TryFindCombatPosition(actor,c=>c==cell,out _);
        }
        public bool TryReadEngagement(string actor,string target,out WeaponEngagement context)
        {
            context=default;
            bool structure=world.TryReadSiegeStructure(target,out _) || world.TryReadTrainingDummy(target, out _);
            WeaponUseView weapon = default;
            bool armed = (structure || world.HasRuneWorkshop) && weapons.TryReadWeapon(actor, out weapon);
            bool support = false;
            if (armed && !world.CanEngageWithRunes(actor, target, weapon.Instance, out support, out _)) return false;
            if(structure ? !Resident(actor)||!armed : !support && Resident(actor)==Resident(target))return false;
            if(!TryReadPosition(actor,out var from)||!TryReadPosition(target,out var to))return false;
            context=new WeaponEngagement(actor,target,WorldSites.Local,from.X,from.Y,to.X,to.Y,world.Grid.HasLineOfSight(from,to));return true;
        }
        public EngagementPositionState ResolveApproach(string actor,string target,double range,WeaponSpec weapon,EngagementPosition plan,out CellCoord cell)
        {
            cell=default;if(!TryReadPosition(actor,out var from) || !TryReadPosition(target,out var to))return EngagementPositionState.Blocked;
            bool Search(Predicate<CellCoord> matches,out CellCoord found)
            {found=default;return Resident(actor)?travel is IResidentManualControl control && control.TryFindControlPosition(actor,matches,out found):world.DefenseSimulation.TryFindCombatPosition(actor,matches,out found);}
            return plan.Resolve(from,to,range,weapon,world.Grid.Revision,Search,world.Grid.HasLineOfSight,out cell);
        }
        public TacticalMoveResult Move(string actor,CellCoord cell,double seconds)
        {
            if(Resident(actor))
            {
                if(travel is not IResidentManualControl control)return TacticalMoveResult.Interrupted;
                return control.MoveControlled(actor,cell,seconds) switch {MovementResult.Moving=>TacticalMoveResult.Moving,MovementResult.Arrived=>TacticalMoveResult.Arrived,MovementResult.Unreachable=>TacticalMoveResult.Unreachable,_=>TacticalMoveResult.Interrupted};
            }
            if(!world.DefenseSimulation.TryMoveForCombat(actor,cell,seconds,out bool arrived))return TacticalMoveResult.Unreachable;
            return arrived?TacticalMoveResult.Arrived:TacticalMoveResult.Moving;
        }
        public bool TryHitUnarmed(string actor,string target,uint seed,double injury)
        {
            if (actors.Bodies.AreCombatActionsBlocked(actor) || actors.Bodies.TryReadCombatControl(actor, out _) ||
                Resident(actor) == Resident(target) || world.TryReadTrainingDummy(target, out _) ||
                !TryReadEngagement(actor,target,out _)) return false;
            world.DefenseSimulation.ReportAggression(target,actor);
            return actors.TryApplyCombatHit(target,seed,injury,out _,actor);
        }
        public void Stop(string actor){if(Resident(actor))travel.StopActivityMovement(actor);else world.DefenseSimulation.StopCombatMovement(actor);}
        public void Finished(string actor,string reason)=>complete(actor,reason,false);
        public void Failed(string actor,string reason)=>complete(actor,reason,true);
        internal bool Validate(string actor,TacticalGoal goal,out string reason)
        {if(actions==null){reason="전술 정책 콘텐츠가 연결되지 않았습니다.";return false;}return actions.Validate(actor,goal,out reason);}
        internal bool Start(string actor,TacticalGoal goal,out string reason)
        {if(actions==null){reason="전술 정책 콘텐츠가 연결되지 않았습니다.";return false;}return actions.TryStart(actor,goal,out reason);}
        internal bool Active(string actor)=>actions?.IsActive(actor)==true;
        internal void Clear(string actor)=>actions?.Stop(actor);
        public void Advance(string actor,double seconds)
        {if(!world.AdvanceResidentSiegeRecovery(actor,seconds))actions?.Advance(actor,seconds);}
        public void Pause(string actor)
        {world.ReleaseSiegeRecovery(actor);actions?.Pause(actor);}
        bool IRaidEngagement.AdvanceKnownRangedTarget(string actor,string target,double seconds)
        {
            if(target==null||actions==null||!TryReadEngagement(actor,target,out var contact)||
                !weapons.TryReadEngagementWeapon(actor,contact.Distance,out var weapon)||
                !weapons.TryReadWeapon(actor,out var use)||use.Verb<0||use.Verb>=weapon.Verbs.Count||
                weapon.Verbs[use.Verb].Kind==WeaponAttackKind.Melee||!EngagementExecutor.Reaches(
                    new CellCoord(contact.FromX,contact.FromY),new CellCoord(contact.ToX,contact.ToY),weapon.EffectiveRange,contact.HasLineOfSight,weapon))return false;
            return ((IRaidEngagement)this).Advance(actor,target,seconds);
        }
        bool IRaidEngagement.Advance(string actor,string aggressor,double seconds)
        {
            if(actions==null || !TryReadEngagement(actor,aggressor,out _))return false;
            if(!actions.IsActive(actor) && !actions.TryStart(actor,new TacticalGoal(TacticalActionKind.Attack,default,aggressor),out _))return false;
            actions.Advance(actor,seconds);return actions.IsActive(actor);
        }
        void IRaidEngagement.Stop(string actor)=>Clear(actor);

    }
    internal sealed class TacticalOrderSource : IDraftedWorkSource
    {
        private readonly HomeTacticalSpace space;
        public string Key=>"tactics";
        internal TacticalOrderSource(HomeTacticalSpace space)=>this.space=space;
        public void CollectOffers(string actor,OrderObject target,List<CharacterOrderOffer> output)
        {
            if(target.Kind=="cell")
            {
                Add(new OrderTarget(Key,target.Id,"move"));Add(new OrderTarget(Key,target.Id,"retreat"));
            }
            else if(target.Kind=="character"||target.Kind=="siege-structure"||target.Kind=="facility" && space.IsDummy(target.Id))Add(new OrderTarget(Key,target.Id,"attack"));
            void Add(OrderTarget goal){Evaluate(actor,goal,out var reason);output.Add(new CharacterOrderOffer(goal,Describe(goal),reason));}
        }
        private bool Decode(OrderTarget target,out TacticalGoal goal)
        {
            goal=default;
            if(target.Source!=Key)return false;
            if(target.Detail=="attack" && !string.IsNullOrWhiteSpace(target.Id)){goal=new TacticalGoal(TacticalActionKind.Attack,default,target.Id);return true;}
            var parts=target.Id?.Split(':');
            if(parts?.Length!=2 || !int.TryParse(parts[0],NumberStyles.Integer,CultureInfo.InvariantCulture,out int x) || !int.TryParse(parts[1],NumberStyles.Integer,CultureInfo.InvariantCulture,out int y))return false;
            if(target.Detail!="move" && target.Detail!="retreat")return false;
            goal=new TacticalGoal(target.Detail=="move"?TacticalActionKind.Move:TacticalActionKind.Retreat,new CellCoord(x,y));return true;
        }
        public bool Evaluate(string actor,OrderTarget target,out string reason)
        {if(!Decode(target,out var goal)){reason="전술 지시 대상이 올바르지 않습니다.";return false;}return space.Validate(actor,goal,out reason);}
        public bool TryStart(string actor,OrderTarget target,out string reason)
        {if(!Decode(target,out var goal)){reason="전술 지시 대상이 올바르지 않습니다.";return false;}return space.Start(actor,goal,out reason);}
        public bool IsRunning(string actor,OrderTarget target)=>space.Active(actor);
        public bool TryCancel(string actor,OrderTarget target,out string reason){space.Clear(actor);reason=null;return true;}
        public string Describe(OrderTarget target)=>target.Detail=="attack"?"공격 · "+target.Id:target.Detail=="retreat"?"이 지점으로 후퇴":"여기로 이동";
    }
}
