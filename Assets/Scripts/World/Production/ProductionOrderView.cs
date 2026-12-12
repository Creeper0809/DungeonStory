namespace DungeonStory.World.Production
{
    public readonly struct ProductionQueueEntry
    {
        public long OrderId { get; }
        public bool IsCurrent { get; }
        public int Priority { get; }
        public string AssignedWorker { get; }
        public int Completed { get; }
        public int InProgress { get; }
        public double StoredProgress { get; }
        public string RecipeKey { get; }
        public string Product { get; }
        public int Target { get; }

        internal ProductionQueueEntry(long id, IQueuedProductionRecipe recipe, int target, int completed, int inProgress, double progress, bool current, int priority, string worker)
        {
            IsCurrent=current; Priority=priority; AssignedWorker=worker;
            OrderId = id; Completed = completed; InProgress = inProgress; StoredProgress = progress;
            RecipeKey = recipe.Key;
            Product = recipe.Product;
            Target = target;
        }
    }

    public readonly struct ProductionOrderView
    {
        public bool IsItemService { get; }
        public bool IsDismantling { get; }
        public static ProductionOrderView ItemService(string item, string rule, bool dismantling) => new(item, rule, dismantling);
        private ProductionOrderView(string item, string rule, bool dismantling)
        {
            this = default;
            Product = item; RecipeKey = rule; IsItemService = true; IsDismantling = dismantling;
            UnitsPerBatch = Target = InProgress = Remaining = 1; RequiresResident = true;
        }
        public string Product { get; }
        public string RecipeKey { get; }
        public int UnitsPerBatch { get; }
        public bool RequiresResident { get; }
        public bool IsContinuous { get; }
        public bool IsAutomatic { get; }
        public int QueuedOrders { get; }
        public int Target { get; }
        public int Completed { get; }
        public int InProgress { get; }
        public int Remaining { get; }

        public static ProductionOrderView Automatic(IQueuedProductionRecipe recipe,bool requiresResident,ProductionRefillSnapshot plan,int manualOrders)
            =>new ProductionOrderView(recipe,requiresResident,plan,manualOrders);
        private ProductionOrderView(IQueuedProductionRecipe recipe,bool requiresResident,ProductionRefillSnapshot plan,int manualOrders)
        {
            this = default;
            Product=recipe.Product;RecipeKey=recipe.Key;UnitsPerBatch=recipe.UnitsPerBatch;RequiresResident=requiresResident;
            IsContinuous=false;IsAutomatic=true;QueuedOrders=manualOrders;Target=plan.Target;
            Completed=(int)System.Math.Min(int.MaxValue,plan.Ready);InProgress=plan.InProgress;Remaining=(int)System.Math.Min(int.MaxValue,plan.Remaining);
        }
        public static ProductionOrderView Continuous(IQueuedProductionRecipe recipe, bool requiresResident) =>
            new ProductionOrderView(recipe, requiresResident, null, 0, 0, true);

        internal ProductionOrderView(IQueuedProductionRecipe recipe, bool requiresResident, ProductionOrder head, int completed, int count, bool continuous)
        {
            this = default;
            Product = recipe.Product;
            RecipeKey = recipe.Key;
            UnitsPerBatch = recipe.UnitsPerBatch;
            RequiresResident = requiresResident;
            IsContinuous = continuous;
            IsAutomatic=false;
            QueuedOrders = count;
            Target = head?.Target ?? 0;
            Completed = completed;
            InProgress = head?.InProgress ?? 0;
            Remaining = head?.Remaining(completed) ?? 0;
        }
    }
}
