using System;
using System.Collections.Generic;
using DungeonStory.World.Hauling;
using DungeonStory.World.Inventory;
using DungeonStory.World.Residents;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Runtime
{
    public sealed partial class GridWorld
    {
#if DUNGEONSTORY_GRID_RENDERED_QA
        private readonly Dictionary<(string Source,string Item),long> foodPickupsForQa=new();
        public long ReadFoodPickupsAtSourceForQa(string source,string item) => foodPickupsForQa.TryGetValue((source,item),out var count)?count:0;
        private void RecordFoodPickupForQa(string source,string item)
        {
            if(source==null)return;
            foodPickupsForQa.TryGetValue((source,item),out long count);
            foodPickupsForQa[(source,item)]=count+1;
        }
#endif
        // Transient pickup promises only. Collected items remain in the worker's saved inventory.
        private sealed class BreakdownWorldAccess : IResidentBreakdownWorld
        {
            private readonly GridWorld world;
            private readonly IActivitySupplies supplies;
            private readonly Dictionary<string, Claim> claims = new(StringComparer.Ordinal);
            private readonly List<string> foodSources = new(), foodItems = new();
            private readonly List<CellCoord> foodCells = new();
            private readonly struct Claim
            {
                internal readonly PickupReservation Pickup;
                internal readonly string Item, Source;
                internal readonly CellCoord Cell;
                internal Claim(PickupReservation pickup, string item, string source, CellCoord cell)
                { Pickup=pickup; Item=item; Source=source; Cell=cell; }
            }
            internal BreakdownWorldAccess(GridWorld world)
            {
                this.world=world;
                supplies=world.workforce.CreateActivitySupplies(id=>
                    world.Residents.TryRead(id,out var resident) && resident.BreakdownKind!=ResidentBreakdownKind.None);
            }
            public double PollutionAt(CellCoord cell)=>world.liquids?.PollutionMassAt(cell)??0;
            public bool IsWaterBank(CellCoord cell,bool requireWater)=>world.naturalIntakeAccess.IsBank(cell,requireWater);
            public bool TryClean(string actor,CellCoord cell,string wasteItem,int massPerItem,int maximumMass,out double removed)
            {
                removed=0;
                if(world.liquids==null || massPerItem<=0 || maximumMass<massPerItem || string.IsNullOrEmpty(wasteItem))return false;
                int units=(int)Math.Min(maximumMass/massPerItem,Math.Floor(PollutionAt(cell)/massPerItem));
                if(units<=0)return false;
                double mass=units*(double)massPerItem;
                if(!world.liquids.TryRemovePollution(cell,mass,()=>world.Construction.Ground.TryDrop(cell,wasteItem,units)))return false;
                removed=mass;return true;
            }
            public bool TryReserveFood(string actor,string tag,out CellCoord cell,out string source)
            {
                cell=default;source=null;
                if(claims.TryGetValue(actor,out var held))
                {
                    if(held.Pickup.IsUsable){cell=held.Cell;source=held.Source;return true;}
                    CancelFood(actor);
                }
                foodSources.Clear();foodItems.Clear();foodCells.Clear();
                foreach(var stock in world.Construction.SupplySnapshots)
                {
                    string candidate=FindFood(actor,tag,stock.Inventory);
                    if(candidate==null || !supplies.TryReadSource(stock.Id,out _))continue;
                    foodSources.Add(stock.Id);foodItems.Add(candidate);foodCells.Add(stock.Cell);
                }
                foreach(var facility in world.Facilities.Snapshots)
                {
                    // Warehouses and ruins are already represented by the regular supply list.
                    if(facility.Ruined || supplies.TryReadSource(facility.Id,out _))continue;
                    string candidate=FindFood(actor,tag,facility.Inventory);
                    if(candidate==null)continue;
                    foodSources.Add(facility.Id);foodItems.Add(candidate);foodCells.Add(facility.Cell);
                }
                PickupReservation pickup;
                while(world.workforce.ResidentWork.TrySelectActivityFacility(actor,foodSources,out int selectedIndex,acceptHeldCargo:true))
                {
                    string id=foodSources[selectedIndex],item=foodItems[selectedIndex];
                    bool reserved=supplies.TryReadSource(id,out var selected)
                        ? selected.Source.TryReserve(actor,item,1,out pickup)
                        : world.FacilitySimulation.TryReserveActivityPickup(id,actor,item,1,out pickup);
                    if(reserved)
                    {
                        cell=foodCells[selectedIndex];source=id;
                        claims.Add(actor,new Claim(pickup,item,source,cell));return true;
                    }
                    foodSources.RemoveAt(selectedIndex);foodItems.RemoveAt(selectedIndex);foodCells.RemoveAt(selectedIndex);
                }
                string groundItem=null;
                bool hasGroundCandidate=false;
                foreach(var pile in world.Construction.Ground.PileSnapshots)
                    if(pile.Inventory.Available(pile.Item)>0 && world.Facilities.MatchesItem(pile.Item,tag) && supplies.FreeUnits(actor,pile.Item)>0)
                    {hasGroundCandidate=true;break;}
                if(!hasGroundCandidate)return false;
                bool Match(CellCoord at)
                {
                    foreach(var pile in world.Construction.Ground.ReadPilesAt(at))
                        if(pile.Inventory.Available(pile.Item)>0 && world.Facilities.MatchesItem(pile.Item,tag) && supplies.FreeUnits(actor,pile.Item)>0)
                        {groundItem=pile.Item;return true;}
                    return false;
                }
                if(!world.workforce.ResidentWork.TryFindActivityPosition(actor,Match,out cell) ||
                    !world.Construction.Ground.TryReservePickup(cell,groundItem,actor,1,out pickup))return false;
                claims.Add(actor,new Claim(pickup,groundItem,null,cell));return true;
            }
            private string FindFood(string actor,string tag,InventorySnapshot stock)
            {
                for(int i=0;i<stock.StackCount;i++)
                {
                    var row=stock.GetStack(i);
                    if(row.Available>0 && world.Facilities.MatchesItem(row.Item,tag) && supplies.FreeUnits(actor,row.Item)>0)return row.Item;
                }
                return null;
            }
            public bool TryCollectFood(string actor,out string item)
            {
                item=null;
                if(!claims.TryGetValue(actor,out var claim) || !supplies.Collect(actor,claim.Pickup))return false;
                claims.Remove(actor);item=claim.Item;
#if DUNGEONSTORY_GRID_RENDERED_QA
                world.RecordFoodPickupForQa(claim.Source,claim.Item);
#endif
                return true;
            }
            public bool TryDropFood(string actor,string item,CellCoord cell)
            {
                if(item==null)return false;
                // Ageing preserves the SKU and physical lot, but only disposal claims can move spoiled units.
                if(!supplies.TryReserveCarried(actor,"breakdown:"+actor,item,1,out var cargo) &&
                    !supplies.TryReserveCarried(actor,"breakdown:"+actor,item,1,StockUse.Disposal,out cargo))return false;
                try{return world.Construction.Ground.TryDrop(cell,item,1,cargo);}
                finally{cargo.Release();}
            }
            public void CancelFood(string actor)
            {if(claims.Remove(actor,out var claim))claim.Pickup.Release();}
        }
    }
}
