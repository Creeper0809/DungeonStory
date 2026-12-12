using System;
using DungeonStory.World.Campaign;
using DungeonStory.World.Residents;

namespace DungeonStory.World.Runtime
{
    internal sealed class CampaignRecoveryAccess : ICampaignRecovery
    {
        private readonly GridWorld world;
        private readonly Func<string,WorldActor> readActor;
        internal CampaignRecoveryAccess(GridWorld world,Func<string,WorldActor> readActor)
        {this.world=world;this.readActor=readActor;}
        public CampaignRecoveryView ReadRecovery()
        {
            int residents=0, ready=0, facilities=0;double damaged=0,impaired=0;
            foreach(var id in world.Residents.EnrolledResidents)
            {
                var actor=readActor(id)??throw new InvalidOperationException("Missing resident body for campaign observation: "+id);
                if((actor.Autonomy & ResidentAutonomy.Work)==0)continue;
                residents++;
                if(!actor.HasCombatBody)throw new InvalidOperationException("Missing resident physiology for campaign observation: "+id);
                double capacity=actor.IsDowned||world.Medicine.TryReadRescue(id,out _)?0:Math.Clamp(Math.Min(actor.CombatReadiness,actor.Walking),0,1);
                if(capacity>0)ready++;
                impaired+=1-capacity;
            }
            foreach(var facility in world.Facilities.Snapshots)
            {
                var durability=facility.Definition.Durability;
                if(durability==null)continue;
                facilities++;
                damaged+=1-facility.Durability/durability.Capacity;
            }
            return new(residents,ready,facilities,damaged,impaired);
        }
    }
}
