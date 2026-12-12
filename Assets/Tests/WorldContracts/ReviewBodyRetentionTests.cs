using DungeonStory.World.Residents;
using NUnit.Framework;

namespace DungeonStory.Tests.WorldContracts
{
    public sealed class ReviewBodyRetentionTests
    {
        private const string Visitor = "retained-visitor";

        private static ActorPopulation Population()
        {
            var people = new ActorPopulation();
            var plan = new BodyPlan("walker", new[] { "leg" }, new[] { "leg" }, new[] { -1 }, new[] { 10d },
                new[] { "walk" }, new[] { 1d }, new[] { new[] { 1d } }, mending: new BodyWoundMendingRule(1, "recovery"));
            people.ConfigureBodies(new[] { plan }, "walker", "walk");
            return people;
        }

        [TestCase(0)]
        [TestCase(1)]
        [TestCase(2)]
        [TestCase(3)]
        [TestCase(4)]
        public void CombatStateKeepsAbsentVisitorAndSurvivesReturn(int kind)
        {
            var people = Population();
            Assert.That(people.BeginVisit(Visitor, () => default, false), Is.True);
            Assert.That(people.TryApplyCombatStatus(Visitor, kind == 0 ? 1 : 0, kind == 1 ? 1 : 0,
                kind == 2 ? 1 : 0, kind == 3 ? 1 : 0, kind == 3 ? 1 : 0), Is.True);
            SavedBody saved = null;
            Assert.That(people.SuspendVisit(Visitor), Is.True);
            people.CaptureAway((id, body) => saved = body);
            if (kind == 4) saved.combat = new SavedCombatVitals { manaSpent = 1 };
            var restored = Population();
            Assert.That(restored.RestoreAway(Visitor, saved), Is.True);
            Assert.That(restored.HasPersistentPersonalState(Visitor), Is.True);
            Assert.That(restored.CanForgetAbsentVisitor(Visitor), Is.False);
            Assert.That(restored.TryForgetAbsentVisitor(Visitor), Is.False);
            Assert.That(restored.ReturnFromAway(Visitor, () => default), Is.True);
            Assert.That(restored.TryFind(Visitor, out var actor), Is.True);
            var combat = actor.CaptureBody().combat;
            Assert.That(combat, Is.Not.Null);
            Assert.That(combat.manaSpent + combat.suppression + combat.sedation + combat.manaBlocked + combat.burning, Is.GreaterThan(0));
        }

        [Test]
        public void HealthyVisitorCanBeForgottenButClosedWoundIsRetained()
        {
            var people = Population();
            Assert.That(people.BeginVisit(Visitor, () => default, false), Is.True);
            Assert.That(people.SuspendVisit(Visitor), Is.True);
            Assert.That(people.CanForgetAbsentVisitor(Visitor), Is.True);
            Assert.That(people.ReturnFromAway(Visitor, () => default), Is.True);
            Assert.That(people.Bodies.TryInjure(Visitor, "leg", 2), Is.True);
            Assert.That(people.TryCloseWound(Visitor, "leg", 1), Is.True);
            Assert.That(people.SuspendVisit(Visitor), Is.True);
            Assert.That(people.TryForgetAbsentVisitor(Visitor), Is.False);
            SavedBody saved = null;
            people.CaptureAway((id, body) => saved = body);
            Assert.That(saved.mending, Has.Length.EqualTo(1));
            var restored = Population();
            Assert.That(restored.RestoreAway(Visitor, saved), Is.True);
            Assert.That(restored.TryForgetAbsentVisitor(Visitor), Is.False);
        }

        [TestCase(0)]
        [TestCase(1)]
        [TestCase(2)]
        [TestCase(3)]
        [TestCase(4)]
        [TestCase(5)]
        public void BodylessRestoreRejectsCombatStateWithoutCreatingIdentity(int field)
        {
            var combat = new SavedCombatVitals();
            if (field == 0) combat.manaSpent = 1;
            if (field == 1) combat.suppression = 1;
            if (field == 2) combat.sedation = 1;
            if (field == 3) combat.manaBlocked = 1;
            if (field == 4) combat.burning = 1;
            if (field == 5) combat.burnPotency = 1;
            var people = new ActorPopulation();
            var saved = new SavedBody { sex = CharacterSex.Female, combat = combat };
            Assert.That(people.TryRestore(Visitor, default, saved, int.MaxValue, out var actor), Is.False);
            Assert.That(actor, Is.Null);
            Assert.That(people.HasIdentity(Visitor), Is.False);
            saved.combat = new SavedCombatVitals();
            Assert.That(people.TryRestore(Visitor, default, saved, int.MaxValue, out _), Is.True);
        }
    }
}
