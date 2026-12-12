#if UNITY_EDITOR || DUNGEONSTORY_GRID_RENDERED_QA
using System;
using System.Collections.Generic;
using System.IO;
using DungeonStory.World.Runtime;

namespace DungeonStory.World.Presentation
{
    // Observe committed game events. Queue progress is not a lifetime production counter.
    public sealed class LateDungeonMetrics : IDisposable
    {
        private readonly GridWorld world;
        private readonly StreamWriter production;
        private readonly StreamWriter meals;
        private readonly Dictionary<string,int> products=new(StringComparer.Ordinal);
        public int Meals { get; private set; }
        public int Produced { get; private set; }
        public LateDungeonMetrics(GridWorld world,string output)
        {
            this.world=world;
            production=new StreamWriter(Path.Combine(output,"production.tsv")){AutoFlush=true};
            production.WriteLine("game\tworker\tfacility\titem\tunits");
            meals=new StreamWriter(Path.Combine(output,"meals.tsv")){AutoFlush=true};
            meals.WriteLine("game\tactor\titem\tunits");
            world.Residents.MealConsumed+=OnMeal;
            world.FacilitySimulation.ProductionCompleted+=OnProduced;
        }
        private void OnMeal(string actor,string item,int units)
        {
            Meals+=units;
            meals.WriteLine(FormattableString.Invariant($"{world.Facilities.SimulatedSeconds:F3}\t{actor}\t{item}\t{units}"));
        }
        private void OnProduced(string actor,string facility,string item,int units)
        {
            Produced+=units;products.TryGetValue(item,out int prior);products[item]=prior+units;
            production.WriteLine(FormattableString.Invariant($"{world.Facilities.SimulatedSeconds:F3}\t{actor}\t{facility}\t{item}\t{units}"));
        }
        public void WriteTotals(string path)
        {
            using var file=new StreamWriter(path);file.WriteLine("item\tproduced");
            foreach(var row in products)file.WriteLine(row.Key+"\t"+row.Value);
        }
        public void Dispose()
        {
            world.Residents.MealConsumed-=OnMeal;
            world.FacilitySimulation.ProductionCompleted-=OnProduced;
            production.Dispose();
            meals.Dispose();
        }
    }
}
#endif
