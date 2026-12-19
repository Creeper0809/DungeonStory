using System;
using DungeonStory.World.Hauling;
using DungeonStory.World.Navigation;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Construction
{
    [DungeonStory.World.Loading.PrepareOnWorldLoad(nameof(ChoosePickup), nameof(TryDispatch), nameof(TryPickupAtStand), nameof(TryAddGroundPickup))]
    internal static class GroundHauling
    {
        internal static bool ChoosePickup(ConstructionWorker worker, long costLimit)
        {
            var system = worker.Crew.System;
            var piles = system.Ground.Piles;
            if (piles.Count == 0 || system.Supplies.Count == 0) return false;
            GroundResourcePile nearest = null;
            long best = long.MaxValue;
            for (int i = 0; i < piles.Count; i++)
            {
                var pile = piles[i];
                long distance = Math.Abs((long)pile.Cell.X - worker.Cell.X) + Math.Abs((long)pile.Cell.Y - worker.Cell.Y);
                if (distance >= best || pile.Inventory.Available(pile.Item) == 0) continue;
                nearest = pile;
                best = distance;
            }
            if (nearest == null) return false;
            if (TryDispatch(worker, nearest, out _, costLimit)) return true;
            for (int i = 0; i < piles.Count; i++)
                if (piles[i] != nearest && TryDispatch(worker, piles[i], out _, costLimit)) return true;
            return false;
        }

        internal static bool CanDispatch(ConstructionWorker worker, GroundResourcePile pile, out string reason)
        {
            return TryPlanDispatch(worker, pile, out _, out _, out _, out reason);
        }

        internal static bool TryDispatch(ConstructionWorker worker, GroundResourcePile pile) =>
            TryDispatch(worker, pile, out _);

        internal static bool TryDispatch(ConstructionWorker worker, GroundResourcePile pile, out string reason, long costLimit = long.MaxValue)
        {
            if (!TryPlanDispatch(worker, pile, out var store, out var approach, out int units, out reason, costLimit)) return false;
            worker.PrepareFieldStop(pile.Area, ref approach, 0, store, pile.Item, ref units);
            if (!worker.ReserveGroundPickup(pile, store, units))
            { worker.CancelFieldStop(); reason = "다른 작업이 먼저 예약해 더미를 맡을 수 없습니다."; return false; }
            worker.Navigation.SetPath(approach);
            return true;
        }

        private static bool TryPlanDispatch(ConstructionWorker worker, GroundResourcePile pile,
            out ConstructionSupply store, out PathResult approach, out int units, out string reason, long costLimit = long.MaxValue)
        {
            store = null; approach = null; units = 0;
            int available = Math.Min(worker.FreeCarryUnits(pile.Item), pile.Inventory.Available(pile.Item));
            if (available <= 0)
            { reason = "운반 가능한 물량이 없거나 가방 무게 한도를 초과합니다."; return false; }
            if (!NearbyHaulPlanner.TryFindStore(worker, pile.Item, available, pile.Area, HaulRouteOrder.LowestCost,
                out store, out approach, out units, costLimit))
            { reason = "입고 여유가 있고 도달 가능한 창고가 없습니다."; return false; }
            reason = null;
            return true;
        }

        private readonly struct PickupRoute
        {
            internal readonly PathResult Path;
            internal readonly int Steps;
            internal PickupRoute(PathResult path, int steps) { Path = path; Steps = steps; }
        }

        private static bool TryAddGroundPickup(ConstructionWorker worker, ConstructionSupply store, PathResult home, out PickupRoute route)
        {
            route = default;
            var crew = worker.Crew;
            if (!store.AcceptsLooseStorage || crew.System.Ground.Piles.Count == 0 || home.Steps.Count == 0) return false;
            int room = crew.FreeReturnSpace(store, worker) - worker.Bag.CountedTotal;
            if (room <= 0) return false;

            // A service face on the existing path needs no additional walking.
            for (int i = 0; i < home.Steps.Count; i++)
            {
                var stand = i == 0 ? home.Start : home.Steps[i - 1].To;
                if (TryPickupAtStand(worker, store, home, room, stand, i, out route)) return true;
            }
            if (worker.UsedGroundDetour) return false;

            // Only examine one walkable side step off the path. The horizontal grid
            // has no such branch in the middle of an ordinary straight corridor.
            for (int i = 0; i <= home.Steps.Count; i++)
            {
                var stand = i == 0 ? home.Start : home.Steps[i - 1].To;
                for (int direction = -1; direction <= 1; direction += 2)
                {
                    var side = new CellCoord(stand.X + direction, stand.Y);
                    if (i > 0 && home.Steps[i - 1].From == side ||
                        i < home.Steps.Count && home.Steps[i].To == side) continue;
                    if (!crew.System.Travel.Navigation.IsStepCurrent(new TraversalStep(stand, side), worker.Navigation.Policy)) continue;
                    if (TryPickupAtStand(worker, store, home, room, side, -1, out route)) return true;
                }
            }
            return false;
        }

        private static bool TryPickupAtStand(ConstructionWorker worker, ConstructionSupply store, PathResult home,
            int room, CellCoord stand, int prefix, out PickupRoute route)
        {
            route = default;
            var system = worker.Crew.System;
            var navigation = worker.Navigation;
            var warehouseStand = home.Steps[home.Steps.Count - 1].To;
            int candidates = checked(4 + 2 * (navigation.Policy.StandingHeightCells - 1));
            for (int i = 0; i < candidates; i++)
            {
                // Keep the four immediate faces, then inspect only the two columns within arm height.
                var offset = i < 4 ? WorkArea.Sides[i] : new CellCoord((i - 4) % 2 == 0 ? -1 : 1, (i - 4) / 2 + 1);
                var cell = new CellCoord(stand.X + offset.X, stand.Y + offset.Y);
                var local = system.Ground.At(cell);
                if (local.Count == 0) continue;
                for (int j = 0; j < local.Count; j++)
                {
                    var pile = local[j];
                    if (!pile.Area.CanInteract(system.Travel.Navigation, navigation.Policy, stand) ||
                        pile.Area.CanInteract(system.Travel.Navigation, navigation.Policy, warehouseStand)) continue;
                    int available = pile.Inventory.Available(pile.Item);
                    int units = Math.Min(available, Math.Min(room, worker.FreeCarryUnits(pile.Item)));
                    if (units <= 0 || !store.CanAccept(pile.Item, units)) continue;
                    PathResult toPile = home;
                    int approachSteps = prefix;
                    long extraCost = 0;
                    if (prefix < 0)
                    {
                        if (!navigation.TryPlan(system.Travel, worker.Cell, pile.Area, store.Area, out toPile, out var onward)) continue;
                        extraCost = Math.Max(0L, toPile.Cost + onward.Cost - home.Cost);
                        if (extraCost > 2L * navigation.Policy.WalkCost) continue;
                        approachSteps = toPile.Steps.Count;
                    }
                    if (extraCost > 0)
                    {
                        // Only charge a detour to a round trip that this pickup actually eliminates.
                        if (units < available && !HaulPlanner.SavesPickup(available, units, worker.FreeCarryUnits(pile.Item, emptyBag: true))) continue;
                        if (!navigation.TryPlan(system.Travel, warehouseStand, pile.Area, store.Area, out var outward, out var back) ||
                            extraCost >= (long)outward.Cost + back.Cost) continue;
                    }
                    if (!worker.ReserveGroundPickup(pile, store, units, extraCost > 0)) continue;
                    route = new PickupRoute(toPile, approachSteps);
                    return true;
                }
            }
            return false;
        }

        internal static bool TryJoinStorageTrip(ConstructionWorker worker, ConstructionSupply store, PathResult home)
        {
            if (TryAddGroundPickup(worker, store, home, out var extraRoute))
            {
                worker.Navigation.SetPath(extraRoute.Path, extraRoute.Steps);
                return true;
            }
            return false;
        }
    }
}
