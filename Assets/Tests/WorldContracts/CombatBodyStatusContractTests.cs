using System;
using System.Collections.Generic;
using DungeonStory.World.Combat;
using DungeonStory.World.Residents;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEngine;
namespace DungeonStory.World.ContractTests
{
    public sealed class CombatBodyStatusContractTests
    {
        private static CombatStatusDefinition Status() => new("#frost", "냉기", 10, 6, .5, 1,
            StatusStacking.Add, StatusDuration.Refresh, false,
            new[] { new CombatStatusModifier(CombatFactor.Movement, -.1, .1, 1) });
        private static ActorPopulation People(List<CombatEvent> events, CombatStatusDefinition status = null)
        {
            var plan = new BodyPlan("fighter", new[] { "core" }, new[] { "몸통" }, new[] { -1 }, new[] { 100d },
                new[] { "walk", "vital" }, new[] { 1d, 1d }, new[] { new[] { 1d, 1d } },
                physiology: new BodyPhysiologyRule(new[] { "vital" }, 0, 0, .1, .2, .3, .4, .1, .2));
            var people = new ActorPopulation(); people.ConfigureBodies(new[] { plan }, "fighter", "walk");
            people.Bodies.ConfigureCombatStatuses(new[] { status ?? Status() }, events.Add);
            return people;
        }
        [TestCase(1e-12)]
        [TestCase(0.25)]
        public void PeriodicEventsRespectActualElapsedTimeWithoutAbsoluteEpsilon(double interval)
        {
            var events = new List<CombatEvent>();
            var status = new CombatStatusDefinition("pulse", "pulse", 10, 10, 0, interval,
                StatusStacking.Add, StatusDuration.Refresh, false);
            var people = People(events, status);
            people.TrySpawn("resident", default, null, out var actor);
            people.Bodies.TryAddCombatStatus(actor.Id, "pulse", 3);
            people.AdvancePhysiology(interval / 2);
            Assert.That(events.FindAll(e => e.Kind == CombatEventKind.Interval), Is.Empty);
            people.AdvancePhysiology(interval / 2);
            Assert.That(events.FindAll(e => e.Kind == CombatEventKind.Interval).Count, Is.EqualTo(1));
            people.AdvancePhysiology(interval * 2);
            Assert.That(events.FindAll(e => e.Kind == CombatEventKind.Interval).Count, Is.EqualTo(3));
        }

        [Test]
        public void UnrepresentablePeriodicOutputCountFailsBeforeStatusMutation()
        {
            var events = new List<CombatEvent>();
            var status = new CombatStatusDefinition("pulse", "pulse", 10, 10, 0, double.Epsilon,
                StatusStacking.Add, StatusDuration.Refresh, false);
            var people = People(events, status);
            people.TrySpawn("resident", default, null, out var actor);
            people.Bodies.TryAddCombatStatus(actor.Id, "pulse", 3);
            events.Clear();
            Assert.Throws<OverflowException>(() => people.AdvancePhysiology(1));
            Assert.That(people.Bodies.ReadCombatStatus(actor.Id, "pulse"), Is.EqualTo(3));
            Assert.That(events, Is.Empty);
        }

        [Test] public void StatusChangesWalkingAndDecaysThroughBodyOwner()
        {
            var events = new List<CombatEvent>(); var people = People(events);
            Assert.That(people.TrySpawn("resident", default, null, out var actor), Is.True);
            double walking = actor.Walking;
            Assert.That(people.Bodies.TryAddCombatStatus(actor.Id, "#frost", 4), Is.True);
            Assert.That(actor.Walking, Is.EqualTo(walking * .6).Within(1e-8));
            people.AdvancePhysiology(2);
            Assert.That(people.Bodies.ReadCombatStatus(actor.Id, "#frost"), Is.EqualTo(3).Within(1e-8));
            Assert.That(actor.Walking, Is.EqualTo(walking * .7).Within(1e-8));
            Assert.That(events.FindAll(e => e.Kind == CombatEventKind.Interval).Count, Is.EqualTo(2));
            people.AdvancePhysiology(4);
            Assert.That(people.Bodies.ReadCombatStatus(actor.Id, "#frost"), Is.Zero);
            Assert.That(actor.Walking, Is.EqualTo(walking));
        }
        [Test] public void RestorePreservesDoseControlAndDoesNotPublishApplicationAgain()
        {
            var events = new List<CombatEvent>(); var people = People(events);
            people.TrySpawn("resident", default, null, out var actor);
            people.Bodies.TryAddCombatStatus(actor.Id, "#frost", 4);
            people.Bodies.TryApplyCombatControl(actor.Id, CombatControl.Flee, new CellCoord(5,2), 3);
            people.AdvancePhysiology(.4);
            var save = JsonUtility.FromJson<SavedBody>(JsonUtility.ToJson(actor.CaptureBody()));
            var replay = new List<CombatEvent>(); var restored = People(replay);
            Assert.That(restored.TryRestore(actor.Id, default, save, true, out _), Is.True);
            Assert.That(replay, Is.Empty);
            Assert.That(restored.Bodies.ReadCombatStatus(actor.Id, "#frost"), Is.EqualTo(3.8).Within(1e-8));
            Assert.That(restored.Bodies.TryReadCombatControl(actor.Id, out var control), Is.True);
            Assert.That(control.Threat, Is.EqualTo(new CellCoord(5,2)));
            Assert.That(control.Remaining, Is.EqualTo(2.6).Within(1e-8));
            restored.AdvancePhysiology(.6);
            Assert.That(replay.FindAll(e => e.Kind == CombatEventKind.Interval).Count, Is.EqualTo(1));
        }
        [Test] public void UnknownOrCorruptSavedStatusIsRejectedWithoutPublishingActor()
        {
            var events = new List<CombatEvent>(); var people = People(events);
            people.TrySpawn("resident", default, null, out var actor);
            people.Bodies.TryAddCombatStatus(actor.Id, "#frost", 2);
            var save = actor.CaptureBody(); save.combat.statuses[0].definition = "#missing";
            var restored = People(new());
            Assert.Throws<ArgumentException>(() => restored.TryRestore(actor.Id, default, save, true, out _));
            Assert.That(restored.TryFind(actor.Id, out _), Is.False);
            Assert.That(restored.TryRestore(actor.Id, default, actor.CaptureBody(), true, out _), Is.True);
        }
        [Test] public void FailedMultiStatusConsumptionDoesNotSpendFirstCost()
        {
            var people = People(new()); people.TrySpawn("resident", default, null, out var actor);
            people.Bodies.TryAddCombatStatus(actor.Id, "#frost", 3);
            Assert.That(people.Bodies.TryConsumeCombatStatuses(actor.Id, new[] { new CombatStatusCost("#frost", 2), new CombatStatusCost("#missing", 1) }), Is.False);
            Assert.That(people.Bodies.ReadCombatStatus(actor.Id, "#frost"), Is.EqualTo(3));
        }
        [Test] public void StatusInspectionReturnsDetachedValuesAndClearsMissingActor()
        {
            var people = People(new()); people.TrySpawn("resident", default, null, out var actor);
            people.Bodies.TryAddCombatStatus(actor.Id, "#frost", 3);
            var values = new List<CombatStatusSnapshot>();
            people.Bodies.CollectCombatStatuses(actor.Id, values);
            Assert.That(values.Count, Is.EqualTo(1));
            Assert.That(values[0].Label, Is.EqualTo("냉기"));
            var observed = values[0];
            people.AdvancePhysiology(1);
            Assert.That(observed.Amount, Is.EqualTo(3));
            Assert.That(observed.Remaining, Is.EqualTo(6));
            people.Bodies.CollectCombatStatuses("missing", values);
            Assert.That(values, Is.Empty);
            Assert.That(people.Bodies.ReadCombatStatus(actor.Id, "#frost"), Is.EqualTo(2.5));
        }
    }
}
