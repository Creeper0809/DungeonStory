using System;
using System.Collections.Generic;

namespace DungeonStory.World.Expeditions
{
    public readonly struct FortOutcomeView
    {
        public bool Captured { get; }
        public FortOutcomeView(bool captured) => Captured=captured;
    }
    public interface IFortCampaignQuery { bool TryReadOutcome(string siteId,out FortOutcomeView outcome); }
    public delegate bool GarrisonDeparture(IReadOnlyList<string> members,out string party,out string reason);
    public interface IGarrisonMuster
    {
        IReadOnlyList<string> Members { get; }
        bool TryDepart(GarrisonDeparture start,out string party,out string reason);
        void Release();
    }
    public readonly struct GarrisonDeploymentView
    {
        public string SiteId { get; }
        public string SourceId { get; }
        public long PlanId { get; }
        public GarrisonDeploymentView(string site,string source,long plan) {SiteId=site;SourceId=source;PlanId=plan;}
    }
    public interface IGarrisonMobilization
    {
        bool TryReadAvailable(string siteId,out int count,out string reason,string recruitment=null);
        bool TryReserve(string siteId,string sourceId,long planId,int count,out IGarrisonMuster muster,out string reason,int minimumRemaining=0,string recruitment=null);
        bool TryReadDeployment(string actor,out GarrisonDeploymentView deployment);
        bool TryReceiveReturn(string actor,string siteId,out string reason);
    }
    public sealed class GarrisonUnitDefinition
    {
        public string Id { get; }
        public string PostEntryId { get; }
        public int Count { get; }
        public int EquipmentCapacity { get; }
        public string Species { get; }
        public string Recruitment { get; }
        public IReadOnlyList<string> Equipment { get; }
        public GarrisonUnitDefinition(string id,string postEntryId,int count,string[] equipment=null,string recruitment=null,int equipmentCapacity=8,string species=null)
        {
            if(string.IsNullOrWhiteSpace(id)||string.IsNullOrWhiteSpace(postEntryId)||count<1||equipmentCapacity<1)throw new ArgumentException("Invalid garrison unit.");
            var copy=equipment==null?Array.Empty<string>():(string[])equipment.Clone();
            foreach(var item in copy)if(string.IsNullOrWhiteSpace(item))throw new ArgumentException("Invalid garrison equipment.");
            Id=id;PostEntryId=postEntryId;Count=count;Recruitment=recruitment;EquipmentCapacity=equipmentCapacity;Equipment=Array.AsReadOnly(copy);Species=species;
        }
    }
    public interface IExpeditionGuardFormation
    {
        void BindFormation(string actorId,string fortId,string entryId,IReadOnlyList<string> equipment,bool expectExisting,int equipmentCapacity=8,string species=null);
    }
}
