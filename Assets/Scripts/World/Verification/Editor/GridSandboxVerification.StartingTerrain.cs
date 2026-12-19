using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DungeonStory.World.Construction;
using DungeonStory.World.Contracts.Tests;
using DungeonStory.World.Navigation;
using DungeonStory.World.Spatial;
using DungeonStory.World.Exploration;
using DungeonStory.World.Persistence;
using DungeonStory.World.Presentation;
using DungeonStory.World.Runtime;
using DungeonStory.World.TerrainGeneration;
using NUnit.Framework;
using UnityEditor;

namespace DungeonStory.World.Editor
{
    public static partial class GridSandboxVerification
    {
        public static void VerifyStartingTerrain()
        {
            RequireBatch();
            using var report = new StreamWriter(EvidencePath("starting-terrain.txt")) { AutoFlush = true };
            bool failed = false;
            foreach (var fixture in new[] { typeof(DemoStartingTerrainTests), typeof(TerrainStartLandContractTests),
                typeof(TerrainGenerationContractTests), typeof(DungeonStory.Tests.WorldContracts.ResourceGenerationContractTests),
                typeof(DungeonStory.Tests.WorldContracts.UndergroundHarvestContractTests) })
                foreach (string line in RunContractFixture(fixture))
                {
                    failed |= !line.StartsWith("PASS ", StringComparison.Ordinal);
                    report.WriteLine(line);
                }
            DungeonStory.Tests.WorldContracts.BoundaryConstructionTests.Verify();
            report.WriteLine("PASS boundary planning, delivery, completion, cancellation and refund");
            DungeonStory.Tests.ExplorationContracts.LocalExplorationContractTests.RunLiquidDiscoveryContracts();
            report.WriteLine("PASS liquid discovery, observation, persistence and legacy notification contracts");
            foreach (var line in GenerationSelectionVerification.Verify()) report.WriteLine(line);
            foreach (var line in GenerationSelectionVerification.VerifyMapSizeOptions()) report.WriteLine(line);
            foreach (var (seed, size) in new[] { (61429, new LocalMapSize(128, 24)),
                (73911, new LocalMapSize(192, 48)), (1217, new LocalMapSize(256, 72)) })
            {
                var world = GenerationSelectionVerification.Create(seed, size);
                VerifyStartingResources(world);
                VerifyInitialDiscoveries(world);
                VerifyResidentBlocksFloor(world);
                report.WriteLine($"PASS occupied floor rejected without changing the world, seed {seed}");
                var checkpoint = GridWorldPersistence.CaptureForSceneReload(world);
                Assert.That(GridWorldPersistence.TryRestoreForSceneReload(checkpoint, world, out var restored, out var failure), Is.True, failure);
                VerifyStartingResources(restored);
                VerifyInitialDiscoveries(restored);
                CollectionAssert.AreEqual(world.NaturalResourceSites.Select(s => s.Cell), restored.NaturalResourceSites.Select(s => s.Cell));
                report.WriteLine($"PASS demo seed {seed}, {size.Width}x{size.UndergroundDepth}, shore, pump, cave, ore and restore");
            }
            Assert.That(failed, Is.False, "See starting-terrain.txt.");
            RunAutonomousRaidTrial(AssetDatabase.LoadAssetAtPath<DemoScenarioSO>("Assets/Settings/World/Demo/DemoScenario.asset"));
        }

        private static void VerifyInitialDiscoveries(GridWorld world)
        {
            var cards = new List<DiscoverySnapshot>();
            world.Exploration.CopyDiscoveries(cards);
            Assert.That(cards.Any(d => !d.IsDismissed && d.NotificationSent), Is.False,
                "Initial water and visible entrances must not generate discovery cards.");
        }

        private static void VerifyResidentBlocksFloor(GridWorld world)
        {
            var resident = world.Construction.Workforce.WorkerSnapshots.First(w => w.ExternalDispatch && world.Residents.TryRead(w.Id, out _));
            var edge = new BoundaryCoord(resident.Cell.X, resident.Cell.Y + 1, BoundaryAxis.Horizontal);
            var before = world.Grid.GetBoundary(edge);
            Assert.That(before.IsSolid, Is.False);
            Assert.That(world.TryChangeBoundary(edge, new CellBoundary(BoundaryKind.Floor), out _, out var reason), Is.False);
            Assert.That(reason, Is.EqualTo(GridFailure.Occupied), "A resident with routine-managed work still occupies the full body height.");
            Assert.That(world.Grid.GetBoundary(edge), Is.EqualTo(before));
        }

        private static GridWorld VerifyStartingOreMining(GridWorld world)
        {
            using var report = new StreamWriter(EvidencePath("starting-ore-mining.txt")) { AutoFlush = true };
            report.WriteLine("Scene-reload JSON copy; only the existing residents and the public excavation-plan command are used. No terrain, stock, needs, research or worker assignments are injected.");
            double originalSeconds = world.Facilities.SimulatedSeconds;
            int originalOre = OreTotal(world);
            string inputJson = UnityEngine.JsonUtility.ToJson(GridWorldPersistence.CaptureForSceneReload(world));
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(UnityEngine.JsonUtility.FromJson<GridWorldSaveData>(inputJson), world,
                out var trial, out var failure), Is.True, failure);
            Assert.That(ReferenceEquals(trial, world), Is.False);
            var extractor = trial.Facilities.Definitions.Single(d => d.Id == "demo-site-extractor");
            var permanent = FirstStartingSite(trial, extractor.Extraction.SiteDefinition);
            var target = permanent.Cell;
            var ground = trial.Construction.Ground;
            Assert.That(ground.TryReadNode(target, out var node), Is.True, "The actual entrance resource site needs its finite excavation node.");
            Assert.That(node.DefinitionId, Is.EqualTo("demo-ore-vein"));
            Assert.That(node.Item, Is.EqualTo("ore"));
            Assert.That(node.ExcavatesTerrain, Is.True);
            Assert.That(node.Units, Is.EqualTo(2));
            Assert.That(trial.Grid.TryGetCell(target, out var beforeCell) && beforeCell.Area == CellArea.Blocked, Is.True);
            Assert.That(ground.NodeSnapshots.Any(n => n.Item == "ore" && n.OrderedUnits > 0), Is.False,
                "The isolated trial must begin without another ore order that could obscure the exact yield.");
            var people = trial.Construction.Workforce.WorkerSnapshots.Where(w => trial.Residents.TryRead(w.Id, out _)).Select(w => w.Id).ToHashSet();
            Assert.That(people.Count, Is.EqualTo(3), "Use the actual three starting Demo residents.");
            int beforeOre = OreTotal(trial);
            Assert.That(beforeOre, Is.EqualTo(originalOre), "The initial JSON copy must preserve existing ore quantities.");
            int permanentCount = trial.NaturalResourceSites.Count;
            var inputs = host.EnvironmentInputs;
            report.WriteLine($"INPUT target={target}; definition={node.DefinitionId}; item={node.Item}; units={node.Units}; beforeOre={beforeOre}; permanentSite={permanent.Id}; known={trial.Exploration.Read(target)}; workAllowed={trial.Exploration.IsWorkAllowed(target)}; people={string.Join(",", people)}");
            Assert.That(ground.TryRequestExcavationPlan(target), Is.True, "Request excavation through the same coordinate command used by player orders.");
            var miners = new HashSet<string>(StringComparer.Ordinal);
            double started = trial.Facilities.SimulatedSeconds;
            int ticks = 0;
            for (; ticks < 1200 && ground.TryReadNode(target, out _); ticks++)
            {
                Assert.That(trial.DemoEnded, Is.False, "Unexpected terminal outcome during the resident mining trial.");
                foreach (var worker in trial.Construction.Workforce.WorkerSnapshots)
                    if (people.Contains(worker.Id) && worker.Stage == ConstructionWorkerStage.Harvesting && worker.GroundPickupCell == target)
                        miners.Add(worker.Id);
                trial.Tick(.1, inputs);
                foreach (var worker in trial.Construction.Workforce.WorkerSnapshots)
                    if (people.Contains(worker.Id) && worker.Stage == ConstructionWorkerStage.Harvesting && worker.GroundPickupCell == target)
                        miners.Add(worker.Id);
                if (ticks % 50 != 0) continue;
                bool remains = ground.TryReadNode(target, out var current);
                report.WriteLine($"PROGRESS game={trial.Facilities.SimulatedSeconds - started:F1}; node={remains}; ordered={(remains ? current.OrderedUnits : 0)}; ore={OreTotal(trial)}; pending={ground.PendingExcavationPlans.Contains(target)}; known={trial.Exploration.Read(target)}; workAllowed={trial.Exploration.IsWorkAllowed(target)}");
                foreach (var worker in trial.Construction.Workforce.WorkerSnapshots.Where(w => people.Contains(w.Id)))
                {
                    trial.Residents.TryRead(worker.Id, out var resident);
                    report.WriteLine($"RESIDENT {worker.Id} cell={worker.Cell} stage={worker.Stage} targetCell={worker.GroundPickupCell} item={worker.Item} activity={resident.ActivityId} action={resident.Action} target={resident.TargetId} care={resident.SelfCareStatus}");
                }
            }
            if (ground.TryReadNode(target, out _))
                File.WriteAllText(EvidencePath("starting-ore-mining-timeout.json"), UnityEngine.JsonUtility.ToJson(GridWorldPersistence.CaptureForSceneReload(trial), true));
            Assert.That(ground.TryReadNode(target, out _), Is.False, "The existing residents did not mine the entrance ore in 120 game seconds; see starting-ore-mining.txt and starting-ore-mining-timeout.json.");
            string completedJson = UnityEngine.JsonUtility.ToJson(GridWorldPersistence.CaptureForSceneReload(trial), true);
            File.WriteAllText(EvidencePath("starting-ore-mining-complete.json"), completedJson);
            Assert.That(miners.Count, Is.GreaterThan(0), "Observe an original resident harvesting this exact node before completion.");
            Assert.That(OreTotal(trial), Is.EqualTo(beforeOre + node.Units), "Finite mining must produce exactly one two-ore yield across piles, bags and storage.");
            AssertOpened(trial);
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(UnityEngine.JsonUtility.FromJson<GridWorldSaveData>(completedJson), trial,
                out var restored, out failure), Is.True, failure);
            Assert.That(trial.Environment.Query.TryGetValue(DungeonStory.World.Environment.EnvironmentChannels.Light, target, out var minedLight), Is.True);
            Assert.That(restored.Environment.Query.TryGetValue(DungeonStory.World.Environment.EnvironmentChannels.Light, target, out var restoredLight), Is.True);
            Assert.That(restoredLight, Is.EqualTo(minedLight).Within(.001f), "Paused mining restore must reconstruct lighting without another game tick.");
            Assert.That(restored.Exploration.Read(target), Is.EqualTo(trial.Exploration.Read(target)), "Paused restore must not turn the lit mined face into remembered darkness.");
            // The elapsed work counter is session-local. Calendar time and the fractional
            // step are the two persisted clocks and must not advance during light reconstruction.
            Assert.That(GridWorldPersistence.CaptureForSceneReload(restored).calendar.elapsedSeconds,
                Is.EqualTo(GridWorldPersistence.CaptureForSceneReload(trial).calendar.elapsedSeconds).Within(1e-8));
            Assert.That(restored.Facilities.SecondsSinceLastStep, Is.EqualTo(trial.Facilities.SecondsSinceLastStep).Within(1e-8));
            report.WriteLine($"PASS paused lighting restore target={target}; before={minedLight:F3}; after={restoredLight:F3}; knowledge={restored.Exploration.Read(target)}; no extra tick");
            AssertOpened(restored);
            Assert.That(OreTotal(restored), Is.EqualTo(beforeOre + node.Units), "JSON restoration must neither lose nor repeat the mined yield.");
            Assert.That(world.Facilities.SimulatedSeconds, Is.EqualTo(originalSeconds));
            Assert.That(OreTotal(world), Is.EqualTo(originalOre));
            Assert.That(world.Construction.Ground.TryReadNode(target, out var originalNode) && originalNode.Units == node.Units, Is.True);
            Assert.That(world.Grid.TryGetCell(target, out var originalCell) && originalCell.Area == CellArea.Blocked, Is.True);
            report.WriteLine($"PASS target={target}; miners={string.Join(",", miners)}; yield={node.Units}; totalOre={OreTotal(restored)}; elapsed={trial.Facilities.SimulatedSeconds - started:F1}; ticks={ticks}; node removed; cell excavated; permanent site retained; completed JSON restored; original world unchanged.");
            return restored;

            int OreTotal(GridWorld value) => value.Construction.Ground.PileSnapshots.Sum(p => p.Inventory.Count("ore")) +
                value.Construction.Workforce.WorkerSnapshots.Sum(w => w.Bag.Count("ore")) +
                value.Construction.SupplySnapshots.Sum(s => s.Inventory.Count("ore")) +
                value.Facilities.Snapshots.Sum(f => f.Inventory.Count("ore")) +
                value.Construction.SiteSnapshots.Sum(s => s.Delivered.Count("ore"));
            void AssertOpened(GridWorld value)
            {
                Assert.That(value.Construction.Ground.TryReadNode(target, out _), Is.False);
                Assert.That(value.Grid.TryGetCell(target, out var opened) && opened.Area != CellArea.Blocked && opened.IsExcavated, Is.True);
                Assert.That(value.Construction.Ground.PendingExcavationPlans.Contains(target), Is.False);
                Assert.That(value.NaturalResourceSites.Count, Is.EqualTo(permanentCount));
                var site = value.NaturalResourceSites.Single(s => s.Id == permanent.Id);
                Assert.That(site.Cell, Is.EqualTo(target)); Assert.That(site.DefinitionId, Is.EqualTo(permanent.DefinitionId));
                Assert.That(site.ResourceKind, Is.EqualTo(permanent.ResourceKind));
            }
        }

        private static GridWorld VerifyStartingLakeBridge(GridWorld world, CellCoord firstWater, HashSet<CellCoord> lake)
        {
            using var report = new StreamWriter(EvidencePath("starting-lake-bridge.txt")) { AutoFlush = true };
            report.WriteLine("Demo residents gather stone and build a stone-floor bridge on a scene-reload copy. No materials or terrain modifications are injected.");
            double originalSeconds = world.Facilities.SimulatedSeconds;
            long originalWater = world.Liquids.TotalUnits;
            var saved = GridWorldPersistence.CaptureForSceneReload(world);
            string json = UnityEngine.JsonUtility.ToJson(saved);
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(UnityEngine.JsonUtility.FromJson<GridWorldSaveData>(json), world,
                out var trial, out var failure), Is.True, failure);
            Assert.That(ReferenceEquals(trial, world), Is.False);
            Assert.That(trial.Liquids.TotalUnits, Is.EqualTo(originalWater), "Trial restore must preserve actual water.");
            var inputs = host.EnvironmentInputs;
            var people = trial.Construction.Workforce.WorkerSnapshots.Where(w => trial.Residents.TryRead(w.Id, out _)).Select(w => w.Id).ToArray();
            Assert.That(people.Length, Is.EqualTo(3), "Use the original three Demo residents.");
            var core = trial.Facilities.Snapshots.Single(f => f.Definition.CoreCapacity > 0);
            var floor = trial.Construction.BoundaryDefinitions.Single(d => d.Id == "boundary:stone-floor");
            CollectionAssert.AreEquivalent(new[] { "stone" }, floor.Construction.Items);
            int stonePerCell = floor.Construction.Quantity("stone");
            Assert.That(stonePerCell, Is.GreaterThan(0));
            Assert.That(trial.Liquids.UnitsAt(firstWater), Is.GreaterThan(0));
            int left = lake.Min(c => c.X), right = lake.Max(c => c.X), deckY = lake.Max(c => c.Y) + 1;
            Assert.That(right - left + 1, Is.GreaterThan(1), "The representative trial needs an actual lake span.");
            Assert.That(lake.Any(c => trial.Liquids.DepthAt(c) >= .65f), Is.True, "Use the actual deep first lake.");
            var near = At(core.Cell.X < left ? left - 1 : right + 1, deckY);
            var far = At(core.Cell.X < left ? right + 1 : left - 1, deckY);
            var walking = new TraversalPolicy(canSwim: false, standingHeightCells: 2).ForResident(people[0]);
            Assert.That(trial.Navigation.CanOccupy(near, walking), Is.True, "Near shore must support an ordinary resident: " + near);
            Assert.That(trial.Navigation.CanOccupy(far, walking), Is.True, "Far shore must support an ordinary resident: " + far);
            var person = trial.Construction.Workforce.WorkerSnapshots.Single(w => w.Id == people[0]);
            Assert.That(trial.Navigation.FindPath(person.Cell, near, walking).Status, Is.EqualTo(PathStatus.Success), "The existing resident must reach the first bank.");
            var beforeRoute = trial.Navigation.FindPath(near, far, walking);
            Assert.That(beforeRoute.Status, Is.Not.EqualTo(PathStatus.Success), "The representative lake must block non-swimming crossing before construction.");
            var edits = new List<BoundaryEdit>();
            var horizontal = BoundaryAxis.Horizontal;
            var floorKind = BoundaryKind.Floor;
            for (int x = left; x <= right; x++)
            {
                var stand = At(x, deckY);
                Assert.That(trial.Liquids.UnitsAt(stand), Is.Zero, "The proposed deck must be above the actual water: " + stand);
                Assert.That(trial.Exploration.IsWorkAllowed(stand), Is.True, "Do not reveal or authorize hidden construction cells for this trial: " + stand);
                var edge = new BoundaryCoord(x, deckY, horizontal);
                Assert.That(trial.Grid.GetBoundary(edge).Kind, Is.Not.EqualTo(floorKind), "No prebuilt floor may substitute for actual construction.");
                edits.Add(new BoundaryEdit(edge, new CellBoundary(floorKind)));
            }
            int required = checked(edits.Count * stonePerCell);
            int Stock() => trial.Facilities.TryGetSnapshot(core.Id, out var depot) ? depot.Inventory.Count("stone") : 0;
            int needed = required - Stock();
            report.WriteLine($"INPUT lake={firstWater}; span={left}..{right}; deckY={deckY}; near={near}; far={far}; residents={string.Join(",", people)}; beforePath={beforeRoute.Status}; required={required}; existingStone={Stock()}");
            Assert.That(trial.Facilities.TryRequestStock(core.Id, "stone", required), Is.True);
            var ground = trial.Construction.Ground;
            foreach (var node in ground.NodeSnapshots.Where(n => n.Item == "stone" && !n.ExcavatesTerrain)
                         .OrderBy(n => Math.Abs(n.Cell.X - core.Cell.X)))
            {
                if (needed <= 0) break;
                var area = ((WorkArea)node.Cell).WithBodyHeightSideApproaches();
                if (!trial.Navigation.TryFindNearestPosition(person.Cell, walking,
                    cell => area.CanInteract(trial.Navigation, walking, cell), out _)) continue;
                int units = Math.Min(needed, node.Units - node.OrderedUnits);
                if (units <= 0) continue;
                Assert.That(ground.TryOrderHarvest(node.Cell, units), Is.True);
                report.WriteLine($"HARVEST requested={units} at {node.Cell}");
                needed -= units;
            }
            Assert.That(needed, Is.LessThanOrEqualTo(0), "Not enough accessible stone before building the bridge.");
            for (int tick = 0; tick < 600 && Stock() < required; tick++) trial.Tick(.2, inputs);
            report.WriteLine($"HARVEST stored={Stock()}; gameSeconds={trial.Facilities.SimulatedSeconds - originalSeconds:F1}");
            Assert.That(Stock(), Is.GreaterThanOrEqualTo(required), "The residents did not retrieve the requested stone.");
            long waterBeforePlan = trial.Liquids.TotalUnits, lakeBefore = lake.Sum(c => (long)trial.Liquids.UnitsAt(c));
            Assert.That(trial.Construction.TryPlanBoundaries(floor.Id, edits, out failure), Is.True, failure);
            Assert.That(trial.Liquids.TotalUnits, Is.EqualTo(waterBeforePlan), "Planning a bridge must not displace or delete water.");
            Assert.That(Completed(), Is.Zero, "Planning must not commit any floor immediately.");
            foreach (var edit in edits) Assert.That(trial.Construction.TryGetBoundarySite(edit.Edge, out _), Is.True);
            bool delivered = false, worked = false;
            double started = trial.Facilities.SimulatedSeconds;
            for (int tick = 0; tick < 600 && Completed() != edits.Count; tick++)
            {
                Assert.That(trial.DemoEnded, Is.False, "Unexpected terminal outcome during resident bridge construction.");
                trial.Tick(.2, inputs);
                var sites = trial.Construction.SiteSnapshots.Where(s => s.Boundary.HasValue &&
                    s.Boundary.Value.Axis == horizontal && s.Boundary.Value.Y == deckY && s.Boundary.Value.X >= left && s.Boundary.Value.X <= right).ToArray();
                delivered |= sites.Any(s => s.Delivered.Count("stone") > 0);
                worked |= sites.Any(s => s.WorkDone > 0);
                if (tick % 25 == 0)
                {
                    report.WriteLine($"PROGRESS game={trial.Facilities.SimulatedSeconds - started:F1}; completed={Completed()}/{edits.Count}; sites=" +
                        string.Join(";", sites.Select(s => $"{s.Id} stone={s.Delivered.Count("stone")} work={s.WorkDone:F2}/{s.WorkRequired:F2}")));
                    foreach (var worker in trial.Construction.Workforce.WorkerSnapshots.Where(w => people.Contains(w.Id)))
                    {
                        trial.Residents.TryRead(worker.Id, out var resident);
                        report.WriteLine($"RESIDENT {worker.Id} {worker.Cell} {worker.Stage} {resident.ActivityId} {resident.Action} {resident.TargetId} care={resident.SelfCareStatus}");
                    }
                }
            }
            report.WriteLine($"RESULT completed={Completed()}/{edits.Count}; deliveredObserved={delivered}; workObserved={worked}; gameSeconds={trial.Facilities.SimulatedSeconds - started:F1}; waterBefore={waterBeforePlan}; waterAfter={trial.Liquids.TotalUnits}; lakeBefore={lakeBefore}; originalLakeCellsAfter={lake.Sum(c => (long)trial.Liquids.UnitsAt(c))}; natural weather, intake and flow remain active");
            File.WriteAllText(EvidencePath("starting-lake-bridge-trial.json"),
                UnityEngine.JsonUtility.ToJson(GridWorldPersistence.CaptureForSceneReload(trial)));
            Assert.That(Completed(), Is.EqualTo(edits.Count), "Actual residents did not finish the bridge in 120 game seconds; see starting-lake-bridge.txt.");
            Assert.That(delivered && worked, Is.True, "Observe physical stone delivery and actual construction progress.");
            Assert.That(trial.Liquids.TotalUnits, Is.GreaterThan(0));
            Assert.That(lake.Sum(c => (long)trial.Liquids.UnitsAt(c)), Is.GreaterThan(0), "Completed bridge must retain the lake underneath.");
            foreach (var edit in edits) Assert.That(trial.Construction.TryGetBoundarySite(edit.Edge, out _), Is.False);
            var afterRoute = trial.Navigation.FindPath(near, far, walking);
            Assert.That(afterRoute.Status, Is.EqualTo(PathStatus.Success), "An ordinary non-swimming resident must cross to the opposite bank after actual construction.");
            Assert.That(afterRoute.Steps.Any(step => step.To.Y == deckY && step.To.X >= left && step.To.X <= right), Is.True, "The walking path must use the completed bridge.");
            Assert.That(world.Facilities.SimulatedSeconds, Is.EqualTo(originalSeconds), "The original world must not advance.");
            Assert.That(world.Liquids.TotalUnits, Is.EqualTo(originalWater), "The original lake must remain unchanged.");
            report.WriteLine($"PASS actual resident-built {edits.Count}-cell stone-floor bridge; before={beforeRoute.Status}; after={afterRoute.Status}; routeSteps={afterRoute.Steps.Count}; original world unchanged");

            return trial;

            CellCoord At(int x, int y) => new(x, y);
            int Completed() => edits.Count(e => trial.Grid.GetBoundary(e.Edge).Kind == floorKind);
        }
    }
}
