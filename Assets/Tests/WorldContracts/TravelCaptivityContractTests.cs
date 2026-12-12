using System;
using DungeonStory.World.Travel;
using DungeonStory.World.WorldMap;
using NUnit.Framework;
using UnityEngine;

namespace DungeonStory.Tests.WorldContracts
{
    public sealed class TravelCaptivityContractTests
    {
        private static TravelSimulation Simulation()
        {
            var map = HexWorld.Generate(new HexWorldDefinition(3, 2, 1, "plain",
                new[] { new HexTerrain("plain", "평지", 1, 1, true, 0x669944) },
                new[] { new HexSiteRule("goal", "목표", 1, 2, true) }), 63);
            var simulation = new TravelSimulation(_ => 1);
            var profile = new TravelProfile("escort", 1, canAssist: true);
            simulation.Configure(map, new[]
            {
                new TravelPartyDefinition("friendly", "아군", "ally", profile),
                new TravelPartyDefinition("enemy", "적군", "hostile", profile)
            });
            return simulation;
        }
        private static string Start(TravelSimulation simulation, string kind, params string[] members)
        {
            Assert.That(simulation.Parties.TryStart(kind, members, new HexCoord(0, 0), new HexCoord(2, 0),
                out var id, out var reason), Is.True, reason);
            return id;
        }
        private static TravelPartyView Read(TravelSimulation simulation, string id)
        { Assert.That(simulation.Parties.TryRead(id, out var view), Is.True); return view; }
        private static void Capture(TravelSimulation simulation, string winner, string loser, string owner)
        {
            Assert.That(simulation.Parties.TryHoldPair(winner, loser, owner, out var hold, out var reason), Is.True, reason);
            Assert.That(simulation.Parties.TryResolve(hold, new[] { new TravelRedirect(winner, new HexCoord(2, 0)) },
                new[] { new TravelCapture(winner, loser, "field:" + owner) }, out reason), Is.True, reason);
        }
        private static void AssertFollows(TravelSimulation simulation, string follower, string carrier)
        {
            var group = Read(simulation, follower); var leader = Read(simulation, carrier);
            Assert.That(group.Following, Is.EqualTo(carrier));
            Assert.That(group.Cell, Is.EqualTo(leader.Cell));
            Assert.That(group.Next, Is.EqualTo(leader.Next));
            Assert.That(group.Fraction, Is.EqualTo(leader.Fraction));
            Assert.That(group.Destination, Is.EqualTo(leader.Destination));
        }

        [Test]
        public void LocalCaptureReturnValidatesBothJourneysBeforeAtomicAdmissionAndPreservesFollowerAfterJson()
        {
            var simulation=Simulation();int commits=0;
            Assert.That(simulation.Parties.TryStartCapturedReturn("enemy","friendly","captor","resident",new HexCoord(0,0),new HexCoord(2,0),"home",
                ()=>{commits++;return false;},out _,out _,out _),Is.False);
            Assert.That(commits,Is.EqualTo(1));
            var all=new System.Collections.Generic.List<TravelPartyView>();simulation.Parties.CollectParties(all);Assert.That(all,Is.Empty);
            Assert.That(simulation.Parties.TryStartCapturedReturn("missing","friendly","captor","resident",new HexCoord(0,0),new HexCoord(2,0),"home",
                ()=>{commits++;return true;},out _,out _,out _),Is.False);
            Assert.That(commits,Is.EqualTo(1));
            Assert.That(simulation.Parties.TryStartCapturedReturn("enemy","friendly","captor","resident",new HexCoord(0,0),new HexCoord(2,0),"home",
                ()=>{commits++;return true;},out var carrier,out var captive,out var reason),Is.True,reason);
            Assert.That(commits,Is.EqualTo(2));
            Assert.That(simulation.Parties.TryStartCapturedReturn("enemy","friendly","captor","resident",new HexCoord(0,0),new HexCoord(2,0),"home",
                ()=>{commits++;return true;},out _,out _,out _),Is.False);
            Assert.That(commits,Is.EqualTo(2),"An existing membership must reject before local ownership commits.");
            Assert.That(Read(simulation,captive).Members,Is.EqualTo(new[]{"resident"}));
            Assert.That(Read(simulation,captive).IsCaptive,Is.True);AssertFollows(simulation,captive,carrier);
            var saved=JsonUtility.FromJson<TravelCheckpoint>(JsonUtility.ToJson(simulation.Capture()));
            var restored=Simulation();restored.Restore(saved);AssertFollows(restored,captive,carrier);
            restored.Advance(100);Assert.That(Read(restored,carrier).Arrived,Is.True);AssertFollows(restored,captive,carrier);
        }

        [Test]
        public void CapturedOriginalMembersFollowWinnerAndContinueAfterVersionThreeJsonRestore()
        {
            var simulation = Simulation(); string winner = Start(simulation, "friendly", "escort");
            string loser = Start(simulation, "enemy", "captive-a", "captive-b");
            Capture(simulation, winner, loser, "first");
            Assert.That(Read(simulation, loser).IsCaptive, Is.True);
            Assert.That(Read(simulation, loser).CaptureSite, Is.EqualTo("field:first"));
            Assert.That(Read(simulation, loser).Members, Is.EqualTo(new[] { "captive-a", "captive-b" }));
            Assert.That(simulation.Parties.TryRedirect(loser, new HexCoord(-2, 0), out _), Is.False);
            Assert.That(simulation.Parties.TryHoldParty(loser, "independent", out _, out _), Is.False);
            Assert.That(simulation.Parties.TryFinish(loser, out _), Is.False);
            simulation.Advance(.5); AssertFollows(simulation, loser, winner);
            var saved = JsonUtility.FromJson<TravelCheckpoint>(JsonUtility.ToJson(simulation.Capture()));
            Assert.That(saved.version, Is.EqualTo(3));
            var restored = Simulation(); restored.Restore(saved);
            AssertFollows(restored, loser, winner);
            Assert.That(Read(restored, loser).Members, Is.EqualTo(new[] { "captive-a", "captive-b" }));
            restored.Advance(100);
            Assert.That(Read(restored, winner).Arrived, Is.True);
            AssertFollows(restored, loser, winner);
            Assert.That(Read(restored, loser).Cell, Is.EqualTo(new HexCoord(2, 0)));
        }

        [Test]
        public void FinishedCaptorSettlesCaptivesAndReceiptRemovesOnlyAcceptedMembers()
        {
            var simulation = Simulation(); string winner = Start(simulation, "friendly", "escort");
            string loser = Start(simulation, "enemy", "captive-a", "captive-b");
            Capture(simulation, winner, loser, "arrival"); simulation.Advance(100);
            Assert.That(simulation.Parties.TryFinish(winner, out var reason), Is.True, reason);
            var settled = Read(simulation, loser);
            Assert.That(settled.Following, Is.Null);
            Assert.That(settled.IsCaptive, Is.True);
            Assert.That(settled.Arrived, Is.True);
            Assert.That(settled.Cell, Is.EqualTo(new HexCoord(2, 0)));
            Assert.That(settled.CaptureSite, Is.EqualTo("field:arrival"));
            int attempts = 0;
            Assert.That(simulation.Parties.TryReceiveCaptive(loser, "captive-a", () => { attempts++; return false; }, out _), Is.False);
            Assert.That(attempts, Is.EqualTo(1));
            Assert.That(Read(simulation, loser).Members, Is.EqualTo(new[] { "captive-a", "captive-b" }));
            Assert.That(simulation.Parties.TryReceiveCaptive(loser, "captive-a", () => true, out reason), Is.True, reason);
            Assert.That(Read(simulation, loser).Members, Is.EqualTo(new[] { "captive-b" }));
            Assert.That(simulation.Parties.TryReceiveCaptive(loser, "captive-a", () => { Assert.Fail("Already received member must not be handed over twice."); return true; }, out _), Is.False);
            Assert.That(simulation.Parties.TryReceiveCaptive(loser, "captive-b", () => false, out _), Is.False);
            Assert.That(Read(simulation, loser).Cell, Is.EqualTo(new HexCoord(2, 0)));
            Assert.That(simulation.Parties.TryReceiveCaptive(loser, "captive-b", () => true, out reason), Is.True, reason);
            Assert.That(simulation.Parties.TryRead(loser, out _), Is.False);
        }

        [Test]
        public void MissingOrCyclicSavedCaptorRejectsWithoutReplacingLiveEscort()
        {
            var simulation = Simulation(); string winner = Start(simulation, "friendly", "escort");
            string loser = Start(simulation, "enemy", "captive"); Capture(simulation, winner, loser, "saved");
            simulation.Advance(.5);
            var before = Read(simulation, winner); long revision = simulation.Parties.Revision; double clock = simulation.Parties.Clock;
            var missing = simulation.Capture();
            foreach (var row in missing.parties) if (row.id == loser) row.following = "party:missing";
            Assert.Throws<ArgumentException>(() => simulation.Restore(missing));
            var cyclic = simulation.Capture();
            foreach (var row in cyclic.parties)
                if (row.id == winner) { row.following = loser; row.captured = true; row.captorFaction = "hostile"; row.captureSite = "field:cycle"; }
            Assert.Throws<ArgumentException>(() => simulation.Restore(cyclic));
            Assert.That(simulation.Parties.Revision, Is.EqualTo(revision));
            Assert.That(simulation.Parties.Clock, Is.EqualTo(clock));
            Assert.That(Read(simulation, winner).Cell, Is.EqualTo(before.Cell));
            Assert.That(Read(simulation, winner).Fraction, Is.EqualTo(before.Fraction));
            Assert.That(Read(simulation, winner).IsCaptive, Is.False);
            Assert.That(Read(simulation, loser).Members, Is.EqualTo(new[] { "captive" }));
            AssertFollows(simulation, loser, winner);
            simulation.Advance(100);
            Assert.That(Read(simulation, winner).Arrived, Is.True);
        }

        [Test]
        public void FriendlyRescueFlattensFollowersAndCapturesDefeatedCarrier()
        {
            var simulation = Simulation(); string enemy = Start(simulation, "enemy", "enemy-guard");
            string rescued = Start(simulation, "friendly", "rescued-a", "rescued-b");
            Capture(simulation, enemy, rescued, "taken");
            Assert.That(Read(simulation, rescued).IsCaptive, Is.True);
            string rescueParty = Start(simulation, "friendly", "rescuer");
            Capture(simulation, rescueParty, enemy, "rescue");
            Assert.That(Read(simulation, rescued).IsCaptive, Is.False);
            Assert.That(Read(simulation, rescued).Members, Is.EqualTo(new[] { "rescued-a", "rescued-b" }));
            Assert.That(Read(simulation, enemy).IsCaptive, Is.True);
            Assert.That(Read(simulation, enemy).Members, Is.EqualTo(new[] { "enemy-guard" }));
            Assert.That(Read(simulation, rescued).CaptorFaction, Is.EqualTo("ally"));
            AssertFollows(simulation, rescued, rescueParty);
            AssertFollows(simulation, enemy, rescueParty);
            simulation.Advance(100);
            Assert.That(Read(simulation, rescueParty).Arrived, Is.True);
            AssertFollows(simulation, rescued, rescueParty);
            AssertFollows(simulation, enemy, rescueParty);
        }
    }
}
