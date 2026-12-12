using System;
using System.Collections.Generic;
using DungeonStory.World.Residents;
using NUnit.Framework;

namespace DungeonStory.Tests.WorldContracts
{
    public static class IngestionHealthTests
    {
        public static void Verify()
        {
            IngestionIncubatesDespiteWoundHealingAndRestoresThenRecoversOnce();
            SafeItemsZeroChanceAndRejectedExposureDoNotCreateDisease();
            ExposureRandomSequenceAndActiveIllnessSurviveRestore();
        }
        private static ActorPopulation Population(double chance, double incubation, List<string> records)
        {
            var people = new ActorPopulation();
            people.BindHealthProgress((id, formula) => 1, (id, text) => records.Add(text), gas => false, (gas, cell) => 0);
            var rule = WoundIllnessRule.FromIngestion("gut-fever", "장열", "walk", "raw-water", chance, incubation, 3, .5);
            var plan = new BodyPlan("walker", new[] { "leg" }, new[] { "다리" }, new[] { -1 }, new[] { 10d },
                new[] { "walk" }, new[] { 1d }, new[] { new[] { 1d } }, illnesses: new[] { rule });
            people.ConfigureBodies(new[] { plan }, "walker", "walk");
            return people;
        }
        [Test]
        public static void IngestionIncubatesDespiteWoundHealingAndRestoresThenRecoversOnce()
        {
            var records = new List<string>();
            var people = Population(1, 2, records);
            Assert.That(people.TrySpawn("patient", default, null, out var actor), Is.True);
            Assert.That(people.TryExposeToIngestion(actor.Id, "raw-water"), Is.True);
            Assert.That(people.Bodies.TryInjure(actor.Id, "leg", 5), Is.True);
            Assert.That(people.Bodies.TryTreat(actor.Id, "leg", 5), Is.True);
            Assert.That(people.Bodies.GetIllnessCount(actor.Id), Is.EqualTo(1));
            people.AdvancePhysiology(1);
            var saved = actor.CaptureBody();
            var resumedRecords = new List<string>();
            var restored = Population(1, 2, resumedRecords);
            Assert.That(restored.TryRestore(actor.Id, default, saved, true, out var resumed), Is.True);
            Assert.That(restored.Bodies.TryReadIllness(actor.Id, 0, out var before) && !before.Active, Is.True);
            Assert.That(before.Progress, Is.EqualTo(1));
            restored.AdvancePhysiology(1);
            Assert.That(resumed.Walking, Is.EqualTo(.5));
            Assert.That(restored.TryExposeToIngestion(actor.Id, "raw-water", 10), Is.True);
            Assert.That(restored.Bodies.GetIllnessCount(actor.Id), Is.EqualTo(1));
            restored.AdvancePhysiology(3);
            Assert.That(restored.Bodies.GetIllnessCount(actor.Id), Is.Zero);
            Assert.That(resumed.Walking, Is.EqualTo(1));
            Assert.That(records, Is.Empty);
            Assert.That(resumedRecords, Is.EqualTo(new[] { "장열 발병", "장열 회복" }));
        }
        [Test]
        public static void SafeItemsZeroChanceAndRejectedExposureDoNotCreateDisease()
        {
            var people = Population(0, 0, new List<string>());
            Assert.That(people.TrySpawn("patient", default, null, out var actor), Is.True);
            Assert.That(people.TryExposeToIngestion("missing", "raw-water"), Is.False);
            Assert.That(people.TryExposeToIngestion(actor.Id, "raw-water", 0), Is.False);
            Assert.That(people.TryExposeToIngestion(actor.Id, " "), Is.False);
            Assert.That(actor.CaptureBody().ingestionRandomState, Is.Zero);
            Assert.That(people.TryExposeToIngestion(actor.Id, "boiled-water"), Is.True);
            Assert.That(actor.CaptureBody().ingestionRandomState, Is.Zero);
            Assert.That(people.TryExposeToIngestion(actor.Id, "raw-water", int.MaxValue), Is.True);
            Assert.That(people.Bodies.GetIllnessCount(actor.Id), Is.Zero);
            Assert.That(actor.CaptureBody().ingestionRandomState, Is.GreaterThan(0));
            Assert.Throws<ArgumentException>(() => WoundIllnessRule.FromIngestion("bad", "Bad", "walk", "water", double.NaN, 0, 1, .5));
        }
        [Test]
        public static void ExposureRandomSequenceAndActiveIllnessSurviveRestore()
        {
            var people = Population(.35, 0, new List<string>());
            Assert.That(people.TrySpawn("patient", default, null, out var actor), Is.True);
            Assert.That(people.TryExposeToIngestion(actor.Id, "raw-water", 2), Is.True);
            people.AdvancePhysiology(3);
            var saved = actor.CaptureBody();
            var restored = Population(.35, 0, new List<string>());
            Assert.That(restored.TryRestore(actor.Id, default, saved, true, out var resumed), Is.True);
            for (int i = 0; i < 12; i++)
            {
                Assert.That(people.TryExposeToIngestion(actor.Id, "raw-water", 2), Is.True);
                Assert.That(restored.TryExposeToIngestion(actor.Id, "raw-water", 2), Is.True);
                Assert.That(resumed.CaptureBody().ingestionRandomState, Is.EqualTo(actor.CaptureBody().ingestionRandomState));
                Assert.That(restored.Bodies.GetIllnessCount(actor.Id), Is.EqualTo(people.Bodies.GetIllnessCount(actor.Id)));
                var active = resumed.CaptureBody();
                var activeRestore = Population(.35, 0, new List<string>());
                Assert.That(activeRestore.TryRestore(actor.Id, default, active, true, out var copy), Is.True);
                Assert.That(copy.Walking, Is.EqualTo(resumed.Walking));
                people.AdvancePhysiology(3);
                restored.AdvancePhysiology(3);
            }
            var invalid = resumed.CaptureBody(); invalid.ingestionRandomState = -1;
            var rejected = Population(.35, 0, new List<string>());
            Assert.Throws<ArgumentException>(() => rejected.TryRestore(actor.Id, default, invalid, true, out _));
        }
    }
}
