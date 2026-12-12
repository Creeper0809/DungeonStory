using System;
using System.Collections.Generic;

namespace DungeonStory.World.Inventory
{
    // Save representation only. Remaining is a fraction of the definition's lifetime, in thousandths.
    [Serializable]
    public sealed class SavedStockLot
    {
        public long id;
        public string item;
        public int units, remaining;
        public bool spoiled;
        public SavedFoodExposure[] exposures;
    }

    public sealed partial class StockLifecycle
    {
        public SavedStockLot[] CaptureStock(StockInventory stock)
        {
            if (stock == null || !ReferenceEquals(stock.Lifecycle, this))
                throw new ArgumentException("The inventory does not belong to this lifecycle.");
            if (stock.LotCount == 0) return Array.Empty<SavedStockLot>();
            var saved = new SavedStockLot[stock.LotCount];
            for (int i = 0; i < saved.Length; i++)
            {
                var lot = stock.ReadLot(i);
                saved[i] = new SavedStockLot { id = lot.Id, item = lot.Item, units = lot.Units, spoiled = lot.Spoiled, exposures = FoodExposureValues.Save(stock.ReadLotFoodExposures(i)),
                    remaining = lot.Spoiled ? 0 : Math.Clamp((int)Math.Ceiling(lot.RemainingFraction * 1000), 1, 1000) };
            }
            return saved;
        }

        // Physical quantities are restored by the container's owner, then checked before any lifecycle state changes.
        public void BindRestored(StockInventory stock, string context, SavedStockLot[] saved, bool migrateUntrackedFood = false)
        {
            if (stock == null || context == null || !climates.ContainsKey(context) || saved == null)
                throw new ArgumentException("Missing saved inventory climate or lots.");
            if (climates[context].Owner != null) throw new ArgumentException("Storage climate belongs to another container.");
            stock.ValidateLifecycleBinding(this);
            var ids = new HashSet<long>();
            var totals = new Dictionary<string, int>(StringComparer.Ordinal);
            long last = nextLot;
            foreach (var row in saved)
            {
                if (row == null || Definition(row.item) == null || row.id <= 0 || row.id == long.MaxValue || row.units <= 0 ||
                    row.remaining < 0 || row.remaining > 1000 || row.spoiled != (row.remaining == 0) ||
                    !ids.Add(row.id) || activeLotIds.Contains(row.id))
                    throw new ArgumentException("Invalid or multiply owned saved food lot.");
                FoodExposureValues.Restore(row.exposures);
                totals.TryGetValue(row.item, out int count);
                if (row.units > stock.Count(row.item) - count) throw new ArgumentException("Saved food lots exceed physical stock: " + row.item);
                totals[row.item] = count + row.units;
                last = Math.Max(last, row.id);
            }
            var entries = stock.GetStacks();
            List<SavedStockLot> migrated = null;
            while (entries.MoveNext())
            {
                var row = entries.Current;
                if (Definition(row.Key) != null && (!totals.TryGetValue(row.Key, out int count) || count != row.Value))
                {
                    if (!migrateUntrackedFood || totals.ContainsKey(row.Key)) throw new ArgumentException("Saved food lots do not match physical stock: " + row.Key);
                    // Before profiles were enabled in v79, these items were saved as quantity-only stock.
                    // Preserve real saved lots; only the previously untracked item starts fresh once.
                    migrated ??= new List<SavedStockLot>(saved);
                    migrated.Add(new SavedStockLot { id = checked(++last), item = row.Key, units = row.Value, remaining = 1000 });
                }
            }
            stock.BindLifecycle(this, context, migrated?.ToArray() ?? saved);
            nextLot = last; bindingStarted = true;
        }
    }
}
