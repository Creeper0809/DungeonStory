namespace DungeonStory.World.Inventory
{
    public interface ITravelPack
    {
        int Available(string item);
        int FreeUnits(string item);
        bool TryReceive(StockInventory.TransferPort source, string item, int units);
        bool TryGiveTo(StockInventory.TransferPort destination, string item, int units);
        bool TryReserve(string owner, string item, int units, out StockReservation reservation);
    }
}
