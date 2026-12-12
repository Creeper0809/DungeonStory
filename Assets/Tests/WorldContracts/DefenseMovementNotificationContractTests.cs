using System;
using System.Collections.Generic;
using DungeonStory.World.Navigation;
using DungeonStory.World.Residents;
using DungeonStory.World.Spatial;
using NUnit.Framework;
namespace DungeonStory.Tests.WorldContracts
{
    public sealed class DefenseMovementNotificationContractTests
    {
        [Test] public void EveryCommittedStepPublishesItsActualCell_WhileCreationAndRestorePublishNoEntry()
        {
            var population = new ActorPopulation(); var moves = new List<(CellCoord from, CellCoord to)>();
            population.Moved += (id, from, to) =>
            {
                Assert.That(population.TryFind(id, out var present), Is.True);
                Assert.That(present.Cell, Is.EqualTo(to)); moves.Add((from, to));
            };
            Assert.That(population.TrySpawn("resident", new CellCoord(0, 0), null, out var actor), Is.True);
            Assert.That(moves, Is.Empty);
            actor.CompleteStep(new TraversalStep(new CellCoord(0, 0), new CellCoord(1, 0)));
            actor.CompleteStep(new TraversalStep(new CellCoord(1, 0), new CellCoord(2, 0)));
            Assert.That(moves, Has.Count.EqualTo(2));
            Assert.That(moves[0].to, Is.EqualTo(moves[1].from));
            var restored = new ActorPopulation(); int restoredEntries = 0;
            restored.Moved += (_, _, _) => restoredEntries++;
            Assert.That(restored.TryRestore("resident", actor.Cell, actor.CaptureBody(), 88, out _), Is.True);
            Assert.That(restoredEntries, Is.Zero);
        }
        [Test] public void ObserverFailureIsReported_AndOtherConsumersSeeTheCommittedStep()
        {
            var population = new ActorPopulation(); int errors = 0, observed = 0;
            population.BindMovementErrorReporter(_ => errors++);
            population.Moved += (_, _, _) => throw new InvalidOperationException("rejected observer");
            population.Moved += (_, _, _) => observed++;
            Assert.That(population.TrySpawn("resident", new CellCoord(0, 0), null, out var actor), Is.True);
            Assert.DoesNotThrow(() => actor.CompleteStep(new TraversalStep(new CellCoord(0, 0), new CellCoord(1, 0))));
            Assert.That(actor.Cell, Is.EqualTo(new CellCoord(1, 0)));
            Assert.That(errors, Is.EqualTo(1)); Assert.That(observed, Is.EqualTo(1));
        }
        [Test] public void VisitingAndDepartureInvalidatePresenceWithoutInventingMovement()
        {
            var population = new ActorPopulation(); int moves = 0;
            population.Moved += (_, _, _) => moves++;
            Assert.That(population.TrySpawn("visitor", new CellCoord(0, 0), null, out _), Is.True);
            long before = population.LocalActorsRevision;
            Assert.That(population.BeginVisit("visitor", () => new CellCoord(0, 0), true), Is.True);
            Assert.That(population.LocalActorsRevision, Is.GreaterThan(before)); before = population.LocalActorsRevision;
            Assert.That(population.EndVisit("visitor"), Is.True);
            Assert.That(population.LocalActorsRevision, Is.GreaterThan(before)); Assert.That(moves, Is.Zero);
        }
    }
}
