using DungeonStory.World.Construction;

namespace DungeonStory.World.Industry
{
    internal sealed class RaidFacilityTarget : IRaidTarget
    {
        private readonly FacilitySystem facilities;
        internal FacilityNode Node { get; }
        internal RaidFacilityTarget(FacilitySystem facilities, FacilityNode node) { this.facilities = facilities; Node = node; }

        public string Id => Node.Id;
        public WorkArea Approach => new WorkArea(Node.Cell, Node.Definition.ShapeAt(Node.Rotation));
        public bool HasCore => Node.Definition.CoreCapacity > 0;
        public int CoreHealth => Node.CoreHealth;
        public bool OffersLoot => Node.Definition.IsDispatchStorage && Node.Definition.OffersHauling;
        public int AvailableItem(string item) => CanLoot(item) ? Node.AvailableItem(item) : 0;
        public bool TryTransferTo(Inventory.StockInventory.TransferPort destination, string item, int units) => CanLoot(item) && Node.TryTransferTo(destination, item, units);
        private bool CanLoot(string item) => OffersLoot && facilities.IsRegisteredCountedItem(item) &&
            facilities.TryGet(Id, out var live) && live == Node;
    }

    internal sealed class RaidFacilityAccess : IRaidFacilities
    {
        private readonly FacilitySystem facilities;
        internal RaidFacilityAccess(FacilitySystem facilities) => this.facilities = facilities;

        public System.Collections.Generic.IEnumerable<IRaidTarget> Targets
        {
            get { foreach (var node in facilities.Nodes) yield return node.RaidTarget; }
        }

        public bool TryGet(string id, out IRaidTarget target)
        {
            target = facilities.TryGet(id, out var node) ? node.RaidTarget : null;
            return target != null;
        }

        public bool TryDamageCore(IRaidTarget target, int damage) =>
            target is RaidFacilityTarget fixture && facilities.TryDamageCore(fixture.Node, damage);
        public bool IsLootItem(string item) => facilities.IsRegisteredCountedItem(item);
    }
}
