using DungeonStory.World.Spatial;
namespace DungeonStory.World.Battlefields
{
    public sealed partial class BattlefieldSimulation
    {
        private IBattlefieldQuery queryPort;
        public IBattlefieldQuery Query => queryPort ??= new QueryPort(this);
        private sealed class QueryPort : IBattlefieldQuery
        {
            private readonly BattlefieldSimulation owner;
            internal QueryPort(BattlefieldSimulation owner) => this.owner = owner;
            public bool TryRead(string id, out BattlefieldView view) => owner.TryRead(id, out view);
            public bool TryReadGrid(string id, out Grid grid) => owner.TryReadGrid(id, out grid);
        }
    }
}
