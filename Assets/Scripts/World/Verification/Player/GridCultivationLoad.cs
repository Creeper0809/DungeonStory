#if DUNGEONSTORY_GRID_RENDERED_QA
using System;
using DungeonStory.World.Runtime;
using DungeonStory.World.Navigation;
using DungeonStory.World.Residents;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Presentation
{
    // QA-only inputs and result observation; all state changes use the ordinary world commands.
    internal sealed class GridCultivationLoad
    {
        [Serializable] internal sealed class Report
        {
            public string size;
            public int farms, plots, initialFoodLots, finalFoodLots, growing, harvestedPlots, coolers, cooledRooms;
            public long harvests, mushroomHarvests, grainHarvests;
            public int initialStoredGrain, storedGrain, storedHarvestGrain, groundGrain, carriedGrain, farmGrain;
            public bool groundHarvestConfigured;
            public Plot[] plotStates;
            public bool activated;
            public double activatedAtGameSeconds;
        }
        [Serializable] internal sealed class Plot
        {
            public string facility, slot, crop, stage, job, worker, workerAction;
            public double growth, moisture, work;
            public float temperature, light;
            public long harvests;
        }
        internal readonly Report Result;
        private double nextReadinessCheck;
        private bool ready;
        internal bool Ready(GridWorld world, double game)
        {
            if (!Result.activated) return false;
            if (game < nextReadinessCheck) return ready;
            nextReadinessCheck = game + 5;
            long mushrooms = 0, grain = 0;
            for (int i = 0; i < farms.Length; i++)
                foreach (var site in world.Crops.Definitions)
                    if (site.FacilityDefinition == (i % 2 == 0 ? "mushroom-bed" : "soil-planter"))
                        foreach (var slot in site.Slots)
                            if (world.Crops.TryRead(farms[i], slot.Key, out var plot))
                            { if (i % 2 == 0) mushrooms += plot.Harvests; else grain += plot.Harvests; }
            bool delivered = ReadStoredGrain(world) > Result.initialStoredGrain;
            return ready = mushrooms > 0 && grain > 0 && delivered;
        }
        private readonly string[] farms, stores, coolers;
        private GridCultivationLoad(string size)
        {
            Result = new Report { size = size };
            farms = new string[size == "small" ? 8 : 32];
            stores = new string[size == "small" ? 32 : 256];
            coolers = new string[size == "small" ? 4 : 16];
        }
        internal static GridCultivationLoad Create()
        {
            string size = System.Environment.GetEnvironmentVariable("DUNGEONSTORY_QA_PRESERVATION_LOAD");
            if (string.IsNullOrEmpty(size)) return null;
            if (size != "small" && size != "large") throw new InvalidOperationException("Unknown preservation load: " + size);
            return new GridCultivationLoad(size);
        }
        internal void Setup(GridWorld world)
        {
            var platforms = new System.Collections.Generic.List<BoundaryEdit>();
            for (int y = 14; y < 22; y++)
            {
                for (int x = 23; x < 46; x++) platforms.Add(new BoundaryEdit(new BoundaryCoord(x, y, BoundaryAxis.Horizontal), new CellBoundary(BoundaryKind.Floor)));
            }
            for (int i = 0; i < stores.Length; i++)
            {
                int y = 30 + i / 32; if (y >= 36) y++;
                platforms.Add(new BoundaryEdit(new BoundaryCoord(60 + i % 32 * 3, y, BoundaryAxis.Horizontal), new CellBoundary(BoundaryKind.Floor)));
            }
            Require(world.TryChangeBoundaries(platforms, out _, out var platformError), "Preservation platforms: " + platformError);
            // The two defense entrances occupy x24 on some floors. Crops use the same real
            // vertical traversal as the workshop, so an adjacent open entrance can reach every field.
            for (int y = 15; y < 22; y++)
                Require(world.TryAddTraversalLink(new TraversalLink("preservation-field-stair-" + y,
                    new CellCoord(29, y - 1), new CellCoord(29, y), TraversalKind.Stairs, 100), out var stairError),
                    "Field stairs: " + stairError);
            for (int i = 0; i < farms.Length; i++)
            {
                string id = farms[i] = "preservation-farm-" + i;
                string definition = i % 2 == 0 ? "mushroom-bed" : "soil-planter";
                Require(world.Facilities.TryPlaceForSetup(id, definition, new CellCoord(30 + i % 4 * 4, 14 + i / 4), 0, out var error), id + ": " + error);
                string seed = i % 2 == 0 ? "seed:mushroom-spores" : "seed:grain";
                Require(world.Facilities.TryDepositItem(id, seed, 6), "Cannot deposit crop seed.");
                Require(world.Facilities.TryDepositItem(id, "water", 12), "Cannot deposit crop water.");
                foreach (var site in world.Crops.Definitions)
                {
                    if (site.FacilityDefinition != definition) continue;
                    if (definition == "soil-planter")
                    {
                        Require(site.HarvestOnGround, "The authored grain site must emit its real harvest on the ground.");
                        Result.groundHarvestConfigured = true;
                    }
                    foreach (var slot in site.Slots)
                    {
                        Result.plots++;
                    }
                }
                Result.farms++;
            }
            for (int i = 0; i < stores.Length; i++)
            {
                string id = stores[i] = "preservation-food-" + i;
                Require(world.Facilities.TryPlaceForSetup(id, "warehouse", new CellCoord(60 + i % 32 * 3, 30 + i / 32 + (i / 32 >= 6 ? 1 : 0)), 0, out var error), id + ": " + error);
                Require(world.Facilities.TryDepositItem(id, "food:cave-mushroom", 1), "Cannot stock fresh mushroom.");
                Require(world.Facilities.TryDepositItem(id, "food:grain", 1), "Cannot stock fresh grain.");
                Require(world.Facilities.TryGetSnapshot(id, out var snapshot), "Missing food store.");
                Result.initialFoodLots += snapshot.FoodLotCount;
            }
            for (int i = 0; i < coolers.Length; i++)
            {
                int x = 60 + i * 6; const int y = 42;
                var edges = new System.Collections.Generic.List<BoundaryEdit>();
                foreach (int wall in new[] { x, x + 2 }) edges.Add(new BoundaryEdit(new BoundaryCoord(wall, y, BoundaryAxis.Vertical), new CellBoundary(BoundaryKind.Wall)));
                for (int cell = x; cell < x + 5; cell++)
                {
                    edges.Add(new BoundaryEdit(new BoundaryCoord(cell, y, BoundaryAxis.Horizontal), new CellBoundary(BoundaryKind.Floor)));
                    if (cell < x + 2) edges.Add(new BoundaryEdit(new BoundaryCoord(cell, y + 1, BoundaryAxis.Horizontal), new CellBoundary(BoundaryKind.Roof)));
                }
                Require(world.TryChangeBoundaries(edges, out _, out _), "Cannot enclose refrigerated room.");
                string cooler = coolers[i] = "preservation-cooler-" + i;
                Require(world.Facilities.TryPlaceForSetup(cooler, "room-cooler", new CellCoord(x + 2, y), 0, out var error), cooler + ": " + error);
                Require(world.Facilities.TryPlaceForSetup(cooler + "-wire", "wire", new CellCoord(x + 3, y), 0, out error), error);
                Require(world.Facilities.TryPlaceForSetup(cooler + "-power", "generator", new CellCoord(x + 4, y), 0, out error), error);
                Require(world.Facilities.TryPlaceForSetup(cooler + "-food", "warehouse", new CellCoord(x, y), 0, out error), error);
                Require(world.Facilities.TryDepositItem(cooler + "-food", "food:cave-mushroom", 1), "Cannot stock refrigerated food.");
                Result.coolers++;
            }
        }
        internal void AppendSources(System.Collections.Generic.List<DungeonStory.World.Environment.EnvironmentSource> sources)
        {
            for (int i = 1; i < farms.Length; i += 2)
                sources.Add(new DungeonStory.World.Environment.EnvironmentSource(new CellCoord(31 + i % 4 * 4, 14 + i / 4), DungeonStory.World.Environment.EnvironmentChannels.Light, 100, 3, "qa-grain-light-" + i));
        }
        internal void Observe(GridWorld world, double game)
        {
            // Publish the new work orders after the existing full-wave admission. Initial evacuation remains the same test input.
            if (Result.activated || world.Defense.ActiveCount < 200) return;
            var gates = new System.Collections.Generic.List<BoundaryEdit>();
            for (int y = 14; y < 22; y++) gates.Add(new BoundaryEdit(new BoundaryCoord(24, y, BoundaryAxis.Vertical), new CellBoundary(BoundaryKind.OpenDoor)));
            Require(world.TryChangeBoundaries(gates, out _, out var failure), "Open crop access after admission: " + failure);
            Result.initialStoredGrain = ReadStoredGrain(world);
            for (int i = 0; i < farms.Length; i++)
                foreach (var site in world.Crops.Definitions)
                    if (site.FacilityDefinition == (i % 2 == 0 ? "mushroom-bed" : "soil-planter"))
                        foreach (var slot in site.Slots)
                            Require(world.Crops.TrySelectCrop(farms[i], slot.Key, slot.Crops[0].Id, out var error, false), error);
            foreach (var actor in world.Construction.Workforce.WorkerSnapshots)
                Require(world.Residents.TrySetWorkPriority(actor.Id, ResidentWorkKinds.Cultivation, 1), "Cannot enable ordinary crop work.");
            Result.activated = true; Result.activatedAtGameSeconds = game;
        }
        private static int ReadStoredGrain(GridWorld world)
        {
            int total = 0;
            // Residents may choose an existing stockpile instead of a newly added probe store.
            foreach (var stock in world.Construction.SupplySnapshots) total = checked(total + stock.Inventory.Count("food:grain"));
            return total;
        }
        internal bool Finish(GridWorld world)
        {
            var diagnostics = new System.Collections.Generic.List<Plot>();
            foreach (string id in farms)
                foreach (var site in world.Crops.Definitions)
                    foreach (var slot in site.Slots)
                        if (world.Crops.TryRead(id, slot.Key, out var plot))
                        {
                            // All authored farms currently use the same slot keys: count each actual plot once.
                            if (site.FacilityDefinition != (Array.IndexOf(farms, id) % 2 == 0 ? "mushroom-bed" : "soil-planter")) continue;
                            Require(world.Environment.Query.TryGetValue(DungeonStory.World.Environment.EnvironmentChannels.Temperature, plot.Cell, out var temperature), "Missing crop temperature.");
                            Require(world.Environment.Query.TryGetValue(DungeonStory.World.Environment.EnvironmentChannels.Light, plot.Cell, out var light), "Missing crop light.");
                            string action = null;
                            if (plot.Worker != null && world.Residents.TryRead(plot.Worker, out var actor)) action = actor.Action;
                            diagnostics.Add(new Plot { facility = id, slot = slot.Key, crop = plot.GrowingCrop, stage = plot.Stage, job = plot.Job.ToString(), worker = plot.Worker, workerAction = action, growth = plot.Growth, moisture = plot.Moisture, work = plot.Work, temperature = temperature, light = light, harvests = plot.Harvests });
                            if (plot.GrowingCrop != null) Result.growing++;
                            Result.harvests += plot.Harvests;
                            if (site.FacilityDefinition == "mushroom-bed") Result.mushroomHarvests += plot.Harvests;
                            else Result.grainHarvests += plot.Harvests;
                            if (plot.Harvests > 0) Result.harvestedPlots++;
                        }
            Result.plotStates = diagnostics.ToArray();
            foreach (string id in stores)
                if (world.Facilities.TryGetSnapshot(id, out var stock))
                {
                    Result.finalFoodLots += stock.FoodLotCount;
                }
            Result.storedGrain = ReadStoredGrain(world);
            Result.storedHarvestGrain = Math.Max(0, Result.storedGrain - Result.initialStoredGrain);
            foreach (var pile in world.Construction.Ground.PileSnapshots)
                Result.groundGrain += pile.Inventory.Count("food:grain");
            foreach (var actor in world.Construction.Workforce.WorkerSnapshots)
                Result.carriedGrain += actor.Bag.Count("food:grain");
            foreach (string id in farms)
                if (world.Facilities.TryGetSnapshot(id, out var farm)) Result.farmGrain += farm.Inventory.Count("food:grain");
            foreach (string id in coolers)
                if (world.Facilities.TryGetSnapshot(id, out var device) && device.Cooling.Value.IntakeTemperature < 10) Result.cooledRooms++;
            return Result.cooledRooms == coolers.Length && Result.plots == farms.Length * 3 && Result.initialFoodLots == stores.Length * 2 && Result.activated && Result.mushroomHarvests > 0 && Result.grainHarvests > 0 && Result.finalFoodLots > 0 && Result.storedHarvestGrain > 0 && Result.groundHarvestConfigured && Result.farmGrain == 0;
        }
        private static void Require(bool ok, string reason) { if (!ok) throw new InvalidOperationException(reason); }
    }
}
#endif
