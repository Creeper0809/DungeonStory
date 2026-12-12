using System;
using System.Collections.Generic;
using DungeonStory.World.Travel;
using DungeonStory.World.WorldMap;
using NUnit.Framework;
using UnityEngine;

namespace DungeonStory.Tests.WorldContracts
{
    public sealed class TravelSiteCaptureContractTests
    {
        private sealed class Fixture
        {
            internal readonly HexWorld Map;
            internal readonly TravelSimulation Simulation;
            internal TravelParties Parties => Simulation.Parties;
            internal HexCoord SiteCell { get; }
            internal Fixture(bool assist = true)
            {
                Map = HexWorld.Generate(new HexWorldDefinition(3, 2, 1, "plain",
                    new[] { new HexTerrain("plain", "평지", 1, 1, true, 0x669944) },
                    new[] { new HexSiteRule("fort", "거점", 1, 2, true), new HexSiteRule("other", "다른 거점", 1, 2, false) }), 63);
                Assert.That(Map.TryGetSite("fort", out var site), Is.True); SiteCell = site.Cell;
                Simulation = new TravelSimulation(_ => 1);
                var profile = new TravelProfile("escort", 1, canAssist: assist, escortBurden: .25);
                Simulation.Configure(Map, new[]
                {
                    new TravelPartyDefinition("player", "아군", "player", profile),
                    new TravelPartyDefinition("enemy", "적군", "enemy", profile),
                    new TravelPartyDefinition("third", "다른 진영", "third", profile)
                });
            }
            internal string Start(string kind, params string[] members)
            {
                Assert.That(Parties.TryStart(kind, members, Map.Home, SiteCell, out var id, out var reason), Is.True, reason);
                return id;
            }
            internal TravelPartyView Read(string id) { Assert.That(Parties.TryRead(id, out var value), Is.True); return value; }
            internal TravelHold ArriveAndHold(string party, string owner = "siege")
            {
                Simulation.Advance(100);
                Assert.That(Read(party).Arrived, Is.True);
                Assert.That(Parties.TryHoldParty(party, owner, out var hold, out var reason), Is.True, reason);
                return hold;
            }
            internal void CaptureFollower(string winner, string loser, string owner)
            {
                Assert.That(Parties.TryHoldPair(winner, loser, owner, out var hold, out var reason), Is.True, reason);
                Assert.That(Parties.TryResolve(hold, Array.Empty<TravelRedirect>(),
                    new[] { new TravelCapture(winner, loser, "field:" + owner) }, out reason), Is.True, reason);
            }
            internal Fixture Reload(bool assist = true)
            {
                var copy = new Fixture(assist);
                copy.Simulation.Restore(JsonUtility.FromJson<TravelCheckpoint>(JsonUtility.ToJson(Simulation.Capture())));
                return copy;
            }
        }

        [Test]
        public void SingleSiteDetentionKeepsMembersOriginAndActualCellAcrossJsonRestore()
        {
            var f = new Fixture(); var party = f.Start("player", "a", "b");
            f.Simulation.Advance(100);
            Assert.That(f.Parties.TryRest(party, out var reason), Is.True, reason);
            var hold = f.ArriveAndHold(party);
            Assert.That(f.Parties.TryDetainAtSite(hold, party, "fort", "enemy", out reason), Is.True, reason);
            var captive = f.Read(party);
            Assert.That(captive.Members, Is.EqualTo(new[] { "a", "b" }));
            Assert.That(captive.Origin, Is.EqualTo(f.Map.Home));
            Assert.That(captive.Cell, Is.EqualTo(f.SiteCell));
            Assert.That(captive.Destination, Is.EqualTo(f.SiteCell));
            Assert.That(captive.Arrived, Is.True); Assert.That(captive.IsCaptive, Is.True);
            Assert.That(captive.CaptorFaction, Is.EqualTo("enemy")); Assert.That(captive.CaptureSite, Is.EqualTo("fort"));
            Assert.That(captive.Following, Is.Null); Assert.That(captive.Held, Is.False); Assert.That(captive.Resting, Is.False);
            Assert.That(f.Parties.TryRelease(hold, out _), Is.False);
            var at = new List<TravelPartyView>(); f.Parties.CollectAt(f.SiteCell, at); Assert.That(at, Is.Empty);
            Assert.That(f.Parties.TryStart("player", new[] { "a" }, f.Map.Home, f.SiteCell, out _, out _), Is.False);
            f = f.Reload();
            Assert.That(f.Read(party).Members, Is.EqualTo(captive.Members));
            Assert.That(f.Read(party).Origin, Is.EqualTo(captive.Origin));
            Assert.That(f.Read(party).Cell, Is.EqualTo(captive.Cell));
            Assert.That(f.Read(party).CaptorFaction, Is.EqualTo("enemy"));
            var invalid = f.Simulation.Capture(); invalid.parties[0].captorFaction = "unregistered";
            Assert.Throws<ArgumentException>(() => f.Simulation.Restore(invalid));
            Assert.That(f.Read(party).CaptorFaction, Is.EqualTo("enemy"));
        }

        [TestCase("foreign-hold")]
        [TestCase("unknown-faction")]
        [TestCase("same-faction")]
        [TestCase("wrong-site")]
        [TestCase("repeated")]
        [TestCase("not-arrived")]
        public void RejectedSiteDetentionPreservesTravelStateAndHold(string failure)
        {
            var f = new Fixture(); var party = f.Start("player", "a");
            TravelHold hold;
            if (failure == "not-arrived") Assert.That(f.Parties.TryHoldParty(party, "siege", out hold, out _), Is.True);
            else hold = f.ArriveAndHold(party);
            if (failure == "repeated") Assert.That(f.Parties.TryDetainAtSite(hold, party, "fort", "enemy", out _), Is.True);
            var suppliedHold = hold;
            if (failure == "foreign-hold")
            {
                var foreign = new Fixture(); suppliedHold = foreign.ArriveAndHold(foreign.Start("player", "other-a"));
            }
            var before = JsonUtility.ToJson(f.Simulation.Capture()); long revision = f.Parties.Revision;
            Assert.That(f.Parties.TryDetainAtSite(suppliedHold, party, failure == "wrong-site" ? "other" : "fort",
                failure == "unknown-faction" ? "missing" : failure == "same-faction" ? "player" : "enemy", out _), Is.False);
            Assert.That(f.Parties.Revision, Is.EqualTo(revision));
            Assert.That(JsonUtility.ToJson(f.Simulation.Capture()), Is.EqualTo(before));
            Assert.That(f.Parties.HoldsParty(hold, party), Is.EqualTo(failure != "repeated"));
        }

        [Test]
        public void SiteDetentionSettlesPreviousFollowersAndRecoversTheCaptorsOwnFaction()
        {
            var f = new Fixture(); var loser = f.Start("player", "defeated");
            var recovered = f.Start("enemy", "guard"); var captive = f.Start("third", "third-person");
            f.CaptureFollower(loser, recovered, "first"); f.CaptureFollower(loser, captive, "second");
            var hold = f.ArriveAndHold(loser);
            Assert.That(f.Parties.TryDetainAtSite(hold, loser, "fort", "enemy", out var reason), Is.True, reason);
            foreach (var id in new[] { loser, recovered, captive })
            {
                Assert.That(f.Read(id).Following, Is.Null); Assert.That(f.Read(id).Cell, Is.EqualTo(f.SiteCell));
                Assert.That(f.Read(id).CaptorFaction, Is.EqualTo("enemy")); Assert.That(f.Read(id).CaptureSite, Is.EqualTo("fort"));
                Assert.That(f.Read(id).Origin, Is.EqualTo(f.Map.Home));
            }
            Assert.That(f.Read(loser).IsCaptive, Is.True); Assert.That(f.Read(captive).IsCaptive, Is.True);
            Assert.That(f.Read(recovered).IsCaptive, Is.False);
            f = f.Reload();
            Assert.That(f.Read(recovered).Members, Is.EqualTo(new[] { "guard" }));
            Assert.That(f.Parties.TryFinish(recovered, out reason), Is.True, reason);
            Assert.That(f.Read(loser).Members, Is.EqualTo(new[] { "defeated" }));
        }

        [TestCase(true)]
        [TestCase(false)]
        public void RescuedGroupFollowsAtExistingAssistedPaceAndSettlesOnArrival(bool assist)
        {
            var f = new Fixture(assist); var captive = f.Start("player", "saved-a", "saved-b");
            var captureHold = f.ArriveAndHold(captive);
            Assert.That(f.Parties.TryDetainAtSite(captureHold, captive, "fort", "enemy", out _), Is.True);
            var rescuer = f.Start("player", "rescuer");
            var before = JsonUtility.ToJson(f.Simulation.Capture());
            Assert.That(f.Parties.TryRecoverAtSite(captive, rescuer, "fort", out _), Is.False);
            Assert.That(JsonUtility.ToJson(f.Simulation.Capture()), Is.EqualTo(before));
            var rescueHold = f.ArriveAndHold(rescuer, "rescue");
            before = JsonUtility.ToJson(f.Simulation.Capture());
            Assert.That(f.Parties.TryRecoverAtSite(captive, rescuer, "other", out _), Is.False);
            Assert.That(JsonUtility.ToJson(f.Simulation.Capture()), Is.EqualTo(before));
            Assert.That(f.Parties.TryRecoverAtSite(captive, rescuer, "fort", out var reason), Is.True, reason);
            Assert.That(f.Parties.HoldsParty(rescueHold, rescuer), Is.True);
            Assert.That(f.Read(captive).IsCaptive, Is.False); Assert.That(f.Read(captive).Following, Is.EqualTo(rescuer));
            before = JsonUtility.ToJson(f.Simulation.Capture());
            Assert.That(f.Parties.TryRecoverAtSite(captive, rescuer, "fort", out _), Is.False);
            Assert.That(JsonUtility.ToJson(f.Simulation.Capture()), Is.EqualTo(before));
            Assert.That(f.Parties.TryResume(rescueHold, new[] { new TravelRedirect(rescuer, f.Map.Home) }, out reason), Is.True, reason);
            f = f.Reload(assist);
            f.Simulation.Advance(.1);
            Assert.That(f.Read(captive).Cell, Is.EqualTo(f.Read(rescuer).Cell));
            Assert.That(f.Read(captive).Fraction, Is.EqualTo(f.Read(rescuer).Fraction));
            Assert.That(f.Read(rescuer).Fraction, assist ? Is.EqualTo(.1 / 1.5).Within(1e-9) : Is.Zero);
            if (!assist) return;
            f.Simulation.Advance(100);
            Assert.That(f.Read(rescuer).Arrived, Is.True);
            Assert.That(f.Parties.TryFinish(rescuer, out reason), Is.True, reason);
            Assert.That(f.Read(captive).Following, Is.Null); Assert.That(f.Read(captive).Cell, Is.EqualTo(f.Map.Home));
            foreach (var member in new[] { "saved-a", "saved-b" })
                Assert.That(f.Parties.TryTransferArrivedMember(captive, member, () => true, out reason), Is.True, reason);
            Assert.That(f.Parties.TryRead(captive, out _), Is.False);
        }
    }
}
