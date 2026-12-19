using DungeonStory.World.Construction;
using DungeonStory.World.Content;
using DungeonStory.World.Persistence;
using DungeonStory.World.Environment;
using DungeonStory.World.Navigation;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEditor;

namespace DungeonStory.Tests.WorldContracts
{
    public sealed class PendingExcavationPlanContractTests
    {
        [Test]
        public void HarvestPreviewCountsOnlyNewOutputAcrossPartialOrdersAndCancellation()
        {
            var ground = ContractFacilityContent.CreateWorld(8).Construction.Ground;
            var cell = new CellCoord(4, 0);
            Assert.That(ground.OrderableHarvestUnits(cell), Is.Zero);
            Assert.That(ground.TryDefineHarvest("test:tree", "wood", 3, 7), Is.True);
            Assert.That(ground.TryAddNode(cell, "test:tree", 11), Is.True);
            Assert.That(ground.OrderableHarvestUnits(cell), Is.EqualTo(11));
            Assert.That(ground.TryOrderHarvest(cell, 4), Is.True);
            long before = ground.Revision;
            int remaining = ground.OrderableHarvestUnits(cell);
            Assert.That(remaining, Is.EqualTo(7));
            Assert.That(ground.TryOrderHarvest(cell, remaining + 1), Is.False);
            Assert.That(ground.Revision, Is.EqualTo(before));
            Assert.That(ground.TryOrderHarvest(cell, remaining), Is.True);
            Assert.That(ground.OrderableHarvestUnits(cell), Is.Zero);
            Assert.That(ground.TryCancelHarvest(cell), Is.True);
            Assert.That(ground.OrderableHarvestUnits(cell), Is.EqualTo(11));
        }

        [Test]
        public void HuntPreviewFollowsOrdersAndHabitatWithoutConsumingTheTarget()
        {
            var catalog = AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>("Assets/Settings/World/Demo/DemoCatalog.asset");
            var world = catalog.CreateWorld(8, 3, new CellData(TerrainKind.Ground, CellArea.Interior),
                naturalEnvironment: new NaturalEnvironmentSetup(new DungeonStory.World.Liquids.LiquidDefinition("water", 100, 20, .1), null, null, null));
            var ground = world.Construction.Ground;
            var cell = new CellCoord(4, 1);
            Assert.That(ground.TryAddNode(cell, "surface:rabbit", 1), Is.True);
            Assert.That(ground.TryReadWildlifeAt(cell, out var rabbit), Is.True);
            Assert.That(ground.HuntOrderBlockReason(cell), Does.Contain("보이지"));
            Assert.That(ground.TryOrderHunt(rabbit.Wildlife.Id), Is.False);
            var dry = new CellCoord(5, 1);
            var light = new float[world.Grid.CellCount];
            System.Array.Fill(light, 100f);
            world.Exploration.UpdateIllumination(light, 1f);
            Assert.That(world.Exploration.TrySetWorkAccess(new[] { cell }, false, out _), Is.True);
            Assert.That(ground.HuntOrderBlockReason(cell), Does.Contain("금지"));
            Assert.That(ground.TryOrderHunt(rabbit.Wildlife.Id), Is.False);
            world.Exploration.AllowInitialArea(new[] { cell, dry });
            long before = ground.Revision;
            Assert.That(ground.HuntOrderBlockReason(cell), Is.Empty);
            Assert.That(ground.Revision, Is.EqualTo(before));
            Assert.That(ground.TryOrderHunt(rabbit.Wildlife.Id), Is.True);
            Assert.That(ground.HuntOrderBlockReason(cell), Is.Not.Empty);
            Assert.That(ground.TryOrderHunt(rabbit.Wildlife.Id), Is.False);
            Assert.That(ground.TryCancelHunt(rabbit.Wildlife.Id), Is.True);
            Assert.That(ground.HuntOrderBlockReason(cell), Is.Empty);

            Assert.That(ground.TryAddNode(dry, "surface:river-fish", 1), Is.True);
            Assert.That(ground.TryReadWildlifeAt(dry, out var fish), Is.True);
            Assert.That(ground.HuntOrderBlockReason(dry), Does.Contain("물"));
            Assert.That(ground.TryOrderHunt(fish.Wildlife.Id), Is.False);
        }

        [Test]
        public void DryFishingSpotOffersNoHarvest()
        {
            var catalog = AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>("Assets/Settings/World/Demo/DemoCatalog.asset");
            var world = catalog.CreateWorld(8, 3, new CellData(TerrainKind.Ground, CellArea.Interior),
                naturalEnvironment: new NaturalEnvironmentSetup(new DungeonStory.World.Liquids.LiquidDefinition("water", 100, 20, .1), null, null, null));
            var ground = world.Construction.Ground;
            var cell = new CellCoord(4, 1);
            Assert.That(ground.TryAddNode(cell, "surface:fishing", 2), Is.True);
            Assert.That(ground.OrderableHarvestUnits(cell), Is.Zero);
            Assert.That(ground.TryOrderHarvest(cell, 2), Is.False);
            Assert.That(ground.CanCancelHarvest(cell), Is.False);
        }

        [Test]
        public void SiegeClaimProtectsAnExcavationFromPlayerCancellation()
        {
            var ground = ContractFacilityContent.CreateWorld(8, 3, new CellData(TerrainKind.Ground, CellArea.Blocked)).Construction.Ground;
            var cell = new CellCoord(4, 1);
            Assert.That(ground.TryDefineHarvest("test:rock", "stone", 2, 1, true), Is.True);
            Assert.That(ground.TryAddNode(cell, "test:rock", 2), Is.True);
            Assert.That(ground.OrderableHarvestUnits(cell), Is.EqualTo(2));
            Assert.That(ground.TryClaimSiegeExcavation(cell, "test:rock", "breach", "sapper"), Is.True);
            Assert.That(ground.OrderableHarvestUnits(cell), Is.Zero);
            Assert.That(ground.CanCancelHarvest(cell), Is.False);
            Assert.That(ground.TryCancelHarvest(cell), Is.False);
        }

        [Test]
        public void HiddenCoordinateIntentPersistsAndKnownEmptySpaceClearsWithoutYield()
        {
            var world = new GridWorld(8, 1, new CellData(TerrainKind.Ground, CellArea.Interior));
            var ground = world.Construction.Ground;
            var cell = new CellCoord(4, 0);
            bool known = false; int allowedReads = 0;
            ground.BindExcavationKnowledge(_ => known, _ => { allowedReads++; return true; });
            Assert.That(ground.TryRequestExcavationPlan(cell), Is.True);
            Assert.That(ground.TryRequestExcavationPlan(cell), Is.False);
            Assert.That(ground.TryRequestExcavationPlan(new CellCoord(-1, 0)), Is.False);
            ground.RefreshExcavationPlans();
            Assert.That(allowedReads, Is.Zero);
            Assert.That(ground.PendingExcavationPlans, Is.EqualTo(new[] { cell }));
            var saved = GridWorldPersistence.CaptureForSceneReload(world);
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved, world, out var restored, out var reason), Is.True, reason);
            Assert.That(restored.Construction.Ground.PendingExcavationPlans, Is.EqualTo(new[] { cell }));
            Assert.That(restored.Construction.Ground.HasExcavationPlan(cell), Is.True);
            Assert.That(restored.Construction.Ground.TryCancelExcavationPlan(cell), Is.True);
            Assert.That(restored.Construction.Ground.HasExcavationPlan(cell), Is.False);
            Assert.That(restored.Construction.Ground.TryCancelExcavationPlan(cell), Is.False);
            known = true; ground.RefreshExcavationPlans();
            Assert.That(ground.PendingExcavationPlans, Is.Empty);
            Assert.That(ground.PileSnapshots, Is.Empty);
        }
        [TestCase(true, false)]
        [TestCase(false, true)]
        [TestCase(true, true)]
        [TestCase(false, false)]
        public void CancelHarvestClearsPendingAndManualIntentsTogether(bool pending, bool manual)
        {
            var world = ContractFacilityContent.CreateWorld(8);
            var ground = world.Construction.Ground;
            var cell = new CellCoord(4, 0);
            Assert.That(ground.TryAddNode(cell, "wood", 4), Is.True);
            if (pending) Assert.That(ground.TryRequestExcavationPlan(cell), Is.True);
            if (manual) Assert.That(ground.TryOrderHarvest(cell, 3), Is.True);
            long before = ground.Revision;
            Assert.That(ground.HasExcavationPlan(cell), Is.EqualTo(pending));
            Assert.That(ground.CanCancelHarvest(cell), Is.EqualTo(pending || manual));
            Assert.That(ground.Revision, Is.EqualTo(before));
            Assert.That(ground.TryCancelHarvest(cell), Is.EqualTo(pending || manual));
            Assert.That(ground.HasExcavationPlan(cell), Is.False);
            Assert.That(ground.CanCancelHarvest(cell), Is.False);
            Assert.That(ground.Revision, Is.EqualTo(before + (pending || manual ? 1 : 0)));
            Assert.That(ground.PendingExcavationPlans, Is.Empty);
            Assert.That(ground.TryReadNode(cell, out var node), Is.True);
            Assert.That(node.OrderedUnits, Is.Zero);
            Assert.That(node.Units, Is.EqualTo(4));
            Assert.That(ground.TryCancelHarvest(cell), Is.False);
        }

        [TestCase(true, false)]
        [TestCase(false, true)]
        [TestCase(true, true)]
        [TestCase(false, false)]
        public void CancellationFilterPreservesUnselectedOrdersOnTheSameCell(bool harvest, bool excavation)
        {
            var ground = ContractFacilityContent.CreateWorld(8).Construction.Ground;
            var cell = new CellCoord(4, 0);
            Assert.That(ground.TryAddNode(cell, "wood", 4), Is.True);
            Assert.That(ground.TryOrderHarvest(cell, 3), Is.True);
            Assert.That(ground.TryRequestExcavationPlan(cell), Is.True);

            long before = ground.Revision;
            Assert.That(ground.CanCancelHarvest(cell, harvest, excavation), Is.EqualTo(harvest || excavation));
            Assert.That(ground.TryCancelHarvest(cell, harvest, excavation), Is.EqualTo(harvest || excavation));
            Assert.That(ground.CanCancelHarvest(cell, harvest, excavation), Is.False);
            Assert.That(ground.TryCancelHarvest(cell, harvest, excavation), Is.False);
            Assert.That(ground.Revision, Is.EqualTo(before + (harvest || excavation ? 1 : 0)));
            Assert.That(ground.HasExcavationPlan(cell), Is.EqualTo(!excavation));
            Assert.That(ground.TryReadNode(cell, out var node), Is.True);
            Assert.That(node.OrderedUnits, Is.EqualTo(harvest ? 0 : 3));
        }

        [Test]
        public void PromotedExcavationRemainsCancellableAfterReloadWithoutPendingIntent()
        {
            var world = ContractFacilityContent.CreateWorld(8, 3, new CellData(TerrainKind.Ground, CellArea.Blocked));
            var ground = world.Construction.Ground;
            var cell = new CellCoord(4, 1);
            Assert.That(ground.TryDefineHarvest("test:excavation", "stone", 2, 1, true), Is.True);
            Assert.That(ground.TryAddNode(cell, "test:excavation", 2), Is.True);
            ground.BindExcavationKnowledge(_ => true, _ => true);
            Assert.That(ground.TryRequestExcavationPlan(cell), Is.True);
            ground.RefreshExcavationPlans();
            Assert.That(ground.PendingExcavationPlans, Is.Empty);
            Assert.That(ground.HasExcavationPlan(cell), Is.False);
            Assert.That(ground.OrderableHarvestUnits(cell), Is.Zero);
            Assert.That(ground.TryReadNode(cell, out var ordered) && ordered.OrderedUnits == 2, Is.True);
            var saved = GridWorldPersistence.CaptureForSceneReload(world);
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved, world, out var restored, out var reason), Is.True, reason);
            ground = restored.Construction.Ground;
            Assert.That(ground.CanCancelHarvest(cell), Is.True);
            Assert.That(ground.CanCancelHarvest(cell, true, false), Is.False);
            Assert.That(ground.TryCancelHarvest(cell, true, false), Is.False);
            Assert.That(ground.CanCancelHarvest(cell, false, true), Is.True);
            Assert.That(ground.TryCancelHarvest(cell), Is.True);
            Assert.That(ground.TryReadNode(cell, out var cancelled) && cancelled.Units == 2 && cancelled.OrderedUnits == 0, Is.True);
            Assert.That(ground.PileSnapshots, Is.Empty);
            Assert.That(ground.TryCancelHarvest(cell), Is.False);
            Assert.That(ground.TryOrderHarvest(cell, 2), Is.True);
            Assert.That(ground.TryCancelHarvest(cell, false, true), Is.True);
            Assert.That(ground.OrderableHarvestUnits(cell), Is.EqualTo(2));
        }

        [Test]
        public void CancelHarvestPreservesConstructionClearingDemand()
        {
            var world = ContractFacilityContent.CreateWorld(12);
            var ground = world.Construction.Ground;
            var cell = new CellCoord(4, 0);
            Assert.That(world.Facilities.TryDefineTable("test:clearing", 2, 8, 1,
                new[] { new ConstructionMaterial("wood", 4) }, false), Is.True);
            Assert.That(ground.TryAddNode(cell, "wood", 8), Is.True);
            Assert.That(ground.TryOrderHarvest(cell, 3), Is.True);
            Assert.That(ground.TryRequestExcavationPlan(cell), Is.True);
            Assert.That(world.Construction.TryStart("build", "test:clearing", cell, 0, out var reason), Is.True, reason);
            long before = ground.Revision;
            Assert.That(ground.TryCancelHarvest(cell), Is.True);
            Assert.That(ground.Revision, Is.EqualTo(before + 1));
            Assert.That(ground.PendingExcavationPlans, Is.Empty);
            Assert.That(ground.TryReadNode(cell, out var clearing) && clearing.OrderedUnits == 8, Is.True);
            Assert.That(ground.CanCancelHarvest(cell), Is.False);
            Assert.That(ground.OrderableHarvestUnits(cell), Is.Zero);
            Assert.That(ground.TryCancelHarvest(cell), Is.False);
            Assert.That(world.Construction.TryCancel("build", out reason), Is.True, reason);
            Assert.That(ground.OrderableHarvestUnits(cell), Is.EqualTo(8));
            Assert.That(ground.TryReadNode(cell, out var cancelled) && cancelled.OrderedUnits == 0 && cancelled.Units == 8, Is.True);
        }
        [TestCase(false)]
        [TestCase(true)]
        public void DiagonalExcavationNeedsClearHandPassageButNotIntermediateBodyHeadroom(bool wall)
        {
            var rock = new CellData(TerrainKind.Ground, CellArea.Blocked, isNaturalTerrain: true);
            var open = new CellData(TerrainKind.Ground, CellArea.Interior);
            var cells = new CellData[20];
            for (int i = 0; i < cells.Length; i++) cells[i] = rock;
            var target = new CellCoord(2, 1);
            var intermediate = new CellCoord(2, 2);
            var stand = new CellCoord(3, 2);
            cells[intermediate.Y * 5 + intermediate.X] = open;
            cells[stand.Y * 5 + stand.X] = open;
            cells[3 * 5 + 3] = open;
            var world = ContractFacilityContent.CreateWorld(5, 4, rock, initialCells: cells);
            var policy = new TraversalPolicy(standingHeightCells: 2);
            Assert.That(world.Navigation.CanOccupy(stand, policy), Is.True);
            Assert.That(world.Navigation.CanOccupy(intermediate, policy), Is.False);
            if (wall) Assert.That(world.TryChangeBoundary(new BoundaryCoord(3, 2, BoundaryAxis.Vertical),
                new CellBoundary(BoundaryKind.Wall), out _, out _), Is.True);
            var ground = world.Construction.Ground;
            Assert.That(ground.TryDefineHarvest("test:hand-excavation", "stone", 2, 1, true), Is.True);
            Assert.That(ground.TryAddNode(target, "test:hand-excavation", 2), Is.True);
            Assert.That(ground.TryOrderHarvest(target, 2), Is.True);
            Assert.That(world.Construction.Workforce.TryAdd("miner", stand, 4, policy), Is.True);
            var ambient = new EnvironmentStepInputs(20, 70);
            for (int i = 0; i < 50; i++) world.Tick(.1, ambient);
            Assert.That(world.Grid.TryGetCell(target, out var result), Is.True);
            Assert.That(result.IsExcavated, Is.EqualTo(!wall));
            Assert.That(ground.TryReadNode(target, out _), Is.EqualTo(wall));
            Assert.That(world.Construction.Workforce.WorkerSnapshots[0].Cell, Is.EqualTo(stand));
            var support = new CellCoord(stand.X, stand.Y - 1);
            Assert.That(world.Grid.TryGetCell(support, out var below) && below.Area == CellArea.Blocked, Is.True);
            if (!wall)
            {
                Assert.That(ground.TryAddNode(support, "test:hand-excavation", 2), Is.True);
                Assert.That(ground.TryOrderHarvest(support, 2), Is.True);
                for (int i = 0; i < 30; i++) world.Tick(.1, ambient);
                Assert.That(world.Grid.TryGetCell(support, out below) && below.Area == CellArea.Blocked, Is.True);
                Assert.That(ground.TryReadNode(support, out var retained) && retained.OrderedUnits == 2, Is.True);
            }
        }
        private static GridWorld HeadSideMiningWorld(int height = 2)
        {
            var rock = new CellData(TerrainKind.Ground, CellArea.Blocked);
            var cells = new CellData[20];
            for (int i = 0; i < cells.Length; i++) cells[i] = rock;
            cells[1 * 5 + 3] = cells[2 * 5 + 3] = new CellData(TerrainKind.Ground, CellArea.Interior);
            var world = ContractFacilityContent.CreateWorld(5, 4, rock, initialCells: cells);
            Assert.That(world.Construction.Ground.TryDefineHarvest("test:layered-rock", "stone", 2, 1, true), Is.True);
            Assert.That(world.Construction.Workforce.TryAdd("miner", new CellCoord(3, 1), 4,
                new TraversalPolicy(standingHeightCells: height)), Is.True);
            return world;
        }
        [TestCase(1, false)]
        [TestCase(2, false)]
        [TestCase(2, true)]
        public void ExcavationSideReachUsesActualBodyHeightAndHandBoundary(int height, bool wall)
        {
            var world = HeadSideMiningWorld(height);
            var target = new CellCoord(2, 2); var stand = new CellCoord(3, 1);
            var ground = world.Construction.Ground;
            Assert.That(ground.TryAddNode(target, "test:layered-rock", 2), Is.True);
            Assert.That(ground.TryOrderHarvest(target, 2), Is.True);
            if (wall) Assert.That(world.TryChangeBoundary(new BoundaryCoord(3, 2, BoundaryAxis.Vertical),
                new CellBoundary(BoundaryKind.Wall), out _, out _), Is.True);
            WorkArea area = target; area = area.WithBodyHeightSideApproaches();
            var policy = new TraversalPolicy(standingHeightCells: height);
            Assert.That(area.CanInteract(world.Navigation, policy, stand), Is.EqualTo(height == 2 && !wall));
            var ambient = new EnvironmentStepInputs(20, 70);
            for (int i = 0; i < 40; i++) world.Tick(.1, ambient);
            Assert.That(world.Grid.TryGetCell(target, out var result) && result.IsExcavated, Is.EqualTo(height == 2 && !wall));
            Assert.That(world.Grid.TryGetCell(new CellCoord(3, 0), out var support) && support.Area == CellArea.Blocked, Is.True);
        }
        [Test]
        public void AlreadyOrderedVerticalExcavationsCompleteUpperCellBeforeLowerCell()
        {
            var world = HeadSideMiningWorld(); var ground = world.Construction.Ground;
            var lower = new CellCoord(2, 1); var upper = new CellCoord(2, 2);
            foreach (var cell in new[] { lower, upper })
            {
                Assert.That(ground.TryAddNode(cell, "test:layered-rock", 2), Is.True);
                Assert.That(ground.TryOrderHarvest(cell, 2), Is.True);
            }
            var ambient = new EnvironmentStepInputs(20, 70); bool sawUpperFirst = false;
            for (int i = 0; i < 60; i++)
            {
                world.Tick(.1, ambient);
                world.Grid.TryGetCell(upper, out var above); world.Grid.TryGetCell(lower, out var below);
                if (above.IsExcavated && !below.IsExcavated) sawUpperFirst = true;
                if (below.IsExcavated) Assert.That(above.IsExcavated, Is.True);
            }
            Assert.That(sawUpperFirst, Is.True);
            Assert.That(world.Grid.TryGetCell(lower, out var result) && result.IsExcavated, Is.True);
        }
        [TestCase(false)]
        [TestCase(true)]
        public void UnreachableOrPendingUpperOrderDoesNotBlockLowerExcavationAndCanBeCancelled(bool pending)
        {
            var world = HeadSideMiningWorld(); var ground = world.Construction.Ground;
            var lower = new CellCoord(2, 1); var upper = new CellCoord(2, 2);
            Assert.That(ground.TryAddNode(lower, "test:layered-rock", 2), Is.True);
            Assert.That(ground.TryOrderHarvest(lower, 2), Is.True);
            if (pending) Assert.That(ground.TryRequestExcavationPlan(upper), Is.True);
            else
            {
                Assert.That(ground.TryAddNode(upper, "test:layered-rock", 2), Is.True);
                Assert.That(ground.TryOrderHarvest(upper, 2), Is.True);
            }
            Assert.That(world.TryChangeBoundary(new BoundaryCoord(3, 2, BoundaryAxis.Vertical),
                new CellBoundary(BoundaryKind.Wall), out _, out _), Is.True);
            var ambient = new EnvironmentStepInputs(20, 70);
            for (int i = 0; i < 30; i++) world.Tick(.1, ambient);
            Assert.That(world.Grid.TryGetCell(lower, out var held) && held.IsExcavated, Is.True);
            Assert.That(ground.TryCancelHarvest(upper), Is.True);
            for (int i = 0; i < 40; i++) world.Tick(.1, ambient);
            Assert.That(world.Grid.TryGetCell(lower, out var dug) && dug.IsExcavated, Is.True);
            Assert.That(world.Grid.TryGetCell(upper, out var untouched) && !untouched.IsExcavated, Is.True);
        }
        [Test]
        public void OneCellTallWorkerCanExposeLowerFaceWhileUpperUnknownPlanRemainsPending()
        {
            var world = HeadSideMiningWorld(height: 1); var ground = world.Construction.Ground;
            var lower = new CellCoord(2, 1); var upper = new CellCoord(2, 2);
            ground.BindExcavationKnowledge(_ => false, _ => false);
            Assert.That(ground.TryRequestExcavationPlan(upper), Is.True);
            Assert.That(ground.TryAddNode(lower, "test:layered-rock", 2), Is.True);
            Assert.That(ground.TryOrderHarvest(lower, 2), Is.True);
            var ambient = new EnvironmentStepInputs(20, 70);
            for (int i = 0; i < 40; i++) world.Tick(.1, ambient);
            Assert.That(world.Grid.TryGetCell(lower, out var dug) && dug.IsExcavated, Is.True);
            Assert.That(world.Grid.TryGetCell(upper, out var untouched) && !untouched.IsExcavated, Is.True);
            Assert.That(ground.PendingExcavationPlans, Is.EqualTo(new[] { upper }));
        }
    }
}
