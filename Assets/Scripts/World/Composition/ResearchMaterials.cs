using System;
using System.Collections.Generic;
using DungeonStory.World.Hauling;
using DungeonStory.World.Research;

namespace DungeonStory.World.Runtime
{
    internal sealed class ResearchMaterials : IResearchMaterials
    {
        private const string Owner = "research:material-submission";
        private readonly Func<IActivitySupplies> createSupplies;
        private IActivitySupplies cached;
        private IActivitySupplies supplies => cached ??= createSupplies();
        private bool submitting;

        internal ResearchMaterials(Func<IActivitySupplies> createSupplies) =>
            this.createSupplies = createSupplies ?? throw new ArgumentNullException(nameof(createSupplies));

        public bool CanSubmit(IReadOnlyList<ResearchMaterialRequirement> requirements, out ResearchMaterialRequirement missing)
        {
            if (requirements == null) throw new ArgumentNullException(nameof(requirements));
            missing = default;
            if (submitting)
            {
                if (requirements.Count > 0) missing = requirements[0];
                return false;
            }
            foreach (var requirement in requirements)
            {
                int remaining = requirement.Units;
                for (int i = 0; i < supplies.SourceCount && remaining > 0; i++)
                {
                    var source = supplies.ReadSource(i);
                    remaining -= Math.Min(remaining, supplies.AvailableAt(source.Id, requirement.Item));
                }
                if (remaining > 0) { missing = requirement; return false; }
            }
            return true;
        }

        public bool TrySubmit(IReadOnlyList<ResearchMaterialRequirement> requirements, out ResearchMaterialRequirement missing)
        {
            if (!CanSubmit(requirements, out missing)) return false;
            submitting = true;
            var claims = new List<(PickupReservation claim, ResearchMaterialRequirement requirement)>();
            try
            {
                foreach (var requirement in requirements)
                {
                    int remaining = requirement.Units;
                    string owner = Owner + "/" + requirement.Item;
                    for (int i = 0; i < supplies.SourceCount && remaining > 0; i++)
                    {
                        var source = supplies.ReadSource(i);
                        int take = Math.Min(remaining, supplies.AvailableAt(source.Id, requirement.Item));
                        if (take <= 0) continue;
                        if (!source.Source.TryReserve(owner, requirement.Item, take, out var claim))
                        { missing = requirement; return false; }
                        claims.Add((claim, requirement));
                        remaining -= take;
                    }
                    if (remaining != 0) { missing = requirement; return false; }
                }
                foreach (var held in claims)
                    if (!held.claim.IsUsable) { missing = held.requirement; return false; }
                // Every source is held before any consumption. The world executes this command
                // synchronously, without a simulation tick between reservation and consumption.
                foreach (var held in claims)
                    if (!held.claim.StockClaim.Consume())
                        throw new InvalidOperationException("A held research material reservation could not be consumed.");
                return true;
            }
            finally
            {
                foreach (var held in claims) held.claim.Release();
                submitting = false;
            }
        }
    }
}
