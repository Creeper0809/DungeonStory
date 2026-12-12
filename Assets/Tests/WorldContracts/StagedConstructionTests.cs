using System;
using DungeonStory.World.Construction;
using DungeonStory.World.Environment;
using DungeonStory.World.Persistence;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;

namespace DungeonStory.Tests.WorldContracts
{
    public static class StagedConstructionTests
    {
        public static void Verify()
        {
            StagedWorkKeepsConsumedAndRecoverableMaterialsAcrossReload();
            CancellingBeforePickupReleasesWarehouseStockAndFootprint();
            MaterialNeedsAreFrozenAtTheObservedDeliveryAndStage();
            PreparationKeepsAuthoredPhasesAndSharedRepairDefinitions();
        }

        [Test]
        public static void PreparationKeepsAuthoredPhasesAndSharedRepairDefinitions()
        {
            var authored = new BuildSpecification(new[] {
                new ConstructionStage("clear-ruins", 4, new[] { new ConstructionMaterial("wood", 4) }) });
            var prepared = authored.WithPreparation("clear-ruins", 1);
            Assert.That(prepared.Seconds, Is.EqualTo(5));
            Assert.That(prepared.Quantity("wood"), Is.EqualTo(4));
            Assert.That(prepared.StageAt(0).Id, Is.Not.EqualTo("clear-ruins"));
            Assert.That(prepared.StageAt(1).Id, Is.EqualTo("clear-ruins"));
            var repair = authored.ForFraction(.25);
            Assert.That(repair.Seconds, Is.EqualTo(1));
            Assert.That(repair.Quantity("wood"), Is.EqualTo(1));
            Assert.That(authored.Seconds, Is.EqualTo(4));
            Assert.That(authored.Quantity("wood"), Is.EqualTo(4));
        }

        [Test]
        public static void MaterialNeedsAreFrozenAtTheObservedDeliveryAndStage()
        {
            var world = ContractFacilityContent.CreateWorld(12);
            var plans = new BuildSpecification(new[] {
                new ConstructionStage("frame", 1, new[] { new ConstructionMaterial("stone", 2) }),
                new ConstructionStage("finish", 2, new[] { new ConstructionMaterial("wood", 3) }, new[] { "joinery" })
            });
            Assert.That(world.Facilities.TryDefineTable("staged-needs", 1, 4, plans), Is.True);
            Assert.That(world.Construction.TryAddSupply("depot", new CellCoord(2, 0), 10, out var error), Is.True, error);
            Assert.That(world.Construction.TryDepositSupply("depot", "stone", 1), Is.True);
            Assert.That(world.Construction.TryStart("site", "staged-needs", new CellCoord(7, 0), 0, out error), Is.True, error);
            var initial = world.Construction.SiteSnapshots[0];
            Assert.That(initial.RemainingNeed("stone"), Is.EqualTo(2));
            Assert.That(initial.RemainingNeed("wood"), Is.EqualTo(3));
            Assert.That(initial.RemainingNeed(null), Is.Zero);
            Assert.That(initial.RemainingNeed("unknown"), Is.Zero);
            Assert.That(world.Construction.Workforce.TryAdd("carrier", default, 1), Is.True);
            Until(world, () => world.Construction.SiteSnapshots[0].Delivered.Count("stone") == 1);
            var partial = world.Construction.SiteSnapshots[0];
            Assert.That(partial.RemainingNeed("stone"), Is.EqualTo(1));
            Assert.That(initial.RemainingNeed("stone"), Is.EqualTo(2));
            Assert.That(world.Construction.TryDepositSupply("depot", "stone", 1), Is.True);
            Until(world, () => world.Construction.SiteSnapshots[0].WorkDone == 1);
            var stage = world.Construction.SiteSnapshots[0];
            Assert.That(stage.RemainingNeed("stone"), Is.Zero);
            Assert.That(stage.RemainingNeed("wood"), Is.EqualTo(3));
            Assert.That(stage.Consumed("stone"), Is.EqualTo(2));
            Assert.That(world.Construction.TryDepositSupply("depot", "wood", 4), Is.True);
            Until(world, () => world.Construction.SiteSnapshots[0].Delivered.Count("wood") == 3);
            var delivered = world.Construction.SiteSnapshots[0];
            Assert.That(delivered.RemainingNeed("wood"), Is.Zero);
            Assert.That(world.Construction.SupplySnapshots[0].Inventory.Count("wood"), Is.EqualTo(1),
                "The carrier may deliver only the outstanding quantity shown by the snapshot.");
            Assert.That(world.Construction.TryCancel("site", out error), Is.True, error);
            var cancelled = world.Construction.SiteSnapshots[0];
            Assert.That(cancelled.IsCancelled, Is.True);
            Assert.That(cancelled.RemainingNeed("wood"), Is.Zero);
            Assert.That(cancelled.RemainingNeed("stone"), Is.Zero);
            Assert.That(stage.RemainingNeed("wood"), Is.EqualTo(3), "Earlier snapshots remain immutable after delivery and cancellation.");
            Assert.That(partial.RemainingNeed("stone"), Is.EqualTo(1));
        }

        [Test]
        public static void StagedWorkKeepsConsumedAndRecoverableMaterialsAcrossReload()
        {
            var world = ContractFacilityContent.CreateWorld(12);
            var plans = new BuildSpecification(new[]
            {
                new ConstructionStage("frame", 1, new[] { new ConstructionMaterial("stone", 2) }),
                new ConstructionStage("finish", 2, new[] { new ConstructionMaterial("wood", 2) }, new[] { "joinery" })
            });
            Assert.That(world.Facilities.TryDefineTable("framed-table", 2, 4, plans), Is.True);
            Assert.That(world.Construction.TryAddSupply("depot", new CellCoord(2, 0), 10, out var error), Is.True, error);
            Assert.That(world.Construction.TryDepositSupply("depot", "stone", 2), Is.True);
            Assert.That(world.Construction.Workforce.TryAdd("labourer", default, 4), Is.True);
            var cell = new CellCoord(7, 0);
            Assert.That(world.Construction.CanStart("bench", "framed-table", cell, 0, out error), Is.True, error);
            Assert.That(world.Construction.TryStart("bench", "framed-table", cell, 0, out error), Is.True, error);
            Assert.That(world.Construction.CanStart("bench", "framed-table", cell, 0, out _), Is.False);
            Until(world, () => world.Construction.SiteSnapshots[0].WorkDone == 1);
            var phase = world.Construction.SiteSnapshots[0];
            Assert.That(phase.Consumed("stone"), Is.EqualTo(2));
            Assert.That(phase.Consumed("wood"), Is.Zero);
            world = Restore(world);
            Assert.That(world.Construction.TryDepositSupply("depot", "wood", 2), Is.True);
            Until(world, () => world.Construction.SiteSnapshots[0].Delivered.Count("wood") == 2);
            for (int i = 0; i < 30; i++) world.Tick(.1, Ambient);
            Assert.That(world.Construction.SiteSnapshots[0].WorkDone, Is.EqualTo(1));
            var cancelled = Restore(world);
            Assert.That(cancelled.Construction.TryCancel("bench", out error), Is.True, error);
            Until(cancelled, () => cancelled.Construction.SupplySnapshots[0].Inventory.Count("wood") == 2);
            Assert.That(cancelled.Construction.SupplySnapshots[0].Inventory.Count("stone"), Is.Zero);

            var skilled = new BuilderQualifications(new[] { "joinery" });
            Assert.That(world.Construction.Workforce.TryAdd("joiner", new CellCoord(8, 0), 4, qualifications: skilled), Is.True);
            Until(world, () => world.Construction.SiteSnapshots[0].WorkDone >= 2);
            Assert.That(world.Construction.SiteSnapshots[0].Consumed("wood"), Is.EqualTo(1));
            world = Restore(world);
            Assert.That(world.Construction.Workforce.TryReadWorker("joiner", out var actor), Is.True);
            Assert.That(actor.Qualifications.Includes("joinery"), Is.True);
            Until(world, () => world.Facilities.TryGetSnapshot("bench", out _));
            Assert.That(world.Construction.SiteSnapshots.Count, Is.Zero);
            Assert.That(world.Facilities.TryReserveSeat("bench", "visitor", out _), Is.True);
        }

        [Test]
        public static void CancellingBeforePickupReleasesWarehouseStockAndFootprint()
        {
            var world = ContractFacilityContent.CreateWorld(12);
            var jobs = world.Construction;
            var facilities = world.Facilities;
            var cell = new CellCoord(8, 0);
            Assert.That(facilities.TryPlaceForSetup("store", "warehouse", new CellCoord(2, 0), 0, out var error), Is.True, error);
            Assert.That(facilities.TryDepositItem("store", "wood", 6), Is.True);
            Assert.That(jobs.Workforce.TryAdd("builder", new CellCoord(11, 0), 4), Is.True);
            Assert.That(jobs.TryStart("original", "table", cell, 0, out error), Is.True, error);
            Until(world, () => jobs.Workforce.WorkerSnapshots[0].Stage == ConstructionWorkerStage.ToSupply);
            Assert.That(jobs.TryStart("replacement", "table", cell, 0, out _), Is.False);
            Assert.That(jobs.SiteSnapshots.Count, Is.EqualTo(1));
            Assert.That(jobs.Workforce.WorkerSnapshots[0].Bag.Total, Is.Zero);
            Assert.That(jobs.SupplySnapshots[0].Inventory.Count("wood"), Is.EqualTo(6));
            Assert.That(jobs.SupplySnapshots[0].Inventory.Available("wood"), Is.EqualTo(2));
            Assert.That(facilities.TryWithdrawItem("store", "wood", 3), Is.False);

            Assert.That(jobs.TryCancel("original", out error), Is.True, error);
            Assert.That(jobs.TryCancel("original", out _), Is.False);
            Assert.That(jobs.SupplySnapshots[0].Inventory.Available("wood"), Is.EqualTo(6));
            Assert.That(facilities.TryWithdrawItem("store", "wood", 6), Is.True);
            Assert.That(facilities.TryDepositItem("store", "wood", 4), Is.True);
            Assert.That(jobs.TryStart("replacement", "table", cell, 0, out error), Is.True, error);
            Until(world, () => facilities.TryGetSnapshot("replacement", out _));
            Assert.That(jobs.SiteSnapshots, Is.Empty);
            Assert.That(facilities.TryGetSnapshot("original", out _), Is.False);
            Assert.That(facilities.Snapshots.Count, Is.EqualTo(2));
            Assert.That(world.Grid.GetPlacements(cell).Count, Is.EqualTo(1));
            Assert.That(world.Grid.GetPlacements(cell)[0].Id, Is.EqualTo("replacement"));
            Assert.That(jobs.SupplySnapshots[0].Inventory.Total, Is.Zero);
            Assert.That(jobs.Workforce.WorkerSnapshots[0].Bag.Total, Is.Zero);
        }

        private static readonly EnvironmentStepInputs Ambient = new EnvironmentStepInputs(20, 70);
        private static GridWorld Restore(GridWorld world)
        {
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(GridWorldPersistence.Capture(world), world,
                out var restored, out var error), Is.True, error);
            return restored;
        }

        private static void Until(GridWorld world, Func<bool> finished)
        {
            for (int step = 0; step < 1800; step++)
            {
                if (finished()) return;
                world.Tick(.1, Ambient);
            }
            Assert.Fail("Construction did not reach the requested stage or inventory state.");
        }
    }
}
