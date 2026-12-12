using System;
using DungeonStory.World.Inventory;

namespace DungeonStory.World.Industry
{
    public sealed class FacilityStockExport
    {
        public string Item { get; }
        public double StartFillFraction { get; }
        public FacilityStockExport(string item, double startFillFraction)
        {
            if (string.IsNullOrWhiteSpace(item) || !double.IsFinite(startFillFraction) || startFillFraction <= 0 || startFillFraction > 1)
                throw new ArgumentException("Invalid stock export trigger.");
            Item = item; StartFillFraction = startFillFraction;
        }
    }
    internal sealed partial class FacilityNode
    {
        internal bool ExportingStock { get; private set; }
        internal bool CanExportStock(string item, StockUse use)
        {
            var rule = Definition.StockExport;
            if (rule == null || item != rule.Item || use != StockUse.Usable) return true;
            RefreshExportStock();
            return ExportingStock;
        }
        private void RefreshExportStock()
        {
            var rule = Definition.StockExport;
            if (rule == null) return;
            int held = stock.Count(rule.Item);
            if (held >= Math.Ceiling(Definition.Capacity * rule.StartFillFraction)) ExportingStock = true;
            else if (held == 0) ExportingStock = false;
        }
        internal void RestoreExportStock(bool active)
        {
            var rule = Definition.StockExport;
            if (rule == null ? active : active && stock.Count(rule.Item) == 0 || !active && stock.Count(rule.Item) >= Math.Ceiling(Definition.Capacity * rule.StartFillFraction))
                throw new ArgumentException("Invalid saved stock export state: " + Id);
            ExportingStock = active;
        }
    }
}
