using System;
using DungeonStory.World.Construction;
using DungeonStory.World.Environment;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;

namespace DungeonStory.Tests.WorldContracts
{
    public sealed class ReviewConstructionSnapshotTests
    {
        private static readonly EnvironmentStepInputs Air = new(20, 70);
        private static GridWorld World(BuildSpecification specification)
        {
            var world = ContractFacilityContent.CreateWorld(12);
            Assert.That(world.Facilities.TryDefineTable("snapshot-table", 1, 4, specification), Is.True);
            Assert.That(world.Construction.TryAddSupply("depot", new CellCoord(2, 0), 20, out var reason), Is.True, reason);
            Assert.That(world.Construction.TryStart("site", "snapshot-table", new CellCoord(7, 0), 0, out reason), Is.True, reason);
            return world;
        }
        private static ConstructionSiteSnapshot Read(GridWorld world) => world.Construction.SiteSnapshots[0];
        private static void Until(GridWorld world, Func<bool> ready)
        {
            for (int i = 0; i < 1800 && !ready(); i++) world.Tick(.1, Air);
            Assert.That(ready(), Is.True, "Construction did not reach the requested public state.");
        }

        [Test]
        public void RepeatedMaterialAcrossStagesKeepsFrozenNeedsThroughDeliveryLabourAndCancellation()
        {
            var world = World(new BuildSpecification(new[] {
                new ConstructionStage("frame", 2, new[] { new ConstructionMaterial("stone", 2) }),
                new ConstructionStage("finish", 4, new[] { new ConstructionMaterial("stone", 3), new ConstructionMaterial("wood", 1) }, new[] { "joinery" })
            }));
            var initial = Read(world);
            Assert.That(initial.RemainingNeed("stone"), Is.EqualTo(5));
            Assert.That(initial.RemainingNeed("wood"), Is.EqualTo(1));
            Assert.That(world.Construction.TryDepositSupply("depot", "stone", 1), Is.True);
            Assert.That(world.Construction.Workforce.TryAdd("carrier", default, 1), Is.True);
            Until(world, () => Read(world).Delivered.Count("stone") == 1);
            var partial = Read(world);
            Assert.That(partial.RemainingNeed("stone"), Is.EqualTo(4));
            Assert.That(world.Construction.TryDepositSupply("depot", "stone", 1), Is.True);
            Until(world, () => Read(world).WorkDone == 2);
            var stage = Read(world);
            Assert.That(stage.Consumed("stone"), Is.EqualTo(2));
            Assert.That(stage.Delivered.Count("stone"), Is.Zero);
            Assert.That(stage.RemainingNeed("stone"), Is.EqualTo(3));
            Assert.That(world.Construction.TryDepositSupply("depot", "stone", 3), Is.True);
            Assert.That(world.Construction.TryDepositSupply("depot", "wood", 1), Is.True);
            Until(world, () => Read(world).Delivered.Count("stone") == 3 && Read(world).Delivered.Count("wood") == 1);
            var delivered = Read(world);
            Assert.That(delivered.RemainingNeed("stone"), Is.Zero);
            Assert.That(delivered.RemainingNeed("wood"), Is.Zero);
            Assert.That(world.Construction.Workforce.TryAdd("joiner", new CellCoord(8, 0), 4,
                qualifications: new BuilderQualifications(new[] { "joinery" })), Is.True);
            Until(world, () => Read(world).Consumed("stone") > 2);
            var working = Read(world);
            Assert.That(working.Delivered.Count("stone"), Is.LessThan(3));
            Assert.That(working.RemainingNeed("stone"), Is.Zero, "Labour converts delivered material to consumed material without reopening demand.");
            Assert.That(world.Construction.TryCancel("site", out var reason), Is.True, reason);
            var cancelled = Read(world);
            Assert.That(cancelled.IsCancelled, Is.True);
            Assert.That(cancelled.RemainingNeed("stone"), Is.Zero);
            Assert.That(cancelled.RemainingNeed("wood"), Is.Zero);
            Until(world, () => world.Construction.SupplySnapshots[0].Inventory.Count("stone") == 5 - working.Consumed("stone") &&
                world.Construction.SupplySnapshots[0].Inventory.Count("wood") == 1 - working.Consumed("wood"));
            Assert.That(world.Construction.SiteSnapshots, Is.Empty);
            var recovered = world.Construction.SupplySnapshots[0].Inventory;
            Assert.That(recovered.Count("stone"), Is.EqualTo(5 - working.Consumed("stone")));
            Assert.That(recovered.Count("wood"), Is.EqualTo(1 - working.Consumed("wood")));
            Assert.That(initial.RemainingNeed("stone"), Is.EqualTo(5));
            Assert.That(initial.Delivered.Count("stone"), Is.Zero);
            Assert.That(partial.RemainingNeed("stone"), Is.EqualTo(4));
            Assert.That(partial.Delivered.Count("stone"), Is.EqualTo(1));
            Assert.That(stage.RemainingNeed("stone"), Is.EqualTo(3));
            Assert.That(stage.RemainingNeed("wood"), Is.EqualTo(1));
            Assert.That(delivered.Delivered.Count("stone"), Is.EqualTo(3));
            Assert.That(working.Delivered.Count("stone"), Is.EqualTo(cancelled.Delivered.Count("stone")));
        }

        [Test]
        public void SnapshotDuringLabourKeepsConsumedAndDeliveredValuesAfterCompletion()
        {
            var world = World(new BuildSpecification(4, new[] { new ConstructionMaterial("wood", 4) }));
            Assert.That(world.Construction.TryDepositSupply("depot", "wood", 4), Is.True);
            Assert.That(world.Construction.Workforce.TryAdd("builder", default, 4), Is.True);
            Until(world, () => Read(world).Consumed("wood") > 0);
            var working = Read(world);
            int consumed = working.Consumed("wood"), delivered = working.Delivered.Count("wood");
            Assert.That(consumed + delivered, Is.EqualTo(4));
            Assert.That(working.RemainingNeed("wood"), Is.Zero);
            Until(world, () => world.Facilities.TryGetSnapshot("site", out _));
            Assert.That(world.Construction.SiteSnapshots, Is.Empty);
            Assert.That(working.Consumed("wood"), Is.EqualTo(consumed));
            Assert.That(working.Delivered.Count("wood"), Is.EqualTo(delivered));
            Assert.That(working.RemainingNeed("wood"), Is.Zero);
        }

        [Test]
        public void DefaultSnapshotAndNullOrUnknownMaterialsHaveNoNeed()
        {
            var empty = default(ConstructionSiteSnapshot);
            Assert.That(empty.RemainingNeed("wood"), Is.Zero);
            Assert.That(empty.RemainingNeed(null), Is.Zero);
            var world = World(new BuildSpecification(1, new[] { new ConstructionMaterial("wood", 1) }));
            Assert.That(Read(world).RemainingNeed(null), Is.Zero);
            Assert.That(Read(world).RemainingNeed("unknown"), Is.Zero);
        }
    }
}
