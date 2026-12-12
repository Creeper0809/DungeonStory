using System;
using DungeonStory.World.Navigation;
using DungeonStory.World.Spatial;
namespace DungeonStory.World.Industry
{
    public sealed class HostileCaptureDefinition
    {
        public double SearchRadius { get; }
        public double MaximumCarryMassKilograms { get; }
        public HostileCaptureDefinition(double searchRadius,double maximumCarryMassKilograms)
        {
            if(!double.IsFinite(searchRadius)||searchRadius<=0||!double.IsFinite(maximumCarryMassKilograms)||maximumCarryMassKilograms<=0)
                throw new ArgumentException("Invalid hostile capture policy.");
            SearchRadius=searchRadius;MaximumCarryMassKilograms=maximumCarryMassKilograms;
        }
    }
    public readonly struct CaptorMotion
    {
        public CellCoord Cell { get; }
        public float X { get; }
        public float Y { get; }
        public CaptorMotion(CellCoord cell,float x,float y){Cell=cell;X=x;Y=y;}
    }
    public interface IHostileCaptureWorld
    {
        bool TrySelect(string captor,CellCoord from,HostileCaptureDefinition policy,out string victim);
        bool TryRead(string victim,out CellCoord cell,out bool downed);
        bool TryReserve(string captor,string victim,Func<CaptorMotion> motion,bool restoring);
        bool TryBeginCarry(string captor,string victim);
        void MoveCarried(string captor,string victim,CellCoord previous,CellCoord next);
        void Release(string captor,string victim);
        bool TryDepart(string captor,string victim,out string reason);
    }
    public sealed partial class DefenseSystem
    {
        private IHostileCaptureWorld captiveWorld;
        public void BindHostileCapture(IHostileCaptureWorld world)
        {
            if(world==null)throw new ArgumentNullException(nameof(world));
            if(captiveWorld!=null)throw new InvalidOperationException("Hostile capture is already bound.");
            captiveWorld=world;
        }
        public bool TryReadHostileCapture(string captor,out string victim,out bool carrying)
        {
            int index=CombatIndex(captor);victim=null;carrying=false;if(index<0)return false;
            victim=incoming[index].Captive;carrying=incoming[index].CarryingCaptive;return victim!=null;
        }
        public string ReadHostileCaptureFailure(string captor)
        {int index=CombatIndex(captor);return index<0?null:incoming[index].CaptiveFailure;}
        public bool TryCancelHostileCapture(string captor)
        {
            int index=CombatIndex(captor);if(index<0 || incoming[index].Captive==null)return false;
            ReleaseHostileCapture(incoming[index]);return true;
        }
        private CaptorMotion CaptureMotion(Invader actor)
        {actor.Position(out float x,out float y);return new CaptorMotion(actor.Cell,x,y);}
        private void ReleaseHostileCapture(Invader actor)
        {
            if(actor.Captive==null)return;
            captiveWorld?.Release(actor.CharacterId,actor.Captive);
            actor.Captive=null;actor.CarryingCaptive=false;actor.CaptiveExit=null;actor.CaptiveFailure=null;ResetMovement(actor);
        }
        private bool AdvanceHostileCapture(Invader actor,int index,double seconds)
        {
            if(actor.Kind.Capture==null)return false;
            if(captiveWorld==null)throw new InvalidOperationException("A capture-enabled invader has no capture world.");
            if(actor.Captive==null)
            {
                if(!captiveWorld.TrySelect(actor.CharacterId,actor.Cell,actor.Kind.Capture,out var selected))return false;
                if(!captiveWorld.TryRead(selected,out _,out bool disabled))return false;
                if(!disabled)
                {
                    // The existing personal combat owner performs real weapon/unarmed attacks.
                    if(PersonalCombat==null)throw new InvalidOperationException("Capture incapacitation requires the real personal combat owner.");
                    PersonalCombat.Advance(actor.CharacterId,selected,seconds);
                    return true;
                }
                if(!captiveWorld.TryReserve(actor.CharacterId,selected,()=>CaptureMotion(actor),false))return true;
                PersonalCombat?.Stop(actor.CharacterId);
                actor.Captive=selected;actor.CarryingCaptive=false;ResetMovement(actor);
            }
            if(!captiveWorld.TryRead(actor.Captive,out var victimCell,out bool downed) || !downed)
            {ReleaseHostileCapture(actor);return true;}
            if(!actor.CarryingCaptive)
            {
                if(actor.Cell!=victimCell || TraversalInProgress(actor))
                {
                    if(actor.CombatGoal!=victimCell){ResetMovement(actor);actor.CombatGoal=victimCell;}
                    Move(index,seconds,victimCell);return true;
                }
                if(!captiveWorld.TryBeginCarry(actor.CharacterId,actor.Captive))
                {ReleaseHostileCapture(actor);return true;}
                actor.CarryingCaptive=true;ResetMovement(actor);
            }
            if(!actor.CaptiveExit.HasValue)
            {
                var exits=entrance??new WorldEntrance(grid,navigation);
                if(!exits.TryResolve(actor.Cell,InvaderPolicy(actor),out var exit)){actor.CaptiveFailure="No physical exterior escape route is available.";return true;}
                actor.CaptiveExit=exit;ResetMovement(actor);
            }
            if(actor.Cell!=actor.CaptiveExit.Value || TraversalInProgress(actor))
            {Move(index,seconds,actor.CaptiveExit.Value);return true;}
            if(!captiveWorld.TryDepart(actor.CharacterId,actor.Captive,out var departureFailure)){actor.CaptiveFailure=departureFailure;return true;}
            actor.Captive=null;actor.CarryingCaptive=false;
            Exit(actor);RemoveAt(index);
            return true;
        }
        private void RestoreHostileCapture(Invader actor,DungeonStory.World.Persistence.SavedInvader saved)
        {
            if(string.IsNullOrEmpty(saved.captive))
            {if(saved.carryingCaptive)throw new ArgumentException("Captive carry has no victim.");return;}
            if(actor.Kind.Capture==null || captiveWorld==null || !captiveWorld.TryReserve(actor.CharacterId,saved.captive,()=>CaptureMotion(actor),true))
                throw new ArgumentException("Invalid restored hostile capture.");
            actor.Captive=saved.captive;
            if(saved.carryingCaptive)
            {
                if(!captiveWorld.TryBeginCarry(actor.CharacterId,actor.Captive))throw new ArgumentException("Restored captive is not beside its carrier.");
                actor.CarryingCaptive=true;
            }
        }
    }
}
