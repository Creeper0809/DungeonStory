using System;
using System.Collections.Generic;
using DungeonStory.World.Inventory;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Industry
{
    public sealed partial class ShopSystem
    {
        private readonly Func<CellCoord, string, int, StockReservation, bool> dropStock;
        private readonly Action<StockInventory, Func<CellCoord?>, SavedStockLot[]> bindStorage;
        private readonly Func<string, InventoryAllowance?> purchaseAllowance;
        private readonly Func<string, StockInventory, bool> receivePurchases;
        private ItemInstances merchandiseInstances;
        private readonly Dictionary<StockInventory, string> individualContainers = new();
        private readonly Dictionary<StockInventory, Dictionary<string, int>> restoredMerchandise = new();
        private readonly List<ItemInstanceView> purchaseCarryItems = new();
        internal void BindIndividualItems(ItemInstances items)
        {
            if (items == null || merchandiseInstances != null || customers.Count != 0)
                throw new InvalidOperationException("Individual merchandise must bind once before admitting or restoring customers.");
            merchandiseInstances = items;
        }
        private void RegisterVisitorStock(StockInventory stock, Shopper owner, string shelf)
        {
            if (merchandiseInstances == null) return;
            string key = shelf == null ? "shop-purchases:" + owner.Id : "shop-basket:" + owner.Id + ":" + shelf;
            merchandiseInstances.RegisterContainer(key, stock);
            individualContainers.Add(stock, key);
        }

        private bool CanCarryPurchase(Shopper actor, string item = null)
        {
            if (actor.CharacterId == null) return true; // Local visitors receive their identity after the initial offer.
            var limit = purchaseAllowance?.Invoke(actor.CharacterId);
            if (!limit.HasValue) return true;
            var free = limit.Value;
            if (free.IsOverloaded) return false;
            var paid = actor.Purchases?.Snapshot ?? default;
            for (int i = 0; i < paid.StackCount; i++)
            {
                var row = paid.GetStack(i);
                if (!free.TryInclude(row.Item, row.Count)) return false;
            }
            if (actor.Purchases?.IndividualCount > 0)
            {
                actor.Purchases.CollectIndividualItems(purchaseCarryItems);
                foreach (var row in purchaseCarryItems) if (!free.TryIncludeInstance(row.Item)) return false;
            }
            foreach (var line in actor.Basket)
                if (merchandiseInstances?.IsIndividualProduct(line.Item) == true
                    ? !free.TryIncludeInstance(line.Item) : !free.TryInclude(line.Item, line.Stock.Total)) return false;
            return item == null || (merchandiseInstances?.IsIndividualProduct(item) == true
                ? free.TryIncludeInstance(item) : free.TryInclude(item, 1));
        }

        // A basket line owns its physical unit and its historical price together. Different shelves can
        // sell the same food at different prices and with different remaining lifetimes.
        private StockInventory CreateVisitorStock(Shopper owner, int capacity, string shelf = null)
        {
            var stock = CreateOwnedStock(() => owner.Cell, capacity);
            RegisterVisitorStock(stock, owner, shelf);
            return stock;
        }
        private StockInventory CreateOwnedStock(Func<CellCoord?> position, int capacity)
        {
            var stock = new StockInventory(capacity, requiresIdentity: merchandiseInstances == null ? null : merchandiseInstances.IsIndividualProduct);
            bindStorage?.Invoke(stock, position, null);
            return stock;
        }
        private StockInventory RestoreVisitorStock(Shopper owner, int capacity, IReadOnlyList<string> items, SavedStockLot[] food, string shelf = null)
        {
            var stock = RestoreMerchandiseStock(() => owner.Cell, capacity, items, food);
            RegisterVisitorStock(stock, owner, shelf);
            if (merchandiseInstances != null)
            {
                var expected = new Dictionary<string, int>(StringComparer.Ordinal);
                foreach (string item in items) { expected.TryGetValue(item, out int count); expected[item] = checked(count + 1); }
                restoredMerchandise.Add(stock, expected);
            }
            return stock;
        }
        private StockInventory RestoreMerchandiseStock(Func<CellCoord?> position, int capacity, IReadOnlyList<string> items, SavedStockLot[] food)
        {
            var counts = new Dictionary<string, int>(StringComparer.Ordinal);
            var perishables = new HashSet<string>(StringComparer.Ordinal);
            if (food != null) foreach (var row in food)
            {
                if (row == null || merchandiseInstances?.IsIndividualProduct(row.item) == true) throw new ArgumentException("Missing or individual carried food lot.");
                perishables.Add(row.item);
            }
            foreach (var item in items)
            {
                if (!facilities.IsRegisteredMerchandise(item)) throw new ArgumentException("Unknown carried merchandise: " + item);
                counts.TryGetValue(item, out int previous); counts[item] = checked(previous + 1);
            }
            var durable = new List<InventoryStack>(counts.Count);
            int individual = 0;
            foreach (var row in counts)
                if (merchandiseInstances?.IsIndividualProduct(row.Key) == true) individual += row.Value;
                else if (!perishables.Contains(row.Key)) durable.Add(new InventoryStack(row.Key, row.Value));
            var stock = StockInventory.FromSavedStock(capacity, durable.ToArray(), facilities.IsRegisteredMerchandise,
                requiresIdentity: merchandiseInstances == null ? null : merchandiseInstances.IsIndividualProduct, food: food);
            foreach (var row in counts)
                if (merchandiseInstances?.IsIndividualProduct(row.Key) != true && stock.Count(row.Key) != row.Value)
                    throw new ArgumentException("Carried lot quantity disagrees with its merchandise.");
            if (stock.Total != items.Count - individual) throw new ArgumentException("Unaccounted carried food.");
            bindStorage?.Invoke(stock, position, food);
            return stock;
        }
        private void RetireVisitorStock(StockInventory stock)
        {
            if (stock.Total != 0) throw new InvalidOperationException("Cannot discard carried merchandise.");
            if (individualContainers.TryGetValue(stock, out var key))
            {
                if (!merchandiseInstances.TryRetireContainer(key)) throw new InvalidOperationException("Cannot retire merchandise instance container.");
                individualContainers.Remove(stock);
            }
            if (!stock.TryRetire()) throw new InvalidOperationException("Cannot discard merchandise reservations.");
            restoredMerchandise.Remove(stock);
        }
        private bool TryRetireDepartingPurchases(Shopper actor)
        {
            // The caller has settled every unpaid line. A local visitor without a travel pack
            // takes paid possessions out of this simulated world, retaining the existing exit policy.
            if (actor.Basket.Count != 0) return false;
            var expected = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (string item in actor.BoughtItems) { expected.TryGetValue(item, out int count); expected[item] = checked(count + 1); }
            var actual = MerchandiseCounts(actor.Purchases);
            // Travel may already have moved every purchased unit into its original pack.
            if (actor.Purchases.Total != 0 && !SameCounts(expected, actual)) return false;
            if (individualContainers.TryGetValue(actor.Purchases, out var key))
            {
                if (!merchandiseInstances.TryRetireContainer(key)) return false;
                individualContainers.Remove(actor.Purchases);
            }
            if (!actor.Purchases.TryRetire()) return false;
            restoredMerchandise.Remove(actor.Purchases);
            return true;
        }
        private void PickVisitorItem(Shopper actor, ShopStation shelf)
        {
            if (!CanCarryPurchase(actor, shelf.Item)) return;
            var stock = CreateVisitorStock(actor, 1, shelf.Id);
            if (!facilities.TryTakeUnit(shelf, stock.Transfers)) { RetireVisitorStock(stock); return; }
            actor.Basket.Add(new ShopLine(shelf.Id, shelf.Item, shelf.UnitPrice, shelf.Cell, stock));
        }
        private bool DropMerchandise(StockInventory stock, CellCoord cell, string item, int units, StockUse use)
        {
            if (units == 0) return true;
            if (merchandiseInstances?.IsIndividualProduct(item) == true)
                return DropIndividualMerchandise(stock, cell, item, units);
            if (!stock.TryReserve("return-merchandise", item, units, use, out var claim)) return false;
            if (!dropStock(cell, item, units, claim))
            {
                if (!claim.Release()) throw new InvalidOperationException("Cannot release rejected merchandise return.");
                return false;
            }
            if (claim.State != StockReservationState.Closed) throw new InvalidOperationException("Merchandise return did not accept its physical unit.");
            return true;
        }
        private bool DropIndividualMerchandise(StockInventory stock, CellCoord cell, string item, int units)
        {
            if (!individualContainers.TryGetValue(stock, out var container) || !grid.Contains(cell)) return false;
            var physical = new List<ItemInstanceView>();
            merchandiseInstances.Collect(container, physical);
            var selected = new List<ItemInstanceView>();
            foreach (var row in physical) if (row.Item == item && !row.Reserved && selected.Count < units) selected.Add(row);
            if (selected.Count != units) return false;
            foreach (var row in selected)
            {
                if (!merchandiseInstances.TryReserve(row.Id, "return-merchandise", null, out var claim,
                    use: row.Spoiled ? StockUse.Disposal : StockUse.Usable)) return false;
                bool dropped = claim.DropAt(WorldSites.Local, cell.X, cell.Y);
                if (!claim.Release()) throw new InvalidOperationException("Cannot release individual merchandise return.");
                if (!dropped) return false;
            }
            return true;
        }
        private bool DropVisitorLine(Shopper actor, ShopLine line)
        {
            var use = line.Stock.SpoiledCount(line.Item) > 0 ? StockUse.Disposal : StockUse.Usable;
            if (!DropMerchandise(line.Stock, actor.Cell, line.Item, 1, use)) return false;
            actor.Handling.Hold();
            RetireVisitorStock(line.Stock); return true;
        }
        private bool DropVisitorPurchases(Shopper actor)
        {
            var contents = actor.Purchases.Snapshot;
            for (int i = 0; i < contents.StackCount; i++)
            {
                var row = contents.GetStack(i);
                if (!DropMerchandise(actor.Purchases, actor.Cell, row.Item, row.Usable, StockUse.Usable) ||
                    !DropMerchandise(actor.Purchases, actor.Cell, row.Item, row.Count - row.Usable, StockUse.Disposal)) return false;
                actor.Handling.Hold();
            }
            if (individualContainers.TryGetValue(actor.Purchases, out var container))
            {
                var physical = new List<ItemInstanceView>();
                merchandiseInstances.Collect(container, physical);
                foreach (var row in physical)
                {
                    if (!DropIndividualMerchandise(actor.Purchases, actor.Cell, row.Item, 1)) return false;
                    actor.Handling.Hold();
                }
            }
            actor.BoughtItems.Clear(); return true;
        }
        internal void VerifyRestoredIndividualMerchandise()
        {
            foreach (var restored in restoredMerchandise)
            {
                if (!SameCounts(restored.Value, MerchandiseCounts(restored.Key)))
                    throw new ArgumentException("Restored merchandise quantity disagrees with its commercial record.");
            }
            restoredMerchandise.Clear();
        }
        private Dictionary<string, int> MerchandiseCounts(StockInventory stock)
        {
            var actual = new Dictionary<string, int>(StringComparer.Ordinal);
            var counted = stock.Snapshot;
            for (int i = 0; i < counted.StackCount; i++)
            { var row = counted.GetStack(i); actual.Add(row.Item, row.Count); }
            if (individualContainers.TryGetValue(stock, out var container))
            {
                var physical = new List<ItemInstanceView>();
                merchandiseInstances.Collect(container, physical);
                foreach (var row in physical) { actual.TryGetValue(row.Item, out int count); actual[row.Item] = checked(count + 1); }
            }
            return actual;
        }
        private static bool SameCounts(Dictionary<string, int> expected, Dictionary<string, int> actual)
        {
            if (actual.Count != expected.Count) return false;
            foreach (var row in expected) if (!actual.TryGetValue(row.Key, out int count) || count != row.Value) return false;
            return true;
        }
    }
}
