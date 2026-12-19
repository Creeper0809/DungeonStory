using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using DungeonStory.World.Construction;
using DungeonStory.World.Content;
using DungeonStory.World.Navigation;
using DungeonStory.World.Persistence;
using DungeonStory.World.Presentation;
using DungeonStory.World.Residents;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace DungeonStory.World.Editor
{
    public static partial class GridSandboxVerification
    {
        // In-memory domain integration using the actual Demo assets. No active scene or player save is touched.
        public static void VerifyDemoPlate()
        {
            RequireBatch();
            RunPlateTrial();
        }

        // No setup buildings, material injections or unlocked projects in this new-game path.
        private static void VerifyFirstStoneBatch(DemoScenarioSO scenario)
        {
            const string core = "demo-dungeon-stone", cutter = "first-cutter";
            using var report = new StreamWriter(EvidencePath("first-stone-batch.txt")) { AutoFlush = true };
            var draft = scenario.CreateDraft(61429);
            Assert.That(draft.TryChooseSettlement(draft.Region.Home, out var reason), Is.True, reason);
            var world = scenario.CreateWorld(draft, out var inputs);
            Assert.That(world.Facilities.TryGetSnapshot(core, out var start), Is.True);
            foreach (string item in new[] { "wood", "stone", "dressed-stone" })
                Assert.That(start.Inventory.Count(item), Is.Zero);
            var crew = world.Construction.Workforce.WorkerSnapshots.Where(w => world.Residents.TryRead(w.Id, out _)).ToArray();
            foreach (var person in crew)
            {
                Assert.That(world.Residents.TrySetSchedule(person.Id, 0, 24, ResidentScheduleSlot.Work), Is.True);
                foreach (string kind in new[] { ResidentWorkKinds.Harvesting, ResidentWorkKinds.Hauling,
                    ResidentWorkKinds.Construction, ResidentWorkKinds.Production, ResidentWorkKinds.Research })
                    Assert.That(world.Residents.TrySetWorkPriority(person.Id, kind, 1), Is.True);
            }
            Assert.That(world.Research.TryQueueAt("research:core-shelter", core, out reason), Is.True, reason);
            // The first world frame observes sunlit terrain and publishes surface work access.
            world.Tick(.2, inputs);
            var walking = new TraversalPolicy(canSwim: false, standingHeightCells: 2).ForResident(crew[0].Id);
            var ground = world.Construction.Ground;
            foreach (string item in new[] { "wood", "stone" })
            {
                int needed = 6;
                foreach (var node in ground.NodeSnapshots.Where(n => n.Item == item && !n.ExcavatesTerrain)
                    .OrderBy(n => Math.Abs(n.Cell.X - start.Cell.X)))
                {
                    var area = ((WorkArea)node.Cell).WithBodyHeightSideApproaches();
                    report.WriteLine($"SOURCE {item} {node.Cell} known={world.Exploration.Read(node.Cell)} allowed={world.Exploration.IsWorkAllowed(node.Cell)}");
                    if (!world.Exploration.IsWorkAllowed(node.Cell) || !world.Navigation.TryFindNearestPosition(crew[0].Cell,
                        walking, cell => area.CanInteract(world.Navigation, walking, cell), out _)) continue;
                    int units = Math.Min(needed, node.Units);
                    Assert.That(ground.TryOrderHarvest(node.Cell, units), Is.True);
                    report.WriteLine($"HARVEST {item} {units} at {node.Cell}");
                    needed -= units;
                    if (needed == 0) break;
                }
                Assert.That(needed, Is.Zero, item);
            }
            WaitFor(() => world.Facilities.IsConstructionUnlocked("stonecutter"), "shelter");
            var site = Enumerable.Range(0, world.Grid.Width).Select(x => new CellCoord(x, start.Cell.Y))
                .OrderBy(cell => Math.Abs(cell.X - start.Cell.X))
                .First(cell => world.Construction.CanStart(cutter, "stonecutter", cell, 0, out _));
            Assert.That(world.Construction.TryStart(cutter, "stonecutter", site, 0, out reason), Is.True, reason);
            WaitFor(() => world.Facilities.Contains(cutter), "construction");
            Assert.That(world.Facilities.TryQueueProduction(cutter, "cut-stone", 2), Is.True);
            WaitFor(() => world.Facilities.TryGetSnapshot(cutter, out var station) && station.Progress > 0, "resident cutting");
            File.WriteAllText(EvidencePath("demo-plate-first-cut.json"), JsonUtility.ToJson(GridWorldPersistence.CaptureForSceneReload(world)));
            Assert.That(world.Facilities.TryRequestStock(core, "dressed-stone", 2), Is.True);
            WaitFor(() => world.Facilities.TryGetSnapshot(core, out var depot) && depot.Inventory.Count("dressed-stone") == 2,
                "first batch delivered");
            report.WriteLine($"PASS new game, 6 wood and 6 stone harvested, stonecutter built at {site}, 2 dressed stone delivered");

            void WaitFor(Func<bool> ready, string step)
            {
                for (int i = 0; i < 1500 && !ready() && !world.DemoEnded; i++) world.Tick(.2, inputs);
                report.WriteLine($"{step} at {world.Facilities.SimulatedSeconds:F1}");
                if (!ready())
                    foreach (var w in world.Construction.Workforce.WorkerSnapshots)
                        if (world.Residents.TryRead(w.Id, out var actor))
                            report.WriteLine($"{w.Id} {w.Cell} {w.Stage} {actor.Action} {actor.SelfCareStatus}");
                Assert.That(ready(), Is.True, step);
            }
        }

        private static void RunPlateTrial()
        {
            const string core = "demo-dungeon-stone", smith = "plate-proof-smith", supply = "plate-proof-inputs";
            const string plate = "dungeon-stone-plate", iron = "research:core-iron", medieval = "research:core-medieval";
            using var report = new StreamWriter(EvidencePath("demo-plate.txt")) { AutoFlush = true };
            var wall = Stopwatch.StartNew();
            report.WriteLine("Controlled domain integration: actual DemoScenario seed61429; prepared ordinary life facilities and physical inputs; public resident research, construction, production, hauling and JSON restore. No completion, actor-position, need or plate injection. This does not verify natural acquisition, pacing, UI or rendered Play.");
            var scenario = AssetDatabase.LoadAssetAtPath<DemoScenarioSO>("Assets/Settings/World/Demo/DemoScenario.asset");
            Assert.That(scenario, Is.Not.Null);
            var draft = scenario.CreateDraft(61429);
            Assert.That(draft.TryChooseSettlement(draft.Region.Home, out var reason), Is.True, reason);
            var world = scenario.CreateWorld(draft, out var inputs);
            Assert.That(world.HasDemoGoal, Is.True);
            Assert.That(world.DemoCompletionProjectId, Is.EqualTo(medieval));
            Assert.That(world.DemoEnded, Is.False);
            Assert.That(world.Facilities.TryGetSnapshot(core, out var coreState), Is.True);
            var center = coreState.Cell;
            var people = world.Construction.Workforce.WorkerSnapshots.Where(w => world.Residents.TryRead(w.Id, out _)).Select(w => w.Id).ToArray();
            Assert.That(people.Length, Is.EqualTo(3));
            var ironDefinition = world.Research.Projects.Single(p => p.Id == iron);
            var medievalDefinition = world.Research.Projects.Single(p => p.Id == medieval);
            Assert.That(medievalDefinition.Materials.Count, Is.EqualTo(1));
            Assert.That(medievalDefinition.Materials[0].Item, Is.EqualTo(plate));
            int target = medievalDefinition.Materials[0].Units;
            var smithDefinition = world.Facilities.Definitions.Single(f => f.Id == "blacksmith-workbench");
            var recipe = smithDefinition.ProductionOptions.Single(r => r.Product == plate);
            Assert.That(recipe.AcceptsTarget(target), Is.True);
            Assert.That(world.Facilities.IsRecipeUnlocked(smithDefinition.Id, recipe.Key), Is.False, "Primitive plate assembly must be locked.");
            Assert.That(coreState.Definition.SupportsStageUpgrade, Is.True);
            Assert.That(world.Research.NextUpgrade.EntryProject, Is.EqualTo(iron));
            Assert.That(world.Research.TryUpgradeAt(medieval, core, out _), Is.False, "Medieval entry must be unavailable before iron.");

            foreach (string person in people)
            {
                Assert.That(world.Residents.TrySetSchedule(person, 0, 24, ResidentScheduleSlot.Work), Is.True);
                foreach (string kind in new[] { ResidentWorkKinds.Hauling, ResidentWorkKinds.Construction, ResidentWorkKinds.Production })
                    Assert.That(world.Residents.TrySetWorkPriority(person, kind, person == people[0] ? 2 : 1), Is.True);
                Assert.That(world.Residents.TrySetWorkPriority(person, ResidentWorkKinds.Research, person == people[0] ? 1 : 2), Is.True);
            }
            Assert.That(world.Construction.TryAddSupply(supply, new CellCoord(center.X - 2, center.Y), 1024, out reason), Is.True, reason);
            // Reserve a supported footprint spatially before the life fixtures take the last
            // level section of ground. The workbench still requires its unlock, materials and labour.
            const string cutter = "plate-proof-cutter", cut = "dressed-stone";
            const string study2 = "research:core-upgrade-foundation", study3 = "research:core-upgrade-reinforcement";
            int stoneTarget = ironDefinition.Materials.Single(row => row.Item == cut).Units;
            Assert.That(stoneTarget, Is.EqualTo(24));
            Assert.That(ironDefinition.Materials.Any(row => row.Item == "stone"), Is.False);
            var cutterDefinition = world.Facilities.Definitions.Single(f => f.Id == "stonecutter");
            var cutterShape = cutterDefinition.ShapeAt(0);
            var stoneRecipe = cutterDefinition.ProductionOptions.Single(r => r.Key == "cut-stone");
            Assert.That(stoneRecipe.Product, Is.EqualTo(cut));
            Assert.That(stoneRecipe.UnitsPerBatch, Is.EqualTo(2));
            Assert.That(stoneRecipe.Inputs.Single().item, Is.EqualTo("stone"));
            Assert.That(stoneRecipe.Inputs.Single().units, Is.EqualTo(2));
            Assert.That(world.Facilities.IsConstructionUnlocked(cutterDefinition.Id), Is.False);
            Assert.That(world.Research.TryQueueAt(study2, core, out _), Is.False);
            Assert.That(world.Research.TryQueueAt(study3, core, out _), Is.False);
            var smithShape = smithDefinition.ShapeAt(0);
            var plot = NearbySurfaceCandidates().First(cell =>
                world.Grid.CanPlace(new PlacementRequest(smith, cell, smithShape, smithDefinition.AllowsWaterPlacement), out _));
            var cutterPlot = NearbySurfaceCandidates().First(cell =>
                (cell.X > plot.X + smithShape.MaxX || cell.X + cutterShape.MaxX < plot.X) &&
                world.Grid.CanPlace(new PlacementRequest(cutter, cell, cutterShape, cutterDefinition.AllowsWaterPlacement), out _));
            report.WriteLine($"WORKSHOP supported candidates {plot} and {cutterPlot} on the generated map");
            // Let the crew clear surface resources before installing the prepared life fixtures.
            // Place wide furniture before single-cell fixtures so it has continuous support.
            world.Tick(.2, inputs);
            PlaceFixture("plate-proof-table", "demo-commons-table");
            for (int i = 0; i < people.Length; i++) PlaceFixture("plate-proof-bed-" + i, "bed");
            PlaceFixture("plate-proof-basin", "washbasin");
            PlaceFixture("plate-proof-toilet", "toilet");
            foreach (var row in new[] { ("ration-plate", 120), ("drinking-water", 200), ("wood", 100), ("stone", 80) })
                Assert.That(world.Construction.TryDepositSupply(supply, row.Item1, row.Item2), Is.True, row.Item1);
            foreach (var row in ironDefinition.Materials.Where(row => row.Item != cut))
                Assert.That(world.Construction.TryDepositSupply(supply, row.Item, row.Units), Is.True, row.Item);
            Assert.That(world.Facilities.TryRequestStock("plate-proof-table", "ration-plate", 4), Is.True);
            Assert.That(world.Facilities.TryRequestStock("plate-proof-table", "drinking-water", 4), Is.True);
            Assert.That(world.Facilities.TryFillFluid("plate-proof-basin", "water", 20), Is.True);

            foreach (string project in new[] { "shelter", "hearth", "trade", "defense", "archive", "upgrade-foundation", "iron" })
            {
                string id = "research:core-" + project;
                if (id == study2)
                {
                    Assert.That(world.Research.TryUpgradeAt(iron, core, out _), Is.False);
                    RoundTrip("before-study");
                }
                if (id == iron)
                {
                    Assert.That(world.Research.CurrentStage.Id, Is.EqualTo("stage:primitive"));
                    Assert.That(Count(cut), Is.EqualTo(stoneTarget));
                    RoundTrip("study-finished");
                    Assert.That(world.Research.TryQueueAt(id, core, out _), Is.False);
                    Assert.That(world.Research.TryUpgradeAt(id, core, out reason), Is.True, reason);
                }
                else Assert.That(world.Research.TryQueueAt(id, core, out reason), Is.True, id + ": " + reason);
                if (id == study2)
                {
                    Until(() => world.Research.TryRead(id, out var current) && current.Work > 0, 300, "new research starts");
                    Assert.That(world.Research.TryUpgradeAt(iron, core, out _), Is.False);
                    RoundTrip("study-progress");
                }
                WaitResearch(id);
                if (project == "shelter")
                {
                    Assert.That(world.Facilities.IsConstructionUnlocked(cutterDefinition.Id), Is.True);
                    Assert.That(world.Construction.TryStart(cutter, cutterDefinition.Id, cutterPlot, 0, out reason), Is.True, reason);
                    Until(() => world.Facilities.Contains(cutter), 300, "resident stonecutter construction");
                    Assert.That(Count(cut), Is.Zero);
                    int raw = Count("stone");
                    Assert.That(world.Facilities.TryQueueProduction(cutter, stoneRecipe.Key, stoneTarget), Is.True);
                    Until(() => world.Facilities.TryGetSnapshot(cutter, out var active) && active.Progress > 0, 180, "cutting stone");
                    RoundTrip("cutting");
                    Until(() => Count(cut) == stoneTarget, 600, "cut stone complete");
                    Assert.That(Count("stone"), Is.EqualTo(raw - stoneTarget));
                    Assert.That(people.Sum(person => world.Residents.GetRecentActivity(person)
                        .Where(e => e.Description.Contains(cutter + " / " + cut, StringComparison.Ordinal)).Sum(e => e.Count)),
                        Is.EqualTo(stoneTarget / stoneRecipe.UnitsPerBatch));
                    report.WriteLine("PASS actual resident-built stonecutter, 24 raw stone processed and 12 production records");
                }
                Assert.That(world.Research.CompletionLog.Count(c => c.ProjectId == id), Is.EqualTo(1));
                report.WriteLine("PASS actual resident research " + id + " game=" + world.Facilities.SimulatedSeconds);
            }
            Assert.That(world.Research.CurrentStage.Id, Is.EqualTo("stage:iron"));
            Assert.That(world.Facilities.IsRecipeUnlocked(smithDefinition.Id, recipe.Key), Is.True);
            Assert.That(world.DemoWon, Is.False);
            Assert.That(Count(cut), Is.Zero, "The first upgrade consumed the processed stone exactly once.");
            RoundTrip("iron");
            Assert.That(world.Research.TryUpgradeAt(medieval, core, out _), Is.False);
            Assert.That(world.Research.TryQueueAt(study3, core, out reason), Is.True, reason);
            WaitResearch(study3);
            Assert.That(world.DemoWon, Is.False, "Studying an upgrade must not complete it.");

            // Build through the actual material-delivery/construction path after its foundation unlock.
            Assert.That(world.Construction.TryStart(smith, smithDefinition.Id, plot, 0, out string placementFailure),
                Is.True, placementFailure);
            Until(() => world.Facilities.Contains(smith), 240, "resident blacksmith construction");
            int batches = target / recipe.UnitsPerBatch;
            foreach (var item in recipe.Inputs)
                Assert.That(world.Construction.TryDepositSupply(supply, item.item, item.units * batches), Is.True, item.item);
            var inputTotals = recipe.Inputs.ToDictionary(item => item.item, item => Count(item.item));
            Assert.That(world.Facilities.TryQueueProduction(smith, recipe.Key, target), Is.True);
            Until(() => world.Facilities.TryReadProduction(smith, out var order) && order.InProgress > 0 &&
                world.Facilities.TryGetSnapshot(smith, out var bench) && bench.Progress > 0, 180, "actual plate work in progress");
            RoundTrip("assembly-progress");
            Until(() => Count(plate) == target, 360, "all requested plate batches");
            foreach (var item in recipe.Inputs)
                Assert.That(Count(item.item), Is.EqualTo(inputTotals[item.item] - item.units * batches), "Exact plate input consumption: " + item.item);
            int assemblyRecords = people.Sum(person => world.Residents.GetRecentActivity(person)
                .Where(e => e.Description.Contains(smith + " / " + plate, StringComparison.Ordinal)).Sum(e => e.Count));
            Assert.That(assemblyRecords, Is.EqualTo(batches), "Each completed assembly batch records one worker activity.");
            report.WriteLine("PASS assembly batches=" + batches + " units=" + target + " exact input consumption; activity records=" + assemblyRecords);
            RoundTrip("plates-finished");

            Assert.That(world.Research.TryUpgradeAt(medieval, core, out reason), Is.True, reason);
            Assert.That(world.DemoWon, Is.False, "Queueing the final upgrade cannot win.");
            Until(() => world.Construction.Workforce.WorkerSnapshots.Any(w => w.Bag.Count(plate) > 0), 180, "physical plate hauling");
            RoundTrip("plates-carried");
            Until(() => world.Research.TryRead(medieval, out var state) && state.MaterialSubmitted, 240, "plate arrival and submission");
            Assert.That(Count(plate), Is.Zero, "Submission consumes exactly the assembled stock.");
            Assert.That(world.DemoWon, Is.False, "Submitted materials cannot win before research completion.");
            RoundTrip("medieval-submitted");
            Assert.That(world.Research.TryRemove(medieval), Is.False);
            Assert.That(world.Research.TryCancelUpgrade(medieval, core, out reason), Is.True, reason);
            Assert.That(world.Research.TryUpgradeAt(medieval, core, out reason), Is.True, reason);
            Assert.That(world.Research.TryRead(medieval, out var requeued) && requeued.MaterialSubmitted, Is.True);
            Until(() => world.Research.TryRead(medieval, out var progress) && progress.Work >= progress.RequiredWork * .95,
                600, "final research in progress");
            RoundTrip("finish-ready");
            Until(() => world.DemoEnded, 60, "actual medieval completion");
            double endTime = world.Facilities.SimulatedSeconds;
            world.Tick(30, inputs);
            Assert.That(world.Facilities.SimulatedSeconds, Is.EqualTo(endTime));
            Assert.That(world.Research.TryRemove(medieval), Is.False);
            Assert.That(world.DemoWon, Is.True);
            Assert.That(world.DemoLost, Is.False);
            Assert.That(world.Research.CurrentStage.Id, Is.EqualTo("stage:medieval"));
            Assert.That(Count(plate), Is.Zero);
            var completion = world.Research.CompletionLog.Where(c => c.ProjectId == medieval).ToArray();
            Assert.That(completion.Length, Is.EqualTo(1));
            Assert.That(world.Residents.GetRecentActivity(completion[0].ResearcherId)
                .Where(e => e.Description.Contains("연구 완료 · " + medievalDefinition.Label + " 이용", StringComparison.Ordinal)).Sum(e => e.Count), Is.EqualTo(1));
            report.WriteLine("PASS physical hauling, JSON carry/submission restore, paid cancellation/requeue, exact consumption, medieval stage, DemoWon and one completion activity. wallSeconds=" + wall.Elapsed.TotalSeconds);

            void WaitResearch(string id)
            {
                var definition = world.Research.Projects.Single(p => p.Id == id);
                Until(() => world.Research.TryRead(id, out var state) && state.IsCompleted,
                    300 + 2 * definition.RequiredWork, id);
                var recorded = world.Research.CompletionLog.Single(c => c.ProjectId == id);
                Assert.That(world.Residents.GetRecentActivity(recorded.ResearcherId)
                    .Where(e => e.Description.Contains("연구 완료 · " + definition.Label + " 이용", StringComparison.Ordinal)).Sum(e => e.Count), Is.EqualTo(1));
            }

            void Until(Func<bool> ready, double gameBudget, string phase)
            {
                int ticks = (int)Math.Ceiling(gameBudget / .2);
                for (int i = 0; i < ticks && !ready(); i++)
                {
                    Assert.That(wall.Elapsed.TotalSeconds, Is.LessThan(180), "Whole verification wall budget: " + phase);
                    Assert.That(world.DemoEnded, Is.False, "Unexpected terminal outcome during " + phase);
                    world.Tick(.2, inputs);
                    if (i % 250 == 0)
                    {
                        string status = string.Join(" ", world.Research.Queue.Select(id => world.Research.TryRead(id, out var state)
                            ? $"{id} {state.Work}/{state.RequiredWork} {state.ResearcherId} active={state.IsActive} material={state.MaterialStationId}" : id));
                        report.WriteLine($"{phase} t={world.Facilities.SimulatedSeconds:0.0} {status}");
                        foreach (var worker in world.Construction.Workforce.WorkerSnapshots)
                            if (world.Residents.TryRead(worker.Id, out var resident))
                                report.WriteLine($"{worker.Id} {worker.Cell} {worker.Stage} {resident.ActivityId} {resident.Action} {resident.TargetId} care={resident.SelfCareStatus}");
                    }
                }
                report.WriteLine("CHECK " + phase + " game=" + world.Facilities.SimulatedSeconds);
                if (!ready())
                    foreach (var worker in world.Construction.Workforce.WorkerSnapshots)
                    {
                        world.Residents.TryRead(worker.Id, out var resident);
                        report.WriteLine("WAIT " + worker.Id + " cell=" + worker.Cell + " stage=" + worker.Stage + " action=" + resident.Action);
                    }
                if (!ready())
                {
                    foreach (string who in people)
                        foreach (var entry in world.Residents.GetRecentActivity(who))
                            report.WriteLine($"{who} {entry.Description} x{entry.Count}");
                    File.WriteAllText(EvidencePath("demo-plate-wait.json"), JsonUtility.ToJson(GridWorldPersistence.CaptureForSceneReload(world)));
                }
                Assert.That(ready(), Is.True, "Timed out: " + phase);
            }
            System.Collections.Generic.IEnumerable<CellCoord> NearbySurfaceCandidates()
            {
                for (int distance = 3; distance <= 30; distance++)
                    foreach (int sign in new[] { -1, 1 })
                        for (int y = world.Grid.Height - 1; y >= 0; --y)
                        {
                            var cell = new CellCoord(center.X + sign * distance, y);
                            if (!world.Grid.TryGetCell(cell, out var terrain) || terrain.Area == CellArea.Blocked) break;
                            if (world.Grid.TryGetCell(new CellCoord(cell.X, y - 1), out var below) && below.Area == CellArea.Blocked)
                                yield return cell;
                        }
            }
            void PlaceFixture(string id, string definition)
            {
                string last = "No placement candidate";
                var shape = world.Facilities.Definitions.Single(d => d.Id == definition).ShapeAt(0);
                foreach (var cell in NearbySurfaceCandidates())
                {
                    if (cell.X <= plot.X + smithShape.MaxX && cell.X + shape.MaxX >= plot.X &&
                        cell.Y <= plot.Y + smithShape.MaxY && cell.Y + shape.MaxY >= plot.Y) continue;
                    if (cell.X <= cutterPlot.X + cutterShape.MaxX && cell.X + shape.MaxX >= cutterPlot.X &&
                        cell.Y <= cutterPlot.Y + cutterShape.MaxY && cell.Y + shape.MaxY >= cutterPlot.Y) continue;
                    if (!world.Grid.CanPlace(new PlacementRequest(id, cell, shape), out _)) continue;
                    var ground = world.Construction.Ground;
                    while (!ground.AllowsPlacement(cell, shape))
                    {
                        // Harvesting a tree can expose a fresh stump on the same cell.
                        var blockers = Enumerable.Range(0, shape.Count).Select(i => shape.GetOffset(i))
                            .Select(offset => new CellCoord(cell.X + offset.X, cell.Y + offset.Y))
                            .Where(at => ground.TryReadNode(at, out _)).ToArray();
                        if (blockers.Length == 0 || blockers.Any(at => !world.Exploration.IsWorkAllowed(at) ||
                            !ground.TryReadNode(at, out var node) || node.ExcavatesTerrain || ground.OrderableHarvestUnits(at) != node.Units)) break;
                        foreach (var at in blockers)
                            Assert.That(ground.TryOrderHarvest(at, ground.OrderableHarvestUnits(at)), Is.True, id);
                        Until(() => blockers.All(at => !ground.TryReadNode(at, out var node) || node.OrderedUnits == 0),
                            300, "clear " + id + " at " + cell);
                    }
                    if (world.Facilities.TryPlaceForSetup(id, definition, cell, 0, out last))
                    {
                        report.WriteLine($"FIXTURE {id} at {cell}");
                        return;
                    }
                }
                Assert.Fail("Controlled life fixture " + definition + ": " + last);
            }
            int Count(string item)
            {
                int total = world.Facilities.Snapshots.Sum(f => f.Inventory.Count(item));
                total += world.Construction.SupplySnapshots.Where(s => s.IsStockpile).Sum(s => s.Inventory.Count(item));
                total += world.Construction.Workforce.WorkerSnapshots.Sum(w => w.Bag.Count(item));
                return total;
            }
            void RoundTrip(string label)
            {
                var tracked = recipe.Inputs.Select(r => r.item).Concat(new[] { plate }).Distinct().ToDictionary(item => item, Count);
                string json = JsonUtility.ToJson(GridWorldPersistence.CaptureForSceneReload(world));
                File.WriteAllText(EvidencePath("demo-plate-" + label + ".json"), json);
                Assert.That(GridWorldPersistence.TryRestoreForSceneReload(JsonUtility.FromJson<GridWorldSaveData>(json), world, out var restored, out var failure), Is.True, failure);
                world = restored;
                Assert.That(world.HasDemoGoal, Is.True);
                Assert.That(world.DemoCompletionProjectId, Is.EqualTo(medieval));
                foreach (var pair in tracked) Assert.That(Count(pair.Key), Is.EqualTo(pair.Value), "Restore stock conservation: " + label + "/" + pair.Key);
                report.WriteLine("PASS JSON restore " + label);
            }
        }
    }
}
