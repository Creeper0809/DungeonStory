#if DUNGEONSTORY_GRID_RENDERED_QA
using System;
using System.Collections.Generic;
using System.Linq;
using DungeonStory.World.Runtime;
using DungeonStory.World.Residents;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Presentation
{
    // Additional workload inputs only. It uses authored material, ordinary work priorities and real water.
    internal sealed class GridFireLoad
    {
        [Serializable] internal sealed class Report
        {
            public string target;
            public bool ignited, extinguished;
            public double extinguishedAtGameSeconds;
            public int suppliedWater = 8;
            public int completionLogCount;
            public bool sprinklerEnrolled, sprinklerExtinguished;
            public int sprinklerWaterRemaining;
            public double sprinklerExtinguishedAtGameSeconds;
            public bool maintenanceEnrolled, maintenanceRepaired;
            public int repairCompletionLogs;
            public string maintenanceEndState;
        }
        internal readonly Report Result = new();
        private const string Target = "fire-load-kitchen", Supply = "fire-load-stock";
        private const string Tank = "safety-load-tank", Head = "safety-load-head", Cabinet = "safety-load-cabinet";
        private static readonly string[] RepairTargets = { Target, Cabinet };
        private long observedMaintenanceStep = -1;
        internal void CaptureEnd(GridWorld world)
        {
            if (!Result.maintenanceEnrolled) return;
            var text = new System.Text.StringBuilder();
            foreach (string id in RepairTargets)
            {
                if (world.Facilities.TryGetSnapshot(id, out var node))
                    text.AppendLine($"facility {id}: health={node.Durability:R}/{node.Definition.Durability.Capacity:R}, ruined={node.Ruined}, maintenance={node.UnderMaintenance}");
                if (world.Fire.TryRead(id, out var fire)) text.AppendLine($"fire {id}: burning={fire.Burning}");
            }
            foreach (var site in world.Construction.SiteSnapshots)
            {
                text.AppendLine($"site {site.Id}: {site.Kind}, work={site.WorkDone:R}/{site.WorkRequired:R}, cancelled={site.IsCancelled}");
                foreach (string item in site.MaterialItems)
                    text.AppendLine($"  {item}: need={site.RemainingNeed(item)}, staged={site.Delivered.Count(item)}, consumed={site.Consumed(item)}");
            }
            foreach (var supply in world.Construction.SupplySnapshots)
                if (supply.Id.StartsWith("crowd-", StringComparison.Ordinal)) text.AppendLine($"supply {supply.Id}: wood={supply.Inventory.Count("wood")}, stone={supply.Inventory.Count("stone")}");
            foreach (var worker in world.Construction.Workforce.WorkerSnapshots)
                text.AppendLine($"worker {worker.Id}: {worker.Cell} {worker.Stage}, site={worker.SiteId}, source={worker.SourceId}, item={worker.Item}, units={worker.Units}, paused={worker.Paused}, bagWood={worker.Bag.Count("wood")}");
            Result.maintenanceEndState = text.ToString();
        }
        internal bool MaintenanceReady => !Result.maintenanceEnrolled || Result.maintenanceRepaired;
        internal static GridFireLoad Create(GridWorld world)
        {
            if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_QA_FIRE_LOAD") != "1") return null;
            var trial = new GridFireLoad();
            var floor = new List<BoundaryEdit>();
            bool safety = System.Environment.GetEnvironmentVariable("DUNGEONSTORY_QA_FIRE_SAFETY_LOAD") == "1";
            for (int x = 45; x <= (safety ? 53 : 47); x++)
                floor.Add(new BoundaryEdit(new BoundaryCoord(x, 14, BoundaryAxis.Horizontal), new CellBoundary(BoundaryKind.Floor)));
            // Cultivation connects the west platform. The base map's x48 wall otherwise
            // encloses the sprinkler cabinet with no resident entrance for repairs.
            if (safety && System.Environment.GetEnvironmentVariable("DUNGEONSTORY_QA_MAINTENANCE_LOAD") == "1")
                floor.Add(new BoundaryEdit(new BoundaryCoord(48, 14, BoundaryAxis.Vertical), new CellBoundary(BoundaryKind.ClosedDoor)));
            if (!world.TryChangeBoundaries(floor, out _, out var gridError)) throw new InvalidOperationException("Fire load floor: " + gridError);
            var kitchen = world.Facilities.Definitions.First(d => d.Combustion != null && d.BuffetTarget > 0);
            if (!world.Facilities.TryPlaceForSetup(Target, kitchen.Id, new CellCoord(46, 14), 0, out string error))
                throw new InvalidOperationException("Fire load kitchen: " + error);
            if (!world.Construction.TryAddSupply(Supply, new CellCoord(45, 14), 12, out error) ||
                !world.Construction.TryDepositSupply(Supply, "water", trial.Result.suppliedWater))
                throw new InvalidOperationException("Fire load water: " + error);
            trial.Result.target = Target;
            trial.Result.ignited = world.TryIgnite(Target, kitchen.Combustion.Material.IgnitionDose);
            if (!trial.Result.ignited) throw new InvalidOperationException("Fire workload did not ignite.");
            if (safety)
            {
                void Place(string id, string definition, int x)
                {
                    if (!world.Facilities.TryPlaceForSetup(id, definition, new CellCoord(x, 14), 0, out var failure))
                        throw new InvalidOperationException("Sprinkler load placement: " + id + ": " + failure);
                }
                Place(Tank, "source-tank", 48); Place("safety-load-pipe", "pipe", 49);
                Place(Head, "water-sprinkler", 50); Place("safety-load-generator", "generator", 51);
                Place(Cabinet, "wooden-fire-cabinet", 52);
                if (!world.Facilities.TryFillFluid(Tank, "water", 8) || !world.TryIgnite(Cabinet,
                    world.Facilities.Definitions.First(d => d.Id == "wooden-fire-cabinet").Combustion.Material.IgnitionDose))
                    throw new InvalidOperationException("Sprinkler workload did not receive water or ignite.");
                trial.Result.sprinklerEnrolled = true;
            }
            if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_QA_MAINTENANCE_LOAD") == "1")
            {
                if (!safety || !world.Facilities.TryConfigureRepair(Target, true, 1, out error) ||
                    !world.Facilities.TryConfigureRepair(Cabinet, true, 1, out error))
                    throw new InvalidOperationException("Maintenance workload could not enable automatic repair.");
                trial.Result.maintenanceEnrolled = true;
                var completed = new HashSet<string>(StringComparer.Ordinal);
                world.Construction.ProjectCompleted += completion =>
                {
                    if (completion.Kind != DungeonStory.World.Construction.ConstructionProjectKind.Repair || !RepairTargets.Contains(completion.TargetId)) return;
                    if (!completed.Add(completion.TargetId) || world.Residents.GetRecentActivity(completion.Actor)
                        .Where(entry => entry.Description.Contains("수리 · " + completion.TargetId)).Sum(entry => entry.Count) != 1)
                        throw new InvalidOperationException("Automatic repair completion log was missing or duplicated.");
                    trial.Result.repairCompletionLogs++;
                };
            }
            return trial;
        }
        internal void ConfigureEnrolledWorkers(GridWorld world)
        {
            foreach (var actor in world.Construction.Workforce.WorkerSnapshots.Take(2))
                if (!world.Residents.TrySetWorkPriority(actor.Id, ResidentWorkKinds.Firefighting, 1))
                    throw new InvalidOperationException("Fire load worker priority: " + actor.Id);
        }
        internal void Observe(GridWorld world, double game)
        {
            if (Result.maintenanceEnrolled && Result.extinguished && !Result.maintenanceRepaired && observedMaintenanceStep != world.CompletedWorkSteps)
            {
                observedMaintenanceStep = world.CompletedWorkSteps;
                bool healthy = true;
                foreach (string id in RepairTargets)
                    healthy &= world.Facilities.TryGetSnapshot(id, out var node) && !node.Ruined && !node.UnderMaintenance &&
                        node.Durability == node.Definition.Durability.Capacity;
                if (healthy)
                {
                    if (Result.repairCompletionLogs != 2) throw new InvalidOperationException("Expected two completed automatic repairs.");
                    Result.maintenanceRepaired = true;
                }
            }
            if (Result.sprinklerEnrolled && !Result.sprinklerExtinguished && world.Fire.TryRead(Cabinet, out var cabinet) && !cabinet.Burning)
            {
                Result.sprinklerExtinguished = true; Result.sprinklerExtinguishedAtGameSeconds = game;
                if (!world.Facilities.TryGetSnapshot(Tank, out var tank) || !world.Facilities.TryGetSnapshot(Head, out var head))
                    throw new InvalidOperationException("Sprinkler workload lost its physical facilities.");
                Result.sprinklerWaterRemaining = tank.FluidUnits + head.FluidUnits;
                if (Result.sprinklerWaterRemaining != 4)
                    throw new InvalidOperationException("Sprinkler did not consume exactly four real water units.");
            }
            if (Result.extinguished) return;
            if (world.Fire.TryRead(Target, out var fire) && !fire.Burning)
            {
                Result.extinguished = true; Result.extinguishedAtGameSeconds = game;
                foreach (var worker in world.Construction.Workforce.WorkerSnapshots)
                    Result.completionLogCount += world.Residents.GetRecentActivity(worker.Id)
                        .Where(entry => entry.Description.Contains("진화 · " + Target)).Sum(entry => entry.Count);
                if (Result.completionLogCount != 1)
                    throw new InvalidOperationException("Fire completion must have one personal log; observed " + Result.completionLogCount);
            }
        }
    }
}
#endif
