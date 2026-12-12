using System.Collections.Generic;
using DungeonStory.World.Spatial;
namespace DungeonStory.World.Expeditions
{
    public sealed partial class ExpeditionOutfitting
    {
        private IExpeditionOutfitting commandPort;
        public IExpeditionOutfitting Commands => commandPort ??= new CommandPort(this);
        private sealed class CommandPort : IExpeditionOutfitting
        {
            private readonly ExpeditionOutfitting owner;
            internal CommandPort(ExpeditionOutfitting owner) => this.owner = owner;
            public bool IsPreparing => owner.IsPreparing;
            public OutfittingView View => owner.View;
            public bool TryPrepare(string destination, IReadOnlyList<string> residents, ExpeditionMode purpose, IReadOnlyList<ProvisionRequest> supplies, CellCoord gatheringPoint, out string reason, string transferSite = null) => owner.TryPrepare(destination, residents, purpose, supplies, gatheringPoint, out reason, transferSite);
            public bool TryPrepare(ExpeditionDestination destination, IReadOnlyList<string> residents, ExpeditionMode purpose, IReadOnlyList<ProvisionRequest> supplies, CellCoord gatheringPoint, out string reason, string transferSite = null) => owner.TryPrepare(destination, residents, purpose, supplies, gatheringPoint, out reason, transferSite);
            public bool TryDepart(out string reason) => owner.TryDepart(out reason);
            public bool TryCancel(out string reason) => owner.TryCancel(out reason);
        }
    }
}
