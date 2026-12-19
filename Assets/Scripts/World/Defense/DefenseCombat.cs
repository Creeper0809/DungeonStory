using System;
using DungeonStory.World.Navigation;
using DungeonStory.World.Spatial;
namespace DungeonStory.World.Industry
{
    public interface IRaidEngagement
    {
        bool Advance(string actor,string aggressor,double seconds);
        void Stop(string actor);
        bool AdvanceKnownRangedTarget(string actor,string target,double seconds)=>false;
    }
    public sealed partial class DefenseSystem
    {
        public event Action<string,CellCoord,CellCoord> Moved;
        internal IRaidEngagement PersonalCombat;
        private Func<string,CellCoord,CellCoord?> combatDestination;
        public void BindCombatSteering(Func<string,CellCoord,CellCoord?> destination)
        {
            if(destination==null)throw new ArgumentNullException(nameof(destination));
            if(combatDestination!=null)throw new InvalidOperationException("Combat steering is already bound.");
            combatDestination=destination;
        }
        private bool ConsumeCombatSteering(Invader actor,int index,double seconds)
        {
            var goal=combatDestination?.Invoke(actor.CharacterId,actor.Cell);
            if(!goal.HasValue)
            {
                if(actor.CombatSteeringActive){ResetMovement(actor);actor.CombatSteeringActive=false;actor.CombatSteeringGoal=null;}
                return false;
            }
            if(!actor.CombatSteeringActive || actor.CombatSteeringGoal!=goal)
            {
                ResetMovement(actor);actor.CombatSteeringActive=true;actor.CombatSteeringGoal=goal;
            }
            if(goal.Value!=actor.Cell && navigation.CanOccupy(goal.Value,InvaderPolicy(actor)))Move(index,seconds,goal.Value);
            return true;
        }
        private ForcedMotionProfile MotionProfile;
        private Action<string,double> MotionLanded;
        private Func<CellCoord,double> motionIceCoverage;
        public void ConfigureForcedMotion(ForcedMotionProfile profile,Action<string,double> landed,Func<CellCoord,double> iceCoverage=null)
        {
            if(profile==null || landed==null)throw new ArgumentNullException(profile==null?nameof(profile):nameof(landed));
            if(MotionProfile!=null)throw new InvalidOperationException("Forced motion is already configured.");
            MotionProfile=profile;MotionLanded=landed;motionIceCoverage=iceCoverage;
        }
        // Loot is distinct from the character container holding its worn and personal items.
        public bool TryReadCarriedMassGrams(string id,Func<string,int> itemMassGrams,out long grams)
        {
            if(itemMassGrams==null)throw new ArgumentNullException(nameof(itemMassGrams));
            grams=0;int index=CombatIndex(id);if(index<0)return false;
            grams=incoming[index].Loot?.ReadMassGrams(itemMassGrams)??0;return true;
        }
        public bool CanApplyImpulse(string id)
        {int i=CombatIndex(id);return MotionProfile!=null && i>=0 && incoming[i].Active && incoming[i].ArrivalOffset==0;}
        public bool TryApplyImpulse(string id,double dx,double dy,double magnitude,double mass,double resistance)
        {
            if(!CanApplyImpulse(id))return false;
            int i=CombatIndex(id);if(i<0)return false;var person=incoming[i];
            if(!person.Active || person.ArrivalOffset!=0)return false;
            person.Position(out float x,out float y);
            if(!person.Motion.TryApplyImpulse(dx,dy,magnitude,mass,resistance,x,y,MotionProfile,anchor=>{if(anchor!=person.Cell)CompleteCombatStep(i,anchor);} ))return false;
            EndWork(person);ResetMovement(person,false);return true;
        }
        public void DetachRemovedTraversalLink(string id)
        {
            if(MotionProfile==null||id==null)return;
            foreach(var link in navigation.Links)if(link.Id==id)return;
            for(int i=0;i<incoming.Count;i++)
            {
                var actor=incoming[i];
                if(!actor.Active||actor.ArrivalOffset!=0||actor.Path==null||actor.Step>=actor.Path.Steps.Count||actor.Path.Steps[actor.Step].Link?.Id!=id)continue;
                int index=i;
                if(actor.Motion.TryDetachTraversal(actor.Path.Steps[actor.Step],actor.Fraction,next=>CompleteCombatStep(index,next)))
                {EndWork(actor);ResetMovement(actor,false);}
            }
        }
        private bool AdvanceForcedMotion(Invader actor,int index,double seconds)
        {
            if(actor.ArrivalOffset!=0 || MotionProfile==null || !actor.Motion.Active && navigation.HasMotionSupport(actor.Cell,InvaderPolicy(actor)))return false;
            actor.Position(out float x,out float y);
            return actor.Motion.Advance(navigation,InvaderPolicy(actor),MotionProfile,actor.Cell,seconds,
                next=>CompleteCombatStep(index,next),injury=>MotionLanded(actor.CharacterId,injury),x,y,motionIceCoverage);
        }
        public bool TryReadMotion(string id,out ForcedMotionView view)
        {view=default;int i=CombatIndex(id);if(i<0)return false;view=incoming[i].Motion.View;return true;}

        private int CombatIndex(string actor)
        {for(int i=0;i<incoming.Count;i++)if(incoming[i].CharacterId==actor)return i;return -1;}
        internal bool TryReadCombatPosition(string actor,out CellCoord cell)
        {
            int index=CombatIndex(actor);cell=default;
            if(index<0 || !incoming[index].Active || incoming[index].ArrivalOffset != 0 || characters.IsDowned(actor))return false;
            cell=incoming[index].Cell;return true;
        }
        internal bool CanStandForCombat(string actor,CellCoord cell)
        {int i=CombatIndex(actor);return i>=0 && navigation.CanOccupy(cell,InvaderPolicy(incoming[i]));}
        internal bool TryFindCombatPosition(string actor,Predicate<CellCoord> matches,out CellCoord cell)
        {int i=CombatIndex(actor);cell=default;return i>=0 && navigation.FindNearest(incoming[i].Cell,InvaderPolicy(incoming[i]),matches,out cell).Status==PathStatus.Success;}
        internal bool TryMoveForCombat(string actor,CellCoord cell,double seconds,out bool arrived)
        {
            if(!double.IsFinite(seconds) || seconds<0)throw new ArgumentOutOfRangeException(nameof(seconds));
            int i=CombatIndex(actor);arrived=false;
            if(i<0 || incoming[i].Objective?.IsScout == true || !CanStandForCombat(actor,cell) || characters.IsDowned(actor))return false;
            var person=incoming[i];
            if(person.CombatGoal!=cell)
            {
                // The first combat route replaces a mission route too.
                ResetMovement(person);person.CombatGoal=cell;
            }
            if(person.Cell!=cell)EndWork(person);
            Move(i,seconds,cell);arrived=person.Cell==cell && !TraversalInProgress(person);
            return person.BlockedGrid!=grid.Revision || person.BlockedLinks!=navigation.GetTraversalRevision(InvaderPolicy(person));
        }
        internal void StopCombatMovement(string actor)
        {
            int i=CombatIndex(actor);if(i<0)return;var person=incoming[i];
            if(!person.CombatGoal.HasValue)return;
            ResetMovement(person);
        }
        private static void ResetMovement(Invader person,bool preserveStep=true)
        {
            InvalidateRoute(person,preserveStep);person.CombatGoal=null;
        }
        internal void ReportAggression(string victim,string attacker)
        {
            int i=CombatIndex(victim);
            if(i<0 || !incoming[i].Active || characters.IsDowned(victim) || victim==attacker)return;
            var actor=incoming[i];
            if (actor.Objective?.IsScout == true)
            {
                actor.Aggressor = null;
                PersonalCombat?.Stop(victim);
                Retreat(actor);
                return;
            }
            actor.Aggressor=attacker;
        }
        private void CompleteCombatStep(int index,CellCoord next)
        {
            var actor=incoming[index];var previous=actor.Cell;actor.Cell=next;
            if(actor.CarryingCaptive)captiveWorld.MoveCarried(actor.CharacterId,actor.Captive,previous,next);
            emplacements.Entered(actor.CharacterId, previous, next);
            if(previous!=next)Moved?.Invoke(actor.CharacterId,previous,next);
        }
    }
}
