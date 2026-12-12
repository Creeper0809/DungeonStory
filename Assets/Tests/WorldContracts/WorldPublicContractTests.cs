using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using DungeonStory.World.Construction;
using DungeonStory.World.Content;
using DungeonStory.World.Environment;
using DungeonStory.World.Industry;
using DungeonStory.World.Persistence;
using DungeonStory.World.Presentation;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace DungeonStory.Tests.WorldContracts
{
    [TestFixture]
    public sealed class WorldPublicContractTests
    {
        private static readonly EnvironmentStepInputs Ambient = new EnvironmentStepInputs(20, 70);
        [Test]
        public static void InitialCellLayoutOwnsInputAndSurvivesRestore()
        {
            var inside = new CellData(TerrainKind.Ground, CellArea.Interior);
            var outside = new CellData(TerrainKind.ShallowWater, CellArea.Exterior);
            var cells = new[] { inside, outside };
            var world = new GridWorld(2, 1, inside, initialCells: cells);
            cells[1] = inside;
            Assert.That(world.Grid.TryGetCell(new CellCoord(1, 0), out var actual) && actual.Area == outside.Area && actual.Terrain == outside.Terrain, Is.True);
            var saved = GridWorldPersistence.Capture(world);
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved, world, out var loaded, out var failure), Is.True, failure);
            Assert.That(loaded.Grid.TryGetCell(new CellCoord(1, 0), out actual) && actual.Area == outside.Area && actual.Terrain == outside.Terrain, Is.True);
            Assert.Throws<ArgumentException>(() => new GridWorld(2, 1, inside, initialCells: new[] { outside }));
            Assert.Throws<ArgumentException>(() => new GridWorld(1, 1, inside, initialCells: new[] { new CellData((TerrainKind)255, CellArea.Interior) }));
        }
        private static CellCoord At(int x) => new CellCoord(x, 0);
        private static GridWorld World(int width = 12) =>
            ContractFacilityContent.CreateWorld(width);

        private static void Until(GridWorld world, Func<bool> done, string message)
        {
            for (int i = 0; i < 1200 && !done(); i++) world.Tick(.1, Ambient);
            Assert.That(done(), Is.True, message);
        }

        private static void Start(GridWorld world, string id, string definition, int cell)
        {
            Assert.That(world.Construction.TryStart(id, definition, At(cell), 0, out var error), Is.True, error);
        }

        private static void AddDepot(GridWorld world, int wood, int stone, int workerCell, int capacity = 4)
        {
            var c = world.Construction;
            Assert.That(c.TryAddSupply("depot", At(1), 64, out var error), Is.True, error);
            if (wood > 0) Assert.That(c.TryDepositSupply("depot", "wood", wood), Is.True);
            if (stone > 0) Assert.That(c.TryDepositSupply("depot", "stone", stone), Is.True);
            Assert.That(c.Workforce.TryAdd("resident", At(workerCell), capacity), Is.True);
        }

        private static FacilitySnapshot Facility(GridWorld world, string id)
        {
            Assert.That(world.Facilities.TryGetSnapshot(id, out var snapshot), Is.True, id);
            return snapshot;
        }

        private static void Reject(GridWorldSaveData save, GridWorld definitions)
        {
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(save, definitions, out var candidate, out var error), Is.False);
            Assert.That(candidate, Is.Null);
            Assert.That(error, Is.Not.Null.And.Not.Empty);
        }

        // SO definitions are supplied by the source world; the save owns only mutable state.
        private static GridWorld Restore(GridWorldSaveData save, GridWorld definitions)
        {
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(save, definitions, out var world, out var error), Is.True, error);
            return world;
        }

        [Test]
        public static void CommissionedWarehouseTracksOneReservedStockThroughBothCommands()
        {
            var world = World();
            var c = world.Construction;
            var f = world.Facilities;
            AddDepot(world, 4, 2, 3);
            Start(world, "store", "warehouse", 2);
            Until(world, () => f.TryGetSnapshot("store", out _), "Resident never built warehouse");
            Assert.That(c.Workforce.SetPaused("resident", true), Is.True);
            Assert.That(c.Workforce.TryAdd("carrier", At(11), 4), Is.True);
            Assert.That(f.TryDepositItem("store", "wood", 6), Is.True);
            var before = Facility(world, "store").Inventory;
            Start(world, "table", "table", 9);
            Until(world, () => Facility(world, "store").Inventory.Available("wood") == 2, "Missing pickup reservation");
            var reserved = c.SupplySnapshots.Single(s => s.Id == "store").Inventory;
            Assert.That(reserved.Count("wood"), Is.EqualTo(6));
            long stockRevision = f.StockAndSeatingRevision;
            Assert.That(f.TryWithdrawItem("store", "wood", 3), Is.False);
            Assert.That(c.TryWithdrawSupply("store", "wood", 3), Is.False);
            Assert.That(f.StockAndSeatingRevision, Is.EqualTo(stockRevision));
            Assert.That(c.TryWithdrawSupply("store", "wood", 2), Is.True);
            Assert.That(f.StockAndSeatingRevision, Is.GreaterThan(stockRevision));
            var after = Facility(world, "store").Inventory;
            Assert.That(after.Total, Is.EqualTo(4));
            Assert.That(after.Available("wood"), Is.Zero);
            Until(world, () => f.TryGetSnapshot("table", out _), "Reserved wood never reached the table");
            Assert.That(Facility(world, "store").Inventory.Total, Is.Zero);
            Assert.That(before.Count("wood"), Is.EqualTo(6));
            Assert.That(before.Available("wood"), Is.EqualTo(6));
            Assert.That(reserved.Available("wood"), Is.EqualTo(2));
        }

        [Test]
        public static void SiteNotificationsFollowCommitAndReentrantRemovalInFifoOrder()
        {
            var world = World();
            var order = new List<string>();
            bool placed = false, removed = false, removalAccepted = false;
            world.Changed += change =>
            {
                order.Add("A " + change.Kind);
                bool footprint = world.Grid.TryGetPlacement(change.Placement.Id, out _);
                bool registered = world.Construction.SiteSnapshots.Any(s => s.Id == change.Placement.Id);
                if (change.Kind == GridChangeKind.Placement)
                {
                    placed = footprint && registered;
                    removalAccepted = world.TryRemove(change.Placement.Id, out _, out _);
                }
                if (change.Kind == GridChangeKind.Removal) removed = !footprint && !registered;
            };
            world.Changed += change => order.Add("B " + change.Kind);
            Start(world, "site", "table", 5);
            Assert.That(order, Is.EqualTo(new[] { "A Placement", "B Placement", "A Removal", "B Removal" }));
            Assert.That(placed && removalAccepted && removed, Is.True);
            Assert.That(world.Grid.TryGetPlacement("site", out _), Is.False);
            Assert.That(world.Construction.SiteSnapshots, Is.Empty);
        }

        [Test]
        public static void ThrowingSubscriberLeavesCommittedSiteAndDeliversToNextSubscriber()
        {
            var world = World();
            int calls = 0;
            world.Changed += _ => throw new InvalidOperationException("WorldContracts observer failure");
            world.Changed += _ => calls++;
            LogAssert.Expect(LogType.Exception, new Regex("WorldContracts observer failure"));
            Start(world, "site", "table", 5);
            Assert.That(calls, Is.EqualTo(1));
            Assert.That(world.Grid.TryGetPlacement("site", out _), Is.True);
            Assert.That(world.Construction.SiteSnapshots.Single().Id, Is.EqualTo("site"));
        }

        [Test]
        public static void DefinitionQueriesProtectMaterialAndGasIdentities()
        {
            var ingredients = new[] { new ConstructionMaterial("wood", 4) };
            var skills = new[] { "carpentry" };
            var builder = new BuilderQualifications(skills);
            var stage = new ConstructionStage("frame", 2, ingredients, skills);
            var spec = new BuildSpecification(new[] { stage });
            ingredients[0] = new ConstructionMaterial("stone", 1);
            skills[0] = "smithing";
            TryWriteFirst(spec.Items, "stone");
            TryWriteFirst(stage.Items, "stone");
            TryWriteFirst(stage.RequiredSkills, "smithing");
            TryWriteFirst(builder.Ids, "smithing");
            Assert.That(spec.Items.Single(), Is.EqualTo("wood"));
            Assert.That(spec.Quantity(spec.Items[0]), Is.EqualTo(4));
            Assert.That(spec.StageAt(0).Items.Single(), Is.EqualTo("wood"));
            Assert.That(spec.StageAt(0).RequiredSkills.Single(), Is.EqualTo("carpentry"));
            Assert.That(builder.Ids.Single(), Is.EqualTo("carpentry"));
            Assert.That(builder.Includes("carpentry"), Is.True);

            var catalog = AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>("Assets/Settings/World/SandboxContent/WorldCatalog.asset");
            Assert.That(catalog, Is.Not.Null);
            var world = catalog.CreateWorld(6, 1, new CellData(TerrainKind.Ground, CellArea.Interior));
            var kiln = world.Facilities.Definitions.Single(d => d.Id == "smelting-kiln");
            foreach (var rows in new[] { kiln.RecipeInputs, kiln.RecipeOutputs })
            {
                Assert.That(rows, Is.Not.Empty);
                var first = rows[0];
                TryWriteFirst(rows, new ConstructionMaterial("contract:replacement", 99));
                Assert.That(rows[0].item, Is.EqualTo(first.item));
                Assert.That(rows[0].units, Is.EqualTo(first.units));
            }

            var outside = new[] { new OutdoorGas(EnvironmentChannels.Smoke, 12) };
            var inputs = new EnvironmentStepInputs(20, 70, outdoorGases: outside);
            var replacement = new OutdoorGas(EnvironmentChannels.ToxicGas, 80);
            outside[0] = replacement;
            TryWriteFirst(inputs.OutdoorGases, replacement);
            var revised = inputs.WithSources(new[] { new EnvironmentSource(At(1), EnvironmentChannels.Light, 5) });
            TryWriteFirst(revised.OutdoorGases, replacement);
            Assert.That(inputs.OutdoorGases.Single().Channel, Is.EqualTo(EnvironmentChannels.Smoke));
            Assert.That(revised.OutdoorGases.Single().Concentration, Is.EqualTo(12));

            var gases = world.Environment.GasDefinitions;
            var original = gases[0];
            TryWriteFirst(gases, new GasDefinition("contract.gas", .25f, 1));
            Assert.That(world.Environment.GasDefinitions[0], Is.SameAs(original));
            Assert.That(world.Environment.TryGetChannel(original.Channel, out var channel), Is.True);
            Assert.That(channel.Id, Is.EqualTo(original.Channel));
        }

        private static void TryWriteFirst<T>(IReadOnlyList<T> view, T replacement)
        {
            if (view is IList<T> generic)
                try { generic[0] = replacement; } catch (NotSupportedException) { }
            if ((view as ICollection)?.SyncRoot is IList root)
                try { root[0] = replacement; } catch (NotSupportedException) { }
        }

        private sealed class ProbeModule : IEnvironmentModule, IEnvironmentCheckpoint
        {
            public string Id => "contract.probe";
            public IReadOnlyList<EnvironmentChannelDefinition> Channels { get; }
            public double StepSeconds { get; }
            public int Calls { get; private set; }
            public ProbeModule(double interval, params EnvironmentChannelDefinition[] channels)
            { StepSeconds = interval; Channels = channels; }
            public BoundaryImpact TopologyDependencies => BoundaryImpact.None;
            public long GetChannelRevision(string channel) => 0;
            public void ValidateSource(EnvironmentSource source) { }
            public void Accumulate(double seconds, EnvironmentStepInputs inputs) => Calls++;
            public void Step(double seconds) => Calls++;
            public void TopologyChanged(GridChange change, RoomChange roomChange) { }
            public bool TrySample(string channel, CellCoord cell, out float value) { value = 0; return true; }
            public string CaptureCheckpoint() => Calls.ToString(System.Globalization.CultureInfo.InvariantCulture);
            public void RestoreCheckpoint(string payload) => Calls = int.Parse(payload, System.Globalization.CultureInfo.InvariantCulture);
        }

        [Test]
        public static void EnvironmentRegistrationPreservesEachWorldOnConflict()
        {
            var first = World();
            var second = World();
            var channel = new EnvironmentChannelDefinition("contract.sample", "Sample", "", 0, 1);
            var probe = new ProbeModule(1, channel);
            var e = second.Environment;
            var before = e.ChannelDefinitions.Select(c => c.Id).ToArray();
            var revision = e.Revision;
            Assert.Throws<ArgumentException>(() => second.RegisterEnvironmentModule(new ProbeModule(1, channel, EnvironmentChannelDefinition.Temperature)));
            first.RegisterEnvironmentModule(probe);
            Assert.Throws<ArgumentException>(() => second.RegisterEnvironmentModule(probe));
            Assert.That(e.Revision, Is.EqualTo(revision));
            Assert.That(e.ChannelDefinitions.Select(c => c.Id), Is.EqualTo(before));
            Assert.That(e.TryGetChannel(channel.Id, out _), Is.False);
            second.RegisterEnvironmentModule(new ProbeModule(1, channel));
            Assert.That(e.TryGetChannel(channel.Id, out _), Is.True);
        }

        [Test]
        public static void SceneRestoreRequiresFactoriesForEveryLiveModule()
        {
            var live = World();
            var oldSave = GridWorldPersistence.CaptureForSceneReload(live);
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(oldSave, live, out _, out var error), Is.True, error);
            var channel = new EnvironmentChannelDefinition("contract.extra", "Extra", "", 0, 1);
            live.RegisterEnvironmentModule(new ProbeModule(1, channel));
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(oldSave, live, out var candidate, out error), Is.False);
            Assert.That(candidate, Is.Null);
            Assert.That(error, Does.Contain("creation function"));
            Assert.That(live.Environment.TryGetChannel(channel.Id, out _), Is.True);
        }

        [Test]
        public static void ModuleFactoriesRecreateIndependentStateAcrossSceneLoads()
        {
            var channel = new EnvironmentChannelDefinition("contract.reload", "Reload", "", 0, 1);
            var modules = new List<ProbeModule>();
            var world = World();
            world.RegisterEnvironmentModule(context =>
            {
                Assert.That(context.Grid.Width, Is.EqualTo(world.Grid.Width));
                Assert.That(context.Rooms.TryGetRoom(default, out _), Is.True);
                Assert.That(context.Fields.TryGetValue(EnvironmentChannels.Temperature, default, out _), Is.True);
                var module = new ProbeModule(1, channel);
                modules.Add(module);
                return module;
            });
            world.Tick(1, Ambient);
            var first = GridWorldPersistence.CaptureForSceneReload(world);
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(first, world, out var loaded, out var reason), Is.True, reason);
            Assert.That(modules.Count, Is.EqualTo(2));
            Assert.That(modules[1].Calls, Is.EqualTo(modules[0].Calls));
            loaded.Tick(1, Ambient);
            Assert.That(modules[1].Calls, Is.GreaterThan(modules[0].Calls));
            var second = GridWorldPersistence.CaptureForSceneReload(loaded);
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(second, loaded, out _, out reason), Is.True, reason);
            Assert.That(modules[2].Calls, Is.EqualTo(modules[1].Calls));
            second.construction = null;
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(second, loaded, out var rejected, out reason), Is.False);
            Assert.That(rejected, Is.Null);
            Assert.That(loaded.Environment.TryGetChannel(channel.Id, out _), Is.True);
        }

        [Test]
        public static void OversizedUtf8SavePreservesPreviousFile()
        {
            string path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), Guid.NewGuid() + ".grid.gz");
            try
            {
                var save = new GridSandboxSaveData { version = 2, world = GridWorldPersistence.Capture(World()), speed = 3 };
                GridSandboxSaveFile.Write(path, save);
                save.gasChannel = new string('가', 64 * 1024 * 1024 / 3 + 1);
                Assert.Throws<System.IO.InvalidDataException>(() => GridSandboxSaveFile.Write(path, save));
                var previous = GridSandboxSaveFile.Read(path);
                Assert.That(previous.speed, Is.EqualTo(3));
                Assert.That(previous.gasChannel, Is.Null.Or.Empty);
            }
            finally { System.IO.File.Delete(path); }
        }

        [TestCase(double.Epsilon, 1d)]
        [TestCase(1d, double.MaxValue)]
        public static void UnrepresentableEnvironmentStepRejectsBeforeAnyModuleRuns(double interval, double elapsed)
        {
            var world = World();
            var probe = new ProbeModule(interval, new EnvironmentChannelDefinition("contract.sample", "Sample", "", 0, 1));
            world.RegisterEnvironmentModule(probe);
            var revision = world.Environment.Revision;
            var gasRevision = world.Environment.GetChannelRevision(EnvironmentChannels.Smoke);
            Assert.Throws<ArgumentOutOfRangeException>(() => world.Tick(elapsed, Ambient));
            Assert.That(probe.Calls, Is.Zero);
            Assert.That(world.Environment.Revision, Is.EqualTo(revision));
            Assert.That(world.Environment.GetChannelRevision(EnvironmentChannels.Smoke), Is.EqualTo(gasRevision));
            Assert.That(world.Environment.IsFaulted, Is.False);
        }

        [Test]
        public static void CancelledStockSurvivesRestoreAndCannotAliasAnotherPlacement()
        {
            var world = World();
            AddDepot(world, 2, 0, 3, 2);
            var footprint = new Footprint(new[] { At(0) }, OccupancyLayer.FloorOverlay);
            Assert.That(world.TryPlace(new PlacementRequest("marker", At(10), footprint), out _, out _), Is.True);
            Start(world, "site", "table", 8);
            Until(world, () => world.Construction.SiteSnapshots.Single().Delivered.Count("wood") == 2, "Resident never delivered wood");
            Assert.That(world.Construction.TryCancel("site", out var error), Is.True, error);
            var save = GridWorldPersistence.Capture(world);
            var restored = Restore(save, world).Construction.SiteSnapshots.Single();
            Assert.That(restored.IsCancelled, Is.True);
            Assert.That(restored.Delivered.Count("wood"), Is.EqualTo(2));
            foreach (string taken in new[] { "depot", "marker" })
            {
                save.construction.sites.Single().id = taken;
                Reject(save, world);
            }
        }

        [Test]
        public static void BuildingAssignmentRequiresDeliveredMaterials()
        {
            var world = World();
            Start(world, "site", "table", 8);
            Assert.That(world.Construction.Workforce.TryAdd("builder", At(2), 4), Is.True);
            var save = GridWorldPersistence.Capture(world);
            Restore(save, world);
            var worker = save.construction.workers.Single();
            worker.stage = (int)ConstructionWorkerStage.Building;
            worker.site = "site";
            Reject(save, world);
        }

        [Test]
        public static void LoadedCarrierChoosesAnEntranceThatCanReachItsSite()
        {
            var world = World(14);
            var c = world.Construction;
            Assert.That(c.TryAddSupply("store", At(5), 8, out var error), Is.True, error);
            Assert.That(c.TryDepositSupply("store", "wood", 4), Is.True);
            AddForkAtDepot(world);
            Start(world, "site", "table", 10);
            Assert.That(c.Workforce.TryAdd("carrier", At(13), 4), Is.True);
            world.Tick(.1, Ambient);
            var worker = c.Workforce.WorkerSnapshots.Single();
            Assert.That(worker.Stage, Is.EqualTo(ConstructionWorkerStage.ToSupply));
            Assert.That(worker.NextCell, Is.EqualTo(At(6)));
            var resumed = Restore(GridWorldPersistence.Capture(world), world);
            Until(resumed, () => resumed.Facilities.TryGetSnapshot("site", out _),
                "Loaded carrier took the one-way exit on the wrong side of its supply");
            Assert.That(resumed.Construction.SupplySnapshots.Single().Inventory.Total, Is.Zero);
            Assert.That(resumed.Construction.Workforce.WorkerSnapshots.Single().Bag.Total, Is.Zero);
        }

        private static void AddForkAtDepot(GridWorld world)
        {
            var blocker = new Footprint(new[] { At(0) }, OccupancyLayer.Utility, blocksMovement: true);
            Assert.That(world.TryPlace(new PlacementRequest("shelf", At(5), blocker), out _, out _), Is.True);
            Assert.That(world.TryChangeBoundary(new BoundaryCoord(12, 0, BoundaryAxis.Vertical),
                new CellBoundary(BoundaryKind.Wall), out _, out _), Is.True);
            foreach (int end in new[] { 4, 6 })
            {
                var link = new DungeonStory.World.Navigation.TraversalLink("exit-" + end, At(13), At(end),
                    DungeonStory.World.Navigation.TraversalKind.Portal, end == 4 ? 50 : 100, false);
                Assert.That(world.TryAddTraversalLink(link, out _), Is.True);
            }
        }

        [Test]
        public static void LoadedRecoveryWorkerChoosesAnExitBackToStorage()
        {
            var world = World(14);
            var c = world.Construction;
            Assert.That(c.TryAddSupply("store", At(10), 8, out _), Is.True);
            Assert.That(c.TryDepositSupply("store", "wood", 2), Is.True);
            Start(world, "site", "table", 5);
            AddForkAtDepot(world);
            Assert.That(c.Workforce.TryAdd("builder", At(9), 4), Is.True);
            Until(world, () => c.SiteSnapshots.Single().Delivered.Count("wood") == 2, "Partial delivery failed");
            Assert.That(c.Workforce.SetPaused("builder", true), Is.True);
            Assert.That(c.TryCancel("site", out _), Is.True);
            Assert.That(c.Workforce.TryAdd("recovery", At(13), 4), Is.True);
            world.Tick(.1, Ambient);
            Assert.That(c.Workforce.TryReadWorker("recovery", out var worker), Is.True);
            Assert.That(worker.Stage, Is.EqualTo(ConstructionWorkerStage.ToRecovery));
            Assert.That(worker.NextCell, Is.EqualTo(At(6)));
            var restored = Restore(GridWorldPersistence.Capture(world), world);
            Until(restored, () => restored.Construction.SupplySnapshots.Single().Inventory.Count("wood") == 2,
                "Recovered wood did not reach storage through the one-way exit");
            Assert.That(restored.Construction.SiteSnapshots, Is.Empty);
            Assert.That(restored.Construction.Workforce.WorkerSnapshots.Sum(w => w.Bag.Total), Is.Zero);
        }

        [Test]
        public static void DemolishedReturnDestinationReleasesItsAssignmentBeforeSaving()
        {
            var world = World(14);
            var c = world.Construction;
            AddDepot(world, 4, 0, 3);
            Start(world, "site", "table", 12);
            Until(world, () => c.Workforce.WorkerSnapshots.Single().Cell.X >= 7 &&
                c.Workforce.WorkerSnapshots.Single().Bag.Count("wood") == 4, "Worker did not leave with cargo");
            Assert.That(c.TryCancel("site", out _), Is.True);
            world.Tick(.1, Ambient);
            Assert.That(c.Workforce.WorkerSnapshots.Single().SourceId, Is.EqualTo("depot"));
            var moving = c.Workforce.WorkerSnapshots.Single();
            Assert.That(world.TryRemove("depot", out _, out _), Is.True);
            var worker = c.Workforce.WorkerSnapshots.Single();
            Assert.That(worker.SourceId, Is.Null);
            // Releasing a destination must preserve the physical stride already in progress.
            Assert.That(worker.Cell, Is.EqualTo(moving.Cell));
            Assert.That(worker.NextCell, Is.EqualTo(moving.NextCell));
            Assert.That(worker.Bag.Count("wood"), Is.EqualTo(4));
            var restored = Restore(GridWorldPersistence.Capture(world), world);
            Assert.That(restored.Construction.TryAddSupply("replacement", At(4), 8, out _), Is.True);
            Until(restored, () => restored.Construction.SupplySnapshots.Single().Inventory.Count("wood") == 4,
                "Carried stock did not reach the replacement supply");
            Assert.That(restored.Construction.Workforce.WorkerSnapshots.Single().Bag.Total, Is.Zero);
        }

        [Test]
        public static void PausingAtDoorNotificationStopsTheCurrentStep()
        {
            var world = World();
            AddDepot(world, 4, 0, 8);
            var c = world.Construction;
            var edge = new BoundaryCoord(5, 0, BoundaryAxis.Vertical);
            Assert.That(world.TryChangeBoundary(edge, new CellBoundary(BoundaryKind.ClosedDoor), out _, out _), Is.True);
            Start(world, "site", "table", 10);
            CellCoord? stoppedAt = null;
            world.Changed += change =>
            {
                // Only the first opening is this test's pause request. Auto-closing doors may reopen later.
                if (stoppedAt.HasValue || change.Kind != GridChangeKind.Boundary || world.Grid.GetBoundary(edge).Kind != BoundaryKind.OpenDoor) return;
                stoppedAt = c.Workforce.WorkerSnapshots.Single().Cell;
                c.Workforce.SetPaused("resident", true);
            };
            Until(world, () => stoppedAt.HasValue, "Carrier never opened the door");
            var paused = c.Workforce.WorkerSnapshots.Single();
            Assert.That(paused.Paused, Is.True);
            Assert.That(paused.Cell, Is.EqualTo(stoppedAt.Value));
            Assert.That(c.SupplySnapshots.Single().Inventory.Available("wood"), Is.EqualTo(4));
            Assert.That(c.Workforce.SetPaused("resident", false), Is.True);
            Until(world, () => world.Facilities.TryGetSnapshot("site", out _), "Unpaused carrier never completed construction");
        }

        private static GridWorld BuildTransport(bool sortAndEject)
        {
            var world = World();
            AddDepot(world, 12, 12, 5);
            Start(world, "belt", "belt", 3);
            Start(world, "bin", "warehouse", 4);
            if (sortAndEject)
            {
                Start(world, "sorter", "belt-sorter", 6);
                Start(world, "ejector", "ejector", 7);
            }
            Until(world, () => world.Construction.SiteSnapshots.Count == 0, "Transport construction did not finish");
            return world;
        }

        [Test]
        public static void ReplacedCargoTraversesFullBeltAfterDestinationUnblocks()
        {
            var world = BuildTransport(false);
            var f = world.Facilities;
            int capacity = Facility(world, "bin").Inventory.Capacity;
            Assert.That(f.TryDepositItem("bin", "wood", capacity), Is.True);
            Assert.That(f.TryDepositItem("belt", "ore", 1), Is.True);
            Until(world, () => Facility(world, "belt").Credit == 1, "Blocked belt never reached its destination");
            Assert.That(f.TryWithdrawItem("belt", "ore", 1), Is.True);
            Assert.That(f.TryDepositItem("belt", "stone", 1), Is.True);
            Assert.That(f.TryWithdrawItem("bin", "wood", 1), Is.True);
            var replaced = Facility(world, "belt");
            Assert.That(replaced.Credit, Is.Zero);
            Assert.That(replaced.ClaimId, Is.Null);
            world.Tick(.1, Ambient);
            Assert.That(Facility(world, "bin").Inventory.Count("stone"), Is.Zero);
            Until(world, () => Facility(world, "bin").Inventory.Count("stone") == 1, "New cargo never arrived");
            Assert.That(Facility(world, "belt").Inventory.Total, Is.Zero);
        }

        [Test]
        public static void RestoreChecksTransportRolesAndRetainsSettingsForMissingEjectorDestination()
        {
            var world = BuildTransport(true);
            Assert.That(world.Facilities.ConfigureFilter("sorter", "#food"), Is.True);
            Assert.That(world.Facilities.ConfigureEjector("ejector", "bin", "ore", 4, 1.75f), Is.True);
            var ejector = Facility(Restore(GridWorldPersistence.Capture(world), world), "ejector");
            Assert.That(ejector.Rate, Is.EqualTo(1.75f));
            Assert.That(ejector.DestinationId, Is.EqualTo("bin"));
            void Corrupt(string id, Action<SavedFacility> edit)
            {
                var save = GridWorldPersistence.Capture(world);
                edit(save.industry.facilities.Single(f => f.id == id));
                Reject(save, world);
            }
            Corrupt("belt", f => f.rate = 200);
            Corrupt("bin", f => f.claim = "bin");
            Corrupt("sorter", f => f.filter = " ");
            Assert.That(world.TryRemove("bin", out _, out _), Is.True);
            var restored = Restore(GridWorldPersistence.Capture(world), world);
            Assert.That(restored.Facilities.TryGetSnapshot("bin", out _), Is.False);
            Assert.That(Facility(restored, "ejector").DestinationId, Is.EqualTo(Facility(world, "ejector").DestinationId));
        }

        internal static void CheckHostInputs(GridWorldBehaviour host)
        {
            var world = host.World;
            var mapping = host.Coordinates;
            var previous = host.EnvironmentInputs;
            var valid = new EnvironmentSource(At(1), EnvironmentChannels.Smoke, 1);
            var inputs = new EnvironmentStepInputs(20, 70, new[] { valid });
            bool enabled = host.enabled;
            try
            {
                host.SetEnvironmentInputs(inputs);
                foreach (var invalid in new[] { new EnvironmentSource(At(0), "contract.unknown", 1),
                    new EnvironmentSource(At(world.Grid.Width), EnvironmentChannels.Smoke, 1) })
                {
                    var batch = new EnvironmentStepInputs(19, 65, new[] { valid, invalid });
                    Assert.That(() => host.SetEnvironmentInputs(batch), Throws.InstanceOf<ArgumentException>());
                    Assert.That(host.EnvironmentInputs, Is.SameAs(inputs));
                }
                Assert.That(() => host.ReplaceWorld(World(1), mapping), Throws.InstanceOf<ArgumentException>());
                Assert.That(host.World, Is.SameAs(world));
                Assert.That(host.Coordinates, Is.SameAs(mapping));
                Assert.That(host.EnvironmentInputs, Is.SameAs(inputs));
                Assert.That(host.enabled, Is.EqualTo(enabled));
                Assert.DoesNotThrow(() => world.Tick(.1, host.EnvironmentInputs));
            }
            finally { host.SetEnvironmentInputs(previous); }
        }

        // Called with the actual sandbox host by the project's isolated Play verification.
        // The deliberate exception test runs under NUnit, where LogAssert consumes the expected exception.
        public static void VerifyInPlay(GridWorldBehaviour host)
        {
            CommissionedWarehouseTracksOneReservedStockThroughBothCommands();
            SiteNotificationsFollowCommitAndReentrantRemovalInFifoOrder();
            CheckHostInputs(host);
            DefinitionQueriesProtectMaterialAndGasIdentities();
            EnvironmentRegistrationPreservesEachWorldOnConflict();
            SceneRestoreRequiresFactoriesForEveryLiveModule();
            ModuleFactoriesRecreateIndependentStateAcrossSceneLoads();
            UnrepresentableEnvironmentStepRejectsBeforeAnyModuleRuns(double.Epsilon, 1);
            UnrepresentableEnvironmentStepRejectsBeforeAnyModuleRuns(1, double.MaxValue);
            CancelledStockSurvivesRestoreAndCannotAliasAnotherPlacement();
            BuildingAssignmentRequiresDeliveredMaterials();
            LoadedCarrierChoosesAnEntranceThatCanReachItsSite();
            LoadedRecoveryWorkerChoosesAnExitBackToStorage();
            DemolishedReturnDestinationReleasesItsAssignmentBeforeSaving();
            PausingAtDoorNotificationStopsTheCurrentStep();
            ReplacedCargoTraversesFullBeltAfterDestinationUnblocks();
            RestoreChecksTransportRolesAndRetainsSettingsForMissingEjectorDestination();
        }
    }

    [TestFixture]
    public sealed class GridHostPublicContractTests
    {
        [UnitySetUp]
        public IEnumerator EnterSandbox()
        {
            yield return new EnterPlayMode();
            const string path = "Assets/Scenes/GridSandbox.unity";
            var scene = SceneManager.GetSceneByPath(path);
            if (!scene.IsValid() || !scene.isLoaded)
                yield return EditorSceneManager.LoadSceneAsyncInPlayMode(path, new LoadSceneParameters(LoadSceneMode.Single));
        }

        [Test]
        public void BoundSceneRejectsInvalidBulkInputsAndIncompatibleReplacement()
        {
            var host = UnityEngine.Object.FindFirstObjectByType<GridWorldBehaviour>();
            Assert.That(host, Is.Not.Null);
            WorldPublicContractTests.CheckHostInputs(host);
        }

        [UnityTearDown]
        public IEnumerator ExitSandbox() { yield return new ExitPlayMode(); }
    }
}
