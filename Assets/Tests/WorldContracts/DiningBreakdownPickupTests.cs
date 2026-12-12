using System;
using System.Linq;
using DungeonStory.World.Construction;
using DungeonStory.World.Environment;
using DungeonStory.World.Persistence;
using DungeonStory.World.Residents;
using DungeonStory.World.Runtime;
using NUnit.Framework;
using UnityEngine;

namespace DungeonStory.Tests.WorldContracts
{
    public sealed class DiningBreakdownPickupTests
    {
        private const string Person = ResidentBreakdownEpisodeTests.ScenarioActor;
        private const string Table = "episode-table", Food = "food:grain";
        private static readonly EnvironmentStepInputs Ambient = new(20, 70);

        [TestCase(false)]
        [TestCase(true)]
        public void FoodSecurityCollectsDiningOnlyStockAcrossReservedReloadAndInterruption(bool evacuate)
        {
            var world = ResidentBreakdownEpisodeTests.Create(ResidentBreakdownKind.FoodSecurityFixation, tableOnly: true);
            foreach (var helper in world.Construction.Workforce.WorkerSnapshots.Where(worker => worker.Id != Person))
                Assert.That(world.Construction.Workforce.SetPaused(helper.Id, true), Is.True);
            var checkpoint = GridWorldPersistence.CaptureForSceneReload(world);
            var actor = checkpoint.residents.actors.Single(row => row.id == Person);
            actor.needs.Single(need => need.id == "need:hunger").value = .4;
            actor.breakdown.phase = 1;
            world = Reload(world, checkpoint);
            Assert.That(world.Construction.SupplySnapshots.Any(source => source.Id == Table), Is.False,
                "The dining fixture must retain its authored OffersHauling=false behavior.");
            Assert.That(world.Construction.Ground.PileSnapshots.Sum(pile => pile.Inventory.Count(Food)), Is.Zero);
            Assert.That(CountFood(world), Is.EqualTo(4), "The dining inventory is the only food source.");
            int initialMeals = Read(world).Meals;

            Until(world, () => Read(world).BreakdownPhase == 2 && Available(world) == 3 && Worker(world).NextCell.HasValue,
                "The resident must reserve a real dining unit before physically reaching it.");
            Assert.That(Worker(world).Bag.Count(Food), Is.Zero);
            Assert.That(CountFood(world), Is.EqualTo(4), "A promise cannot remove food from its actual container.");
            world = Reload(world, GridWorldPersistence.CaptureForSceneReload(world));
            Assert.That(Read(world).BreakdownPhase, Is.EqualTo(2));
            Assert.That(CountFood(world), Is.EqualTo(4));
            Assert.That(Worker(world).Bag.Count(Food), Is.Zero);
            if (evacuate)
            {
                Until(world, () => Available(world) == 3 && Worker(world).NextCell.HasValue,
                    "The loaded episode must rebuild its dining pickup reservation.");
                Assert.That(world.Environment.TryAddDebugValue(EnvironmentChannels.ToxicGas, Worker(world).Cell, 100,
                    out _, out var error), Is.True, error);
                Until(world, () => Read(world).Evacuating, "Actual toxic gas must interrupt the reserved pickup.");
                Assert.That(Available(world), Is.EqualTo(4), "Evacuation must release the uncollected dining reservation.");
                Assert.That(CountFood(world), Is.EqualTo(4));
                Assert.That(Worker(world).Bag.Count(Food), Is.Zero);
            }

            Until(world, () => Read(world).BreakdownPhase == 3 && Worker(world).Bag.Count(Food) == 1,
                "The dining unit must actually travel into the resident's bag after reload or evacuation.");
            Assert.That(CountFood(world), Is.EqualTo(4));
            Assert.That(world.Facilities.TryGetSnapshot(Table, out var dining), Is.True);
            Assert.That(dining.Inventory.Count(Food), Is.EqualTo(3));
            world = Reload(world, GridWorldPersistence.CaptureForSceneReload(world));
            Assert.That(Worker(world).Bag.Count(Food), Is.EqualTo(1));
            Assert.That(CountFood(world), Is.EqualTo(4));
            Until(world, () => Read(world).BreakdownPhase >= 5,
                "Food security must place the actual collected unit on the ground.");
            Assert.That(Worker(world).Bag.Count(Food), Is.Zero);
            Assert.That(world.Construction.Ground.PileSnapshots.Sum(pile => pile.Inventory.Count(Food)), Is.EqualTo(1));
            Assert.That(CountFood(world), Is.EqualTo(4));
            Until(world, () => Read(world).FixationCause == null,
                "The episode must complete actual eating and restore control.");
            Assert.That(world.Residents.TryReadNeed(Person, "need:hunger", out var hunger), Is.True);
            Assert.That(hunger, Is.GreaterThanOrEqualTo(.9 - 1e-5));
            int meals = Read(world).Meals - initialMeals;
            Assert.That(meals, Is.GreaterThan(0));
            Assert.That(CountFood(world) + meals, Is.EqualTo(4), "Only completed meals may consume the original four units.");
            Assert.That(world.Residents.GetRecentActivity(Person).Where(row => row.KindId == "journal:meal").Sum(row => row.Count),
                Is.EqualTo(meals), "Reload and interruption must not duplicate meal records.");
            Assert.That(world.Construction.Workforce.SetPaused(Person, true), Is.True, "Recovered residents accept ordinary control.");
            Assert.That(world.Construction.SupplySnapshots.Any(source => source.Id == Table), Is.False,
                "Episode recovery must not turn dining stock into a general hauling source.");
        }

        private static GridWorld Reload(GridWorld world, GridWorldSaveData checkpoint)
        {
            var json = JsonUtility.FromJson<GridWorldSaveData>(JsonUtility.ToJson(checkpoint));
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(json, world, out var loaded, out var error), Is.True, error);
            return loaded;
        }
        private static int Available(GridWorld world)
        { Assert.That(world.Facilities.TryGetSnapshot(Table, out var table), Is.True); return table.Inventory.Available(Food); }
        private static int CountFood(GridWorld world) =>
            world.Facilities.Snapshots.Sum(facility => facility.Inventory.Count(Food)) +
            world.Construction.SupplySnapshots.Where(source => !world.Facilities.TryGetSnapshot(source.Id, out _)).Sum(source => source.Inventory.Count(Food)) +
            world.Construction.Ground.PileSnapshots.Sum(pile => pile.Inventory.Count(Food)) +
            world.Construction.Workforce.WorkerSnapshots.Sum(worker => worker.Bag.Count(Food));
        private static ConstructionWorkerSnapshot Worker(GridWorld world)
        { Assert.That(world.Construction.Workforce.TryReadWorker(Person, out var worker), Is.True); return worker; }
        private static ResidentSnapshot Read(GridWorld world)
        { Assert.That(world.Residents.TryRead(Person, out var actor), Is.True); return actor; }
        private static void Until(GridWorld world, Func<bool> done, string message)
        {
            for (int tick = 0; tick < 7000 && !done(); tick++) world.Tick(.1, Ambient);
            Assert.That(done(), Is.True, message + " Action: " + Read(world).Action + " at " + Worker(world).Cell);
        }
    }
}
