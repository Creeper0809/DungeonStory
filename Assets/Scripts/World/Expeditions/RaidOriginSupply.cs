using System;
using System.Collections.Generic;
using DungeonStory.World.Inventory;
namespace DungeonStory.World.Expeditions
{
    public interface IRaidOriginSupply
    {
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
            public bool TryPrepare(string site,string reservation,IReadOnlyList<StockTransferTarget> targets,out StockInventory.TransferBatch batch,out string reason)
            {
                batch=null;
                if(!owner.HasCampaignSite(site)||owner.IsCaptured(site)||owner.Phase==ExpeditionPhase.Siege&&owner.FortId==site)
                {reason="The raid origin is unavailable for supply departure.";return false;}
                if(!owner.garrisons.TryGetValue(site,out var garrison))garrison=owner.LoadGarrison(owner.FindFort(site),false);
                return garrison.TryPrepareRaidSupplies(reservation,targets,out batch,out reason);
            }
        }
    }
}
