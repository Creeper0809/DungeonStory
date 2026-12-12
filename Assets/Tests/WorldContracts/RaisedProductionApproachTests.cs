using System;
using System.Linq;
using DungeonStory.World.Content;
using DungeonStory.World.Environment;
using DungeonStory.World.Navigation;
using DungeonStory.World.Persistence;
using DungeonStory.World.Residents;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEditor;

namespace DungeonStory.Tests.WorldContracts
{
    public static class RaisedProductionApproachTests
    {
        public static void Verify()
        {
            LowerStandingCellRunsActualRaisedWorkshopProduction();
            TwoCellHeightDoesNotGrantRemoteProduction();
            HandWallKeepsProductionInputsUntouched();
        }

        [Test]
        public static void LowerStandingCellRunsActualRaisedWorkshopProduction() => Run(1, false, true);

        [Test]
        public static void TwoCellHeightDoesNotGrantRemoteProduction() => Run(2, false, false);

        [Test]
        public static void HandWallKeepsProductionInputsUntouched() => Run(1, true, false);

        private static void Run(int pillarHeight, bool wall, bool succeeds)
        {
            const string station = "raised-tailor", actor = "producer";
            const string input = "resource:grass-straw", output = "material:cloth";
            var catalog = AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>("Assets/Settings/World/SandboxContent/WorldCatalog.asset");
            Assert.That(catalog, Is.Not.Null);
            var air = new CellData(TerrainKind.Ground, CellArea.Interior);
            var cells = Enumerable.Repeat(air, 45).ToArray();
            for (int y = 0; y < pillarHeight; y++) cells[y * 9 + 3] = new CellData(TerrainKind.Ground, CellArea.Blocked);
            var world = catalog.CreateWorld(9, 5, air, null, Array.Empty<BuilderProfileSO>(), cells);
            if (wall)
                for (int y = 0; y < 5; y++)
                    Assert.That(world.TryChangeBoundary(new BoundaryCoord(3, y, BoundaryAxis.Vertical),
                        new CellBoundary(BoundaryKind.Wall), out _, out _), Is.True);
            var target = new CellCoord(3, pillarHeight);
            var stand = new CellCoord(2, 0);
            var policy = new TraversalPolicy(standingHeightCells: 2);
            Assert.That(world.Facilities.TryPlaceForSetup(station, "tailoring-workbench", target, 0, out var reason), Is.True, reason);
            Assert.That(world.Construction.Workforce.TryAdd(actor, stand, 4, policy), Is.True);
            Assert.That(world.Residents.TryEnroll(actor), Is.True);
            foreach (var kind in new[] { ResidentWorkKinds.Construction, ResidentWorkKinds.Hauling, ResidentWorkKinds.Harvesting,
                ResidentWorkKinds.Cooking, ResidentWorkKinds.Cultivation })
                Assert.That(world.Residents.TrySetWorkPriority(actor, kind, 0), Is.True);
            Assert.That(world.Residents.TrySetWorkPriority(actor, ResidentWorkKinds.Production, 1), Is.True);
            // Controlled contract fixture: only the input stock is supplied directly; the resident performs the actual job.
            Assert.That(world.Facilities.TryDepositItem(station, input, 4), Is.True);
            Assert.That(world.Facilities.TryQueueProduction(station, "outfitting:cloth", 2), Is.True);
            int produced = 0;
            bool observedProducer = false;
            var ambient = new EnvironmentStepInputs(20, 70);
            for (int i = 0; i < 200 && produced == 0; i++)
            {
                world.Tick(.1, ambient);
                Assert.That(world.Facilities.TryGetSnapshot(station, out var running), Is.True);
                produced = running.Inventory.Count(output);
                if (!observedProducer && running.Progress > 0)
                    observedProducer = GridWorldPersistence.CaptureForSceneReload(world).industry.facilities
                        .Single(row => row.id == station).production.worker == actor;
            }
            Assert.That(world.Facilities.TryGetSnapshot(station, out var finished), Is.True);
            Assert.That(produced, Is.EqualTo(succeeds ? 2 : 0));
            Assert.That(finished.Inventory.Count(input), Is.EqualTo(succeeds ? 0 : 4));
            Assert.That(finished.Inventory.Count(output), Is.EqualTo(succeeds ? 2 : 0));
            Assert.That(world.Construction.Workforce.WorkerSnapshots.Single().Bag.CountedTotal, Is.Zero);
            if (succeeds)
            {
                Assert.That(observedProducer, Is.True, "The actual resident owns the in-progress production job.");
                Assert.That(world.Construction.Workforce.WorkerSnapshots.Single().Cell, Is.EqualTo(stand));
            }
            else
            {
                var queued = world.Facilities.ReadProductionQueue(station);
                Assert.That(queued.Count, Is.EqualTo(1));
                Assert.That(queued[0].Completed, Is.Zero);
            }
        }
    }
}
