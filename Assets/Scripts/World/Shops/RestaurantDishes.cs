using System;
using DungeonStory.World.Inventory;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Industry
{
    public sealed partial class ShopSystem
    {
        private Action<string, System.Collections.Generic.IReadOnlyList<FoodExposureDose>> consumedFood;
        internal void BindFoodSafety(Action<string, System.Collections.Generic.IReadOnlyList<FoodExposureDose>> consume)
        { if (consumedFood != null || consume == null) throw new InvalidOperationException("Shop food safety already bound or missing."); consumedFood = consume; }
        private bool PrepareDish(DiningOrder order)
        {
            if (!order.Reservation.IsUsable) return false;
            var stock = CreateOwnedStock(() => ReturnCell(order, order.DishCell), 1);
            bool prepared = order.Reservation.AlreadyPrepared;
            if (!order.Reservation.TryPrepare(stock)) { RetireVisitorStock(stock); return false; }
            if (!prepared) facilities.RecordPreparedInputs(order.Kitchen.Id, order.Service.Cook, order.Menu.Id, 1);
            if (!prepared && facilities.TryReadCookFoodExposure(order.Service.Cook, out var exposure) &&
                !stock.TryMarkFoodExposure(order.Menu.Item, 1, new[] { exposure })) throw new InvalidOperationException("Could not attach prepared dish exposure.");
            if (stock.Count(order.Menu.Item) != 1 || stock.Total != 1)
                throw new InvalidOperationException("The prepared dish does not match its menu.");
            order.Dish = stock; order.Reservation = null; return true;
        }
        private bool ConsumeDish(DiningOrder order, string characterId, Func<bool> apply = null)
        {
            if (order.Dish == null || !order.Dish.TryReserve(order.Guest, order.Menu.Item, 1, out var portion)) return false;
            var exposures = portion.ReadFoodExposures();
            try
            {
                bool consumed = apply == null ? portion.Consume() : portion.TryConsumeIf(apply);
                if (consumed && exposures.Count > 0) consumedFood?.Invoke(characterId, exposures);
                return consumed;
            }
            finally
            {
                if (portion.State != StockReservationState.Closed && !portion.Release())
                    throw new InvalidOperationException("Cannot release rejected dish consumption.");
            }
        }
        private bool DropDish(StockInventory dish, CellCoord location, string item)
        {
            var use = dish.SpoiledCount(item) > 0 ? StockUse.Disposal : StockUse.Usable;
            if (!DropMerchandise(dish, location, item, 1, use)) return false;
            RetireVisitorStock(dish); return true;
        }
        private StockInventory RestoreDish(DiningOrder order, SavedStockLot[] food) =>
            RestoreMerchandiseStock(() => ReturnCell(order, order.DishCell), 1, new[] { order.Menu.Item }, food);
    }
}
