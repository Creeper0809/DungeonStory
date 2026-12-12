namespace DungeonStory.World.Industry
{
    public readonly struct ShopRoomSnapshot
    {
        public int RoomId { get; }
        public int ShelfCount { get; }
        public int CheckoutCount { get; }
        public int CashierCount { get; }
        public int CompletedSales { get; }
        public long Revenue { get; }

        internal ShopRoomSnapshot(int room, int shelves, int checkouts, int cashiers, int sales, long revenue)
        {
            RoomId = room; ShelfCount = shelves; CheckoutCount = checkouts;
            CashierCount = cashiers; CompletedSales = sales; Revenue = revenue;
        }
    }

    public sealed partial class ShopSystem
    {
        public bool TryReadAssignedCheckout(string residentId, out string checkoutId)
        {
            checkoutId = null;
            return residentId != null && enrolled(residentId) && assignments.TryGetValue(residentId, out checkoutId) &&
                Station(checkoutId, ShopStationKind.Checkout, out _);
        }

        public bool TryReadShopRoom(string fixtureId, out ShopRoomSnapshot snapshot)
        {
            snapshot = default;
            if (fixtureId == null || !facilities.TryGet(fixtureId, out var fixture) ||
                !rooms.TryGetRoom(fixture.Cell, out var owner)) return false;
            var kind = fixture.Kind;
            if (kind != ShopStationKind.Shelf && kind != ShopStationKind.Checkout) return false;

            int shelfCount = 0, checkoutCount = 0, cashierCount = 0, sales = 0;
            long revenue = 0;
            foreach (var node in facilities.Stations)
            {
                var interaction = node.Kind;
                if ((interaction != ShopStationKind.Shelf && interaction != ShopStationKind.Checkout) ||
                    !rooms.AreInSameRoom(fixture.Cell, node.Cell)) continue;
                if (interaction == ShopStationKind.Shelf) { shelfCount++; continue; }
                checkoutCount++;
                if (cashiers.TryGetValue(node.Id, out var resident) && enrolled(resident)) cashierCount++;
                var takings = salesLedger.ReadTill(node);
                sales += takings.sales;
                revenue += takings.revenue;
            }
            snapshot = new ShopRoomSnapshot(owner.Id, shelfCount, checkoutCount, cashierCount, sales, revenue);
            return true;
        }
    }
}
