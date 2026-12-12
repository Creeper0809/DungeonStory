using System;
using DungeonStory.World.Inventory;

namespace DungeonStory.World.Construction
{
    public sealed partial class ConstructionWorkforce
    {
        public void RestoreIndividualHauls(SavedItemInstance[] saved)
        {
            var bound = new System.Collections.Generic.HashSet<string>(StringComparer.Ordinal);
            foreach(var worker in Workers)
                if(worker.FinishPhysicalHaulRestore())bound.Add("haul-product/"+worker.Id);
            foreach(var row in saved)
                if(row.reservation?.StartsWith("haul-product/",StringComparison.Ordinal)==true && !bound.Contains(row.reservation))
                    throw new ArgumentException("Physical haul claim has no saved worker job: "+row.id);
        }
        private ItemInstances individualItems;
        internal void BindIndividualItems(ItemInstances items)
        {
            if (items == null || individualItems != null || workers.Count != 0) throw new InvalidOperationException("Bind individual inventory before registering workers.");
            individualItems = items;
        }
        private void BindPossessions(string actor, StockInventory bag)
        {
            if (individualItems == null) return;
            string key = IndividualContainerKey.Character(actor);
            if (!individualItems.HasContainer(key)) individualItems.RegisterContainer(key, bag);
            // Joining the workforce does not acquire new cargo. Preserve an existing overload;
            // the common allowance still refuses further pickups until it is relieved.
            else if (!individualItems.RebindPossessions(key, bag, preserveExistingLoad: true)) throw new InvalidOperationException("Cannot move the same person's possessions into the worker bag: " + actor);
        }
    }
}
