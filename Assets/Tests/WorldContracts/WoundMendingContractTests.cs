using System.Linq;
using System;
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
    public static class WoundMendingContractTests
    {
        private const string Doctor = "wound-doctor", Patient = "wound-patient", Hand = "hand:left";
        private const string Sutures = "surgery:wound-repair", Dressing = "treatment:wound-dressing", Bandage = "item:wound-dressing";
        private static readonly EnvironmentStepInputs Air = new(20, 70);

        public static void Verify()
        {
            ClosureStopsIncubationAndRestoresOnlyThePrescribedHealthOverTime();
            FreshTraumaAndSeveranceInterruptRecovery();
            BasicCareConsumesADressingAndRelievesBloodLossWithoutRepairingTissue();
            DressingMarksOnlySuccessfulTreatmentAndSurvivesRestore();
            DressingClearsWhenTissueHealsIsReinjuredOrIsRemoved();
            InvalidSavedDressingIsRejectedWithoutRegisteringAnActor();
        }

        private static ActorPopulation DressingPopulation()
        {
            var people = new ActorPopulation();
            var plan = new BodyPlan("dressing-body", new[] { "left", "right" }, new[] { "왼손", "오른손" },
                new[] { -1, -1 }, new[] { 10d, 10d }, new[] { "walk" }, new[] { 1d },
                new[] { new[] { .5d }, new[] { .5d } },
                physiology: new BodyPhysiologyRule(new[] { "walk" }, .5, .01, .25, .4, .45, .6, .1, .3));
            people.ConfigureBodies(new[] { plan }, "dressing-body", "walk");
            return people;
        }

        private static bool Dressed(ActorPopulation people, string slot)
        {
            Assert.That(people.Bodies.TryReadPart(Patient, slot, out var part), Is.True);
            return part.Dressed;
        }

        [Test]
        public static void DressingMarksOnlySuccessfulTreatmentAndSurvivesRestore()
        {
            var people = DressingPopulation();
            Assert.That(people.TrySpawn(Patient, default, null, out var actor), Is.True);
            Assert.That(people.TryDressWound(Patient, "left", .08), Is.False);
            Assert.That(Dressed(people, "left"), Is.False);
            Assert.That(people.Bodies.TryInjure(Patient, "left", 2), Is.True);
            Assert.That(people.Bodies.TryReadVitals(Patient, out var wounded), Is.True);
            Assert.That(wounded.BloodLoss, Is.EqualTo(.1).Within(1e-9));
            Assert.That(people.TryDressWound(Patient, "left", 0), Is.False);
            Assert.That(Dressed(people, "left"), Is.False);
            Assert.That(people.TryDressWound(Patient, "right", .08), Is.False);
            Assert.That(people.TryDressWound(Patient, "left", .08), Is.True);
            Assert.That(Dressed(people, "left"), Is.True);
            Assert.That(Dressed(people, "right"), Is.False);
            var restored = DressingPopulation();
            Assert.That(restored.TryRestore(Patient, default, actor.CaptureBody(), true, out _), Is.True);
            Assert.That(Dressed(restored, "left"), Is.True);
            Assert.That(Dressed(restored, "right"), Is.False);
            var priorFormat = actor.CaptureBody();
            priorFormat.dressings = null;
            var migrated = DressingPopulation();
            Assert.That(migrated.TryRestore(Patient, default, priorFormat, true, out _), Is.True);
            Assert.That(Dressed(migrated, "left"), Is.False);
        }

        [Test]
        public static void DressingClearsWhenTissueHealsIsReinjuredOrIsRemoved()
        {
            foreach (string change in new[] { "heal", "injure", "sever" })
            {
                var people = DressingPopulation();
                Assert.That(people.TrySpawn(Patient, default, null, out var actor), Is.True);
                Assert.That(people.Bodies.TryInjure(Patient, "left", 2), Is.True);
                Assert.That(people.TryDressWound(Patient, "left", .08), Is.True);
                Assert.That(Dressed(people, "left"), Is.True);
                bool changed = change == "heal" ? people.Bodies.TryTreat(Patient, "left", 2)
                    : change == "injure" ? people.Bodies.TryInjure(Patient, "left", 1)
                    : people.Bodies.TrySever(Patient, "left");
                Assert.That(changed, Is.True, change);
                Assert.That(Dressed(people, "left"), Is.False, change);
                var restored = DressingPopulation();
                Assert.That(restored.TryRestore(Patient, default, actor.CaptureBody(), true, out _), Is.True, change);
                Assert.That(Dressed(restored, "left"), Is.False, change);
            }
        }

        [Test]
        public static void InvalidSavedDressingIsRejectedWithoutRegisteringAnActor()
        {
            var people = DressingPopulation();
            Assert.That(people.TrySpawn(Patient, default, null, out var actor), Is.True);
            Assert.That(people.Bodies.TryInjure(Patient, "left", 2), Is.True);
            foreach (var invalid in new[] { new[] { "unknown-slot" }, new[] { "left", "left" }, new[] { "right" } })
            {
                var saved = actor.CaptureBody();
                saved.dressings = invalid;
                var restored = DressingPopulation();
                Assert.Throws<ArgumentException>(() => restored.TryRestore(Patient, default, saved, true, out _));
                Assert.That(restored.TrySpawn(Patient, default, null, out _), Is.True);
            }
        }

        private static GridWorld World()
        {
            var catalog = AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>(
                "Assets/Settings/World/SandboxContent/WorldCatalog.asset");
            var world = catalog.CreateWorld(12, 1, new CellData(TerrainKind.Ground, CellArea.Interior));
            Assert.That(world.Construction.Workforce.TryAdd(Doctor, new CellCoord(4,0), 4), Is.True);
            Assert.That(world.Construction.Workforce.TryAdd(Patient, new CellCoord(5,0), 4), Is.True);
            Assert.That(world.Residents.TryEnroll(Patient), Is.True);
            Assert.That(world.Bodies.TryInjure(Patient, Hand, 10), Is.True);
            return world;
        }

        private static double Health(GridWorld world)
        {
            Assert.That(world.Bodies.TryReadPart(Patient, Hand, out var point), Is.True);
            return point.Health;
        }

        private static void Complete(GridWorld world, string operation, string stock)
        {
            Assert.That(world.Medicine.TryStart(operation, Doctor, Patient, Hand, stock, out var reason), Is.True, reason);
            for (int i = 0; i < 80 && world.Medicine.TryRead(Patient, out _); i++) world.Tick(.1, Air);
            Assert.That(world.Medicine.TryRead(Patient, out _), Is.False);
        }

        private static GridWorld Reload(GridWorld world)
        {
            var save = GridWorldPersistence.CaptureForSceneReload(world);
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(save, world, out var loaded, out var error), Is.True, error);
            return loaded;
        }

        [Test]
        public static void ClosureStopsIncubationAndRestoresOnlyThePrescribedHealthOverTime()
        {
            var world = World();
            Assert.That(world.Bodies.GetIllnessCount(Patient), Is.Positive);
            double start = Health(world);
            Complete(world, Sutures, null);
            Assert.That(Health(world), Is.EqualTo(start).Within(1e-8));
            Assert.That(world.Bodies.GetIllnessCount(Patient), Is.Zero);
            Assert.That(world.Medicine.TryStart(Sutures, Doctor, Patient, Hand, null, out _), Is.False);
            Assert.That(world.TryReadPerformance(Patient, "performance:medical:wound-recovery", out double rate), Is.True);
            world.Tick(1, Air);
            Assert.That(Health(world) - start, Is.EqualTo(.4 * rate).Within(1e-6));
            world = Reload(world);
            world.Tick(24, Air);
            Assert.That(Health(world), Is.EqualTo(start + 8).Within(1e-6));
            int Events() => world.Residents.GetRecentActivity(Patient).Count(e => e.Description.Contains("상처 기능 회복 완료"));
            Assert.That(Events(), Is.EqualTo(1));
            world = Reload(world);
            world.Tick(2, Air);
            Assert.That(Events(), Is.EqualTo(1));
            Assert.That(Health(world), Is.EqualTo(start + 8).Within(1e-6));
        }

        [Test]
        public static void FreshTraumaAndSeveranceInterruptRecovery()
        {
            foreach (bool sever in new[] { false, true })
            {
                var world = World();
                Complete(world, Sutures, null);
                world.Tick(1, Air);
                if (sever) Assert.That(world.Bodies.TrySever(Patient, Hand), Is.True);
                else Assert.That(world.Bodies.TryInjure(Patient, Hand, 1), Is.True);
                double before = Health(world);
                world = Reload(world);
                world.Tick(5, Air);
                Assert.That(Health(world), Is.EqualTo(before).Within(1e-8));
                Assert.That(world.Bodies.GetIllnessCount(Patient), Is.EqualTo(sever ? 0 : 1));
                Assert.That(world.Residents.GetRecentActivity(Patient).Any(e => e.Description.Contains("상처 기능 회복 완료")), Is.False);
            }
        }

        [Test]
        public static void BasicCareConsumesADressingAndRelievesBloodLossWithoutRepairingTissue()
        {
            var world = World();
            Assert.That(world.Construction.TryAddSupply("aid-stock", new CellCoord(3,0), 2, out var reason), Is.True, reason);
            Assert.That(world.Medicine.TryStart(Dressing, Doctor, Patient, Hand, "aid-stock", out _), Is.False);
            Assert.That(world.Bodies.TryReadPart(Patient, Hand, out var rejectedPart), Is.True);
            Assert.That(rejectedPart.Dressed, Is.False);
            Assert.That(world.Construction.TryDepositSupply("aid-stock", Bandage, 1), Is.True);
            var control = Reload(world);
            double before = Health(world);
            Complete(world, Dressing, "aid-stock");
            Assert.That(world.Bodies.TryReadPart(Patient, Hand, out var dressedPart), Is.True);
            Assert.That(dressedPart.Dressed, Is.True);
            control.Tick(1, Air);
            Assert.That(world.Bodies.TryReadVitals(Patient, out var treated), Is.True);
            Assert.That(control.Bodies.TryReadVitals(Patient, out var untreated), Is.True);
            Assert.That(untreated.BloodLoss - treated.BloodLoss, Is.EqualTo(.08).Within(1e-6));
            Assert.That(Health(world), Is.EqualTo(before));
            Assert.That(world.Construction.SupplySnapshots.Single(s => s.Id == "aid-stock").Inventory.Count(Bandage), Is.Zero);
        }
    }
}
