using System;
using DungeonStory.World.Production;

namespace DungeonStory.World.Industry
{
    public sealed partial class FacilitySystem
    {
        public bool TrySetProductionPlan(string facilityId,string recipeKey,int start,int target,ProductionStockScope scope=ProductionStockScope.Settlement)
            =>TryGet(facilityId,out var node) && node.ConfigureProductionPlan(node.Definition.FindProductionRecipe(recipeKey),start,target,scope);
        public bool TryPauseProductionPlan(string facilityId,string recipeKey)
            =>TryGet(facilityId,out var node) && node.PauseProductionPlan(recipeKey);
        public bool TryReadProductionPlan(string facilityId,string recipeKey,out ProductionRefillSnapshot plan)
        {
            plan=default;
            if(!TryGet(facilityId,out var node) || node.Definition.FindProductionRecipe(recipeKey)==null)return false;
            node.ReadProductionPlan(recipeKey,out plan);return true;
        }
        private long productionSupplyRevision;
        private readonly System.Collections.Generic.Dictionary<string,(long stock,long layout,long individuals,ProductionSupply supply)> productionSupplies=new(StringComparer.Ordinal);
        internal void InvalidateProductionSupply()=>productionSupplyRevision++;
        internal ProductionSupply ReadProductionSupply(FacilityNode source,ProductionStockScope scope,string product)
        {
            if(scope==ProductionStockScope.Facility)
            {
                var stock=source.ProductStock(product);
                return new ProductionSupply(stock.Available,stock.Incoming+Restocking.Incoming(source,product).matching+source.QueuedProductionNet(product));
            }
            long items=individualItems?.Revision??0;
            if(!productionSupplies.TryGetValue(product,out var cached) || cached.stock!=productionSupplyRevision ||
                cached.layout!=LayoutRevision || cached.individuals!=items)
            {
                long ready=0,committed=0;
                foreach(var node in nodes)
                {
                    var stock=node.ProductStock(product);ready+=stock.Available;
                    // Belt goods already belong to another facility's physical stock in this scope.
                    committed+=stock.Incoming+node.IncomingByWorker(product)+node.QueuedProductionNet(product);
                }
                cached=(productionSupplyRevision,LayoutRevision,items,new ProductionSupply(ready,committed));
                productionSupplies[product]=cached;
            }
            // Construction owns return intentions and has no change contract for them. Read those live.
            long returns=0;
            foreach(var node in nodes)if(node.Definition.OffersHauling)returns+=Restocking.ReturnIncoming(node,product).matching;
            return new ProductionSupply(cached.supply.Ready,cached.supply.Committed+returns);
        }
    }
}
