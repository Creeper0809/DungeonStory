using System;
using System.Collections.Generic;
using DungeonStory.World.Travel;
using DungeonStory.World.WorldMap;
using NUnit.Framework;
using UnityEngine;

namespace DungeonStory.Tests.WorldContracts
{
    public sealed class TravelTransferTests
    {
        private static readonly HexCoord Home = new(0, 0);
        private static readonly HexCoord Gate = new(2, 0);
        private static readonly HexCoord Goal = new(4, 0);

        private static TravelSimulation Simulation(Predicate<HexCoord> enabled = null)
        {
            var map = HexWorld.Generate(new HexWorldDefinition(4, 3, 1, "plain",
                new[] { new HexTerrain("plain", "평지", 1, 1, true, 0x669944) },
                new[] { new HexSiteRule("goal", "목표", 1, 3, true) }), 81);
            var simulation = new TravelSimulation(_ => 1, enabled);
            var profile = new TravelProfile("walking", 1, canAssist: true);
            simulation.Configure(map, new[]
            {
                new TravelPartyDefinition("friendly", "아군", "ally", profile),
                new TravelPartyDefinition("enemy", "적군", "hostile", profile)
            });
            return simulation;
        }

        private static string Start(TravelSimulation simulation, HexCoord from, HexCoord to,
            string kind = "friendly", params string[] members)
        {
            Assert.That(simulation.Parties.TryStart(kind, members.Length == 0 ? new[] { "walker" } : members,
                from, to, out var id, out var reason), Is.True, reason);
            return id;
        }

        private static TravelPartyView Read(TravelSimulation simulation, string id)
        {
            Assert.That(simulation.Parties.TryRead(id, out var view), Is.True);
            return view;
        }

        private static void AssertRejected(TravelSimulation simulation, string id, HexCoord target)
        {
            var before = Read(simulation, id);
            long revision = simulation.Parties.Revision;
            double clock = simulation.Parties.Clock;
            Assert.That(simulation.Parties.CanTransfer(id, target, out var reason), Is.False);
            Assert.That(reason, Is.Not.Null.And.Not.Empty);
            Assert.That(simulation.Parties.TryTransfer(id, target, out reason), Is.False);
            Assert.That(reason, Is.Not.Null.And.Not.Empty);
            var after = Read(simulation, id);
            Assert.That(after.Cell, Is.EqualTo(before.Cell));
            Assert.That(after.Next, Is.EqualTo(before.Next));
            Assert.That(after.Destination, Is.EqualTo(before.Destination));
            Assert.That(after.Fraction, Is.EqualTo(before.Fraction));
            Assert.That(after.Members, Is.EqualTo(before.Members));
            Assert.That(after.Held, Is.EqualTo(before.Held));
            Assert.That(after.Resting, Is.EqualTo(before.Resting));
            Assert.That(after.Following, Is.EqualTo(before.Following));
            Assert.That(after.IsCaptive, Is.EqualTo(before.IsCaptive));
            Assert.That(simulation.Parties.Revision, Is.EqualTo(revision));
            Assert.That(simulation.Parties.Clock, Is.EqualTo(clock));
        }

        [Test]
        public void OutwardTransferPreservesPartyMembersOriginAndMissionDestination()
        {
            var simulation = Simulation(cell => cell == Home || cell == Gate);
            string id = Start(simulation, Home, Goal, "friendly", "scout-a", "scout-b");
            var before = Read(simulation, id);
            long revision = simulation.Parties.Revision;
            Assert.That(simulation.Parties.CanTransfer(id, Gate, out var reason), Is.True, reason);
            Assert.That(simulation.Parties.Revision, Is.EqualTo(revision));
            Assert.That(simulation.Parties.TryTransfer(id, Gate, out reason), Is.True, reason);
            var after = Read(simulation, id);
            Assert.That(after.Id, Is.EqualTo(id));
            Assert.That(after.Members, Is.EqualTo(before.Members));
            Assert.That(after.Origin, Is.EqualTo(Home));
            Assert.That(after.Cell, Is.EqualTo(Gate));
            Assert.That(after.Destination, Is.EqualTo(Goal));
            Assert.That(after.Fraction, Is.Zero);
            Assert.That(after.Arrived, Is.False);
            var atHome = new List<TravelPartyView>();
            simulation.Parties.CollectAt(Home, atHome);
            Assert.That(atHome, Is.Empty);
            var atGate = new List<TravelPartyView>();
            simulation.Parties.CollectAt(Gate, atGate);
            Assert.That(atGate.ConvertAll(party => party.Id), Is.EqualTo(new[] { id }));
            simulation.Advance(2);
            Assert.That(Read(simulation, id).Cell, Is.EqualTo(Goal));
            Assert.That(Read(simulation, id).Arrived, Is.True);
        }

        [Test]
        public void ReturnTransferFromEnabledGateCompletesOriginalHomeRoute()
        {
            var simulation = Simulation(cell => cell == Home || cell == Gate);
            string id = Start(simulation, new HexCoord(3, 0), Home);
            simulation.Advance(1);
            Assert.That(Read(simulation, id).Cell, Is.EqualTo(Gate));
            Assert.That(simulation.Parties.TryTransfer(id, Home, out var reason), Is.True, reason);
            var arrived = Read(simulation, id);
            Assert.That(arrived.Cell, Is.EqualTo(Home));
            Assert.That(arrived.Destination, Is.EqualTo(Home));
            Assert.That(arrived.Origin, Is.EqualTo(new HexCoord(3, 0)));
            Assert.That(arrived.Arrived, Is.True);
            Assert.That(simulation.Parties.TryFinish(id, out reason), Is.True, reason);
            Assert.That(simulation.Parties.TryRead(id, out _), Is.False);
        }

        [Test]
        public void LockedEndpointsSameEndpointAndNonHomePairRejectWithoutMutation()
        {
            bool homeEnabled = true, gateEnabled = true;
            var simulation = Simulation(cell => cell == Home ? homeEnabled : cell == Goal || cell == Gate && gateEnabled);
            string id = Start(simulation, Home, Goal);
            gateEnabled = false; AssertRejected(simulation, id, Gate);
            gateEnabled = true; homeEnabled = false; AssertRejected(simulation, id, Gate);
            homeEnabled = true; AssertRejected(simulation, id, Home);
            Assert.That(simulation.Parties.TryTransfer(id, Gate, out var reason), Is.True, reason);
            AssertRejected(simulation, id, Goal);
            var disabled = Simulation();
            string disabledId = Start(disabled, Home, Goal);
            AssertRejected(disabled, disabledId, Gate);
        }

        [Test]
        public void MissingPartyRejectsWithoutMutation()
        {
            var simulation = Simulation(_ => true);
            long revision = simulation.Parties.Revision;
            Assert.That(simulation.Parties.CanTransfer("missing", Gate, out var reason), Is.False);
            Assert.That(reason, Is.Not.Null.And.Not.Empty);
            Assert.That(simulation.Parties.TryTransfer("missing", Gate, out reason), Is.False);
            Assert.That(reason, Is.Not.Null.And.Not.Empty);
            Assert.That(simulation.Parties.Revision, Is.EqualTo(revision));
        }

        [Test]
        public void MidEdgeHeldAndRestingPartiesRejectWithoutMutation()
        {
            var simulation = Simulation(_ => true);
            string id = Start(simulation, Home, Goal);
            Assert.That(simulation.Parties.TryHoldParty(id, "encounter", out var hold, out var reason), Is.True, reason);
            AssertRejected(simulation, id, Gate);
            Assert.That(simulation.Parties.TryRelease(hold, out reason), Is.True, reason);
            Assert.That(simulation.Parties.TryRest(id, out reason), Is.True, reason);
            AssertRejected(simulation, id, Gate);
            Assert.That(simulation.Parties.TryEndRest(id, out reason), Is.True, reason);
            simulation.Advance(.5);
            Assert.That(Read(simulation, id).Fraction, Is.GreaterThan(0));
            AssertRejected(simulation, id, Gate);
        }

        [Test]
        public void RescuedFriendlyFollowerCannotTransferIndependently()
        {
            var simulation = Simulation(_ => true);
            string enemy = Start(simulation, Home, Goal, "enemy", "enemy-guard");
            string rescued = Start(simulation, Home, Goal, "friendly", "rescued");
            Assert.That(simulation.Parties.TryHoldPair(enemy, rescued, "taken", out var first, out var reason), Is.True, reason);
            Assert.That(simulation.Parties.TryResolve(first, new[] { new TravelRedirect(enemy, Goal) },
                new[] { new TravelCapture(enemy, rescued, "field:taken") }, out reason), Is.True, reason);
            string rescuer = Start(simulation, Home, Goal, "friendly", "rescuer");
            Assert.That(simulation.Parties.TryHoldPair(rescuer, enemy, "rescue", out var second, out reason), Is.True, reason);
            Assert.That(simulation.Parties.TryResolve(second, new[] { new TravelRedirect(rescuer, Goal) },
                new[] { new TravelCapture(rescuer, enemy, "field:rescue") }, out reason), Is.True, reason);
            Assert.That(Read(simulation, rescued).IsCaptive, Is.False);
            Assert.That(Read(simulation, rescued).Following, Is.EqualTo(rescuer));
            AssertRejected(simulation, rescued, Gate);
            Assert.That(simulation.Parties.TryTransfer(rescuer, Gate, out reason), Is.True, reason);
            Assert.That(Read(simulation, rescued).Cell, Is.EqualTo(Gate));
            Assert.That(Read(simulation, rescued).Members, Is.EqualTo(new[] { "rescued" }));
            Assert.That(Read(simulation, enemy).Cell, Is.EqualTo(Gate));
        }
        [Test]
        public void CaptiveFollowerTransfersWithCarrierAndSettlesAfterJsonRestore()
        {
            var simulation = Simulation(_ => true);
            string carrier = Start(simulation, Home, Goal, "friendly", "escort");
            string captive = Start(simulation, Home, Goal, "enemy", "captive-a", "captive-b");
            Assert.That(simulation.Parties.TryHoldPair(carrier, captive, "capture", out var hold, out var reason), Is.True, reason);
            Assert.That(simulation.Parties.TryResolve(hold, new[] { new TravelRedirect(carrier, Goal) },
                new[] { new TravelCapture(carrier, captive, "field:capture") }, out reason), Is.True, reason);
            AssertRejected(simulation, captive, Gate);
            Assert.That(simulation.Parties.TryTransfer(carrier, Gate, out reason), Is.True, reason);
            Assert.That(Read(simulation, captive).Cell, Is.EqualTo(Gate));
            Assert.That(Read(simulation, captive).Following, Is.EqualTo(carrier));
            var checkpoint = JsonUtility.FromJson<TravelCheckpoint>(JsonUtility.ToJson(simulation.Capture()));
            var restored = Simulation(_ => true);
            restored.Restore(checkpoint);
            var follower = Read(restored, captive);
            Assert.That(follower.IsCaptive, Is.True);
            Assert.That(follower.Members, Is.EqualTo(new[] { "captive-a", "captive-b" }));
            Assert.That(follower.Origin, Is.EqualTo(Home));
            Assert.That(follower.CaptureSite, Is.EqualTo("field:capture"));
            Assert.That(follower.CaptorFaction, Is.EqualTo("ally"));
            Assert.That(follower.Following, Is.EqualTo(carrier));
            Assert.That(follower.Cell, Is.EqualTo(Gate));
            Assert.That(follower.Destination, Is.EqualTo(Goal));
            AssertRejected(restored, captive, Home);
            restored.Advance(10);
            Assert.That(restored.Parties.TryFinish(carrier, out reason), Is.True, reason);
            var settled = Read(restored, captive);
            Assert.That(settled.Cell, Is.EqualTo(Goal));
            Assert.That(settled.Following, Is.Null);
            Assert.That(settled.IsCaptive, Is.True);
            Assert.That(settled.Arrived, Is.True);
            Assert.That(settled.Members, Is.EqualTo(follower.Members));
            AssertRejected(restored, captive, Home);
        }
    }
}


