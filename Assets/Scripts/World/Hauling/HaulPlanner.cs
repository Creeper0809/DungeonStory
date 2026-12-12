using System;
using DungeonStory.World.Inventory;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Hauling
{
    public enum HaulRouteOrder { FirstReachable, LowestCost, LowestCostPerUnit }

    // The caller supplies available stock or receiving space, and proves a traversable trip.
    public interface IHaulRoutes<TRoute>
    {
        int Count { get; }
        int Available(int index);
        bool TryRoute(int index, int units, out TRoute route, out long cost);
    }

    public interface IHaulWalk
    {
        int WalkCost { get; }
        bool TryStepCost(CellCoord from, CellCoord to, out long cost);
    }

    public interface INearbyHaulStops<TPriority> where TPriority : struct, IComparable<TPriority>
    {
        void Inspect(CellCoord stand, ref NearbyHaulChoice<TPriority> choice);
        bool TryTake(string id, string item, int units);
    }

    public struct NearbyHaulChoice<TPriority> where TPriority : struct, IComparable<TPriority>
    {
        private readonly int remaining;
        private readonly bool extraWalk;
        internal string Id { get; private set; }
        internal string Item { get; private set; }
        internal int Units { get; private set; }
        private TPriority priority;

        internal NearbyHaulChoice(int spare, bool extraWalk = false)
        {
            remaining = spare;
            this.extraWalk = extraWalk;
            Id = null; Item = null; Units = 0;
            priority = default;
        }

        public void Offer(string id, string item, int units, TPriority preference = default)
        {
            int take = Math.Min(units, remaining);
            if (!WouldPrefer(take, preference)) return;
            Id = id; Item = item; Units = take; priority = preference;
        }

        // A partial load at the same stand needs no extra walking. On a detour it
        // must eliminate a later trip for the available stock and outstanding need.
        public void OfferPickup(string id, string item, int need, int stock, in InventoryAllowance space,
            in InventoryAllowance emptyBag, TPriority preference = default)
        {
            int waiting = Math.Min(need, stock);
            if (waiting <= 0) return;
            int take = Math.Min(remaining, Math.Min(waiting, space.FreeUnitsFor(item)));
            if (!WouldPrefer(take, preference)) return;
            if (extraWalk && take < waiting && !HaulPlanner.SavesPickup(waiting, take, emptyBag.FreeUnitsFor(item))) return;
            Id = id; Item = item; Units = take; priority = preference;
        }

        internal bool WouldPrefer(NearbyHaulChoice<TPriority> candidate) => WouldPrefer(candidate.Units, candidate.priority);

        private bool WouldPrefer(int units, TPriority preference) =>
            units > Units || units > 0 && units == Units && preference.CompareTo(priority) < 0;
    }

    public static class HaulPlanner
    {
        // Ties keep the earlier candidate. The selected route carries as much as fits.
        public static int SelectRoute<TOptions, TRoute>(TOptions options, int limit, HaulRouteOrder order,
            out TRoute route, out int units) where TOptions : IHaulRoutes<TRoute>
        {
            int selected = -1;
            long bestCost = long.MaxValue;
            route = default;
            units = 0;
            if (limit <= 0) return selected;
            for (int i = 0; i < options.Count; i++)
            {
                int load = Math.Min(limit, options.Available(i));
                if (load <= 0 || !options.TryRoute(i, load, out var candidate, out long cost)) continue;
                if (selected >= 0 && (order == HaulRouteOrder.LowestCostPerUnit
                    ? (decimal)Math.Max(1, cost) * units >= (decimal)Math.Max(1, bestCost) * load
                    : cost >= bestCost)) continue;
                selected = i;
                route = candidate;
                units = load;
                bestCost = cost;
                if (order == HaulRouteOrder.FirstReachable) break;
            }
            return selected;
        }

        // Removing the last partial bag saves a trip even when a full bag is still waiting.
        public static bool SavesPickup(int waiting, int taken, int emptyBagCapacity) =>
            waiting > 0 && (taken >= waiting || emptyBagCapacity > 0 && taken > (waiting - 1) % emptyBagCapacity);

        // Keep the first stop. Spend at most two walking steps and a third of the
        // loaded outward journey on all extra stops together.
        public static int FillNearby<TWalk, TStops, TPriority>(TWalk walk, CellCoord firstStand,
            long outwardCost, int spare, ref TStops stops) where TWalk : IHaulWalk
            where TStops : INearbyHaulStops<TPriority> where TPriority : struct, IComparable<TPriority>
        {
            if (spare <= 0) return 0;
            long budget = Math.Min(2L * walk.WalkCost, outwardCost / 3);
            var stand = firstStand;
            int loaded = 0;
            while (loaded < spare)
            {
                long bestCost = long.MaxValue;
                var best = new NearbyHaulChoice<TPriority>(spare - loaded);
                var bestStand = stand;
                for (int direction = -1; direction <= 1; direction += 2)
                {
                    var probe = stand;
                    long cost = 0;
                    for (int steps = 0; steps <= 2; steps++)
                    {
                        if (steps != 0)
                        {
                            var next = new CellCoord(probe.X + direction, probe.Y);
                            if (!walk.TryStepCost(probe, next, out var stepCost)) break;
                            cost += stepCost;
                            if (cost > budget || cost > bestCost) break;
                            probe = next;
                        }
                        else if (direction > 0) continue;

                        var local = new NearbyHaulChoice<TPriority>(spare - loaded, cost > 0);
                        stops.Inspect(probe, ref local);
                        if (local.Id != null && (cost < bestCost || best.WouldPrefer(local)))
                        { best = local; bestCost = cost; bestStand = probe; }
                    }
                }
                if (best.Id == null || !stops.TryTake(best.Id, best.Item, best.Units)) break;
                loaded += best.Units;
                budget -= bestCost;
                stand = bestStand;
            }
            return loaded;
        }
    }
}
