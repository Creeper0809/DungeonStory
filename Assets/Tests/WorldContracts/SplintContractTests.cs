using System;
using DungeonStory.World.Residents;
using NUnit.Framework;

namespace DungeonStory.Tests.WorldContracts
{
    public static class SplintContractTests
    {
        private const string Patient = "splint-patient";
        public static void Verify()
        {
            SplintRestoresSupportedContributionWithoutHealingOrStoppingBloodLoss();
            UnsupportedHealthyMissingZeroAndMechanicalPartsRejectSplints();
            HealingFreshTraumaAndSeveranceClearSplints();
            SplintsSurviveRestoreAndInvalidSavedAttachmentsAreRejected();
            InvalidSupportDefinitionsAreRejected();
        }

        private static BodyPlan Plan(double[] supports)
        {
            var replacement = new BodyImplantRule("mechanical-leg", "의족", new[] { "left" }, true, "walk", .8);
            return new BodyPlan("splint-body", new[] { "left", "right", "unsupported" }, new[] { "왼다리", "오른다리", "기타 조직" },
                new[] { -1, -1, -1 }, new[] { 10d, 10d, 10d }, new[] { "walk" }, new[] { 1d },
                new[] { new[] { .5d }, new[] { .5d }, new[] { 0d } },
                physiology: new BodyPhysiologyRule(new[] { "walk" }, .1, .01, .25, .4, .45, .6, .1, .3),
                implants: new[] { replacement }, splintSupports: supports);
        }

        private static ActorPopulation Population()
        {
            var people = new ActorPopulation();
            people.ConfigureBodies(new[] { Plan(new[] { .5, .25, 0 }) }, "splint-body", "walk");
            return people;
        }

        private static BodyPartSnapshot Part(ActorPopulation people, string slot)
        {
            Assert.That(people.Bodies.TryReadPart(Patient, slot, out var part), Is.True);
            return part;
        }

        private static void RejectSavedSplints(WorldActor actor, params string[] slots)
        {
            var saved = actor.CaptureBody(); saved.splints = slots;
            var rejected = Population();
            Assert.Throws<ArgumentException>(() => rejected.TryRestore(Patient, default, saved, true, out _));
            Assert.That(rejected.TrySpawn(Patient, default, null, out _), Is.True);
        }

        [Test]
        public static void SplintRestoresSupportedContributionWithoutHealingOrStoppingBloodLoss()
        {
            var people = Population();
            Assert.That(people.TrySpawn(Patient, default, null, out var actor), Is.True);
            Assert.That(people.Bodies.TryInjure(Patient, "left", 5), Is.True);
            Assert.That(actor.Walking, Is.EqualTo(.75).Within(1e-9));
            Assert.That(people.Bodies.TryReadVitals(Patient, out var before), Is.True);
            Assert.That(before.BloodLoss, Is.Positive);
            Assert.That(people.CanSplint(Patient, "left"), Is.True);
            Assert.That(people.TrySplint(Patient, "left"), Is.True);
            Assert.That(Part(people, "left").Health, Is.EqualTo(5));
            Assert.That(Part(people, "left").Splinted, Is.True);
            Assert.That(Part(people, "right").Splinted, Is.False);
            Assert.That(actor.Walking, Is.EqualTo(.875).Within(1e-9));
            Assert.That(people.Bodies.TryReadVitals(Patient, out var after), Is.True);
            Assert.That(after.BloodLoss, Is.EqualTo(before.BloodLoss));
            Assert.That(people.CanSplint(Patient, "left"), Is.False);
            Assert.That(people.TrySplint(Patient, "left"), Is.False);
            Assert.That(actor.Walking, Is.EqualTo(.875).Within(1e-9));
            Assert.That(people.CanRemoveSplint(Patient, "left"), Is.True);
            Assert.That(people.TryRemoveSplint(Patient, "left"), Is.True);
            Assert.That(Part(people, "left").Splinted, Is.False);
            Assert.That(actor.Walking, Is.EqualTo(.75).Within(1e-9));
            Assert.That(Part(people, "left").Health, Is.EqualTo(5));
            Assert.That(people.TryRemoveSplint(Patient, "left"), Is.False);
            // A second supported part uses its own authored coefficient through the same commands.
            Assert.That(people.Bodies.TryInjure(Patient, "right", 4), Is.True);
            Assert.That(people.TrySplint(Patient, "right"), Is.True);
            Assert.That(actor.Walking, Is.EqualTo(.6).Within(1e-9));
        }

        [Test]
        public static void UnsupportedHealthyMissingZeroAndMechanicalPartsRejectSplints()
        {
            var people = Population();
            Assert.That(people.TrySpawn(Patient, default, null, out var actor), Is.True);
            Assert.That(people.TrySplint(Patient, "left"), Is.False);
            Assert.That(people.TrySplint(Patient, "unknown"), Is.False);
            Assert.That(people.Bodies.TryInjure(Patient, "unsupported", 5), Is.True);
            Assert.That(people.TrySplint(Patient, "unsupported"), Is.False);
            RejectSavedSplints(actor, "unsupported");
            Assert.That(people.Bodies.TryInjure(Patient, "left", 10), Is.True);
            Assert.That(people.TrySplint(Patient, "left"), Is.False);
            Assert.That(actor.Walking, Is.EqualTo(.5).Within(1e-9));
            RejectSavedSplints(actor, "left");
            Assert.That(people.Bodies.TrySever(Patient, "left"), Is.True);
            Assert.That(people.TrySplint(Patient, "left"), Is.False);
            RejectSavedSplints(actor, "left");
            Assert.That(people.TryInstallImplant(Patient, "left", "mechanical-leg"), Is.True);
            Assert.That(people.Bodies.TryInjure(Patient, "left", 5), Is.True);
            double mechanicalWalking = actor.Walking;
            Assert.That(people.CanSplint(Patient, "left"), Is.False);
            Assert.That(people.TrySplint(Patient, "left"), Is.False);
            Assert.That(Part(people, "left").Splinted, Is.False);
            Assert.That(actor.Walking, Is.EqualTo(mechanicalWalking));
            RejectSavedSplints(actor, "left");
        }

        [Test]
        public static void HealingFreshTraumaAndSeveranceClearSplints()
        {
            foreach (string action in new[] { "heal", "injure", "sever" })
            {
                var people = Population();
                Assert.That(people.TrySpawn(Patient, default, null, out var actor), Is.True);
                Assert.That(people.Bodies.TryInjure(Patient, "left", 5), Is.True);
                Assert.That(people.TrySplint(Patient, "left"), Is.True);
                bool changed = action == "heal" ? people.Bodies.TryTreat(Patient, "left", 5)
                    : action == "injure" ? people.Bodies.TryInjure(Patient, "left", 1)
                    : people.Bodies.TrySever(Patient, "left");
                Assert.That(changed, Is.True, action);
                Assert.That(Part(people, "left").Splinted, Is.False, action);
                Assert.That(people.CanRemoveSplint(Patient, "left"), Is.False, action);
                Assert.That(actor.Walking, Is.EqualTo(action == "heal" ? 1 : action == "injure" ? .7 : .5).Within(1e-9), action);
                var restored = Population();
                Assert.That(restored.TryRestore(Patient, default, actor.CaptureBody(), true, out _), Is.True);
                Assert.That(Part(restored, "left").Splinted, Is.False, action);
            }
        }

        [Test]
        public static void SplintsSurviveRestoreAndInvalidSavedAttachmentsAreRejected()
        {
            var people = Population();
            Assert.That(people.TrySpawn(Patient, default, null, out var actor), Is.True);
            Assert.That(people.Bodies.TryInjure(Patient, "left", 5), Is.True);
            Assert.That(people.TrySplint(Patient, "left"), Is.True);
            var restored = Population();
            Assert.That(restored.TryRestore(Patient, default, actor.CaptureBody(), true, out var resumed), Is.True);
            Assert.That(Part(restored, "left").Splinted, Is.True);
            Assert.That(Part(restored, "left").Health, Is.EqualTo(5));
            Assert.That(resumed.Walking, Is.EqualTo(.875).Within(1e-9));
            var oldSave = actor.CaptureBody(); oldSave.splints = null;
            var legacy = Population();
            Assert.That(legacy.TryRestore(Patient, default, oldSave, true, out var oldActor), Is.True);
            Assert.That(Part(legacy, "left").Splinted, Is.False);
            Assert.That(oldActor.Walking, Is.EqualTo(.75).Within(1e-9));
            foreach (var invalid in new[] { new[] { "unknown" }, new[] { "left", "left" }, new[] { "right" }, new[] { "unsupported" } })
            {
                RejectSavedSplints(actor, invalid);
            }
        }

        [Test]
        public static void InvalidSupportDefinitionsAreRejected()
        {
            foreach (var invalid in new[] { new[] { .5 }, new[] { double.NaN, 0, 0 }, new[] { -.1, 0, 0 }, new[] { 1.1, 0, 0 } })
                Assert.Throws<ArgumentException>(() => Plan(invalid));
        }
    }
}
