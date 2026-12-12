using System;
using System.Collections.Generic;

namespace DungeonStory.World.Inventory
{
    public readonly struct InventoryProductStock
    {
        public int OnHand { get; }
        public int Available { get; }
        public int Incoming { get; }
        internal InventoryProductStock(int onHand,int available,int incoming)
        {OnHand=onHand;Available=available;Incoming=incoming;}
    }
    public sealed partial class StockInventory
    {
        private Dictionary<string,int> productionOutputs;
        public InventoryProductStock ReadProductStock(string item)
        {
            if(string.IsNullOrWhiteSpace(item))throw new ArgumentException("A product is required.");
            var physical=instanceOwner!=null && (instanceUnits>0 || incomingInstanceUnits>0)
                ?instanceOwner.ReadProductStock(instanceContainer,item):default;
            int pending=productionOutputs!=null && productionOutputs.TryGetValue(item,out var units)?units:0;
            return new InventoryProductStock(Count(item)+physical.OnHand,Available(item)+physical.Available,pending+physical.Incoming);
        }
        private void ChangeProductionOutputs(StockLoad outputs,int direction)
        {
            if(outputs.StackCount==0)return;
            productionOutputs??=new Dictionary<string,int>(StringComparer.Ordinal);
            for(int i=0;i<outputs.StackCount;i++)
            {
                var row=outputs.StackAt(i);productionOutputs.TryGetValue(row.item,out int before);
                int after=checked(before+direction*row.units);
                if(after<0)throw new InvalidOperationException("Lost reserved production output: "+row.item);
                if(after==0)productionOutputs.Remove(row.item);else productionOutputs[row.item]=after;
            }
        }
    }
    public sealed partial class ItemInstances
    {
        internal InventoryProductStock ReadProductStock(string container,string item)
        {
            int count=0,available=0,incoming=0;
            foreach(var entry in entries.Values)
            {
                if(entry.Item!=item)continue;
                if(entry.Container==container){count++;if(entry.ReservedBy==null && entry.Condition>0 && entry.Preservation?.Spoiled!=true)available++;}
                if(entry.Destination==container)incoming++;
            }
            return new InventoryProductStock(count,available,incoming);
        }
    }
}
