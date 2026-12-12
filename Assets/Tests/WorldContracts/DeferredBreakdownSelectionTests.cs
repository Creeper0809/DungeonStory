using System;
using System.Linq;
using DungeonStory.World.Content;
using DungeonStory.World.Environment;
using DungeonStory.World.Persistence;
using DungeonStory.World.Residents;
using DungeonStory.World.Runtime;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace DungeonStory.Tests.WorldContracts
{
    public sealed class DeferredBreakdownSelectionTests
    {
        private const string Person = ResidentBreakdownEpisodeTests.ScenarioActor;
        private static readonly EnvironmentStepInputs Ambient = new(20, 70);

        [TestCase(false)]
        [TestCase(true)]
        public void PendingBreakdownSelectsOnRenderedDecisionFramesAndActuallyRecovers(bool reloadWhilePending)
        {
            var world = ResidentBreakdownEpisodeTests.Create(ResidentBreakdownKind.FoodBinge,
                configureEpisodes: OnlyFoodBinge);
            foreach (var helper in world.Construction.Workforce.WorkerSnapshots.Where(worker => worker.Id != Person))
                Assert.That(world.Construction.Workforce.SetPaused(helper.Id, true), Is.True);
            var saved = GridWorldPersistence.CaptureForSceneReload(world);
            var actor = saved.residents.actors.Single(row => row.id == Person);
            string causeId = actor.fixationCause;
            actor.breakdown = null;
            world = Restore(world, saved);
            int food = Food(world), meals = Read(world).Meals;
            double hunger = Hunger(world);
            string cause = Read(world).FixationCause;
            Assert.That(cause, Is.Not.Null);

            world.AdvanceFrame(.1, Ambient);
            Assert.That(Read(world).BreakdownId, Is.Null, "The work boundary prepares the episode without starting its target search.");
            Assert.That(Read(world).FixationCause, Is.EqualTo(cause));
            Assert.That(Food(world), Is.EqualTo(food));
            if (reloadWhilePending)
            {
                saved = GridWorldPersistence.CaptureForSceneReload(world);
                actor = saved.residents.actors.Single(row => row.id == Person);
                Assert.That(actor.fixationCause, Is.EqualTo(causeId));
                world = Restore(world, saved);
                Assert.That(Read(world).BreakdownId, Is.Null);
                Assert.That(Read(world).FixationCause, Is.EqualTo(cause));
                Assert.That(Hunger(world), Is.EqualTo(hunger).Within(1e-9));
                Assert.That(Food(world), Is.EqualTo(food));
                Assert.That(Read(world).Meals, Is.EqualTo(meals));
                // The scheduling queue is reconstructed from the durable cause.
                world.AdvanceFrame(.1, Ambient);
                Assert.That(Read(world).BreakdownId, Is.Null);
            }

            for (int frame = 0; frame < 20 && Read(world).BreakdownId == null; frame++)
                world.AdvanceFrame(.001, Ambient);
            Assert.That(Read(world).BreakdownKind, Is.EqualTo(ResidentBreakdownKind.FoodBinge),
                "A rendered decision slice must select the authored episode from the preserved cause.");
            string label = Read(world).BreakdownLabel;
            Assert.That(Food(world), Is.EqualTo(food), "Selecting an episode cannot consume its future meals.");
            Assert.That(Records(world, label + " 시작"), Is.EqualTo(1));

            for (int frame = 0; frame < 14000 && Read(world).FixationCause != null; frame++)
                world.AdvanceFrame(.05, Ambient);
            Assert.That(Read(world).FixationCause, Is.Null, Read(world).Action);
            Assert.That(Hunger(world), Is.GreaterThanOrEqualTo(.9 - 1e-5));
            int eaten = Read(world).Meals - meals;
            Assert.That(eaten, Is.GreaterThan(0), "Recovery must execute real meals after deferred selection.");
            Assert.That(Food(world) + eaten, Is.EqualTo(food));
            Assert.That(Records(world, label + " 회복"), Is.EqualTo(1));
            Assert.That(world.Residents.GetRecentActivity(Person).Where(row => row.KindId == "journal:meal").Sum(row => row.Count), Is.EqualTo(eaten));
            for (int frame = 0; frame < 40; frame++) world.AdvanceFrame(.05, Ambient);
            Assert.That(Records(world, label + " 시작"), Is.EqualTo(1));
            Assert.That(Records(world, label + " 회복"), Is.EqualTo(1), "Later decision slices must not repeat completion.");
        }

        private static void OnlyFoodBinge(ResidentDistressSO cause)
        {
            using var settings = new SerializedObject(cause);
            var episodes = settings.FindProperty("breakdowns");
            ResidentBreakdownSO selected = null;
            for (int i = 0; i < episodes.arraySize; i++)
            {
                var candidate = episodes.GetArrayElementAtIndex(i).objectReferenceValue as ResidentBreakdownSO;
                if (!candidate) continue;
                using var definition = new SerializedObject(candidate);
                if (definition.FindProperty("kind").enumValueIndex == (int)ResidentBreakdownKind.FoodBinge) selected = candidate;
            }
            Assert.That(selected, Is.Not.Null);
            episodes.arraySize = 1;
            episodes.GetArrayElementAtIndex(0).objectReferenceValue = selected;
            settings.ApplyModifiedPropertiesWithoutUndo();
        }
        private static GridWorld Restore(GridWorld world, GridWorldSaveData saved)
        {
            var json = JsonUtility.FromJson<GridWorldSaveData>(JsonUtility.ToJson(saved));
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(json, world, out var loaded, out var error), Is.True, error);
            return loaded;
        }
        private static ResidentSnapshot Read(GridWorld world)
        { Assert.That(world.Residents.TryRead(Person, out var resident), Is.True); return resident; }
        private static double Hunger(GridWorld world)
        { Assert.That(world.Residents.TryReadNeed(Person, "need:hunger", out var value), Is.True); return value; }
        private static int Records(GridWorld world, string description) =>
            world.Residents.GetRecentActivity(Person).Where(row => row.Description.Contains(description)).Sum(row => row.Count);
        private static int Food(GridWorld world) =>
            world.Facilities.Snapshots.Sum(facility => facility.Inventory.Count("food:grain")) +
            world.Construction.SupplySnapshots.Where(source => !world.Facilities.TryGetSnapshot(source.Id, out _)).Sum(source => source.Inventory.Count("food:grain")) +
            world.Construction.Ground.PileSnapshots.Sum(pile => pile.Inventory.Count("food:grain")) +
            world.Construction.Workforce.WorkerSnapshots.Sum(worker => worker.Bag.Count("food:grain"));
    }
}
