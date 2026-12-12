using System;

namespace DungeonStory.World.Expeditions
{
    public sealed partial class ExpeditionMap
    {
        private IFortCampaignQuery fortCampaignQuery;
        private IGarrisonMobilization mobilization;
        internal IFortCampaignQuery CampaignQuery => fortCampaignQuery ??= new CampaignQueryPort(this);
        internal IGarrisonMobilization Mobilization => mobilization ??= new MobilizationPort(this);
        private bool HasCampaignSite(string id) => FindFort(id)!=null && (Region==null || Region.TryGetSite(id,out var site)&&site.IsAttackTarget);
        private sealed class CampaignQueryPort : IFortCampaignQuery
        {
            private readonly ExpeditionMap owner;
            internal CampaignQueryPort(ExpeditionMap owner)=>this.owner=owner;
            public bool TryReadOutcome(string site,out FortOutcomeView view)
            {
                if(!owner.HasCampaignSite(site)){view=default;return false;}
                view=new(owner.IsCaptured(site));return true;
            }
        }
        private sealed class MobilizationPort : IGarrisonMobilization
        {
            private readonly ExpeditionMap owner;
            internal MobilizationPort(ExpeditionMap owner)=>this.owner=owner;
            public bool TryReadAvailable(string site,out int count,out string reason,string recruitment=null)
            {
                count=0;
                if(!owner.HasCampaignSite(site)||owner.IsCaptured(site)||owner.Phase==ExpeditionPhase.Siege&&owner.FortId==site)
                {reason="현재 동원 가능한 적 거점이 아닙니다.";return false;}
                if(!owner.garrisons.TryGetValue(site,out var garrison))garrison=owner.LoadGarrison(owner.FindFort(site),false);
                count=garrison.AvailableForMuster(recruitment);reason=null;return true;
            }
            public bool TryReserve(string site,string source,long plan,int count,out IGarrisonMuster muster,out string reason,int minimumRemaining=0,string recruitment=null)
            {
                muster=null;var fort=owner.FindFort(site);
                if(!owner.HasCampaignSite(site)||owner.IsCaptured(site)||owner.Phase==ExpeditionPhase.Siege&&owner.FortId==site)
                {reason="존재하고 교전 중이 아닌 적 거점에서만 동원할 수 있습니다.";return false;}
                if(!owner.garrisons.TryGetValue(site,out var garrison))garrison=owner.LoadGarrison(fort,false);
                return garrison.TryReserve(source,plan,count,out muster,out reason,minimumRemaining,recruitment);
            }
            public bool TryReadDeployment(string actor,out GarrisonDeploymentView view)
            {
                foreach(var site in owner.garrisons.Values)if(site.TryReadDeployment(actor,out view))return true;
                view=default;return false;
            }
            public bool TryReceiveReturn(string actor,string siteId,out string reason)
            {
                if(!TryReadDeployment(actor,out var deployment)||!owner.HasCampaignSite(siteId)||owner.IsCaptured(siteId))
                {reason="복귀할 원래 주둔 거점이 없습니다.";return false;}
                if(!owner.garrisons.TryGetValue(siteId,out var destination))destination=owner.LoadGarrison(owner.FindFort(siteId),false);
                return owner.garrisons[deployment.SiteId].TryTransferReturn(actor,destination,out reason);
            }
        }
    }
}
