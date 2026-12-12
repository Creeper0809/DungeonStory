using System;
using System.Collections.Generic;
using DungeonStory.World.Inventory;

namespace DungeonStory.World.Hauling
{
    public interface IHaulSource<TTicket>
    {
        bool TryReserve(string carrier, string item, int units, out TTicket ticket, StockUse use = StockUse.Usable);
    }

    public interface IHaulPickup<TBag>
    {
        bool IsUsable { get; }
        bool TryExtend(string item, int units);
        bool Collect(TBag bag, double capacityFactor);
        void Release();
    }

    public interface IHaulDestination
    {
        string Id { get; }
        bool TryReserve(string item, int units, bool restoring);
        void Release(string item, int units);
    }

    public readonly struct HaulLine
    {
        public IHaulDestination Destination { get; }
        public string SiteId => Destination?.Id;
        public string Item { get; }
        public int Units { get; }
        public StockUse Use { get; }

        public HaulLine(IHaulDestination destination, string item, int units, StockUse use = StockUse.Usable)
        {
            if (use != StockUse.Usable && use != StockUse.Disposal) throw new ArgumentOutOfRangeException(nameof(use));
            Destination = destination; Item = item; Units = units; Use = use;
        }

        internal bool TryHold(bool restoring) => Destination != null && !string.IsNullOrWhiteSpace(Item) &&
            Units > 0 && Destination.TryReserve(Item, Units, restoring);
        internal void Release() => Destination.Release(Item, Units);
    }

    // One carrier owns the booking. A pickup covers all items on its manifest;
    // each destination owns its share until delivery or cancellation.
    public sealed class HaulBooking<TTicket, TBag> where TTicket : struct, IHaulPickup<TBag>
    {
        private TTicket pickup;
        private bool awaitingPickup;
        private List<HaulLine> additional;
        private IReadOnlyList<HaulLine> view;
        public HaulLine Current { get; private set; }
        public bool IsPickupUsable => !awaitingPickup || pickup.IsUsable;
        public IReadOnlyList<HaulLine> Additional => additional == null ? Array.Empty<HaulLine>() : view ??= additional.AsReadOnly();

        public bool Contains(string destinationId, string item)
        {
            if (Current.SiteId == destinationId && Current.Item == item && Current.Destination != null) return true;
            if (additional != null)
                foreach (var line in additional)
                    if (line.SiteId == destinationId && line.Item == item) return true;
            return false;
        }

        public bool TryStart(IHaulSource<TTicket> source, string carrier, HaulLine first) =>
            source != null && Begin(source, carrier, first, false);

        public bool TryAssignCarried(HaulLine first) => Begin(null, null, first, false);

        public void ReduceCarriedUnits(int remaining)
        {
            var line = Current;
            if (awaitingPickup || line.Destination == null || remaining <= 0 || remaining >= line.Units)
                throw new ArgumentOutOfRangeException(nameof(remaining));
            Current = new HaulLine(line.Destination, line.Item, remaining, line.Use);
            line.Destination.Release(line.Item, line.Units - remaining);
        }

        private bool Begin(IHaulSource<TTicket> source, string carrier, HaulLine first, bool restoring)
        {
            if (Current.Destination != null || !first.TryHold(restoring)) return false;
            if (source != null && !source.TryReserve(carrier, first.Item, first.Units, out pickup, first.Use))
            {
                first.Release();
                return false;
            }
            awaitingPickup = source != null;
            Current = first;
            return true;
        }

        public bool TryAddPickup(HaulLine next) => awaitingPickup && Add(next, false);

        private bool Add(HaulLine line, bool restoring)
        {
            if (line.Use != Current.Use) return false;
            if (!line.TryHold(restoring)) return false;
            if (awaitingPickup && !pickup.TryExtend(line.Item, line.Units))
            {
                line.Release();
                return false;
            }
            (additional ??= new List<HaulLine>()).Add(line);
            return true;
        }

        // A loaded carrier already owns the physical cargo and restores only its inbound claims.
        public bool TryRestore(IHaulSource<TTicket> pendingSource, string carrier, HaulLine first,
            IReadOnlyList<HaulLine> remaining)
        {
            if (!Begin(pendingSource, carrier, first, true)) return false;
            if (remaining != null)
                for (int i = 0; i < remaining.Count; i++)
                    if (!Add(remaining[i], true)) { Cancel(); return false; }
            return true;
        }

        public bool TryCollect(TBag bag, double capacityFactor)
        {
            if (!awaitingPickup) return false;
            if (!pickup.IsUsable) { Cancel(); return false; }
            if (!pickup.Collect(bag, capacityFactor)) return false;
            pickup = default;
            awaitingPickup = false;
            return true;
        }

        public void RemoveLaterStops(string destinationId)
        {
            if (additional == null || awaitingPickup) return;
            for (int i = additional.Count - 1; i >= 0; i--)
            {
                var line = additional[i];
                if (line.SiteId != destinationId) continue;
                additional.RemoveAt(i);
                line.Release();
            }
        }

        public void AdvanceToNextStop()
        {
            if (awaitingPickup || additional == null || additional.Count == 0)
                throw new InvalidOperationException("No loaded delivery stop to advance to.");
            Current.Release();
            Current = additional[0];
            additional.RemoveAt(0);
        }

        public void Cancel()
        {
            if (Current.Destination == null) return;
            Current.Release();
            Current = default;
            if (additional != null)
            {
                foreach (var line in additional) line.Release();
                additional.Clear();
            }
            if (awaitingPickup) pickup.Release();
            pickup = default;
            awaitingPickup = false;
        }
    }
}
