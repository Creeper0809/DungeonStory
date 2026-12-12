using System;
using System.Collections.Generic;
using DungeonStory.World.Construction;
using DungeonStory.World.Navigation;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Liquids
{
    // A supported non-swimming standing cell interacts with neighboring water through the grid topology.
    public sealed class NaturalIntakeSource
    {
        private readonly string rawItem, fluidKind;
        private readonly Grid grid;
        private readonly NavigationService navigation;
        private readonly ILiquidTransfer liquids;
        private readonly ITraversalMedium medium;
        private readonly Dictionary<CellCoord, int> reserved = new();
        private readonly List<(CellCoord water, CellCoord bank)> banks = new();
        private readonly IReadOnlyList<(CellCoord water, CellCoord bank)> bankView;
        private long observedWater = -1, observedGrid = -1, observedNavigation = -1, revision;
        private long bankWater = -1, bankGrid = -1, bankNavigation = -1;
        public string Item => rawItem;
        public long Revision
        {
            get
            {
                if (observedWater != liquids.Revision || observedGrid != grid.Revision || observedNavigation != navigation.Revision)
                { observedWater = liquids.Revision; observedGrid = grid.Revision; observedNavigation = navigation.Revision; revision++; }
                return revision;
            }
        }
        public IReadOnlyList<(CellCoord water, CellCoord bank)> Banks { get { RefreshBanks(); return bankView; } }
        private readonly TraversalPolicy bankPolicy = new TraversalPolicy(canSwim: false);
        private static readonly CellCoord[] sources = { new CellCoord(-1, 0), new CellCoord(1, 0),
            new CellCoord(0, -1), new CellCoord(0, 1), new CellCoord(-1, -1), new CellCoord(1, -1) };
        public NaturalIntakeSource(Grid grid, NavigationService navigation, ILiquidTransfer liquids, string rawItem, string fluidKind)
        {
            if (string.IsNullOrWhiteSpace(rawItem)) throw new ArgumentException("Missing natural drinking item.", nameof(rawItem));
            this.rawItem = rawItem;
            this.grid = grid ?? throw new ArgumentNullException(nameof(grid));
            this.navigation = navigation ?? throw new ArgumentNullException(nameof(navigation));
            this.liquids = liquids ?? throw new ArgumentNullException(nameof(liquids));
            if (!liquids.TryReadMaterial(fluidKind, out _))
                throw new ArgumentException("Natural intake requires a registered liquid kind.", nameof(fluidKind));
            this.fluidKind = fluidKind;
            medium = liquids as ITraversalMedium;
            bankView = banks.AsReadOnly();
        }
        private void RefreshBanks()
        {
            long geometry = medium?.TraversalRevision ?? liquids.Revision;
            if (bankWater == geometry && bankGrid == grid.Revision && bankNavigation == navigation.Revision) return;
            bankWater = geometry; bankGrid = grid.Revision; bankNavigation = navigation.Revision;
            banks.Clear();
            foreach (var water in liquids.OccupiedCells)
            {
                if (liquids.FluidAt(water) != fluidKind) continue;
                foreach (var offset in sources)
                {
                    var bank = new CellCoord(water.X - offset.X, water.Y - offset.Y);
                    if (CanReach(bank, water)) banks.Add((water, bank));
                }
            }
            banks.Sort((a, b) => a.water.Y != b.water.Y ? a.water.Y.CompareTo(b.water.Y) :
                a.water.X != b.water.X ? a.water.X.CompareTo(b.water.X) :
                a.bank.Y != b.bank.Y ? a.bank.Y.CompareTo(b.bank.Y) : a.bank.X.CompareTo(b.bank.X));
        }
        public bool CanReach(CellCoord bank, CellCoord water)
        {
            if (!grid.Contains(bank) || !grid.Contains(water) ||
                !navigation.CanOccupy(bank, bankPolicy)) return false;
            WorkArea area = water;
            return area.WithUpperSideApproaches(requireIntermediateSupport: false).CanInteract(navigation, bankPolicy, bank);
        }
        private int Held(CellCoord water) => reserved.TryGetValue(water, out int count) ? count : 0;
        public int AvailableAt(CellCoord bank, CellCoord water) => liquids.FluidAt(water) == fluidKind && CanReach(bank, water)
            ? Math.Max(0, liquids.UnitsAt(water) - Held(water)) : 0;
        private void ChangeHeld(CellCoord water, int amount)
        {
            int total = checked(Held(water) + amount);
            if (total < 0) throw new InvalidOperationException("Natural water reservation underflow.");
            if (total == 0) reserved.Remove(water); else reserved[water] = total;
            revision++;
        }
        public bool TryReserve(CellCoord bank, CellCoord water, int units, out Collection reservation)
        {
            reservation = null;
            if (units <= 0 || units > AvailableAt(bank, water)) return false;
            ChangeHeld(water, units); reservation = new Collection(this, bank, water, units); return true;
        }
        // Pending promises do not extract water. Flow/pumps can invalidate a promise;
        // the common hauler releases it and its destination before choosing new work.
        public sealed class Collection
        {
            private readonly NaturalIntakeSource owner;
            private readonly CellCoord bank, water;
            private int units;
            private bool closed, committing;
            public int Units => units;
            public bool IsUsable => !closed && !committing && owner.liquids.FluidAt(water) == owner.fluidKind &&
                owner.CanReach(bank, water) && owner.liquids.UnitsAt(water) >= owner.Held(water);
            internal Collection(NaturalIntakeSource owner, CellCoord bank, CellCoord water, int units)
            { this.owner = owner; this.bank = bank; this.water = water; this.units = units; }
            public bool TryExtend(int more)
            {
                if (!IsUsable || more <= 0 || more > owner.AvailableAt(bank, water)) return false;
                owner.ChangeHeld(water, more); units = checked(units + more); return true;
            }
            public bool TryCollect(Func<bool> receive)
            {
                if (receive == null) throw new ArgumentNullException(nameof(receive));
                if (!IsUsable) return false;
                committing = true;
                try
                {
                    if (!owner.liquids.TryWithdraw(water, owner.fluidKind, units, receive)) return false;
                    owner.ChangeHeld(water, -units); closed = true; return true;
                }
                finally { committing = false; }
            }
            public void Release()
            {
                if (committing) throw new InvalidOperationException("Cannot release during collection.");
                if (closed) return;
                owner.ChangeHeld(water, -units); closed = true;
            }
        }
        private bool TryFindSource(CellCoord bank, string item, int units, out CellCoord source)
        {
            source = default;
            if (units <= 0 || item != rawItem || !grid.Contains(bank) || !navigation.CanOccupy(bank, bankPolicy)) return false;
            foreach (var offset in sources)
            {
                var candidate = new CellCoord(bank.X + offset.X, bank.Y + offset.Y);
                if (!grid.Contains(candidate) || liquids.FluidAt(candidate) != fluidKind || liquids.UnitsAt(candidate) - Held(candidate) < units) continue;
                WorkArea area = candidate;
                if (!area.WithUpperSideApproaches(requireIntermediateSupport: false).CanInteract(navigation, bankPolicy, bank)) continue;
                source = candidate; return true;
            }
            return false;
        }
        public bool CanDrinkAt(CellCoord bank, string item, int units) => TryFindSource(bank, item, units, out _);
        public bool CanInspectBank(CellCoord bank)
        {
            foreach (var offset in sources)
            {
                var at = new CellCoord(bank.X + offset.X, bank.Y + offset.Y);
                if (!grid.TryGetCell(at, out var cell) || cell.Area == CellArea.Blocked || !CanReach(bank, at)) continue;
                if (liquids.UnitsAt(at) > 0)
                {
                    if (liquids.FluidAt(at) == fluidKind) return true;
                    continue;
                }
                // A drained depression remains a place to check, unlike an arbitrary flat floor.
                if (at.Y < bank.Y && grid.TryGetCell(new CellCoord(at.X, at.Y - 1), out var below) && below.Area == CellArea.Blocked)
                    return true;
            }
            return false;
        }
        public double ContaminationAt(CellCoord bank, string item, int units) =>
            TryFindSource(bank, item, units, out var source) && liquids is ILiquidPollutionQuery pollution
                ? pollution.PollutionConcentrationAt(source) : 0;
        public bool TryDrinkAt(CellCoord bank, string item, int units, Func<bool> consume)
        {
            if (consume == null) throw new ArgumentNullException(nameof(consume));
            return TryFindSource(bank, item, units, out var source) && liquids.TryWithdraw(source, fluidKind, units, consume);
        }
    }
}
