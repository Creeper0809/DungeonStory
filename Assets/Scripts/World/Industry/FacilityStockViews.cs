using DungeonStory.World.Inventory;
using DungeonStory.World.Spatial;
namespace DungeonStory.World.Industry
{
    public readonly struct FacilityStockView
    {
        public CellCoord Cell { get; }
        public InventorySnapshot Inventory { get; }
        public double ExposureFactor { get; }
        internal FacilityStockView(FacilityNode node)
        { Cell = node.Cell; Inventory = node.Inventory; ExposureFactor = node.Definition.StockExposureFactor; }
    }
    public sealed partial class FacilitySystem
    {
        public long StockContentsRevision { get; private set; }
        public int StockViewCount => nodes.Count;
        public FacilityStockView ReadStockView(int index) => new FacilityStockView(nodes[index]);
        private void StockContentsChanged()
        { StockContentsRevision++; StockOrSeatingChanged(); }
    }
}
