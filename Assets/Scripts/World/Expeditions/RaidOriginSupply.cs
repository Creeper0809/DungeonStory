using System;
using System.Collections.Generic;
using DungeonStory.World.Inventory;
namespace DungeonStory.World.Expeditions
{
    public interface IRaidOriginSupply
    {
        int Available(string site,string item);
        int AvailableRations(string site);
        bool TryPrepare(string site,string owner,IReadOnlyList<StockTransferTarget> targets,out StockInventory.TransferBatch batch,out string reason);
    }
    public sealed partial class ExpeditionMap
    {
        private IRaidOriginSupply raidSupply;
        internal IRaidOriginSupply RaidSupply=>raidSupply??=new RaidSupplyPort(this);
        private sealed class RaidSupplyPort : IRaidOriginSupply
        {
            private readonly ExpeditionMap owner;
            internal RaidSupplyPort(ExpeditionMap owner)=>this.owner=owner;
            private bool TryGetOrigin(string site,out FortGarrison garrison)
            {
                garrison=null;
                if(string.IsNullOrWhiteSpace(site)||!owner.HasCampaignSite(site)||owner.IsCaptured(site)||owner.Phase==ExpeditionPhase.Siege&&owner.FortId==site)return false;
                if(!owner.garrisons.TryGetValue(site,out garrison))garrison=owner.LoadGarrison(owner.FindFort(site),false);
                return true;
            }
            public int AvailableRations(string site)=>TryGetOrigin(site,out var garrison)?garrison.AvailableRations:0;
            public int Available(string site,string item)=>!string.IsNullOrWhiteSpace(item)&&TryGetOrigin(site,out var garrison)?garrison.AvailableRaidSupplies(item):0;
            public bool TryPrepare(string site,string reservation,IReadOnlyList<StockTransferTarget> targets,out StockInventory.TransferBatch batch,out string reason)
            {
                batch=null;
                if(!TryGetOrigin(site,out var garrison))
                {reason="The raid origin is unavailable for supply departure.";return false;}
                return garrison.TryPrepareRaidSupplies(reservation,targets,out batch,out reason);
            }
        }
    }
}
