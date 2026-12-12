using System;
using DungeonStory.World.Liquids;
using DungeonStory.World.Navigation;
using DungeonStory.World.Residents;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Runtime
{
    internal sealed class NaturalIntakeAccess : INaturalIntake
    {
        private NaturalIntakeSource source;
        internal NaturalIntakeAccess() { }
        internal NaturalIntakeSource Bind(Grid grid, NavigationService navigation, ILiquidTransfer liquids, string rawItem, string fluidKind)
        {
            if (source != null) throw new InvalidOperationException("Natural intake is already bound.");
            source = new NaturalIntakeSource(grid, navigation, liquids, rawItem, fluidKind);
            return source;
        }
        internal NaturalIntakeAccess(Grid grid, NavigationService navigation, ILiquidTransfer liquids, string rawItem, string fluidKind) =>
            source = new NaturalIntakeSource(grid, navigation, liquids, rawItem, fluidKind);
        public bool CanDrinkAt(CellCoord bank, string item, int units) => source?.CanDrinkAt(bank, item, units) == true;
        internal bool IsBank(CellCoord bank, bool requireWater) => source != null &&
            (requireWater ? source.CanDrinkAt(bank, source.Item, 1) : source.CanInspectBank(bank));
        public double ContaminationAt(CellCoord bank, string item, int units) => source?.ContaminationAt(bank, item, units) ?? 0;
        public bool TryDrinkAt(CellCoord bank, string item, int units, Func<bool> consume) => source?.TryDrinkAt(bank, item, units, consume) == true;
    }
}
