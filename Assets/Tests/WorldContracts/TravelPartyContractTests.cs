using System;
using System.Collections.Generic;
using DungeonStory.World.Travel;
using DungeonStory.World.WorldMap;
using NUnit.Framework;

namespace DungeonStory.Tests.WorldContracts
{
    public sealed class TravelPartyContractTests
    {
        private static HexWorld Map() => HexWorld.Generate(new HexWorldDefinition(4, 3, 1, "plain",
            new[] { new HexTerrain("plain", "평지", 1, 1, true, 0x669944) },
            new[] { new HexSiteRule("goal", "목표", 1, 3, true) }), 81);

        private static TravelSimulation Simulation(Func<string, double> movement = null)
        {
            var simulation = new TravelSimulation(movement ?? (_ => 1));
            simulation.Configure(Map(), new[]
            {
                new TravelPartyDefinition("scouts", "답사대", "settlement", new TravelProfile("walking", 1))
            });
            return simulation;
        }

        private static string Start(TravelSimulation simulation, string member, HexCoord from, HexCoord to)
        {
            Assert.That(simulation.Parties.TryStart("scouts", new[] { member }, from, to, out var id, out var reason), Is.True, reason);
            return id;
        }

        private static TravelPartyView Read(TravelSimulation simulation, string id)
        {
            Assert.That(simulation.Parties.TryRead(id, out var view), Is.True);
            return view;
        }

        private static void AssertAt(TravelSimulation simulation, HexCoord cell, params string[] expected)
        {
            var found = new List<TravelPartyView>();
            simulation.Parties.CollectAt(cell, found);
            Assert.That(found.ConvertAll(party => party.Id), Is.EquivalentTo(expected));
        }

        [Test]
        public void DistinctRoutesArriveAndRedirectWithoutRequiringHome()
        {
            var simulation = Simulation();
            var firstFrom = new HexCoord(-2, 0); var firstTo = new HexCoord(0, 0);
            var secondFrom = new HexCoord(1, -1); var secondTo = new HexCoord(1, 1);
            string first = Start(simulation, "a", firstFrom, firstTo);
            string second = Start(simulation, "b", secondFrom, secondTo);
            var arrivals = new List<TravelArrival>();
            simulation.Parties.CellReached += arrivals.Add;
            Assert.That(simulation.Parties.TryFinish(first, out _), Is.False);
            simulation.Advance(2);
            Assert.That(Read(simulation, first).Cell, Is.EqualTo(firstTo));
            Assert.That(Read(simulation, second).Cell, Is.EqualTo(secondTo));
            Assert.That(Read(simulation, first).Arrived, Is.True);
            Assert.That(Read(simulation, second).Arrived, Is.True);
            AssertAt(simulation, firstFrom);
            AssertAt(simulation, firstTo, first);
            Assert.That(arrivals.Exists(value => value.PartyId == first && value.CharacterId == "a" && value.Cell == firstTo), Is.True);
            Assert.That(simulation.Parties.TryRedirect(first, new HexCoord(-1, 0), out var reason), Is.True, reason);
            simulation.Advance(1);
            Assert.That(Read(simulation, first).Cell, Is.EqualTo(new HexCoord(-1, 0)));
            Assert.That(simulation.Parties.TryFinish(first, out reason), Is.True, reason);
            Assert.That(simulation.Parties.TryRead(first, out _), Is.False);
            AssertAt(simulation, new HexCoord(-1, 0));
            Start(simulation, "a", new HexCoord(-1, 0), firstTo);
        }

        [Test]
        public void MemberAlreadyTravellingRejectsSecondPartyWithoutChangingOriginal()
        {
            var simulation = Simulation();
            string first = Start(simulation, "a", new HexCoord(-2, 0), new HexCoord(2, 0));
            simulation.Advance(.5);
            var before = Read(simulation, first);
            long revision = simulation.Parties.Revision;
            Assert.That(simulation.Parties.TryStart("scouts", new[] { "b", "a" }, new HexCoord(0, 0),
                new HexCoord(1, 0), out var rejected, out var reason), Is.False);
            Assert.That(rejected, Is.Null);
            Assert.That(reason, Is.Not.Null.And.Not.Empty);
            var after = Read(simulation, first);
            Assert.That(after.Cell, Is.EqualTo(before.Cell));
            Assert.That(after.Destination, Is.EqualTo(before.Destination));
            Assert.That(after.Fraction, Is.EqualTo(before.Fraction));
            Assert.That(after.Members, Is.EqualTo(new[] { "a" }));
            Assert.That(simulation.Parties.Revision, Is.EqualTo(revision));
            AssertAt(simulation, before.Cell, first);
            Start(simulation, "b", new HexCoord(0, 0), new HexCoord(1, 0));
        }

        [Test]
        public void SmallStepsCompleteTheRouteWithoutStallingAtRoundedZero()
        {
            foreach (double pace in new[] { .56, 1, 1.3 })
            {
                var simulation = Simulation(_ => pace);
                var target = new HexCoord(4, 0);
                string id = Start(simulation, "walker", new HexCoord(-4, 0), target);
                for (int i = 0; i < 250 && !Read(simulation, id).Arrived; i++) simulation.Advance(.1);
                var view = Read(simulation, id);
                Assert.That(view.Arrived, Is.True, "pace " + pace + " remaining " + view.Remaining);
                Assert.That(view.Cell, Is.EqualTo(target));
                Assert.That(simulation.Parties.TryFinish(id, out var reason), Is.True, reason);
            }
        }

        [Test]
        public void HoldStopsBothPartiesRejectsForeignTokenAndResumesAfterRelease()
        {
            var simulation = Simulation();
            string first = Start(simulation, "a", new HexCoord(-2, 0), new HexCoord(2, 0));
            string second = Start(simulation, "b", new HexCoord(2, 0), new HexCoord(-2, 0));
            Assert.That(simulation.Parties.TryHoldPair(first, second, "encounter", out var hold, out var reason), Is.True, reason);
            var foreign = Simulation();
            string foreignA = Start(foreign, "a", new HexCoord(-2, 0), new HexCoord(2, 0));
            string foreignB = Start(foreign, "b", new HexCoord(2, 0), new HexCoord(-2, 0));
            Assert.That(foreign.Parties.TryHoldPair(foreignA, foreignB, "encounter", out var foreignHold, out reason), Is.True, reason);
            Assert.That(simulation.Parties.TryRelease(foreignHold, out reason), Is.False);
            Assert.That(reason, Is.Not.Null.And.Not.Empty);
            Assert.That(simulation.Parties.TryReadHold("encounter", out var current), Is.True);
            Assert.That(current, Is.SameAs(hold));
            Assert.That(simulation.Parties.TryRedirect(first, new HexCoord(0, 0), out _), Is.False);
            simulation.Advance(2);
            Assert.That(Read(simulation, first).Cell, Is.EqualTo(new HexCoord(-2, 0)));
            Assert.That(Read(simulation, second).Cell, Is.EqualTo(new HexCoord(2, 0)));
            Assert.That(Read(simulation, first).Held, Is.True);
            Assert.That(Read(simulation, second).Held, Is.True);
            Assert.That(simulation.Parties.TryRelease(hold, out reason), Is.True, reason);
            Assert.That(simulation.Parties.TryReadHold("encounter", out _), Is.False);
            simulation.Advance(1);
            Assert.That(Read(simulation, first).Cell, Is.EqualTo(new HexCoord(-1, 0)));
            Assert.That(Read(simulation, second).Cell, Is.EqualTo(new HexCoord(1, 0)));
        }

        [Test]
        public void RestorePreservesLogicalCellsMembersDestinationsAndHolds()
        {
            var original = Simulation();
            Assert.That(original.Parties.TryStart("scouts", new[] { "a", "b" }, new HexCoord(-2, 0),
                new HexCoord(2, 0), out var first, out var reason), Is.True, reason);
            string second = Start(original, "c", new HexCoord(2, 0), new HexCoord(-2, 0));
            original.Advance(1.25);
            Assert.That(original.Parties.TryHoldPair(first, second, "saved-encounter", out _, out reason), Is.True, reason);
            var restored = Simulation();
            restored.Restore(original.Capture());
            foreach (string id in new[] { first, second })
            {
                var before = Read(original, id); var after = Read(restored, id);
                Assert.That(after.Cell, Is.EqualTo(before.Cell));
                Assert.That(after.Destination, Is.EqualTo(before.Destination));
                Assert.That(after.Members, Is.EqualTo(before.Members));
                Assert.That(after.Held, Is.True);
                AssertAt(restored, after.Cell, id);
            }
            Assert.That(restored.Parties.Clock, Is.EqualTo(original.Parties.Clock));
            Assert.That(restored.Parties.TryReadHold("saved-encounter", out var hold), Is.True);
            restored.Advance(10);
            Assert.That(Read(restored, first).Cell, Is.EqualTo(Read(original, first).Cell));
            Assert.That(restored.Parties.TryRelease(hold, out reason), Is.True, reason);
            restored.Advance(10);
            Assert.That(Read(restored, first).Arrived, Is.True);
            Assert.That(Read(restored, second).Arrived, Is.True);
        }

        [Test]
        public void DuplicateSavedMemberIsRejectedWithoutReplacingLiveState()
        {
            var simulation = Simulation();
            string first = Start(simulation, "a", new HexCoord(-2, 0), new HexCoord(2, 0));
            string second = Start(simulation, "b", new HexCoord(2, 0), new HexCoord(-2, 0));
            simulation.Advance(.5);
            Assert.That(simulation.Parties.TryHoldPair(first, second, "live-encounter", out var hold, out var reason), Is.True, reason);
            var beforeFirst = Read(simulation, first); var beforeSecond = Read(simulation, second);
            double clock = simulation.Parties.Clock; long revision = simulation.Parties.Revision;
            var malformed = simulation.Capture();
            malformed.parties[1].members = new[] { malformed.parties[0].members[0] };
            Assert.Throws<ArgumentException>(() => simulation.Restore(malformed));
            Assert.That(Read(simulation, first).Members, Is.EqualTo(beforeFirst.Members));
            Assert.That(Read(simulation, second).Members, Is.EqualTo(beforeSecond.Members));
            Assert.That(Read(simulation, first).Cell, Is.EqualTo(beforeFirst.Cell));
            Assert.That(Read(simulation, second).Cell, Is.EqualTo(beforeSecond.Cell));
            Assert.That(Read(simulation, first).Fraction, Is.EqualTo(beforeFirst.Fraction));
            Assert.That(simulation.Parties.Clock, Is.EqualTo(clock));
            Assert.That(simulation.Parties.Revision, Is.EqualTo(revision));
            Assert.That(simulation.Parties.TryReadHold("live-encounter", out var current), Is.True);
            Assert.That(current, Is.SameAs(hold));
            AssertAt(simulation, beforeFirst.Cell, first);
            AssertAt(simulation, beforeSecond.Cell, second);
        }

        [Test]
        public void ZeroMovementOfInjuredMemberStopsPartyUntilRecovery()
        {
            double injuredRate = 1;
            var simulation = Simulation(member => member == "injured" ? injuredRate : 1);
            Assert.That(simulation.Parties.TryStart("scouts", new[] { "healthy", "injured" }, new HexCoord(-2, 0),
                new HexCoord(2, 0), out var id, out var reason), Is.True, reason);
            simulation.Advance(.25);
            var before = Read(simulation, id);
            injuredRate = 0;
            simulation.Advance(5);
            Assert.That(Read(simulation, id).Cell, Is.EqualTo(before.Cell));
            Assert.That(Read(simulation, id).Fraction, Is.EqualTo(before.Fraction));
            Assert.That(Read(simulation, id).Arrived, Is.False);
            AssertAt(simulation, before.Cell, id);
            injuredRate = 1;
            simulation.Advance(.75);
            Assert.That(Read(simulation, id).Cell, Is.EqualTo(new HexCoord(-1, 0)));
            simulation.Advance(3);
            Assert.That(Read(simulation, id).Arrived, Is.True);
        }
    }
}
