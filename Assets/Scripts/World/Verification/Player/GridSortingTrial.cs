#if DUNGEONSTORY_GRID_RENDERED_QA
using System;
using DungeonStory.World.Industry;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Presentation
{
    internal sealed class GridSortingTrial
    {
        public const int OrderCount = 17;
        private const int SourceStock = 32, InitialMeals = 3, InitialOre = 4, MealTarget = 11, OreTarget = 9;
        private const int WaterLoad = 19, OilLoad = 13, Withdrawal = 3;
        private const double DwellSeconds = 4;
        private const int MealSource = 0, MealEjector = 1, OreSource = 2, OreEjector = 3, SharedBelt = 4,
            BeltSorter = 5, MealBelt = 6, MealStore = 7, OreBelt = 8, OreStore = 9,
            FluidSource = 10, SharedPipe = 11, PipeSorter = 12, WaterPipe = 13, WaterTank = 14, OilPipe = 15, OilTank = 16;
        private static readonly (string part, string definition, int x, int y, int rotation)[] Layout =
        {
            ("meal-source", "warehouse", 6, 18, 0), ("meal-ejector", "ejector", 7, 18, 0),
            ("ore-source", "warehouse", 8, 16, 0), ("ore-ejector", "ejector", 8, 17, 1),
            ("shared-belt", "belt", 8, 18, 0), ("belt-sorter", "belt-sorter", 9, 18, 0),
            ("meal-belt", "belt", 9, 19, 1), ("meal-store", "warehouse", 9, 20, 0),
            ("ore-belt", "belt", 10, 18, 0), ("ore-store", "warehouse", 11, 18, 0),
            ("fluid-source", "source-tank", 15, 18, 0), ("shared-pipe", "pipe", 16, 18, 0),
            ("pipe-sorter", "pipe-sorter", 17, 18, 0), ("water-pipe", "pipe", 17, 19, 1),
            ("water-tank", "tank", 17, 20, 0), ("oil-pipe", "pipe", 18, 18, 0), ("oil-tank", "tank", 19, 18, 0)
        };

        [Serializable] public sealed class Report
        {
            public string phase = "construction", failure;
            public bool functional, itemBalance = true, fluidBalance = true, noOversupply = true, correctBranches = true;
            public int builtParts, mealStock, oreStock, mealSourceRemaining, oreSourceRemaining, mealInTransit, oreInTransit;
            public int mealHighWater, oreHighWater, withdrawnMeals, wrongItemUnitsPeak, wrongFluidUnitsPeak;
            public long mealDispatched, oreDispatched, mealDispatchedBeforeWithdrawal, oreDispatchedBeforeWithdrawal;
            public int sharedBeltMask, beltSorterMask, mealBranchMask, oreBranchMask;
            public int waterLoaded, oilLoaded, waterReceived, oilReceived, waterInPlant, oilInPlant;
            public int sharedPipeMask, pipeSorterMask, waterBranchMask, oilBranchMask;
            public double startedGameSeconds = -1, firstTargetsGameSeconds = -1, withdrawalGameSeconds = -1;
            public double refillGameSeconds = -1, settledGameSeconds = -1;
            internal Report Copy() => (Report)MemberwiseClone();
        }

        private readonly string[] ids = new string[OrderCount];
        private readonly FacilitySnapshot[] nodes = new FacilitySnapshot[OrderCount];
        private readonly Report state = new Report();
        private long layoutRevision = -1, lastStep = -1;
        public bool Functional => state.functional;
        public Report Snapshot() => state.Copy();
        internal const string IdPrefix = "crowd-site-sorting-";
        public static string Id(string part) => IdPrefix + part;

        public GridSortingTrial()
        {
            for (int i = 0; i < Layout.Length; i++) ids[i] = Id(Layout[i].part);
        }

        public static void PlaceOrders(GridWorld world)
        {
            foreach (var p in Layout)
            {
                string id = Id(p.part);
                if (!world.Construction.TryStart(id, p.definition, new CellCoord(p.x, p.y), p.rotation, out var error))
                    throw new InvalidOperationException($"Sorting plant order {id}: {error}");
            }
        }

        public void Observe(GridWorld world)
        {
            var facilities = world.Facilities;
            long step = world.CompletedWorkSteps;
            if (layoutRevision == facilities.LayoutRevision && lastStep == step) return;
            lastStep = step;
            if (layoutRevision != facilities.LayoutRevision)
            {
                layoutRevision = facilities.LayoutRevision;
                state.builtParts = 0;
                for (int i = 0; i < Layout.Length; i++)
                    if (facilities.TryGetSnapshot(ids[i], out nodes[i]) && nodes[i].Definition.Id == Layout[i].definition)
                        state.builtParts++;
            }
            if (state.builtParts != OrderCount)
            {
                if (state.startedGameSeconds >= 0) Fail("A commissioned facility was removed.");
                return;
            }
            double now = facilities.SimulatedSeconds;
            if (state.startedGameSeconds < 0) Commission(facilities, now);
            for (int i = 0; i < nodes.Length; i++)
                if (!facilities.TryGetSnapshot(ids[i], out nodes[i])) throw new InvalidOperationException("Commissioned sorting node missing: " + ids[i]);
            ObserveFluids(facilities);
            ObserveItems(facilities, now);
            state.functional = state.failure == null && state.settledGameSeconds >= 0 && state.sharedBeltMask == 3 &&
                state.beltSorterMask == 3 && state.mealBranchMask == 1 && state.oreBranchMask == 2 &&
                state.sharedPipeMask == 3 && state.pipeSorterMask == 3 && state.waterBranchMask == 1 &&
                state.oilBranchMask == 2 && state.waterReceived == WaterLoad && state.oilReceived == OilLoad;
            if (state.functional) state.phase = "complete";
        }

        private void Commission(FacilitySystem facilities, double now)
        {
            bool configured = facilities.ConfigureFilter(ids[BeltSorter], "#food") && facilities.ConfigureFilter(ids[PipeSorter], "water") &&
                facilities.ConfigureEjector(ids[MealEjector], ids[MealStore], "meal", MealTarget, 2) &&
                facilities.ConfigureEjector(ids[OreEjector], ids[OreStore], "ore", OreTarget, 2);
            if (!configured || !facilities.TryDepositItem(ids[MealStore], "meal", InitialMeals) || !facilities.TryDepositItem(ids[OreStore], "ore", InitialOre) ||
                !facilities.TryDepositItem(ids[MealSource], "meal", SourceStock) || !facilities.TryDepositItem(ids[OreSource], "ore", SourceStock) ||
                !facilities.TryFillFluid(ids[FluidSource], "water", WaterLoad))
                throw new InvalidOperationException("Could not commission the sorting plant with its initial stock and demands.");
            state.startedGameSeconds = now;
            state.waterLoaded = WaterLoad;
            state.phase = "initial delivery";
        }

        private int ItemMask(int part) => (nodes[part].Inventory.Count("meal") > 0 ? 1 : 0) |
            (nodes[part].Inventory.Count("ore") > 0 ? 2 : 0);
        private int FluidMask(int part) => nodes[part].FluidUnits == 0 ? 0 :
            nodes[part].FluidKind == "water" ? 1 : nodes[part].FluidKind == "oil" ? 2 : 4;
        private int Fluid(int part, string kind) => nodes[part].FluidKind == kind ? nodes[part].FluidUnits : 0;

        private void ObserveFluids(FacilitySystem facilities)
        {
            state.sharedPipeMask |= FluidMask(SharedPipe);
            state.pipeSorterMask |= FluidMask(PipeSorter);
            state.waterBranchMask |= FluidMask(WaterPipe);
            state.oilBranchMask |= FluidMask(OilPipe);
            state.waterReceived = Fluid(WaterTank, "water");
            state.oilReceived = Fluid(OilTank, "oil");
            state.waterInPlant = state.oilInPlant = 0;
            for (int i = FluidSource; i <= OilTank; i++)
            {
                state.waterInPlant += Fluid(i, "water");
                state.oilInPlant += Fluid(i, "oil");
            }
            int wrong = Fluid(WaterPipe, "oil") + Fluid(WaterTank, "oil") + Fluid(OilPipe, "water") + Fluid(OilTank, "water");
            state.wrongFluidUnitsPeak = Math.Max(state.wrongFluidUnitsPeak, wrong);
            if (wrong != 0) { state.correctBranches = false; Fail("Fluid reached the other branch."); }
            if (state.waterInPlant != state.waterLoaded || state.oilInPlant != state.oilLoaded)
            { state.fluidBalance = false; Fail("Loaded fluid does not balance across the plant."); }
            if (state.waterReceived != WaterLoad || state.oilLoaded != 0 || state.failure != null) return;
            if (!facilities.TryFillFluid(ids[FluidSource], "oil", OilLoad))
                throw new InvalidOperationException("Could not load oil into the drained shared source.");
            state.oilLoaded = OilLoad;
            state.oilInPlant += OilLoad;
        }

        private void ObserveItems(FacilitySystem facilities, double now)
        {
            state.sharedBeltMask |= ItemMask(SharedBelt);
            state.beltSorterMask |= ItemMask(BeltSorter);
            state.mealBranchMask |= ItemMask(MealBelt);
            state.oreBranchMask |= ItemMask(OreBelt);
            state.mealSourceRemaining = nodes[MealSource].Inventory.Count("meal");
            state.oreSourceRemaining = nodes[OreSource].Inventory.Count("ore");
            state.mealStock = nodes[MealStore].Inventory.Count("meal");
            state.oreStock = nodes[OreStore].Inventory.Count("ore");
            state.mealHighWater = Math.Max(state.mealHighWater, state.mealStock);
            state.oreHighWater = Math.Max(state.oreHighWater, state.oreStock);
            state.mealDispatched = nodes[MealEjector].UnitsDispatched;
            state.oreDispatched = nodes[OreEjector].UnitsDispatched;
            int wrong = nodes[MealStore].Inventory.Count("ore") + nodes[OreStore].Inventory.Count("meal") +
                nodes[MealBelt].Inventory.Count("ore") + nodes[OreBelt].Inventory.Count("meal");
            state.wrongItemUnitsPeak = Math.Max(state.wrongItemUnitsPeak, wrong);
            if (wrong > 0) { state.correctBranches = false; Fail("Cargo reached the other branch."); }
            state.mealInTransit = InTransit("meal");
            state.oreInTransit = InTransit("ore");
            if (state.mealStock + state.mealSourceRemaining + state.mealInTransit + state.withdrawnMeals != SourceStock + InitialMeals ||
                state.oreStock + state.oreSourceRemaining + state.oreInTransit != SourceStock + InitialOre ||
                state.mealDispatched != SourceStock - state.mealSourceRemaining || state.oreDispatched != SourceStock - state.oreSourceRemaining)
            { state.itemBalance = false; Fail("Stored, in-transit, dispatched and withdrawn cargo do not balance."); }
            if (state.mealStock + state.mealInTransit > MealTarget || state.oreStock + state.oreInTransit > OreTarget)
            { state.noOversupply = false; Fail("Cargo already committed exceeds the demand target."); }
            bool atTargets = state.mealStock == MealTarget && state.oreStock == OreTarget &&
                state.mealDispatched == MealTarget - InitialMeals + state.withdrawnMeals && state.oreDispatched == OreTarget - InitialOre;
            if (!atTargets)
            {
                if (state.firstTargetsGameSeconds >= 0 && state.withdrawnMeals == 0 || state.refillGameSeconds >= 0)
                    Fail("Stock or dispatch changed during the demand dwell.");
                return;
            }
            if (state.failure != null) return;
            if (state.withdrawnMeals == 0)
            {
                if (state.firstTargetsGameSeconds < 0) { state.firstTargetsGameSeconds = now; state.phase = "initial dwell"; }
                if (now - state.firstTargetsGameSeconds < DwellSeconds) return;
                if (!facilities.TryWithdrawItem(ids[MealStore], "meal", Withdrawal))
                    throw new InvalidOperationException("Could not withdraw meals from the supplied warehouse.");
                state.withdrawnMeals = Withdrawal;
                state.mealStock -= Withdrawal;
                state.mealDispatchedBeforeWithdrawal = state.mealDispatched;
                state.oreDispatchedBeforeWithdrawal = state.oreDispatched;
                state.withdrawalGameSeconds = now;
                state.phase = "replenishment";
                return;
            }
            if (state.refillGameSeconds < 0) { state.refillGameSeconds = now; state.phase = "replenishment dwell"; }
            if (now - state.refillGameSeconds >= DwellSeconds && state.settledGameSeconds < 0) state.settledGameSeconds = now;
        }

        private int InTransit(string item) => nodes[SharedBelt].Inventory.Count(item) + nodes[BeltSorter].Inventory.Count(item)
            + nodes[MealBelt].Inventory.Count(item) + nodes[OreBelt].Inventory.Count(item);
        private void Fail(string reason) { state.failure ??= reason; state.functional = false; }
    }
}
#endif
