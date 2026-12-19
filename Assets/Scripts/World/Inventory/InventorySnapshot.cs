using System;

namespace DungeonStory.World.Inventory
{
    public readonly struct InventoryStack
    {
        public string Item { get; }
        public int Count { get; }
        public int Available { get; }
        public int Usable { get; }
        public InventoryStack(string item, int count) : this(item, count, count, count) { }
        internal InventoryStack(string item, int count, int available, int usable)
        { Item = item; Count = count; Available = available; Usable = usable; }
    }

    // A prospective load. Including a stack spends both unit and mass capacity on this copy only.
    public struct InventoryAllowance
    {
        private readonly Func<string, int> massGrams;
        private readonly string acceptedItem;
        private readonly Predicate<string> acceptsItem;
        private readonly Predicate<string> requiresIdentity;
        private int remainingUnits;
        private long remainingSpace;
        public bool IsOverloaded { get; }
        public long? LimitGrams { get; }
        public long? CommittedGrams { get; }

        internal InventoryAllowance(int capacity, int total, long usedGrams, double factor, Func<string, int> massGrams,
            string acceptedItem, Predicate<string> acceptsItem, Predicate<string> requiresIdentity)
        {
            this.massGrams = massGrams;
            this.acceptedItem = acceptedItem;
            this.acceptsItem = acceptsItem;
            this.requiresIdentity = requiresIdentity;
            long limit = massGrams == null ? capacity : 1000L * capacity;
            if (!(factor >= 1)) limit = factor > 0 ? (long)(limit * factor) : 0;
            LimitGrams = massGrams == null ? null : limit;
            CommittedGrams = massGrams == null ? null : usedGrams;
            remainingUnits = int.MaxValue - total;
            IsOverloaded = (massGrams == null ? total : usedGrams) > limit;
            remainingSpace = Math.Max(0, limit - (massGrams == null ? total : usedGrams));
        }

        public bool Full => remainingSpace == 0 || remainingUnits == 0;

        public int FreeUnitsFor(string item) => FreeUnitsFor(item, false, out _);
        public int FreeInstancesFor(string item) => FreeUnitsFor(item, true, out _);

        private int FreeUnitsFor(string item, bool individual, out int unitSpace)
        {
            unitSpace = 1;
            if (Full || string.IsNullOrWhiteSpace(item) || acceptedItem != null && item != acceptedItem ||
                acceptsItem?.Invoke(item) == false || !individual && requiresIdentity?.Invoke(item) == true) return 0;
            if (massGrams == null) return (int)Math.Min(remainingUnits, remainingSpace);
            unitSpace = massGrams(item);
            return (int)Math.Min(remainingUnits, remainingSpace / unitSpace);
        }

        public bool TryInclude(string item, int units)
        {
            if (units <= 0 || units > FreeUnitsFor(item, false, out int unitSpace)) return false;
            remainingSpace -= (long)unitSpace * units;
            remainingUnits -= units;
            return true;
        }
        public bool TryIncludeInstance(string item)
        {
            if (FreeUnitsFor(item, true, out int unitSpace) == 0) return false;
            remainingSpace -= unitSpace; remainingUnits--; return true;
        }
    }

    // Values never refer back to live storage. Empty and single-item snapshots need no array.
    public readonly struct InventorySnapshot
    {
        public int Capacity { get; }
        public int Total { get; }
        public int IndividualCount { get; }
        public int CountedTotal => Total - IndividualCount;
        public long Revision { get; }
        public int StackCount { get; }
        private readonly InventoryAllowance allowance;
        public bool Overweight { get; }
        private readonly InventoryStack first;
        private readonly InventoryStack[] rest;

        internal InventorySnapshot(StockInventory source)
        {
            allowance = source.RemainingLoad();
            Overweight = source.UsedGrams > 1000L * source.Capacity;
            Capacity = source.Capacity; Total = source.Total; IndividualCount = source.IndividualCount; Revision = source.Revision;
            StackCount = source.StackCount;
            rest = StackCount > 1 ? new InventoryStack[StackCount - 1] : null;
            first = default;
            int index = 0;
            var entries = source.GetStacks();
            while (entries.MoveNext())
            {
                var pair = entries.Current;
                var entry = new InventoryStack(pair.Key, pair.Value, source.Available(pair.Key), source.UsableCount(pair.Key));
                if (index == 0) first = entry; else rest[index - 1] = entry;
                index++;
            }
        }

        public InventoryStack GetStack(int index)
        {
            if ((uint)index >= (uint)StackCount) throw new ArgumentOutOfRangeException(nameof(index));
            return index == 0 ? first : rest[index - 1];
        }
        private InventoryStack Find(string item)
        {
            for (int i = 0; i < StackCount; i++)
            {
                var entry = GetStack(i);
                if (entry.Item == item) return entry;
            }
            return default;
        }
        public int Count(string item) => Find(item).Count;
        public int Available(string item) => Find(item).Available;
        public int UsableCount(string item) => Find(item).Usable;
        public int SpoiledCount(string item) => Find(item).Count - Find(item).Usable;
        public string FirstItem(string ignored = null)
        {
            for (int i = 0; i < StackCount; i++)
            {
                var item = GetStack(i).Item;
                if (item != ignored) return item;
            }
            return null;
        }
        public int FreeUnitsFor(string item) => allowance.FreeUnitsFor(item);
        public bool CanAdd(string item, int units) => units > 0 && units <= FreeUnitsFor(item);
    }
}
