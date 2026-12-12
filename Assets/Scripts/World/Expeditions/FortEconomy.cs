using System;
using DungeonStory.World.Inventory;
using DungeonStory.World.Production;

namespace DungeonStory.World.Expeditions
{
    // One region owns its recipe progress; Production and Inventory own batch settlement.
    internal sealed class FortEconomy
    {
        private readonly Line[] lines;
        internal FortEconomy(string site, FortEconomyDefinition definition, StockExchange depot,
            Func<string, FortRecruitment> recruitment, SavedFortProduction[] saved)
        {
            lines = new Line[definition.Production.Count];
            if (saved != null && saved.Length != lines.Length) throw new ArgumentException("Missing regional production records.");
            for (int i = 0; i < lines.Length; i++)
            {
                var recipe = definition.Production[i]; SavedFortProduction state = null;
                if (saved != null)
                {
                    foreach (var row in saved) if (row != null && row.recipe == recipe.Id)
                    { if (state != null) throw new ArgumentException("Duplicate regional production."); state = row; }
                    if (state == null) throw new ArgumentException("Missing regional recipe: " + recipe.Id);
                }
                lines[i] = new Line(site, recipe, depot, recipe.Recruitment == null ? null : recruitment(recipe.Recruitment), state);
            }
        }
        internal void Advance(double seconds, bool blocked) { foreach (var line in lines) line.Advance(seconds, blocked); }
        internal void FinishRestore() { foreach (var line in lines) line.FinishRestore(); }
        internal SavedFortProduction[] Capture()
        { var result = new SavedFortProduction[lines.Length]; for (int i = 0; i < lines.Length; i++) result[i] = lines[i].Capture(); return result; }

        private sealed class Line : IProductionBatchSource
        {
            private readonly string owner;
            private readonly FortProductionDefinition recipe;
            private readonly StockExchange depot;
            private readonly FortRecruitment recruitment;
            private ProductionOrder order;
            private double elapsed;
            private bool restore;
            private long checkedRevision = -1;
            public int UnitsPerBatch => 1;
            internal Line(string site, FortProductionDefinition recipe, StockExchange depot, FortRecruitment recruitment, SavedFortProduction saved)
            {
                this.recipe = recipe; this.depot = depot; this.recruitment = recruitment;
                owner = "region:" + site + ":" + recipe.Id;
                if (recipe.Recruitment != null && recruitment == null) throw new ArgumentException("Regional manpower has no training program.");
                if (saved != null)
                {
                    if (!double.IsFinite(saved.elapsed) || saved.elapsed < 0 || saved.elapsed >= recipe.Seconds || !saved.active && saved.elapsed != 0)
                        throw new ArgumentException("Invalid regional production progress.");
                    elapsed = saved.elapsed; restore = saved.active;
                }
            }
            private bool BelowTarget()
            {
                if (recipe.Manpower > 0 && !recruitment.CanProduceManpower(recipe.Manpower, recipe.Target)) return false;
                for (int i = 0; i < recipe.Outputs.StackCount; i++)
                {
                    var row = recipe.Outputs.StackAt(i); var stock = depot.Inventory.ReadProductStock(row.item);
                    if ((long)stock.OnHand + stock.Incoming + row.units > recipe.Target) return false;
                }
                return true;
            }
            internal void Advance(double seconds, bool blocked)
            {
                if (restore) throw new InvalidOperationException("Regional production restore is pending.");
                if (blocked || order?.InputsExpired == true) { Stop(); return; }
                if (order == null)
                {
                    long revision = depot.Inventory.Revision;
                    if (recruitment == null && checkedRevision == revision) return;
                    checkedRevision = revision;
                    if (!BelowTarget()) return;
                    var next = new ProductionOrder(1);
                    if (next.TryStart(0, new ProductionBatchInputs(this), owner)) order = next;
                    return;
                }
                elapsed += seconds;
                if (elapsed < recipe.Seconds) return;
                order.Finish(); order = null; elapsed = 0; checkedRevision = -1;
            }
            private void Stop() { if (order != null) order.Cancel(); order = null; elapsed = 0; checkedRevision = -1; }
            public bool TryReserve(string name, out IStockOperation materials)
            {
                materials = null; IStockOperation manpower = null;
                if (recipe.Manpower > 0 && !recruitment.TryReserveManpower(recipe.Manpower, recipe.Target, out manpower)) return false;
                IStockOperation stock = null;
                if (recipe.Inputs.StackCount + recipe.Outputs.StackCount > 0)
                {
                    if (!depot.TryReserve(name, recipe.Inputs, recipe.Outputs, out var claim))
                    { if (manpower != null && !manpower.Release()) throw new InvalidOperationException("Cannot release regional manpower capacity."); return false; }
                    stock = claim;
                }
                materials = new Inputs(stock, manpower); return true;
            }
            internal void FinishRestore()
            {
                if (!restore) return;
                var next = new ProductionOrder(1);
                if (!next.TryStart(0, new ProductionBatchInputs(this), owner)) throw new ArgumentException("Cannot restore regional production inputs: " + owner);
                order = next; restore = false;
            }
            internal SavedFortProduction Capture()
            {
                if (restore) throw new InvalidOperationException("Regional production restore is pending.");
                if (order?.InputsExpired == true) Stop();
                return new SavedFortProduction { recipe = recipe.Id, active = order != null, elapsed = elapsed };
            }
        }
        private sealed class Inputs : IStockOperation
        {
            private readonly IStockOperation stock, manpower; private bool closed;
            internal Inputs(IStockOperation stock, IStockOperation manpower) { this.stock = stock; this.manpower = manpower; }
            public StockReservationState State => closed ? StockReservationState.Closed : stock?.State ?? manpower.State;
            public bool Consume()
            {
                if (State != StockReservationState.Held) return false;
                if (stock != null && !stock.Consume()) return false;
                if (manpower != null && !manpower.Consume()) throw new InvalidOperationException("Lost regional manpower receipt.");
                closed = true; return true;
            }
            public bool Release()
            {
                if (closed) return false;
                bool a = stock?.Release() ?? true, b = manpower?.Release() ?? true;
                if (!a || !b) throw new InvalidOperationException("Regional production release failed.");
                closed = true; return true;
            }
        }
    }
    [Serializable] public sealed class SavedFortProduction
    {
        public string recipe;
        public bool active;
        public double elapsed;
    }
}
