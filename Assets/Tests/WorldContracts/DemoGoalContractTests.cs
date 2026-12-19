using System;
using System.Linq;
using DungeonStory.World.Content;
using DungeonStory.World.Environment;
using DungeonStory.World.Industry;
using DungeonStory.World.Persistence;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace DungeonStory.Tests.WorldContracts
{
    public static class DemoGoalContractTests
    {
        private const string Core = "contract-demo-core", CoreDefinition = "dungeon-stone";
        private const string TargetStage = "stage:medieval", CompletionProject = "research:core-medieval";
        private const string Ordinary = "ordinary-store", OrdinaryDefinition = "demo-start-storage";
        private static readonly CellCoord CoreCell = new(3, 0);
        private static readonly EnvironmentStepInputs Air = new(20, 70);

        public static void Run()
        {
            InvalidGoalBindingLeavesTheWorldUnboundAndValidBindingIsSingleUse();
            RequiredCoreCannotBeRemovedOrReplacedWhileAnOrdinaryFacilityCan();
            SceneReloadRebindsTheGoalAndPreservesDamagedCoreStock();
            RestoredZeroHealthCoreLosesAndCannotAdvanceOrOverwriteASave();
            AnUnboundSceneDoesNotAcquireDemoRulesFromOrdinaryCoreState();
            InvalidSavedHealthRejectsTheCandidateAndPreservesTheLiveGoal();
            RaidDestroysTheLastCoreHealthAndStopsTheTick();
        }

        [Test]
        public static void InvalidGoalBindingLeavesTheWorldUnboundAndValidBindingIsSingleUse()
        {
            var world = Create();
            PlaceOrdinary(world);
            Assert.Throws<InvalidOperationException>(() => world.ConfigureDemoGoal("missing-core", CoreDefinition, TargetStage));
            Assert.Throws<InvalidOperationException>(() => world.ConfigureDemoGoal(Core, OrdinaryDefinition, TargetStage));
            Assert.Throws<InvalidOperationException>(() => world.ConfigureDemoGoal(Ordinary, OrdinaryDefinition, TargetStage));
            Assert.Throws<InvalidOperationException>(() => world.ConfigureDemoGoal(Core, CoreDefinition, "stage:missing"));
            Assert.That(world.HasDemoGoal, Is.False);
            Assert.That(world.DemoCompletionProjectId, Is.Null);
            Assert.That(world.Facilities.CanRemove(Core, out var reason), Is.True, reason);

            Bind(world);
            Assert.That(world.HasDemoGoal, Is.True);
            Assert.That(world.DemoCompletionProjectId, Is.EqualTo(CompletionProject));
            Assert.That(world.DemoEnded, Is.False);
            Assert.That(world.DemoWon, Is.False);
            Assert.That(world.DemoLost, Is.False);
            Assert.Throws<InvalidOperationException>(() => world.ConfigureDemoGoal(Core, CoreDefinition, TargetStage));
            Assert.That(world.DemoCompletionProjectId, Is.EqualTo(CompletionProject));
        }

        [Test]
        public static void RequiredCoreCannotBeRemovedOrReplacedWhileAnOrdinaryFacilityCan()
        {
            var world = Create();
            PlaceOrdinary(world);
            Bind(world);
            var before = ReadCore(world);
            long revision = world.Grid.Revision;
            Assert.That(before.Inventory.CountedTotal, Is.Zero, "The rejection must come from the required placement, not stored goods.");
            Assert.That(world.Facilities.CanRemove(Core, out var protection), Is.False);
            Assert.That(protection, Is.Not.Null.And.Not.Empty);
            Assert.That(world.TryRemove(Core, out _, out var failure), Is.False);
            Assert.That(failure, Is.EqualTo(GridFailure.FacilityInUse));
            Assert.That(world.Construction.TryStart(Core, CoreDefinition, new CellCoord(8, 0), 0, out var reason), Is.False);
            Assert.That(reason, Is.EqualTo(protection));
            Assert.That(world.Construction.TryRequestDemolition(Core, out reason), Is.False);
            Assert.That(reason, Is.EqualTo(protection));
            Assert.That(world.Construction.SiteSnapshots, Is.Empty);
            Assert.That(world.Grid.Revision, Is.EqualTo(revision));
            Assert.That(ReadCore(world).Cell, Is.EqualTo(CoreCell));
            Assert.That(ReadCore(world).CoreHealth, Is.EqualTo(before.CoreHealth));
            Assert.That(world.TryRemove(Ordinary, out _, out failure), Is.True, failure.ToString());
            Assert.That(world.Facilities.Contains(Ordinary), Is.False);
            Assert.That(world.Facilities.Contains(Core), Is.True);
        }

        [Test]
        public static void SceneReloadRebindsTheGoalAndPreservesDamagedCoreStock()
        {
            var source = Create();
            Assert.That(source.Facilities.TryDepositItem(Core, "wood", 3), Is.True);
            Assert.That(source.Facilities.TryDepositItem(Core, "stone", 2), Is.True);
            Bind(source);
            var saved = Save(source);
            // This fixture exercises a valid damaged checkpoint; live combat is verified separately.
            saved.industry.facilities.Single(row => row.id == Core).coreHealth = 17;
            var loaded = Restore(saved, source);
            Assert.That(loaded.HasDemoGoal, Is.True);
            Assert.That(loaded.DemoCompletionProjectId, Is.EqualTo(CompletionProject));
            Assert.That(loaded.DemoEnded, Is.False);
            var core = ReadCore(loaded);
            Assert.That(core.CoreHealth, Is.EqualTo(17));
            Assert.That(core.Inventory.Count("wood"), Is.EqualTo(3));
            Assert.That(core.Inventory.Count("stone"), Is.EqualTo(2));
            Assert.That(loaded.TryRemove(Core, out _, out _), Is.False);
            Assert.That(ReadCore(source).CoreHealth, Is.EqualTo(ReadCore(source).Definition.CoreCapacity));
            loaded = Restore(Save(loaded), loaded);
            Assert.That(ReadCore(loaded).CoreHealth, Is.EqualTo(17));
            Assert.That(ReadCore(loaded).Inventory.Count("wood"), Is.EqualTo(3));
            Assert.That(ReadCore(loaded).Inventory.Count("stone"), Is.EqualTo(2));
            Assert.That(loaded.HasDemoGoal, Is.True);
        }

        [Test]
        public static void RestoredZeroHealthCoreLosesAndCannotAdvanceOrOverwriteASave()
        {
            var source = Create();
            Assert.That(source.Facilities.TryDepositItem(Core, "wood", 3), Is.True);
            Bind(source);
            var saved = Save(source);
            saved.industry.facilities.Single(row => row.id == Core).coreHealth = 0;
            var loaded = Restore(saved, source);
            Assert.That(loaded.HasDemoGoal, Is.True);
            Assert.That(loaded.DemoLost, Is.True);
            Assert.That(loaded.DemoEnded, Is.True);
            Assert.That(loaded.DemoWon, Is.False);
            double seconds = loaded.Facilities.SimulatedSeconds;
            loaded.Tick(1, Air);
            loaded.AdvanceFrame(1, Air);
            Assert.That(loaded.Facilities.SimulatedSeconds, Is.EqualTo(seconds));
            Assert.That(ReadCore(loaded).CoreHealth, Is.Zero);
            Assert.That(ReadCore(loaded).Inventory.Count("wood"), Is.EqualTo(3));
            Assert.Throws<InvalidOperationException>(() => GridWorldPersistence.Capture(loaded));
            var cell = new CellCoord(15, 0);
            Assert.That(loaded.Construction.TryAddSupply("after-defeat", cell, 32, out _), Is.False);
            Assert.That(source.Construction.TryAddSupply("still-running", cell, 32, out var reason), Is.True, reason);
            Assert.That(source.DemoEnded, Is.False, "Restoring a candidate must not terminate the source world.");
        }

        [Test]
        public static void AnUnboundSceneDoesNotAcquireDemoRulesFromOrdinaryCoreState()
        {
            var source = Create();
            var saved = Save(source);
            saved.industry.facilities.Single(row => row.id == Core).coreHealth = 0;
            var loaded = Restore(saved, source);
            Assert.That(loaded.HasDemoGoal, Is.False);
            Assert.That(loaded.DemoCompletionProjectId, Is.Null);
            Assert.That(loaded.DemoEnded, Is.False);
            Assert.That(loaded.DemoLost, Is.False);
            double seconds = loaded.Facilities.SimulatedSeconds;
            loaded.Tick(1, Air);
            Assert.That(loaded.Facilities.SimulatedSeconds, Is.GreaterThan(seconds));
            Assert.That(loaded.TryRemove(Core, out _, out var failure), Is.True, failure.ToString());
        }

        [Test]
        public static void InvalidSavedHealthRejectsTheCandidateAndPreservesTheLiveGoal()
        {
            var source = Create();
            Assert.That(source.Facilities.TryDepositItem(Core, "wood", 3), Is.True);
            Bind(source);
            var saved = Save(source);
            saved.industry.facilities.Single(row => row.id == Core).coreHealth = ReadCore(source).Definition.CoreCapacity + 1;
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved, source, out var rejected, out var reason), Is.False);
            Assert.That(rejected, Is.Null);
            Assert.That(reason, Is.Not.Null.And.Not.Empty);
            Assert.That(source.HasDemoGoal, Is.True);
            Assert.That(source.DemoEnded, Is.False);
            Assert.That(ReadCore(source).CoreHealth, Is.EqualTo(ReadCore(source).Definition.CoreCapacity));
            Assert.That(ReadCore(source).Inventory.Count("wood"), Is.EqualTo(3));
            Assert.That(source.TryRemove(Core, out _, out _), Is.False);
        }

        [Test]
        public static void RaidDestroysTheLastCoreHealthAndStopsTheTick()
        {
            var world = Create();
            Bind(world);
            var saved = Save(world);
            saved.industry.facilities.Single(row => row.id == Core).coreHealth = 1;
            world = Restore(saved, world);
            Assert.That(world.DemoEnded, Is.False);
            Assert.That(world.Defense.TryAnnounceRaid("core-siege", Core, out var raid), Is.True);
            Assert.That(world.Defense.TrySendRaider(raid, "combat-invader:formation-0", new CellCoord(0, 0)), Is.True);
            world.Tick(60, Air);
            Assert.That(world.Defense.DestroyedCores, Is.EqualTo(1));
            Assert.That(world.DemoLost, Is.True);
            Assert.That(world.Facilities.SimulatedSeconds, Is.LessThan(60));
        }

        private static GridWorld Create()
        {
            var catalog = AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>("Assets/Settings/World/Demo/DemoCatalog.asset");
            Assert.That(catalog, Is.Not.Null);
            var world = catalog.CreateWorld(24, 6, new CellData(TerrainKind.Ground, CellArea.Interior),
                naturalEnvironment: new NaturalEnvironmentSetup(new DungeonStory.World.Liquids.LiquidDefinition("water", 100, 20, .1), null, null, null));
            Assert.That(world.Research.FindStage(TargetStage), Is.Not.Null, "Install the authored demo goal content before running this batch.");
            Assert.That(world.Facilities.TryPlaceForSetup(Core, CoreDefinition, CoreCell, 0, out var reason), Is.True, reason);
            return world;
        }
        private static void Bind(GridWorld world) => world.ConfigureDemoGoal(Core, CoreDefinition, TargetStage);
        private static void PlaceOrdinary(GridWorld world) => Assert.That(
            world.Facilities.TryPlaceForSetup(Ordinary, OrdinaryDefinition, new CellCoord(15, 0), 0, out var reason), Is.True, reason);
        private static FacilitySnapshot ReadCore(GridWorld world)
        { Assert.That(world.Facilities.TryGetSnapshot(Core, out var core), Is.True); return core; }
        private static GridWorldSaveData Save(GridWorld world) => JsonUtility.FromJson<GridWorldSaveData>(
            JsonUtility.ToJson(GridWorldPersistence.CaptureForSceneReload(world)));
        private static GridWorld Restore(GridWorldSaveData saved, GridWorld scene)
        {
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved, scene, out var loaded, out var reason), Is.True, reason);
            return loaded;
        }
    }
}
