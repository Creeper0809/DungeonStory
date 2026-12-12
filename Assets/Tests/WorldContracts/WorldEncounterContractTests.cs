using System;
using System.Collections.Generic;
using System.Linq;
using DungeonStory.World.Encounters;
using DungeonStory.World.Travel;
using DungeonStory.World.WorldMap;
using NUnit.Framework;
using UnityEngine;

namespace DungeonStory.Tests.WorldContracts
{
    public sealed class WorldEncounterContractTests
    {
        private sealed class Operation : IEncounterAction
        {
            public string Id => "operation";
            internal int Starts, Cancels;
            internal bool RejectStart, Finished;
            public bool TryStart(EncounterContext context, out EncounterActionResult result, out string reason)
            {
                Starts++;
                if (RejectStart) { result = default; reason = "작업 중"; return false; }
                return TryRead(context, "job:" + context.Id, out result, out reason);
            }
            public bool TryRead(EncounterContext context, string id, out EncounterActionResult result, out string reason)
            { result = new EncounterActionResult(Finished, id, Finished ? "완료" : "진행 중"); reason = null; return id == "job:" + context.Id; }
            public bool TryCancel(EncounterContext context, string id, out EncounterActionResult result, out string reason)
            { Cancels++; result = new EncounterActionResult(true, id, "취소됨"); reason = null; return true; }
        }
        private sealed class Scenario
        {
            internal readonly HexWorld Map;
            internal readonly TravelSimulation Travel;
            internal readonly EncounterSimulation Simulation;
            internal EncounterDirector Encounters => Simulation.Encounters;
            internal Scenario(Operation operation, int playerSight = 2, int otherSight = 2, bool automatic = false)
            {
                Map = HexWorld.Generate(new HexWorldDefinition(4, 3, 1, "plain", new[] { new HexTerrain("plain", "평지", 1, 1, true, 0x779966) },
                    new[] { new HexSiteRule("goal", "목표", 1, 3, true) }), 91);
                Travel = new TravelSimulation(_ => 1);
                Travel.Configure(Map, new[] {
                    new TravelPartyDefinition("ours", "답사대", "player", new TravelProfile("walk", 1), !automatic),
                    new TravelPartyDefinition("theirs", "상대 부대", "other", new TravelProfile("walk", 1)) });
                var rule = new EncounterRule("contact", Array.Empty<EncounterCondition>(), new[] {
                    new EncounterOption("pass", "지나가기", new PassEncounterAction("pass")),
                    new EncounterOption("retreat", "회피", new RetreatEncounterAction("retreat")),
                    new EncounterOption("operation", "작업", operation) }, automatic ? "operation" : "pass");
                Simulation = new EncounterSimulation(Travel.Parties);
                Simulation.Configure(Map, new FactionRelations(Array.Empty<FactionRelation>(), FactionDisposition.Neutral), new[] {
                    new EncounterPartyPolicy("ours", new DistanceEncounterVisibility(playerSight), new[] { rule }),
                    new EncounterPartyPolicy("theirs", new DistanceEncounterVisibility(otherSight), new[] { rule }) });
            }
            internal string Start(string definition, string member, HexCoord from, HexCoord destination)
            { Assert.That(Travel.Parties.TryStart(definition, new[] { member }, from, destination, out var id, out var reason), Is.True, reason); return id; }
            internal void Advance(double seconds) { Travel.Advance(seconds); Simulation.Advance(); }
            internal void Contact()
            { Start("ours", "a", new HexCoord(0, 0), new HexCoord(1, 0)); Start("theirs", "b", new HexCoord(1, 0), new HexCoord(0, 0)); Advance(.6); }
            internal Scenario ReloadAutomatic(Operation operation)
            {
                var restored = new Scenario(operation, automatic: true);
                restored.Travel.Restore(Travel.Capture());
                restored.Simulation.Restore(Simulation.Capture(), restored.Map);
                return restored;
            }
            internal void AssertBothArrived()
            {
                var parties = new List<TravelPartyView>(); Travel.Parties.CollectParties(parties);
                Assert.That(parties.Count, Is.EqualTo(2));
                Assert.That(parties.All(p => p.Arrived && !p.Held && p.Cell != p.Origin), Is.True);
                Assert.That(Travel.Capture().holds, Is.Empty);
                Assert.That(Simulation.Capture().sessions, Is.Empty);
            }
        }

        [TestCase(false, false)]
        [TestCase(true, false)]
        [TestCase(true, true)]
        public void AutomaticContactCompletesOnceAfterAnOptionalStartRejection(bool rejectFirst, bool reload)
        {
            var operation = new Operation { RejectStart = rejectFirst, Finished = true };
            var game = new Scenario(operation, automatic: true);
            int resolved = 0;
            game.Encounters.Resolved += (_, __) => resolved++;
            game.Contact();
            Assert.That(operation.Starts, Is.EqualTo(1));
            Assert.That(resolved, Is.EqualTo(rejectFirst ? 0 : 1));
            if (rejectFirst)
            {
                var pending = game.Simulation.Capture().sessions.Single();
                Assert.That(pending.phase, Is.EqualTo((int)EncounterPhase.Choosing));
                Assert.That(pending.problem, Is.EqualTo("작업 중"));
                if (reload)
                {
                    game = game.ReloadAutomatic(operation);
                    game.Encounters.Resolved += (_, __) => resolved++;
                    Assert.That(operation.Starts, Is.EqualTo(1));
                }
                operation.RejectStart = false;
            }
            game.Advance(.1);
            Assert.That(resolved, Is.EqualTo(1));
            Assert.That(game.Travel.Capture().holds, Is.Empty);
            for (int i = 0; i < 20; i++) game.Advance(.1);
            Assert.That(operation.Starts, Is.EqualTo(rejectFirst ? 2 : 1));
            Assert.That(resolved, Is.EqualTo(1));
            game.AssertBothArrived();
        }

        [TestCase(false)]
        [TestCase(true)]
        public void RepeatedAutomaticRejectionReleasesBothWithoutResolvingOrRestarting(bool reload)
        {
            var operation = new Operation { RejectStart = true };
            var game = new Scenario(operation, automatic: true);
            game.Contact();
            if (reload) game = game.ReloadAutomatic(operation);
            int resolved = 0;
            game.Encounters.Resolved += (_, __) => resolved++;
            game.Advance(.1);
            Assert.That(game.Encounters.Problem, Does.Contain("작업 중"));
            Assert.That(game.Simulation.Capture().sessions, Is.Empty);
            Assert.That(game.Travel.Capture().holds, Is.Empty);
            game = game.ReloadAutomatic(operation);
            game.Encounters.Resolved += (_, __) => resolved++;
            for (int i = 0; i < 20; i++) game.Advance(.1);
            Assert.That(operation.Starts, Is.EqualTo(2));
            Assert.That(resolved, Is.Zero);
            game.AssertBothArrived();
        }

        [Test]
        public void RunningAutomaticContactResumesByOperationWithoutStartingItAgain()
        {
            var operation = new Operation();
            var game = new Scenario(operation, automatic: true);
            game.Contact();
            string id = game.Simulation.Capture().sessions.Single().operation;
            game = game.ReloadAutomatic(operation);
            game.Advance(.1);
            Assert.That(game.Encounters.OwnsOperation(id), Is.True);
            Assert.That(game.Travel.Capture().holds.Length, Is.EqualTo(1));
            operation.Finished = true;
            for (int i = 0; i < 20; i++) game.Advance(.1);
            Assert.That(operation.Starts, Is.EqualTo(1));
            Assert.That(game.Encounters.OwnsOperation(id), Is.False);
            game.AssertBothArrived();
        }

        [Test]
        public void RejectedPlayerChoiceWaitsForThePlayer()
        {
            var operation = new Operation { RejectStart = true };
            var game = new Scenario(operation); game.Contact();
            string id = game.Encounters.Sessions.Single().Id;
            Assert.That(game.Encounters.TryChoose(id, "operation", out _), Is.False);
            game.Advance(.1);
            Assert.That(game.Encounters.Sessions.Single().CanChoose, Is.True);
            Assert.That(game.Travel.Capture().holds.Length, Is.EqualTo(1));
            Assert.That(game.Encounters.TryChoose(id, "pass", out var reason), Is.True, reason);
            Assert.That(operation.Starts, Is.EqualTo(1));
        }

        [Test]
        public void OpposingTrafficMeetsOnTheEdgeAndPassingDoesNotFightOrRepeat()
        {
            var operation = new Operation(); var game = new Scenario(operation, 0, 0); game.Contact();
            var encounter = game.Encounters.Sessions.Single();
            Assert.That(encounter.Phase, Is.EqualTo(EncounterPhase.Choosing));
            Assert.That(operation.Starts, Is.Zero, "A physical contact cannot silently choose combat or trade.");
            Assert.That(game.Encounters.TryChoose(encounter.Id, "unknown", out var reason), Is.False);
            Assert.That(reason, Is.Not.Null.And.Not.Empty);
            Assert.That(game.Encounters.TryChoose(encounter.Id, "pass", out reason), Is.True, reason);
            for (int i = 0; i < 8; i++) game.Advance(.1);
            Assert.That(game.Encounters.Sessions.Count, Is.EqualTo(1));
            Assert.That(game.Encounters.Sessions[0].Phase, Is.EqualTo(EncounterPhase.Complete));
            Assert.That(game.Encounters.TryChoose(encounter.Id, "operation", out _), Is.False);
            Assert.That(operation.Starts, Is.Zero);
        }

        [Test]
        public void ObservationHasDirectionAndDoesNotHoldDistantParties()
        {
            var game = new Scenario(new Operation(), 2, 0); var observations = new List<EncounterObservation>();
            game.Encounters.Observed += observations.Add;
            string ours = game.Start("ours", "a", new HexCoord(-1, 0), new HexCoord(-1, 0));
            string other = game.Start("theirs", "b", new HexCoord(1, 0), new HexCoord(1, 0));
            game.Advance(.1);
            Assert.That(observations.Count, Is.EqualTo(1));
            Assert.That(observations[0].Observer, Is.EqualTo(ours));
            Assert.That(observations[0].Target, Is.EqualTo(other));
            Assert.That(observations[0].PlayerObserved, Is.True);
            Assert.That(game.Encounters.Sessions, Is.Empty);
            Assert.That(game.Travel.Parties.TryRead(ours, out var party) && !party.Held, Is.True);
        }

        [Test]
        public void RetreatResumesBothAndRedirectsOnlyTheChoosingParty()
        {
            var game = new Scenario(new Operation()); game.Contact();
            var encounter = game.Encounters.Sessions.Single();
            Assert.That(game.Encounters.TryChoose(encounter.Id, "retreat", out var reason), Is.True, reason);
            var parties = new List<TravelPartyView>(); game.Travel.Parties.CollectParties(parties);
            foreach (var party in parties)
            {
                Assert.That(party.Held, Is.False);
                if (party.Definition.PlayerControlled) Assert.That(party.Destination, Is.EqualTo(party.Origin));
            }
            for (int i = 0; i < 20; i++) game.Advance(.1);
            parties.Clear(); game.Travel.Parties.CollectParties(parties);
            Assert.That(parties.All(p => p.Arrived), Is.True);
        }

        [Test]
        public void ChoosingContactRestoresWithoutRecreatingOrResolvingIt()
        {
            var operation = new Operation(); var source = new Scenario(operation); source.Contact();
            string id = source.Encounters.Sessions.Single().Id;
            var restored = new Scenario(operation);
            restored.Travel.Restore(JsonUtility.FromJson<TravelCheckpoint>(JsonUtility.ToJson(source.Travel.Capture())));
            restored.Simulation.Restore(JsonUtility.FromJson<EncounterCheckpoint>(JsonUtility.ToJson(source.Simulation.Capture())), restored.Map);
            restored.Advance(.1);
            Assert.That(restored.Encounters.Sessions.Single().Id, Is.EqualTo(id));
            Assert.That(restored.Encounters.Sessions.Single().Phase, Is.EqualTo(EncounterPhase.Choosing));
            Assert.That(operation.Starts, Is.Zero);
            Assert.That(restored.Encounters.TryChoose(id, "pass", out var reason), Is.True, reason);
        }

        [Test]
        public void RunningActionResumesByOperationIdAndCompletesOnce()
        {
            var operation = new Operation(); var source = new Scenario(operation); source.Contact();
            string id = source.Encounters.Sessions.Single().Id;
            Assert.That(source.Encounters.TryChoose(id, "operation", out var reason), Is.True, reason);
            var restored = new Scenario(operation);
            restored.Travel.Restore(source.Travel.Capture());
            restored.Simulation.Restore(source.Simulation.Capture(), restored.Map);
            restored.Advance(.1);
            Assert.That(operation.Starts, Is.EqualTo(1));
            Assert.That(restored.Encounters.Sessions.Single().Phase, Is.EqualTo(EncounterPhase.Running));
            int resolved = 0; restored.Encounters.Resolved += (_, __) => resolved++;
            operation.Finished = true;
            restored.Advance(.1); restored.Advance(.1);
            Assert.That(resolved, Is.EqualTo(1));
            Assert.That(restored.Encounters.TryCancel(id, out _), Is.False);
            Assert.That(operation.Cancels, Is.Zero);
            var again = new Scenario(operation); again.Travel.Restore(restored.Travel.Capture());
            again.Simulation.Restore(restored.Simulation.Capture(), again.Map); again.Advance(2);
            Assert.That(operation.Starts, Is.EqualTo(1));
            Assert.That(again.Encounters.Sessions, Is.Empty, "The pair has not left contact and cannot trigger again after reload.");
        }

        [Test]
        public void WrongHeldPartiesRejectRestoreWithoutReplacingLiveEncounter()
        {
            var game = new Scenario(new Operation()); game.Contact();
            var before = game.Encounters.Sessions.Single();
            string third = game.Start("ours", "c", new HexCoord(2, 0), new HexCoord(2, 0));
            string fourth = game.Start("theirs", "d", new HexCoord(3, 0), new HexCoord(3, 0));
            Assert.That(game.Travel.Parties.TryHoldPair(third, fourth, "unrelated", out _, out var reason), Is.True, reason);
            var saved = game.Simulation.Capture(); saved.sessions[0].other = third;
            saved.blocked = new[] { new SavedEncounterPair { first = saved.sessions[0].decider, second = third } };
            Assert.Throws<ArgumentException>(() => game.Simulation.Restore(saved, game.Map));
            Assert.That(game.Encounters.Sessions.Single().Id, Is.EqualTo(before.Id));
            Assert.That(game.Encounters.TryChoose(before.Id, "pass", out reason), Is.True, reason);
        }
    }
}
