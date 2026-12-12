using System;
namespace DungeonStory.World.Inventory
{
    public sealed partial class ItemInstances
    {
        // Physical snapshots only. The role owning the container decides whether
        // its own checkpoint already records these same stacks and lots.
        public bool TryCaptureCountedContents(string container,out InventoryStack[] stock,out SavedStockLot[] food)
        {
            stock=Array.Empty<InventoryStack>();food=Array.Empty<SavedStockLot>();
            if(container==null || !containers.TryGetValue(container,out var inventory))return false;
            stock=inventory.CaptureDurableStock();food=inventory.CaptureLots();return true;
        }
    }
}
