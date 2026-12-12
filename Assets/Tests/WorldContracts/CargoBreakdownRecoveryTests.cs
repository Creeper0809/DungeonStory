using System;
using System.Linq;
using DungeonStory.World.Construction;
using DungeonStory.World.Environment;
using DungeonStory.World.Persistence;
using DungeonStory.World.Residents;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEngine;

namespace DungeonStory.Tests.WorldContracts
{
    public sealed class CargoBreakdownRecoveryTests
    {
        private const string Person = ResidentBreakdownEpisodeTests.ScenarioActor;
        private const string Site = "cargo-recovery-site", Blueprint = "cargo-recovery-bench";
        private const string Wood = "wood", Food = "food:grain";
        private const int Materials = 24;
        private static readonly EnvironmentStepInputs Ambient = new(20, 70);

        [TestCase(.4)]
        [TestCase(.03)]
        public void FoodSecurityWithFullConstructionCargoRecoversAcrossJsonReloadAndResumesWork(double hunger)
        {
            var world = ResidentBreakdownEpisodeTests.Create(ResidentBreakdownKind.FoodSecurityFixation, groundOnly: true);
            var initial = GridWorldPersistence.CaptureForSceneReload(world);
            var actor = initial.residents.actors.Single(row => row.id == Person);
            string cause = actor.fixationCause;
            string episode = actor.breakdown.definition;
            actor.fixationCause = null;
            actor.breakdown = null;
            actor.needs.Single(need => need.id == "need:hunger").value = .8;
            world = Restore(world, initial);

            // Collect real construction stock before interrupting the order. No cargo
            // quantities or worker stages are manufactured through the checkpoint.
            Assert.That(world.Residents.TryUnenroll(Person), Is.True);
            foreach (var helper in world.Construction.Workforce.WorkerSnapshots.Where(worker => worker.Id != Person))
                Assert.That(world.Construction.Workforce.SetPaused(helper.Id, true), Is.True);
            Assert.That(world.Facilities.TryDefineTable(Blueprint, 1, 1,
                new BuildSpecification(1, new[] { new ConstructionMaterial(Wood, Materials) })), Is.True);
            // The authored washbasin occupies x=0..2, the dining table x=5..7,
            // and the bed x=9..11. The supported gap at x=8 is unoccupied.
            Assert.That(world.Construction.TryAddSupply("cargo-recovery-store", new CellCoord(8, 1), Materials, out var error), Is.True, error);
            Assert.That(world.Construction.TryDepositSupply("cargo-recovery-store", Wood, Materials), Is.True);
            Assert.That(world.Construction.TryStart(Site, Blueprint, new CellCoord(18, 1), 0, out error), Is.True, error);
            Assert.That(world.Construction.Workforce.SetExternalDispatch(Person, true), Is.True);
            Assert.That(world.Construction.Workforce.TryAssignSite(Person, Site), Is.True);
            Until(world, () => Worker(world).Bag.Count(Wood) > 0 && Worker(world).Bag.FreeUnitsFor(Food) == 0,
                "The worker must physically fill its carrying capacity with construction stock.");
            int carried = Worker(world).Bag.Count(Wood);
            Assert.That(world.Construction.Workforce.SetPaused(Person, true), Is.True);
            Assert.That(world.Construction.Workforce.SetPaused(Person, false), Is.True);
            Assert.That(world.Construction.Workforce.SetExternalDispatch(Person, false), Is.True);
            Assert.That(Worker(world).ExternalDispatch, Is.False, "Fresh enrollment must acquire automatic dispatch ownership.");
            Assert.That(Worker(world).Bag.Count(Wood), Is.EqualTo(carried));
            Assert.That(world.Residents.TryEnroll(Person), Is.True);
            Assert.That(world.Residents.TrySetSchedule(Person, 0, 24, ResidentScheduleSlot.Work), Is.True);
            Assert.That(world.Residents.TrySetWorkPriority(Person, ResidentWorkKinds.Construction, 1), Is.True);

            // A valid interrupted episode can resume at food acquisition with cargo
            // from the preceding job and with hunger depleted during the interruption.
            var interrupted = GridWorldPersistence.CaptureForSceneReload(world);
            actor = interrupted.residents.actors.Single(row => row.id == Person);
            actor.fixationCause = cause;
            actor.breakdown = new SavedResidentBreakdown { definition = episode, phase = 1 };
            actor.needs.Single(need => need.id == "need:hunger").value = hunger;
            world = Restore(world, interrupted);
            Assert.That(Read(world).BreakdownPhase, Is.EqualTo(1));
            Assert.That(Worker(world).Bag.FreeUnitsFor(Food), Is.Zero);
            int initialFood = FoodUnits(world), initialMeals = Read(world).Meals;
            Assert.That(WoodUnitsIncludingConsumed(world), Is.EqualTo(Materials));

            Until(world, () => Read(world).BreakdownPhase == 3 && Worker(world).Bag.Count(Food) > 0,
                "Food security must clear the old cargo and physically acquire food instead of waiting forever.");
            Assert.That(Worker(world).Bag.Count(Wood), Is.Zero);
            Assert.That(WoodUnitsIncludingConsumed(world), Is.EqualTo(Materials));
            Assert.That(FoodUnits(world) + Read(world).Meals - initialMeals, Is.EqualTo(initialFood));
            int collected = Worker(world).Bag.Count(Food), meals = Read(world).Meals;
            double savedHunger = Need(world);
            world = Restore(world, GridWorldPersistence.CaptureForSceneReload(world));
            Assert.That(Read(world).BreakdownPhase, Is.EqualTo(3));
            Assert.That(Worker(world).Bag.Count(Food), Is.EqualTo(collected));
            Assert.That(Read(world).Meals, Is.EqualTo(meals));
            Assert.That(Need(world), Is.EqualTo(savedHunger).Within(1e-9));
            Assert.That(WoodUnitsIncludingConsumed(world), Is.EqualTo(Materials));

            Until(world, () => Read(world).FixationCause == null,
                "Actual food placement and meals must recover control after the interrupted episode.");
            Assert.That(Need(world), Is.GreaterThanOrEqualTo(.9 - 1e-5));
            Assert.That(Read(world).Meals, Is.GreaterThan(initialMeals));
            Assert.That(FoodUnits(world) + Read(world).Meals - initialMeals, Is.EqualTo(initialFood),
                "Only completed real meals may consume food across either reload.");
            Assert.That(world.Residents.GetRecentActivity(Person).Where(row => row.KindId == "journal:meal").Sum(row => row.Count),
                Is.EqualTo(Read(world).Meals - initialMeals), "Each completed meal must produce one activity record.");
            Until(world, () => world.Facilities.TryGetSnapshot(Site, out _) ||
                world.Construction.SiteSnapshots.Any(site => site.Id == Site && site.WorkDone > 0),
                "The recovered resident must actually resume construction work.");
            Assert.That(WoodUnitsIncludingConsumed(world), Is.EqualTo(Materials),
                "Returned, delivered and consumed construction materials must remain accounted for.");
        }

        private static GridWorld Restore(GridWorld world, GridWorldSaveData data)
        {
            var json = JsonUtility.FromJson<GridWorldSaveData>(JsonUtility.ToJson(data));
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(json, world, out var loaded, out var error), Is.True, error);
            return loaded;
        }

        private static int StockUnits(GridWorld world, string item) =>
            world.Construction.Ground.PileSnapshots.Sum(pile => pile.Inventory.Count(item)) +
            // A hauling facility is also registered as a construction supply under
            // the same instance ID. Its stock is counted by the facility snapshot.
            world.Construction.SupplySnapshots.Where(supply => !world.Facilities.TryGetSnapshot(supply.Id, out _))
                .Sum(supply => supply.Inventory.Count(item)) +
            world.Facilities.Snapshots.Sum(facility => facility.Inventory.Count(item)) +
            world.Construction.Workforce.WorkerSnapshots.Sum(worker => worker.Bag.Count(item)) +
            world.Construction.SiteSnapshots.Sum(site => site.Delivered.Count(item));

        private static int FoodUnits(GridWorld world) => StockUnits(world, Food);
        private static int WoodUnitsIncludingConsumed(GridWorld world) => StockUnits(world, Wood) +
            world.Construction.SiteSnapshots.Sum(site => site.Consumed(Wood)) +
            (world.Facilities.TryGetSnapshot(Site, out _) ? Materials : 0);

        private static ConstructionWorkerSnapshot Worker(GridWorld world)
        { Assert.That(world.Construction.Workforce.TryReadWorker(Person, out var worker), Is.True); return worker; }
        private static ResidentSnapshot Read(GridWorld world)
        { Assert.That(world.Residents.TryRead(Person, out var actor), Is.True); return actor; }
        private static double Need(GridWorld world)
        { Assert.That(world.Residents.TryReadNeed(Person, "need:hunger", out var value), Is.True); return value; }
        private static void Until(GridWorld world, Func<bool> done, string message)
        {
            for (int tick = 0; tick < 7000 && !done(); tick++) world.Tick(.1, Ambient);
            Assert.That(done(), Is.True, message + " Worker: " + Worker(world).Stage + " at " + Worker(world).Cell);
        }
    }
}
