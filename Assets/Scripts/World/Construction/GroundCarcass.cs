using System;
using DungeonStory.World.Inventory;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Construction
{
    public sealed partial class GroundResourceField
    {
        internal void BindCarcass(IHarvestNode node, SavedStockLot[] saved = null)
        {
            if (node?.Wild == null || node.Wild.Mood is not (WildlifeMood.Dead or WildlifeMood.Hooked) || node.Units <= 0)
                throw new ArgumentException("Only a dead or hooked animal can own carcass contents.");
            if (node.Wild.Carcass != null) throw new InvalidOperationException("Carcass storage is already bound.");
            node.Wild.Carcass = stock.CreateCarcassStorage(node.Cell, node.Item, node.Units, saved);
        }

        // Transfers existing physical contents only. The matching node yield is committed before the ground notification.
        internal bool DropCarcass(IHarvestNode node, CellCoord cell, int units)
        {
            if (node?.Wild?.Carcass is not StockInventory contents || units <= 0 || units > contents.Count(node.Item) || !stock.CanDrop(cell, node.Item, units)) return false;
            StockUse use = contents.Available(node.Item, StockUse.Usable) >= units ? StockUse.Usable : StockUse.Disposal;
            if (!contents.TryReserve("carcass:" + node.Wild.Id, node.Item, units, use, out var ticket)) return false;
            if (!stock.TryDrop(cell, node.Item, units, ticket))
            {
                if (!ticket.Release()) throw new InvalidOperationException("Cannot release rejected carcass transfer.");
                return false;
            }
            if (contents.Total == 0)
            {
                if (!contents.TryRetire()) throw new InvalidOperationException("Transferred carcass storage still has reservations.");
                node.Wild.Carcass = null;
            }
            return true;
        }
    }
}
