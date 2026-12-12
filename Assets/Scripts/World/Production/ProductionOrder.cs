using System;
using DungeonStory.World.Inventory;

namespace DungeonStory.World.Production
{
    public interface IProductionRecipe
    {
        int UnitsPerBatch { get; }
        bool TryReserve(StockExchange stock, string owner, out StockExchange.Reservation materials);
    }

    // A producer may reserve non-item inputs alongside Inventory's physical stock.
    public interface IProductionBatchSource
    {
        int UnitsPerBatch { get; }
        bool TryReserve(string owner, out IStockOperation materials);
    }

    // The counter can use its recipe and stock together for this synchronous start.
    // Neither the inventory nor an editable order crosses into the shop adapter.
    public readonly ref struct ProductionBatchInputs
    {
        private readonly IProductionRecipe recipe;
        private readonly StockExchange stock;
        private readonly IProductionBatchSource source;
        public ProductionBatchInputs(IProductionRecipe recipe, StockExchange stock)
        {
            this.recipe = recipe ?? throw new ArgumentNullException(nameof(recipe));
            this.stock = stock ?? throw new ArgumentNullException(nameof(stock));
            source = null;
        }

        public ProductionBatchInputs(IProductionBatchSource source)
        { this.source = source ?? throw new ArgumentNullException(nameof(source)); recipe = null; stock = null; }

        internal int UnitsPerBatch => source?.UnitsPerBatch ?? recipe?.UnitsPerBatch ?? 0;
        internal bool TryReserve(string owner, out StockExchange.Reservation items, out IStockOperation reserved)
        {
            items = default; reserved = null;
            if (source != null) return source.TryReserve(owner, out reserved);
            return recipe.TryReserve(stock, owner, out items);
        }
    }

    // One workstation processes one batch at a time. Credited units are finished output or shelf stock.
    public sealed class ProductionOrder
    {
        private IStockOperation materials;
        private StockExchange.Reservation itemMaterials;
        public int Target { get; private set; }
        public int InProgress { get; private set; }
        public bool InputsExpired => InProgress > 0 && (materials?.State ?? itemMaterials.State) == StockReservationState.Expired;

        public ProductionOrder(int target)
        {
            if (target <= 0) throw new ArgumentOutOfRangeException(nameof(target));
            Target = target;
        }

        public int Remaining(int credited)
        {
            if (credited < 0) throw new ArgumentOutOfRangeException(nameof(credited));
            return Math.Max(0, Target - InProgress - credited);
        }

        public bool TryStart(int credited, ProductionBatchInputs inputs, string owner)
        {
            int units = inputs.UnitsPerBatch;
            if (InProgress != 0 || units <= 0 || units > Remaining(credited)) return false;
            if (!inputs.TryReserve(owner, out var items, out var reserved)) return false;
            materials = reserved; itemMaterials = items;
            InProgress = units;
            return true;
        }

        public void Finish()
        {
            if (!TryFinish()) throw new InvalidOperationException("Cannot complete production: active material reservation missing.");
        }

        public bool TryFinish()
        {
            if (InProgress == 0 || !(materials?.Consume() ?? itemMaterials.Consume())) return false;
            materials = null; itemMaterials = default; InProgress = 0; return true;
        }

        public void Cancel()
        {
            if (InProgress == 0 || !(materials?.Release() ?? itemMaterials.Release()))
                throw new InvalidOperationException("Cannot cancel production: active material reservation missing.");
            materials = default; itemMaterials = default;
            InProgress = 0;
        }

        public void ReviseTarget(int target, int credited)
        {
            if (target <= 0) throw new ArgumentOutOfRangeException(nameof(target));
            if (credited < 0) throw new ArgumentOutOfRangeException(nameof(credited));
            if (InProgress > 0 && InProgress > target - credited) Cancel();
            Target = target;
        }
    }
}
