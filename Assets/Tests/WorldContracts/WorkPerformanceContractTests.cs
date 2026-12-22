using System;
using DungeonStory.World.Construction;
using DungeonStory.World.Content;
using DungeonStory.World.Environment;
using DungeonStory.World.Persistence;
using DungeonStory.World.Runtime;
using DungeonStory.World.Residents;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEditor;

namespace DungeonStory.Tests.WorldContracts
{
    public static class WorkPerformanceContractTests
    {
        private const string Worker = "pilot-worker", Site = "pilot-site";
        private const string Build = "proficiency:construction-engineering", Field = "proficiency:fieldwork";
        private static readonly EnvironmentStepInputs Ambient = new EnvironmentStepInputs(20, 70);
        private static CellCoord At(int x) => new CellCoord(x, 0);

        public static void Verify()
        {
            CapacityAndPracticeApplyToAcceptedLabour();
            InjuredCarrierKeepsLoadAndLearnsOnlyAtDelivery();
        }

        private static GridWorld StartWorld()
        {
            var catalog = AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>("Assets/Settings/World/SandboxContent/WorldCatalog.asset");
            Assert.That(catalog, Is.Not.Null);
            return catalog.CreateWorld(32, 1, new CellData(TerrainKind.Ground, CellArea.Interior));
        }

        private static double Experience(GridWorld world, string skill) =>
            CharacterPerformanceTests.SavedExperience(world, Worker, skill);

        private static ConstructionWorkerSnapshot Read(GridWorld world)
        {
            Assert.That(world.Construction.Workforce.TryReadWorker(Worker, out var worker), Is.True);
            return worker;
        }

        private static double Position(ConstructionWorkerSnapshot w) =>
            w.Cell.X + ((w.NextCell?.X ?? w.Cell.X) - w.Cell.X) * w.TravelFraction;

        private static GridWorld Restore(GridWorld world)
        {
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(GridWorldPersistence.CaptureForSceneReload(world), world,
                out var restored, out var reason), Is.True, reason);
            return restored;
        }

        [Test]
        public static void CapacityAndPracticeApplyToAcceptedLabour()
        {
            var world = StartWorld();
            var stages = new[] { new ConstructionStage("assembly", 40, Array.Empty<ConstructionMaterial>()) };
            Assert.That(world.Facilities.TryDefineTable("pilot-table", 1, 1, new BuildSpecification(stages)), Is.True);
            Assert.That(world.Construction.TryStart(Site, "pilot-table", At(8), 0, out var error), Is.True, error);
            Assert.That(world.Construction.Workforce.TryAdd(Worker, At(7), 4), Is.True);
            Assert.That(world.Construction.Workforce.SetExternalDispatch(Worker, true), Is.True);
            Assert.That(world.Construction.Workforce.TryAssignSite(Worker, Site), Is.True);
            double Work() => world.Construction.SiteSnapshots[0].WorkDone;

            void CheckTick(double capacity)
            {
                double before = Work();
                double practice = Experience(world, Build);
                // Construction uses its primary at 80% and secondary fieldwork at 20%.
                double skill = 1 + .8 * practice * .001 / .85;
                world.Tick(.1, Ambient);
                double accepted = Work() - before;
                Assert.That(accepted, Is.EqualTo(.1 * capacity * skill).Within(1e-8));
                Assert.That(world.Bodies.TryReadAge(Worker, out var age), Is.True);
                double expected = .08 * accepted * BodyAgingRule.LearningMultiplier(age.Years);
                Assert.That(Experience(world, Build) - practice, Is.EqualTo(expected).Within(1e-9));
            }

            CheckTick(1);
            Assert.That(world.Bodies.TryInjure(Worker, "eye:left", 6), Is.True);
            CheckTick(.95); // Visual contribution is .10, with half the authored vision remaining.
            Assert.That(world.Bodies.TryInjure(Worker, "hand:left", 12), Is.True);
            CheckTick(.625); // Precision at .5 caps the result at .25 + .75 * .5.
            Assert.That(world.Bodies.TryInjure(Worker, "hand:right", 12), Is.True);
            CheckTick(0);
            Assert.That(Read(world).Stage, Is.EqualTo(ConstructionWorkerStage.Building));
            world = Restore(world);
            CheckTick(0);
            Assert.That(world.Bodies.TryTreat(Worker, "hand:right", 12), Is.True);
            CheckTick(.625);

            var corrupt = GridWorldPersistence.CaptureForSceneReload(world);
            var row = corrupt.actorPractice[0].proficiencies[0];
            corrupt.actorPractice[0].proficiencies = new[] { row, row };
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(corrupt, world, out var rejected, out error), Is.False);
            Assert.That(rejected, Is.Null);
            Assert.That(error, Does.Contain("proficiency"));
            CheckTick(.625);
        }

        [Test]
        public static void InjuredCarrierKeepsLoadAndLearnsOnlyAtDelivery()
        {
            var world = StartWorld();
            Assert.That(world.Construction.TryAddSupply("woodpile", At(2), 8, out var error), Is.True, error);
            Assert.That(world.Construction.TryDepositSupply("woodpile", "wood", 4), Is.True);
            Assert.That(world.Construction.TryStart(Site, "table", At(25), 0, out error), Is.True, error);
            Assert.That(world.Construction.Workforce.TryAdd(Worker, At(3), 4), Is.True);
            Assert.That(world.Construction.Workforce.SetExternalDispatch(Worker, true), Is.True);
            Assert.That(world.Construction.Workforce.TryAssignSite(Worker, Site), Is.True);
            world.Tick(.1, Ambient);
            Assert.That(Read(world).Bag.Count("wood"), Is.EqualTo(4));
            Assert.That(world.Bodies.TryInjure(Worker, "arm:left", 22), Is.True);
            // The actual pickup holds movement for the shared contact interval.
            // Verify that pause separately, then measure one full second of walking.
            double pickupPosition = Position(Read(world));
            world.Tick(ItemHandlingPause.DefaultSeconds, Ambient);
            Assert.That(Position(Read(world)), Is.EqualTo(pickupPosition).Within(1e-8));
            Assert.That(Read(world).Bag.Count("wood"), Is.EqualTo(4));
            Assert.That(Experience(world, Field), Is.Zero);
            double start = Position(Read(world));
            world.Tick(1, Ambient);
            // One injured arm leaves .75 physical power and full walking capacity.
            Assert.That(Position(Read(world)) - start, Is.EqualTo(.8125).Within(1e-5));
            Assert.That(Experience(world, Field), Is.Zero);

            // Loss of consciousness interrupts this trip. Resume the same committed load after treatment and reload.
            Assert.That(world.Bodies.TryInjure(Worker, "brain", 12), Is.True);
            world = Restore(world);
            var stopped = Read(world);
            world.Tick(1, Ambient);
            Assert.That(Read(world).Cell, Is.EqualTo(stopped.Cell));
            Assert.That(Read(world).SiteId, Is.EqualTo(Site));
            Assert.That(Read(world).Bag.Count("wood"), Is.EqualTo(4));
            Assert.That(Experience(world, Field), Is.Zero);
            Assert.That(world.Bodies.TryTreat(Worker, "brain", 12), Is.True);
            for (int i = 0; i < 500 && Read(world).Bag.Total > 0; i++) world.Tick(.1, Ambient);
            Assert.That(world.Construction.SupplySnapshots[0].Inventory.Total, Is.Zero);
            Assert.That(world.Construction.SiteSnapshots[0].Delivered.Count("wood"), Is.EqualTo(4));
            Assert.That(world.Bodies.TryReadAge(Worker, out var age), Is.True);
            double deliveryXp = 4 * .08 * BodyAgingRule.LearningMultiplier(age.Years);
            Assert.That(Experience(world, Field), Is.EqualTo(deliveryXp).Within(1e-9));
            Assert.That(Experience(world, Build), Is.Zero);
            world = Restore(world);
            Assert.That(Experience(world, Field), Is.EqualTo(deliveryXp).Within(1e-9));
            Assert.That(Read(world).Bag.Total, Is.Zero);
            // A delivered load's secondary fieldwork experience increases the subsequent construction rate.
            world.Tick(.1, Ambient);
            Assert.That(world.Construction.SiteSnapshots[0].WorkDone,
                Is.EqualTo(.1 * .9375 * (1 + .2 * deliveryXp * .001 / .85)).Within(1e-8));
        }
    }
}
