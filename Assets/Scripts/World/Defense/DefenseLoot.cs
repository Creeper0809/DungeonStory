using System;
using System.Collections.Generic;
using DungeonStory.World.Inventory;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Industry
{
    public sealed partial class DefenseSystem
    {
        private Action<string,IReadOnlyList<FoodExposureDose>> consumedFood;
        internal void BindFoodSafety(Action<string,IReadOnlyList<FoodExposureDose>> consume)
        {
            if (consumedFood != null || consume == null) throw new InvalidOperationException("Raid food safety already bound or missing.");
            consumedFood = consume;
        }
        private readonly Action<StockInventory, Func<CellCoord?>, SavedStockLot[]> bindStorage;
        private void InitializeLoot(Invader actor)
        {
            if (actor.Objective?.CarryLimit > 0)
            {
                actor.Loot = new StockInventory(actor.Objective.CarryLimit, actor.Objective.LootItem);
                BindLoot(actor, actor.Loot, null);
            }
        }
        private void BindLoot(Invader actor, StockInventory stock, SavedStockLot[] food) =>
            bindStorage?.Invoke(stock, () => LootPosition(actor, stock), food);
        private CellCoord LootPosition(Invader actor, StockInventory stock)
        {
            if (ReferenceEquals(actor.Loot, stock)) return actor.Cell;
            foreach (var drop in pendingLoot) if (ReferenceEquals(drop.stock, stock)) return drop.cell;
            throw new InvalidOperationException("Raid loot has lost its actor or pending-drop owner.");
        }
        private static void RetireLoot(StockInventory stock, bool leaving = false)
        {
            if (stock == null) return;
            if (!leaving && stock.Total != 0 || !stock.TryRetire()) throw new InvalidOperationException("Cannot discard raid loot or its reservations.");
        }
        private bool ConsumeLoot(Invader actor, string activity)
        {
            string item = actor.CarriedItem;
            if (!actor.Loot.TryReserve(actor.CharacterId, item, 1, out var portion)) return false;
            try
            {
                var exposures = portion.ReadFoodExposures();
                if (!portion.TryConsumeIf(() => characters.ConsumeSelectedServing(actor.CharacterId, item, activity))) return false;
                if (exposures.Count > 0) consumedFood?.Invoke(actor.CharacterId, exposures);
                return true;
            }
            finally
            {
                if (portion.State != StockReservationState.Closed && !portion.Release())
                    throw new InvalidOperationException("Cannot release rejected raid serving.");
            }
        }
        private int DropLoot(StockInventory stock, CellCoord cell, string item)
        {
            int before = stock.Total;
            if (!ground.CanDrop(cell, item, before)) return 0;
            if (DropLootPart(stock, cell, item, stock.Available(item), StockUse.Usable))
                DropLootPart(stock, cell, item, stock.Available(item, StockUse.Disposal), StockUse.Disposal);
            return before - stock.Total;
        }
        private bool DropLootPart(StockInventory stock, CellCoord cell, string item, int units, StockUse use)
        {
            if (units == 0) return true;
            if (!stock.TryReserve("drop-raid-loot", item, units, use, out var claim)) return false;
            if (!ground.TryDrop(cell, item, units, claim))
            {
                if (!claim.Release()) throw new InvalidOperationException("Cannot release rejected raid loot drop.");
                return false;
            }
            if (claim.State != StockReservationState.Closed) throw new InvalidOperationException("Raid loot was acknowledged without physical transfer.");
            return true;
        }
        private static int SavedLootUnits(int durable, SavedStockLot[] food)
        {
            int total = durable;
            foreach (var row in food ?? Array.Empty<SavedStockLot>())
            {
                if (row == null || row.units <= 0) throw new ArgumentException("Invalid saved raid food.");
                total = checked(total + row.units);
            }
            return total;
        }
        private static StockInventory RestoreLootStock(int capacity, string item, int durable, SavedStockLot[] food) =>
            StockInventory.FromSavedStock(capacity, durable == 0 ? Array.Empty<InventoryStack>() : new[] { new InventoryStack(item, durable) },
                entry => entry == item, food: food);
        private void RestoreLoot(Invader actor, int durable, SavedStockLot[] food)
        {
            if (actor.Objective.CarryLimit == 0)
            {
                if (durable != 0 || food is { Length: > 0 }) throw new ArgumentException("This objective cannot carry loot.");
                return;
            }
            actor.Loot = RestoreLootStock(actor.Objective.CarryLimit, actor.Objective.LootItem, durable, food);
            BindLoot(actor, actor.Loot, food);
        }
    }
}
