using System;
using DungeonStory.World.Inventory;
using DungeonStory.World.Navigation;
using DungeonStory.World.Persistence;
using DungeonStory.World.Residents;

namespace DungeonStory.World.Construction
{
    internal sealed partial class ConstructionWorker
    {
        private bool packedForWork;
        private long? returnCost;
        public double FieldReturnSeconds => returnCost.GetValueOrDefault() * .01 / Math.Max(.01, Navigation.Walking);

        // Estimate the journey once at the actual working stand. On load the route is derived again.
        private void CheckHomeRoute()
        {
            if (returnCost.HasValue || workforce.FieldPolicy == null || dispatchOwner != DispatchOwner.Routine) return;
            long best = long.MaxValue;
            double near = workforce.FieldPolicy.TripSeconds * 50 * Navigation.Walking;
            using (Navigation.BeginRouteSelection(system.Travel))
                foreach (var store in system.Supplies)
                {
                    if (!store.AcceptsLooseStorage || !Navigation.TryApproachCost(system.Travel, store.Area, best, out var cost)) continue;
                    best = cost;
                    if (best < near) break;
                }
            returnCost = best == long.MaxValue || best < near ? 0 : best;
        }
        private string provisionSource;
        private double mealDelay, untilServingCheck;
        private Func<bool> takeServing;
        private string selectedServing;
        public bool PackedForWork
        {
            get
            {
                if (!packedForWork || !HasCargo) return false;
                if (hunted == null) return true;
                // The bow, arrows and tether can still be in the bag after the last meal.
                foreach (var food in workforce.FieldPolicy.Food)
                    if (cargo.Count(food) > 0) return true;
                return false;
            }
        }
        internal bool GatheringProvisions => provisionSource != null;
        internal bool TakingFieldMeal => mealDelay > 0;

        // A generalist can collect the first batch while another worker continues mining.
        // Explicit work categories and higher priority deliveries are still resolved by the caller.
        private bool NeedsCollection()
        {
            if (workforce.FieldPolicy == null || system.Ground.Piles.Count == 0) return false;
            bool mining = false;
            foreach (var other in workforce.Workers)
            {
                if (other == this) continue;
                if (other.Stage == ConstructionWorkerStage.GroundPickup || other.Stage == ConstructionWorkerStage.GroundDeposit) return false;
                if (other.Stage == ConstructionWorkerStage.Harvesting &&
                    system.Ground.TryGetNode(other.TargetCell, out var node) && node.Definition.ExcavatesTerrain) mining = true;
            }
            return mining;
        }

        internal void CancelFieldStop()
        {
            if (access != null) { access.Claim.Release(); access = null; }
            provisionSource = null;
            returnCost = null;
            mealDelay = untilServingCheck = 0;
            if (hunted != null || !HasCargo || Stage != ConstructionWorkerStage.Harvesting && Stage != ConstructionWorkerStage.GroundPickup)
                packedForWork = false;
        }

        private double TripTime(PathResult route, double labour) =>
            route.Cost * .02 / Math.Max(.01, Navigation.Walking) + labour;

        internal void PrepareFieldStop(WorkArea target, ref PathResult route, double labour, ConstructionSupply destination,
            string freight, ref int units)
        {
            var policy = workforce.FieldPolicy;
            if (policy == null || policy.Food.Count == 0 || dispatchOwner != DispatchOwner.Routine || HasCargo) return;
            double duration = TripTime(route, labour);
            if (duration < policy.TripSeconds) return;
            // Prefer a stop on the way out. Never walk all the way home for a top-up between adjacent faces.
            long detour = route.Cost / 3;
            int best = 0, payload = units;
            PathResult approach = null;
            Span<int> portions = policy.Food.Count <= 32 ? stackalloc int[policy.Food.Count] : new int[policy.Food.Count];
            foreach (var store in system.Supplies)
            {
                int capacity = destination == null ? int.MaxValue : workforce.FreeReturnSpace(destination, this) - 1;
                var allowance = CarryLoad();
                if (freight != null && !allowance.TryInclude(freight, 1)) return;
                int count = PlanPortions(store, destination, freight, duration, ref allowance, ref capacity, portions);
                if (count == 0 || count < best || !Navigation.TryPlan(system.Travel, Cell, store.Area, target, out var first, out var second)) continue;
                long extra = first.Cost + second.Cost - route.Cost;
                if (extra > route.Cost / 3 || count == best && extra >= detour) continue;
                best = count; detour = extra;
                provisionSource = store.Id;
                approach = first;
                if (freight != null) payload = Math.Min(units, Math.Min(1 + allowance.FreeUnitsFor(freight), 1 + capacity));
            }
            if (approach == null) return;
            units = payload;
            route = approach;
        }

        // Budget one serving of each needed kind before taking seconds. Run the same
        // calculation again at the store since stock and the worker's needs may change.
        private int PlanPortions(ConstructionSupply source, ConstructionSupply destination, string freight,
            double duration, ref InventoryAllowance remaining, ref int slots, Span<int> portions)
        {
            var kit = workforce.FieldPolicy;
            portions.Clear();
            int total = 0;
            for (int round = 0; round < kit.MaxPortions && slots > 0 && !remaining.Full; round++)
            {
                int before = total;
                for (int i = 0; i < kit.Food.Count && slots > 0; i++)
                {
                    string item = kit.Food[i];
                    if (portions[i] != round || item == freight || source.Available(item) <= round ||
                        destination != null && !destination.CanAccept(item, round + 1) ||
                        workforce.Portions(Id, item, duration) <= round || !remaining.TryInclude(item, 1)) continue;
                    portions[i]++;
                    slots--;
                    total++;
                }
                if (total == before) break;
            }
            return total;
        }

        private bool TakeServing()
        {
            if (selectedServing == null || !cargo.TryReserve(Id, selectedServing, 1, out var portion)) return false;
            var exposures = portion.ReadFoodExposures();
            if (!portion.Consume()) { portion.Release(); return false; }
            if (exposures.Count > 0) workforce.ApplyFieldExposure(Id, exposures);
            return true;
        }

        private bool AdvanceFieldStop(double seconds)
        {
            if (provisionSource != null)
            {
                if (!system.TryGetSupply(provisionSource, out var source))
                { provisionSource = null; Navigation.SetPath(null); return true; }
                var move = Navigation.Approach(system.Travel, source.Area, ref seconds);
                if (move == MovementResult.Moving || move == MovementResult.Interrupted) return true;
                provisionSource = null;
                Navigation.SetPath(null);
                if (!Navigation.TryPlan(system.Travel, Cell, targetArea, out var onward,
                    returnTo: Stage == ConstructionWorkerStage.Harvesting ? Cell : null))
                { ResetJob(); return true; }
                if (move == MovementResult.Arrived) PackAt(source, onward);
                Navigation.SetPath(onward);
                return true;
            }
            if (mealDelay > 0) { mealDelay = Math.Max(0, mealDelay - seconds); return true; }
            bool returning = Stage == ConstructionWorkerStage.GroundDeposit;
            if (!PackedForWork || !returning && Stage != ConstructionWorkerStage.Harvesting && Stage != ConstructionWorkerStage.GroundPickup) return false;
            untilServingCheck -= seconds;
            if (untilServingCheck > 0) return false;
            untilServingCheck = .5;
            var food = workforce.FieldPolicy.Food;
            for (int i = 0; i < food.Count; i++)
            {
                string item = food[i];
                if ((returning || Stage == ConstructionWorkerStage.GroundPickup) && item == Item || cargo.Available(item) == 0) continue;
                // The needs owner requests a unit only once it decides to eat or drink.
                selectedServing = item;
                bool ate = workforce.Serve(Id, item, takeServing ??= TakeServing, out mealDelay);
                selectedServing = null;
                if (!ate) continue;
                if (returning) Units = cargo.CountedTotal;
                if (!HasCargo || returning && Units == cargo.Count(Item)) packedForWork = false;
                system.MarkChanged();
                return true;
            }
            return false;
        }

        private void PackAt(ConstructionSupply source, PathResult onward, double extraCost = 0)
        {
            double work = 0;
            ConstructionSupply store = null;
            int slots = int.MaxValue;
            var remaining = CarryLoad();
            if (Stage == ConstructionWorkerStage.GroundPickup)
            {
                if (!system.TryGetSupply(SourceId, out store) || !remaining.TryInclude(Item, Units)) return;
                slots = workforce.FreeReturnSpace(store, this) - Units;
            }
            else if (system.Ground.TryGetAssignment(access?.Goal ?? TargetCell, Id, out var node))
            {
                work = (node.OrderedUnits - node.PartialYield) * node.Definition.WorkSeconds / node.Definition.YieldUnits;
                if (node.Definition.WorkSpeedFormula != null) work /= workforce.HarvestSpeed(Id, node.Definition.WorkSpeedFormula);
            }
            var kit = workforce.FieldPolicy;
            double duration = TripTime(onward, work) + extraCost * .02 / Math.Max(.01, Navigation.Walking);
            if (duration < kit.TripSeconds) return;
            Span<int> portions = kit.Food.Count <= 32 ? stackalloc int[kit.Food.Count] : new int[kit.Food.Count];
            PlanPortions(source, store, store != null ? Item : null, duration, ref remaining, ref slots, portions);
            for (int i = 0; i < portions.Length; i++)
            {
                int take = portions[i];
                string item = kit.Food[i];
                if (take <= 0 || !source.TryReserve(Id, item, take, out var claim)) continue;
                if (!claim.Collect(cargo, CarryFactor)) { claim.Release(); continue; }
                packedForWork = true;
                system.RecordMaterialCollected(Id, item, take, StockUse.Usable, Cell);
            }
            if (packedForWork) { PauseForItemHandling(); system.MarkChanged(); }
        }

        internal void CaptureProvisions(SavedConstructionWorker row)
        {
            row.fieldPack = PackedForWork;
            row.provisionSource = provisionSource;
        }

        internal bool RestoreProvisions(SavedConstructionWorker row)
        {
            var stage = (ConstructionWorkerStage)row.stage;
            if (!row.fieldPack && string.IsNullOrEmpty(row.provisionSource)) return true;
            var policy = workforce.FieldPolicy;
            if (policy == null || stage != ConstructionWorkerStage.GroundDeposit && stage != ConstructionWorkerStage.GroundPickup && stage != ConstructionWorkerStage.Harvesting &&
                stage != ConstructionWorkerStage.Returning && stage != ConstructionWorkerStage.InstallingAccess) return false;
            if (!string.IsNullOrEmpty(row.provisionSource))
            {
                if (row.fieldPack || HasCargo || stage != ConstructionWorkerStage.GroundPickup && stage != ConstructionWorkerStage.Harvesting) return false;
                if (system.HasSupply(row.provisionSource)) provisionSource = row.provisionSource;
                return true;
            }
            if (!HasCargo || cargo.HauledUnits != 0) return false;
            int freight = stage == ConstructionWorkerStage.InstallingAccess ? 1 :
                stage == ConstructionWorkerStage.GroundDeposit && !string.IsNullOrEmpty(row.item) ? cargo.Count(row.item) : 0;
            int supplies = 0;
            foreach (var item in policy.Food)
            {
                if ((stage == ConstructionWorkerStage.GroundPickup || stage == ConstructionWorkerStage.GroundDeposit) && item == row.item) continue;
                supplies += cargo.Count(item);
            }
            if (stage == ConstructionWorkerStage.Harvesting && system.Ground.TryGetAssignment(row.groundCell.Coordinate, Id, out var prey) &&
                prey.Definition.Life?.Wildlife is WildlifeProfile kit)
                freight = kit.Ammunition == null ? cargo.Count(kit.Tool) : cargo.Count(kit.Ammunition);
            if (supplies == 0 || supplies != cargo.CountedTotal - freight) return false;
            packedForWork = true;
            return true;
        }
    }
}
