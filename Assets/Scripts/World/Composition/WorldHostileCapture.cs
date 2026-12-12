using System;
using DungeonStory.World.Construction;
using DungeonStory.World.Industry;
using DungeonStory.World.Inventory;
using DungeonStory.World.Residents;
using DungeonStory.World.Spatial;
namespace DungeonStory.World.Runtime
{
    public sealed partial class GridWorld
    {
        private string capturedResidentParty;
        internal void ConfigureHostileCapture(string captiveParty)
        {
            if(captiveParty==null)return;
            if(capturedResidentParty!=null)throw new InvalidOperationException("Hostile capture is already configured.");
            if(!travel.Parties.TryReadDefinition(captiveParty,out var definition)||definition.PlayerControlled)
                throw new ArgumentException("Captive residents require a registered non-player travel party definition.");
            admissions.BindResidentCaptiveDeparture(id=>
            {
                if(directedOrders.IsDrafted(id) && !directedOrders.TrySetDrafted(id,false,out _))return false;
                if(directedOrders.HasOrder(id) && !directedOrders.TryCancel(id,out _))return false;
                medical.Operations.ReleaseLocalCareForDeparture(id);return true;
            });
            capturedResidentParty=captiveParty;Defense.BindHostileCapture(new HostileCaptureWorld(this));
        }
        private sealed class HostileCaptureWorld:IHostileCaptureWorld
        {
            private readonly GridWorld world;
            internal HostileCaptureWorld(GridWorld world){this.world=world;}
            public bool TrySelect(string captor,CellCoord from,HostileCaptureDefinition policy,out string victim)
            {
                victim=null;double best=policy.SearchRadius*policy.SearchRadius;
                foreach(var worker in world.Construction.Workforce.WorkerSnapshots)
                {
                    if(!world.Construction.Workforce.CanBeHostileCaptureTarget(worker.Id)||
                        !world.Residents.TryReadAllegiance(worker.Id,out var side)||side!=CharacterAllegiance.Ally||
                        !world.actors.TryFind(worker.Id,out var body)||!world.actors.Bodies.TryReadBodyMass(worker.Id,out double mass))continue;
                    Func<string,int> itemMass=((IConstructionItemRules)world.FacilitySimulation).GetItemMassGrams;
                    world.individualItems.TryReadContainerMassGrams(IndividualContainerKey.Character(worker.Id),itemMass,out long possessions);
                    mass+=possessions*.001+world.equipment.ReadLoadedAmmunitionMassGrams(worker.Id,itemMass)*.001;
                    if(mass>policy.MaximumCarryMassKilograms)continue;
                    double dx=body.Cell.X-from.X,dy=body.Cell.Y-from.Y,distance=dx*dx+dy*dy;
                    if(distance>best || distance==best && victim!=null && string.CompareOrdinal(worker.Id,victim)>=0)continue;
                    victim=worker.Id;best=distance;
                }
                return victim!=null;
            }
            public bool TryRead(string victim,out CellCoord cell,out bool downed)
            {
                cell=default;downed=false;
                if(!world.actors.TryFind(victim,out var body)||body.IsVisiting||body.CapturedAway)return false;
                cell=body.Cell;downed=body.IsDowned;return true;
            }
            public bool TryReserve(string captor,string victim,Func<CaptorMotion> motion,bool restoring)=>
                world.Construction.Workforce.TryReserveHostileCarry(captor,victim,motion,restoring);
            public bool TryBeginCarry(string captor,string victim)=>world.Construction.Workforce.TryBeginHostileCarry(captor,victim);
            public void MoveCarried(string captor,string victim,CellCoord previous,CellCoord next)=>world.Construction.Workforce.MoveHostileCarry(captor,victim,previous,next);
            public void Release(string captor,string victim)=>world.Construction.Workforce.ReleaseHostileCarry(captor,victim);
            public bool TryDepart(string captor,string victim,out string reason)=>world.admissions.TryDepartWithResidentCaptive(captor,victim,world.capturedResidentParty,out reason);
        }
    }
}
