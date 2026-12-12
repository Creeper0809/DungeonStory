using System.Collections.Generic;
namespace DungeonStory.World.Inventory
{
    public sealed partial class ItemInstances
    {
        private IItemInstancesQuery queryPort;
        public IItemInstancesQuery Query => queryPort ??= new QueryPort(this);
        private sealed class QueryPort : IItemInstancesQuery
        {
            private readonly ItemInstances owner;
            internal QueryPort(ItemInstances owner) => this.owner = owner;
            public long Revision => owner.Revision;
            public bool TryRead(string id, out ItemInstanceView view) => owner.TryRead(id, out view);
            public void Collect(string container, List<ItemInstanceView> output) => owner.Collect(container, output);
        }
    }
}
