using System;
using System.Collections.Generic;
using DungeonStory.World.Hauling;
using DungeonStory.World.Industry;
using DungeonStory.World.Inventory;
using DungeonStory.World.Research;

namespace DungeonStory.World.Runtime
{
    internal sealed class ResearchMaterialDelivery : IResearchMaterialDelivery
    {
        private readonly Func<FacilitySimulation> facilities;
        private readonly List<PickupReservation> claims = new();
        private bool submitting;
        internal ResearchMaterialDelivery(Func<FacilitySimulation> facilities) => this.facilities = facilities;
        private static StockLoad Load(IReadOnlyList<ResearchMaterialRequirement> rows) => StockLoad.FromRequirements(rows, row => (row.Item, row.Units));
        public bool CanPrepare(string owner, string station, IReadOnlyList<ResearchMaterialRequirement> requirements, out string reason) => facilities().CanRequestStock(owner, station, Load(requirements), out reason);
        public void Require(string owner, string station, IReadOnlyList<ResearchMaterialRequirement> requirements) => facilities().RequestStock(owner, station, Load(requirements));
        public void Release(string owner, string station) => facilities().ReleaseStockRequest(owner, station);
        public bool CanSubmit(string station, IReadOnlyList<ResearchMaterialRequirement> requirements, out ResearchMaterialRequirement missing)
        {
            for (int i = 0; i < requirements.Count; i++)
            {
                var row = requirements[i];
                if (submitting || facilities().AvailableStock(station, row.Item) < row.Units) { missing = row; return false; }
            }
            missing = default; return true;
        }
        public bool TrySubmit(string owner, string station, IReadOnlyList<ResearchMaterialRequirement> requirements, out ResearchMaterialRequirement missing)
        {
            if (!CanSubmit(station, requirements, out missing)) return false;
            submitting = true;
            try
            {
                foreach (var row in requirements)
                {
                    if (!facilities().TryReserveActivityPickup(station, owner + "/" + row.Item, row.Item, row.Units, out var claim))
                    { missing = row; return false; }
                    claims.Add(claim);
                }
                foreach (var claim in claims) if (!claim.IsUsable) return false;
                foreach (var claim in claims)
                    if (!claim.StockClaim.Consume()) throw new InvalidOperationException("Held research material could not be consumed.");
                return true;
            }
            finally
            {
                foreach (var claim in claims) claim.Release();
                claims.Clear(); submitting = false;
            }
        }
    }
}
