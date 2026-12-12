using System;
using System.Linq;
using DungeonStory.World.Environment;
using DungeonStory.World.Persistence;
using DungeonStory.World.Residents;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEngine;

namespace DungeonStory.Tests.WorldContracts
{
    public static class ResidentBurdenTests
    {
        private const string Person = ResidentNeedTests.Person;
        private const string Stomach = "stomach", Left = "kidney:left", Right = "kidney:right";
        private const double Epsilon = 1e-5;
        private static readonly EnvironmentStepInputs Ambient = new EnvironmentStepInputs(20, 70);

        public static void Verify()
        {
            MildHungerDamagesTheStomachBelowTwentyPercentEvenInGoodMood();
            NutritionRelievesAcuteHungerWhileInjuryAndLastingDamagePersist();
            DrinkingAndMedicalTreatmentFollowTheKidneyRule();
            TwoNeedsShareAnInsectTorsoAndRetainTheirOwnTreatmentRules();
            InvalidBurdenRecordsLeaveTheResidentIntact();
        }

        private static GridWorld World(float hunger, float thirst = 0) => ResidentNeedTests.World(settings =>
        {
            ResidentNeedTests.HoldNeedsAtFraction(settings);
            ResidentNeedTests.ConfigureNeed(settings, ResidentNeedTests.Hunger, 1 - hunger, 0);
            ResidentNeedTests.ConfigureNeed(settings, ResidentNeedTests.Thirst, 1 - thirst, 0);
            settings.FindProperty("baseMood").floatValue = 1;
        });

        private static BodyPartSnapshot Part(GridWorld world, string slot, string actor = Person)
        {
            Assert.That(world.Bodies.TryReadPart(actor, slot, out var part), Is.True, slot);
            return part;
        }

        private static GridWorldSaveData Save(GridWorld world) =>
            JsonUtility.FromJson<GridWorldSaveData>(JsonUtility.ToJson(GridWorldPersistence.CaptureForSceneReload(world)));

        private static GridWorld Reload(GridWorld world)
        {
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(Save(world), world, out var restored, out var error),
                Is.True, error);
            return restored;
        }

        private static void ConsumeOne(GridWorld world, string item, string need)
        {
            const string table = "canteen";
            Assert.That(world.Facilities.TryPlaceForSetup(table, "table", new CellCoord(2, 0), 0, out var error), Is.True, error);
            Assert.That(world.Facilities.TryDepositItem(table, item, 1), Is.True, item);
            for (int i = 0; i < 150 && ResidentNeedTests.Read(world, Person, need) < .2; i++)
                world.Tick(.1, Ambient);
            Assert.That(ResidentNeedTests.Read(world, Person, need), Is.GreaterThan(.2), need);
            Assert.That(world.Facilities.TryGetSnapshot(table, out var facility), Is.True);
            Assert.That(facility.Inventory.Count(item), Is.Zero, item);
        }

        [Test]
        public static void MildHungerDamagesTheStomachBelowTwentyPercentEvenInGoodMood()
        {
            var boundary = World(.8f);
            boundary.Tick(10, Ambient);
            var healthy = Part(boundary, Stomach);
            Assert.That(healthy.Health, Is.EqualTo(healthy.MaxHealth));
            Assert.That(healthy.AcuteLoss, Is.Zero);

            var hungry = World(.81f);
            hungry.Tick(10, Ambient);
            Assert.That(hungry.Residents.TryRead(Person, out var actor), Is.True);
            Assert.That(actor.Mood, Is.EqualTo(1).Within(Epsilon));
            Assert.That(actor.FixationCause, Is.Null);
            var stomach = Part(hungry, Stomach);
            Assert.That(stomach.AcuteLoss, Is.EqualTo(.4).Within(Epsilon));
            Assert.That(stomach.LastingLoss, Is.Zero);
            Assert.That(stomach.Health, Is.EqualTo(healthy.MaxHealth - .4).Within(Epsilon));
            Assert.That(Part(hungry, Left).AcuteLoss, Is.Zero);
            Assert.That(Part(hungry, Right).AcuteLoss, Is.Zero);
            Assert.That(hungry.Bodies.TryTreat(Person, Stomach, 1), Is.False);
        }

        [Test]
        public static void NutritionRelievesAcuteHungerWhileInjuryAndLastingDamagePersist()
        {
            var world = World(1);
            Assert.That(world.Bodies.TryInjure(Person, Stomach, 2), Is.True);
            world.Tick(85, Ambient);
            world = Reload(world);
            world.Tick(5, Ambient);
            Assert.That(Part(world, Stomach).PermanentLoss, Is.EqualTo(0).Within(Epsilon));
            world.Tick(10, Ambient);
            Assert.That(Part(world, Stomach).PermanentLoss, Is.EqualTo(.1).Within(Epsilon));
            world.Tick(10, Ambient);
            var beforeMeal = Part(world, Stomach);
            Assert.That(beforeMeal.PermanentLoss, Is.EqualTo(.2).Within(Epsilon));
            Assert.That(beforeMeal.AcuteLoss, Is.EqualTo(4).Within(Epsilon));

            ConsumeOne(world, "meal", ResidentNeedTests.Hunger);
            var fed = Part(world, Stomach);
            world = Reload(world);
            var restored = Part(world, Stomach);
            Assert.That(restored.Health, Is.EqualTo(fed.Health).Within(Epsilon));
            Assert.That(restored.AcuteLoss, Is.EqualTo(fed.AcuteLoss).Within(Epsilon));
            Assert.That(restored.PermanentLoss, Is.EqualTo(fed.PermanentLoss).Within(Epsilon));
            world.Tick(5, Ambient);
            Assert.That(Part(world, Stomach).AcuteLoss, Is.EqualTo(fed.AcuteLoss - .6).Within(Epsilon));
            world.Tick(40, Ambient);
            var recovered = Part(world, Stomach);
            Assert.That(recovered.AcuteLoss, Is.Zero);
            Assert.That(recovered.PermanentLoss, Is.EqualTo(fed.PermanentLoss).Within(Epsilon));
            Assert.That(recovered.LastingLoss, Is.EqualTo(recovered.PermanentLoss).Within(Epsilon));
            Assert.That(recovered.Health, Is.EqualTo(beforeMeal.MaxHealth - 2 - fed.PermanentLoss).Within(Epsilon));
            Assert.That(world.Bodies.TryTreat(Person, Stomach, 100), Is.True);
            var treated = Part(world, Stomach);
            Assert.That(treated.Health, Is.EqualTo(beforeMeal.MaxHealth - fed.PermanentLoss).Within(Epsilon));
            Assert.That(treated.PermanentLoss, Is.EqualTo(fed.PermanentLoss).Within(Epsilon));
            Assert.That(world.Bodies.TryTreat(Person, Stomach, 1), Is.False);
        }

        [Test]
        public static void DrinkingAndMedicalTreatmentFollowTheKidneyRule()
        {
            var world = World(0, 1);
            world.Tick(140, Ambient);
            var left = Part(world, Left);
            var right = Part(world, Right);
            Assert.That(left.AcuteLoss, Is.EqualTo(2).Within(Epsilon));
            Assert.That(left.LastingLoss, Is.EqualTo(.1).Within(Epsilon));
            Assert.That(left.PermanentLoss, Is.Zero);
            Assert.That(right.Health, Is.EqualTo(left.Health).Within(Epsilon));
            var stomach = Part(world, Stomach);
            Assert.That(stomach.Health, Is.EqualTo(stomach.MaxHealth));

            Assert.That(world.Bodies.TryTreat(Person, Left, 100), Is.True);
            Assert.That(Part(world, Left).Health, Is.EqualTo(left.MaxHealth).Within(Epsilon));
            Assert.That(Part(world, Right).Health, Is.EqualTo(right.Health).Within(Epsilon));
            ConsumeOne(world, "drinking-water", ResidentNeedTests.Thirst);
            var hydrated = Part(world, Right);
            world.Tick(30, Ambient);
            var recovered = Part(world, Right);
            Assert.That(recovered.AcuteLoss, Is.Zero);
            Assert.That(recovered.LastingLoss, Is.EqualTo(hydrated.LastingLoss).Within(Epsilon));
            Assert.That(recovered.Health, Is.EqualTo(right.MaxHealth - hydrated.LastingLoss).Within(Epsilon));
            Assert.That(world.Bodies.TryTreat(Person, Right, 100), Is.True);
            Assert.That(Part(world, Right).Health, Is.EqualTo(right.MaxHealth).Within(Epsilon));
        }

        [Test]
        public static void TwoNeedsShareAnInsectTorsoAndRetainTheirOwnTreatmentRules()
        {
            var world = World(1, 1);
            const string insect = "beetle", torso = "torso";
            Assert.That(world.Construction.Workforce.TryAdd(insect, new CellCoord(5, 0), 4, bodyPlanId: "body:insect"), Is.True);
            Assert.That(world.Residents.TryEnroll(insect), Is.True);
            world.Tick(10, Ambient);
            world = Reload(world);
            var exposed = Part(world, torso, insect);
            Assert.That(exposed.AcuteLoss, Is.EqualTo(.6).Within(Epsilon));
            Assert.That(exposed.Health, Is.EqualTo(exposed.MaxHealth - .6).Within(Epsilon));
            Assert.That(world.Bodies.TryTreat(insect, torso, .1), Is.True);
            Assert.That(Part(world, torso, insect).AcuteLoss, Is.EqualTo(.5).Within(Epsilon));
            Assert.That(world.Bodies.TryTreat(insect, torso, 1), Is.True);
            Assert.That(Part(world, torso, insect).AcuteLoss, Is.EqualTo(.4).Within(Epsilon));
            Assert.That(world.Bodies.TryTreat(insect, torso, 1), Is.False);
        }

        [Test]
        public static void InvalidBurdenRecordsLeaveTheResidentIntact()
        {
            var world = World(1);
            world.Tick(10, Ambient);
            var original = Part(world, Stomach);
            void Reject(Action<SavedBody> corrupt)
            {
                var data = Save(world);
                corrupt(data.construction.workers.Single().body);
                Assert.That(GridWorldPersistence.TryRestoreForSceneReload(data, world, out var rejected, out var reason), Is.False);
                Assert.That(reason, Is.Not.Null.And.Not.Empty);
                Assert.That(rejected, Is.Null);
                Assert.That(Part(world, Stomach).Health, Is.EqualTo(original.Health));
            }
            Reject(body => body.burdens.Single().rule = "burden:unknown");
            Reject(body =>
            {
                var record = body.burdens.Single();
                body.burdens = new[] { record, record };
            });
        }
    }
}
