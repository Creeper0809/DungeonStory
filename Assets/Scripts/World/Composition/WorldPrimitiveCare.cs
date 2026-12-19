using System;
using System.Collections.Generic;
using DungeonStory.World.Construction;
using DungeonStory.World.Hauling;
using DungeonStory.World.Residents;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Runtime
{
    public sealed partial class GridWorld
    {
        private sealed class PrimitiveCareAccess : IResidentPrimitiveCare
        {
            private readonly GridWorld world;
            internal PrimitiveCareAccess(GridWorld world) => this.world = world;
            public bool CanUseAt(CellCoord cell, ResidentPrimitiveCareKind kind, string resource, int units) =>
                kind == ResidentPrimitiveCareKind.RoughWash
                    ? world.naturalIntakeAccess.CanDrinkAt(cell, resource, units)
                    : kind == ResidentPrimitiveCareKind.OutdoorDefecation && units > 0 && world.liquids != null &&
                        world.Grid.TryGetCell(cell, out var data) && data.Area != CellArea.Blocked;
            public bool TryCompleteAt(CellCoord cell, ResidentPrimitiveCareKind kind, string resource, int units, Func<bool> apply)
            {
                if (apply == null || !CanUseAt(cell, kind, resource, units)) return false;
                if (kind == ResidentPrimitiveCareKind.RoughWash)
                    return world.naturalIntakeAccess.TryDrinkAt(cell, resource, units, apply);
                if (!world.liquids.TryAddPollution(cell, units)) return false;
                bool accepted = false;
                try { accepted = apply(); return accepted; }
                finally
                {
                    if (!accepted && !world.liquids.TryRemovePollution(cell, units))
                        throw new InvalidOperationException("Failed to release uncommitted waste.");
                }
            }
        }
        private sealed class FoodPickupAccess : IResidentFoodPickup, IRoutedResidentFoodPickup
        {
            private readonly GridWorld world;
            private readonly IActivitySupplies supplies;
            private readonly Dictionary<string, FoodClaim> meals = new(StringComparer.Ordinal);
            private readonly List<string> foodSourceIds = new();
            private readonly List<(ActivitySupply source, string item)> foodSources = new();
            private readonly struct FoodClaim
            {
                internal readonly GroundPickup Ground;
                internal readonly PickupReservation Stock;
                internal readonly string Item, Facility;
                private readonly Func<bool> canUse;
                internal FoodClaim(GroundPickup ground, string item) { Ground = ground; Stock = default; Item = item; Facility = null; canUse = null; }
                internal FoodClaim(PickupReservation stock, string item, string facility, Func<bool> canUse = null) { Ground = default; Stock = stock; Item = item; Facility = facility; this.canUse = canUse; }
                internal bool Consume(Func<bool> apply) => canUse?.Invoke() != false && (Facility == null ? Ground.TryConsumeIf(apply) : Stock.TryConsumeIf(apply));
                internal IReadOnlyList<Inventory.FoodExposureDose> Exposures => Facility == null ? Ground.ReadFoodExposures() : Stock.ReadFoodExposures();
                internal void Release() { if (Facility == null) Ground.Release(); else Stock.Release(); }
            }
            internal FoodPickupAccess(GridWorld world)
            {
                this.world = world;
                supplies = world.workforce.CreateActivitySupplies(id => meals.ContainsKey(id));
            }
            public string FacilityFor(string actor) => meals.TryGetValue(actor, out var meal) ? meal.Facility : null;
            public bool TryReserve(string actor, ResidentServiceRequest request, out CellCoord cell, out string item)
            {
                cell = default; item = null;
                if (meals.ContainsKey(actor)) return false;
                // Seat-free emergency meals still use the warehouse's real outgoing claim.
                // Routing and interaction permission remain with the worker's facility approach.
                foodSourceIds.Clear();
                foodSources.Clear();
                ActivitySupply bestSource = default;
                string bestItem = null;
                foreach (var stock in world.Construction.SupplySnapshots)
                {
                    if (((IResidentCare)world.residentSimulation).IsDangerous(stock.Cell) ||
                        !supplies.TryReadSource(stock.Id, out var source)) continue;
                    string food = null;
                    for (int i = 0; i < stock.Inventory.StackCount; i++)
                    {
                        var stack = stock.Inventory.GetStack(i);
                        if (stack.Available > 0 && request.AllowsItem(stack.Item) && world.Facilities.MatchesItem(stack.Item, request.ItemTag)) { food = stack.Item; break; }
                    }
                    if (food == null) continue;
                    foodSourceIds.Add(stock.Id);
                    foodSources.Add((source, food));
                }
                if (supplies.TrySelectSource(actor, foodSourceIds, out int selectedSource))
                    (bestSource, bestItem) = foodSources[selectedSource];
                foodSourceIds.Clear();
                foodSources.Clear();
                if (bestItem != null && bestSource.Source.TryReserve(actor, bestItem, 1, out var reservation))
                {
                    cell = bestSource.Approach.Origin; item = bestItem;
                    meals.Add(actor, new FoodClaim(reservation, item, bestSource.Id));
                    return true;
                }
                string selected = null;
                bool Accept(CellCoord at)
                {
                    if (((IResidentCare)world.residentSimulation).IsDangerous(at)) return false;
                    foreach (var pile in world.Construction.Ground.ReadPilesAt(at))
                        if (request.AllowsItem(pile.Item) && world.Facilities.MatchesItem(pile.Item, request.ItemTag) && pile.Inventory.Available(pile.Item) > 0)
                        { selected = pile.Item; return true; }
                    return false;
                }
                if (!world.workforce.ResidentWork.TryFindActivityPosition(actor, Accept, out cell) ||
                    !world.Construction.Ground.TryReserveConsumption(cell, selected, actor, out var claim)) return false;
                item = selected; meals.Add(actor, new FoodClaim(claim, selected)); return true;
            }
            public bool MatchesItem(string item, string filter) => world.Facilities.MatchesItem(item, filter);
            public bool TryReserve(string actor, ResidentServiceRequest request, Func<CellCoord, long?> routeCost,
                out CellCoord destination, out string item)
            {
                destination = default; item = null;
                if (routeCost == null || meals.ContainsKey(actor) || !world.actors.TryFind(actor, out var body)) return false;
                var policy = defaultActorTraversal.ForMobility(body.Walking);
                long bestCost = long.MaxValue;
                ActivitySupply bestSource = default;
                string bestItem = null;
                CellCoord bestStand = default;
                foreach (var stock in world.Construction.SupplySnapshots)
                {
                    if (((IResidentCare)world.residentSimulation).IsDangerous(stock.Cell) ||
                        !supplies.TryReadSource(stock.Id, out var source)) continue;
                    string candidate = null;
                    for (int i = 0; i < stock.Inventory.StackCount; i++)
                    {
                        var stack = stock.Inventory.GetStack(i);
                        if (stack.Available > 0 && request.AllowsItem(stack.Item) && MatchesItem(stack.Item, request.ItemTag))
                        { candidate = stack.Item; break; }
                    }
                    if (candidate == null) continue;
                    var area = MealArea(source);
                    for (int i = 0; i < area.StandCount; i++)
                    {
                        var stand = area.Stand(i);
                        if (!world.Grid.Contains(stand) || ((IResidentCare)world.residentSimulation).IsDangerous(stand) ||
                            !area.AccessibleFrom(world.Navigation, policy, i, stand)) continue;
                        var cost = routeCost(stand);
                        if (!cost.HasValue || cost.Value < 0 || cost.Value >= bestCost) continue;
                        bestCost = cost.Value; bestStand = stand; bestSource = source; bestItem = candidate;
                    }
                }
                if (bestItem != null && bestSource.Source.TryReserve(actor, bestItem, 1, out var reservation))
                {
                    destination = bestStand; item = bestItem;
                    string sourceId = bestSource.Id;
                    CellCoord stand = bestStand;
                    meals.Add(actor, new FoodClaim(reservation, item, sourceId, () => CanUseRoutedSource(actor, sourceId, stand)));
                    return true;
                }
                // A ground pickup uses the same exact-cell contract as ordinary resident intake.
                string groundItem = null;
                CellCoord groundCell = default;
                bestCost = long.MaxValue;
                foreach (var pile in world.Construction.Ground.PileSnapshots)
                {
                    if (pile.Inventory.Available(pile.Item) <= 0 || !request.AllowsItem(pile.Item) ||
                        !MatchesItem(pile.Item, request.ItemTag) || ((IResidentCare)world.residentSimulation).IsDangerous(pile.Cell)) continue;
                    var cost = routeCost(pile.Cell);
                    if (!cost.HasValue || cost.Value < 0 || cost.Value >= bestCost) continue;
                    bestCost = cost.Value; groundCell = pile.Cell; groundItem = pile.Item;
                }
                if (groundItem == null || !world.Construction.Ground.TryReserveConsumption(groundCell, groundItem, actor, out var claim)) return false;
                destination = groundCell; item = groundItem;
                meals.Add(actor, new FoodClaim(claim, item));
                return true;
            }
            private WorkArea MealArea(ActivitySupply source) =>
                world.Facilities.TryReadProductionBank(source.Id, out var position, out _)
                    ? WorkArea.ForStandingCell(position)
                    : new WorkArea(source.Approach.Origin, source.Approach.Shape);

            private bool CanUseRoutedSource(string actor, string sourceId, CellCoord stand)
            {
                if (!world.actors.TryFind(actor, out var body) || body.Cell != stand ||
                    ((IResidentCare)world.residentSimulation).IsDangerous(stand) || !supplies.TryReadSource(sourceId, out var source)) return false;
                var area = MealArea(source);
                var policy = defaultActorTraversal.ForMobility(body.Walking);
                for (int i = 0; i < area.StandCount; i++)
                    if (area.Stand(i) == stand && area.AccessibleFrom(world.Navigation, policy, i, stand)) return true;
                return false;
            }
            private bool switchingPickup;
            public bool TrySwitchPickup(string actor, Func<bool> tryStartReplacement)
            {
                if (switchingPickup || tryStartReplacement == null || !meals.Remove(actor, out var previous)) return false;
                switchingPickup = true;
                bool committed = false;
                try { committed = tryStartReplacement(); return committed; }
                finally
                {
                    switchingPickup = false;
                    if (committed) previous.Release();
                    else
                    {
                        Cancel(actor);
                        meals.Add(actor, previous);
                    }
                }
            }
            public bool TryConsume(string actor, Func<string, int, bool> apply)
            {
                if (apply == null || !meals.TryGetValue(actor, out var meal)) return false;
                var exposures = meal.Exposures;
                if (!meal.Consume(() => apply(meal.Item, 1))) return false;
                world.ApplyFoodExposures(actor, exposures);
                meals.Remove(actor); return true;
            }
            public void Cancel(string actor)
            {
                if (meals.Remove(actor, out var meal)) meal.Release();
            }
        }
    }
}
