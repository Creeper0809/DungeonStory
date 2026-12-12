namespace DungeonStory.World.Inventory
{
    // Read-only input owned by the world. Inventory does not know rooms, actors or map coordinates.
    public interface IStockClimate
    {
        string Id { get; }
        double ReadTemperature();
    }
}
