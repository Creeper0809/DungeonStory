using System;
using System.Collections.Generic;
using DungeonStory.World.Inventory;

namespace DungeonStory.World.Expeditions
{
    // Regional productive capacity is authored as timed recipes, never as a minimum raid headcount.
    public sealed class FortProductionDefinition
    {
        public string Id { get; }
        public StockLoad Inputs { get; }
        public StockLoad Outputs { get; }
        public double Seconds { get; }
        public int Target { get; }
        public string Recruitment { get; }
        public int Manpower { get; }
        public FortProductionDefinition(string id, StockLoad inputs, StockLoad outputs, double seconds,
            int target, string recruitment = null, int manpower = 0)
        {
            if (string.IsNullOrWhiteSpace(id) || !double.IsFinite(seconds) || seconds <= 0 || target < 1 || manpower < 0 ||
                (recruitment == null ? manpower != 0 : string.IsNullOrWhiteSpace(recruitment) || manpower < 1) ||
                outputs.StackCount == 0 && manpower == 0)
                throw new ArgumentException("Invalid fortress production: " + id);
            Id = id; Inputs = inputs; Outputs = outputs; Seconds = seconds; Target = target;
            Recruitment = recruitment; Manpower = manpower;
        }
    }

    public sealed class FortEconomyDefinition
    {
        public int Capacity { get; }
        public IReadOnlyList<FortProductionDefinition> Production { get; }
        public IReadOnlyList<InventoryStack> InitialStock { get; }
        public FortEconomyDefinition(int capacity, FortProductionDefinition[] production, InventoryStack[] initialStock=null)
        {
            if (capacity < 1 || production == null) throw new ArgumentException("Missing fortress economy.");
            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (var row in production)
                if (row == null || !ids.Add(row.Id)) throw new ArgumentException("Duplicate fortress production.");
            var stock=initialStock==null?Array.Empty<InventoryStack>():(InventoryStack[])initialStock.Clone();
            var items=new HashSet<string>(StringComparer.Ordinal);
            foreach(var row in stock)if(string.IsNullOrWhiteSpace(row.Item)||row.Count<1||!items.Add(row.Item))throw new ArgumentException("Invalid fortress initial provision stock.");
            InitialStock=Array.AsReadOnly(stock);
            Capacity = capacity;
            Production = Array.AsReadOnly((FortProductionDefinition[])production.Clone());
        }
    }
}
