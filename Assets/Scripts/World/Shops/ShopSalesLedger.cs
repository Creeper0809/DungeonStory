using System;
using System.Collections.Generic;

namespace DungeonStory.World.Industry
{
    internal sealed class ShopSalesLedger
    {
        private readonly Dictionary<ShopStation, (int sales, long revenue)> tillTotals = new();
        internal int CompletedSales { get; private set; }
        internal long Revenue { get; private set; }

        internal void Record(int amount, ShopStation till)
        {
            if (till != null)
            {
                var previous = ReadTill(till);
                tillTotals[till] = (previous.sales + 1, previous.revenue + amount);
            }
            CompletedSales++;
            Revenue += amount;
        }

        internal (int sales, long revenue) ReadTill(ShopStation till) =>
            tillTotals.TryGetValue(till, out var total) ? total : default;

        internal void ForgetRemovedTills(IShopFacilities facilities)
        {
            List<ShopStation> removed = null;
            foreach (var till in tillTotals.Keys)
                if (!facilities.TryGet(till.Id, out var live) || live != till) (removed ??= new()).Add(till);
            if (removed != null) foreach (var till in removed) tillTotals.Remove(till);
        }

        internal void Capture(ShopCheckpoint saved, IShopFacilities facilities)
        {
            saved.completedSales = CompletedSales;
            saved.revenue = Revenue;
            var receipts = new List<ShopCheckpoint.Till>(tillTotals.Count);
            foreach (var entry in tillTotals)
                if (facilities.TryGet(entry.Key.Id, out var live) && entry.Key == live)
                    receipts.Add(new ShopCheckpoint.Till { checkout = live.Id, sales = entry.Value.sales, revenue = entry.Value.revenue });
            saved.tills = receipts.ToArray();
        }

        internal static ShopSalesLedger Restore(ShopCheckpoint saved, int version, IShopFacilities facilities)
        {
            int sales = saved.completedSales;
            long revenue = saved.revenue;
            if (sales < 0 || revenue < 0 || sales == 0 && revenue != 0)
                throw new ArgumentException("Invalid global shop totals.");
            var ledger = new ShopSalesLedger { CompletedSales = sales, Revenue = revenue };
            if (version < 19) return ledger;
            if (saved.tills == null) throw new ArgumentException("Missing checkout receipts.");
            foreach (var receipt in saved.tills)
            {
                if (receipt == null || receipt.sales <= 0 || receipt.sales > sales ||
                    receipt.revenue < receipt.sales || receipt.revenue > revenue || receipt.checkout == null ||
                    !ShopStation.TryResolve(facilities, receipt.checkout, ShopStationKind.Checkout, out var till) ||
                    !ledger.tillTotals.TryAdd(till, (receipt.sales, receipt.revenue)))
                    throw new ArgumentException("Invalid or duplicate checkout receipts: " + receipt?.checkout);
                sales -= receipt.sales;
                revenue -= receipt.revenue;
            }
            // Meals and demolished checkouts still count toward lifetime sales.
            if (revenue < 0 || sales == 0 && revenue != 0)
                throw new ArgumentException("Checkout receipts disagree with global shop totals.");
            return ledger;
        }
    }
}
