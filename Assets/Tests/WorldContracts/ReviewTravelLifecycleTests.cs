using System;
using System.Collections.Generic;
using DungeonStory.World.Inventory;
using DungeonStory.World.JourneyCare;
using DungeonStory.World.Travel;
using DungeonStory.World.WorldMap;
using NUnit.Framework;
using UnityEngine;
using Care = DungeonStory.World.JourneyCare.JourneyCare;

namespace DungeonStory.Tests.WorldContracts
{
    public sealed class ReviewTravelLifecycleTests
    {
        private static readonly HexCoord Home = new(0, 0), Gate = new(2, 0), Goal = new(4, 0);
        private static TravelSimulation Simulation()
        {
            var map = HexWorld.Generate(new HexWorldDefinition(4, 3, 1, "plain",
                new[] { new HexTerrain("plain", "평지", 1, 1, true, 0x669944) },
                new[] { new HexSiteRule("goal", "목표", 1, 3, true) }), 81);
            var simulation = new TravelSimulation(_ => 1, cell => cell == Home || cell == Gate);
            var profile = new TravelProfile("walking", 1, canAssist: true);
            simulation.Configure(map, new[] { new TravelPartyDefinition("ally", "아군", "ally", profile),
                new TravelPartyDefinition("enemy", "적군", "enemy", profile) });
            return simulation;
        }
        private static string Start(TravelSimulation simulation, string kind, string member)
        {
            Assert.That(simulation.Parties.TryStart(kind, new[] { member }, Home, Goal, out var id, out var reason), Is.True, reason);
            return id;
        }
        private static void Capture(TravelSimulation simulation, string winner, string loser)
        {
            Assert.That(simulation.Parties.TryHoldPair(winner, loser, "capture", out var hold, out var reason), Is.True, reason);
            Assert.That(simulation.Parties.TryResolve(hold, new[] { new TravelRedirect(winner, Goal) },
                new[] { new TravelCapture(winner, loser, "field:capture") }, out reason), Is.True, reason);
        }
        private static TravelPartyView Read(TravelSimulation simulation, string id)
        { Assert.That(simulation.Parties.TryRead(id, out var view), Is.True); return view; }
        private static Care Configure(TravelSimulation simulation, Characters characters)
        {
            var care = new Care(simulation.Parties, characters, _ => 1, _ => true, () => true);
            care.Configure(new[] { new JourneyCareDefinition("ally", Array.Empty<JourneySupply>(), false, 1, 25, 1),
                new JourneyCareDefinition("enemy", Array.Empty<JourneySupply>(), false, 1, 25, 1) });
            return care;
        }

        [TestCase(false)]
        [TestCase(true)]
        public void CarrierCampWithCaptiveOrRescuedFollowerRestoresAndCompletesOnce(bool rescued)
        {
            var simulation = Simulation();
            string carrier = Start(simulation, "ally", "escort");
            string follower = Start(simulation, rescued ? "ally" : "enemy", "follower");
            if (rescued)
            {
                string enemy = Start(simulation, "enemy", "enemy");
                Capture(simulation, enemy, follower); Capture(simulation, carrier, enemy);
            }
            else Capture(simulation, carrier, follower);
            Assert.That(Read(simulation, follower).IsCaptive, Is.EqualTo(!rescued));
            var care = Configure(simulation, new Characters());
            Assert.That(care.TryCamp(carrier, out var reason), Is.True, reason);
            care.Advance(.25);
            var saved = JsonUtility.FromJson<JourneyCareCheckpoint>(JsonUtility.ToJson(care.Capture()));
            Assert.That(saved.camps.Length, Is.EqualTo(1));
            Assert.That(saved.camps[0].rests.Length, Is.EqualTo(rescued ? 3 : 2));
            var restoredTravel = Simulation();
            restoredTravel.Restore(JsonUtility.FromJson<TravelCheckpoint>(JsonUtility.ToJson(simulation.Capture())));
            var characters = new Characters(); var restored = Configure(restoredTravel, characters);
            restored.Restore(saved);
            Assert.That(Read(restoredTravel, follower).Resting, Is.True);
            restored.Advance(.75);
            Assert.That(characters.Completed, Is.EqualTo(rescued ? 3 : 2));
            Assert.That(Read(restoredTravel, carrier).Resting, Is.False);
            Assert.That(Read(restoredTravel, follower).Resting, Is.False);
            restored.Advance(2);
            Assert.That(characters.Completed, Is.EqualTo(rescued ? 3 : 2));
            Assert.That(Read(restoredTravel, follower).Following, Is.EqualTo(carrier));
        }

        [Test]
        public void StandaloneCampRestoresButMissingCampRejectsWithoutInstallingCare()
        {
            var simulation = Simulation(); string party = Start(simulation, "ally", "walker");
            var care = Configure(simulation, new Characters());
            Assert.That(care.TryCamp(party, out var reason), Is.True, reason); care.Advance(.25);
            var saved = care.Capture();
            var restoredTravel = Simulation(); restoredTravel.Restore(simulation.Capture());
            var characters = new Characters(); var restored = Configure(restoredTravel, characters);
            Assert.Throws<ArgumentException>(() => restored.Restore(new JourneyCareCheckpoint { random = saved.random }));
            restored.Restore(saved); restored.Advance(.75);
            Assert.That(characters.Completed, Is.EqualTo(1));
            Assert.That(Read(restoredTravel, party).Resting, Is.False);
        }

        [Test]
        public void RescuedSettledPartyRejectsTransferAndPreservesOccupancyAndCaptureState()
        {
            var simulation = Simulation();
            string rescued = Start(simulation, "ally", "rescued"), enemy = Start(simulation, "enemy", "enemy");
            Capture(simulation, enemy, rescued);
            string carrier = Start(simulation, "ally", "escort"); Capture(simulation, carrier, enemy);
            Assert.That(simulation.Parties.TryTransfer(carrier, Gate, out var reason), Is.True, reason);
            // Keep the carrier at the enabled gate, then hand it over to settle its followers there.
            Assert.That(simulation.Parties.TryRedirect(carrier, Gate, out reason), Is.True, reason);
            Assert.That(simulation.Parties.TryFinish(carrier, out reason), Is.True, reason);
            var before = Read(simulation, rescued); long revision = simulation.Parties.Revision;
            var occupancy = new List<TravelPartyView>(); simulation.Parties.CollectAt(Gate, occupancy);
            Assert.That(occupancy, Is.Empty);
            Assert.That(before.IsCaptive, Is.False); Assert.That(before.Following, Is.Null);
            Assert.That(before.CaptureSite, Is.Not.Null);
            Assert.That(simulation.Parties.CanTransfer(rescued, Home, out reason), Is.False);
            Assert.That(reason, Is.Not.Null.And.Not.Empty);
            Assert.That(simulation.Parties.TryTransfer(rescued, Home, out reason), Is.False);
            var after = Read(simulation, rescued);
            Assert.That(after.Cell, Is.EqualTo(before.Cell)); Assert.That(after.Destination, Is.EqualTo(before.Destination));
            Assert.That(after.Members, Is.EqualTo(before.Members)); Assert.That(after.Following, Is.EqualTo(before.Following));
            Assert.That(after.CaptureSite, Is.EqualTo(before.CaptureSite)); Assert.That(after.CaptorFaction, Is.EqualTo(before.CaptorFaction));
            Assert.That(after.IsCaptive, Is.EqualTo(before.IsCaptive)); Assert.That(after.Resting, Is.EqualTo(before.Resting));
            Assert.That(after.Held, Is.EqualTo(before.Held)); Assert.That(after.Fraction, Is.EqualTo(before.Fraction));
            Assert.That(simulation.Parties.Revision, Is.EqualTo(revision));
            occupancy.Clear(); simulation.Parties.CollectAt(Gate, occupancy); Assert.That(occupancy, Is.Empty);
            simulation.Parties.CollectAt(Home, occupancy); Assert.That(occupancy, Is.Empty);
        }

        private sealed class Characters : IJourneyCareCharacters
        {
            internal int Completed;
            public bool IsDeployed(string actor) => false;
            public bool Exists(string actor) => true;
            public bool IsResident(string actor) => false;
            public bool CanAct(string actor) => true;
            public double CarryingFactor(string actor) => 1;
            public bool TryReadResidentPack(string actor, out ITravelPack pack) { pack = null; return false; }
            public bool NeedsServing(string actor, string item) => false;
            public bool TryServe(string actor, ITravelPack donor, string item) => false;
            public string SelectRest(string actor, bool force) => "sleep";
            public bool AdvanceRest(string actor, string activity, double seconds, ref double elapsed, out bool completed)
            { elapsed += seconds; completed = elapsed >= 1; return true; }
            public bool CanResumeRest(string activity, double elapsed, bool completed) => activity == "sleep" && double.IsFinite(elapsed) && elapsed >= 0 && (!completed || elapsed >= 1);
            public bool NeedsTreatment(string patient, string procedure) => false;
            public bool CanTreat(string clinician, string procedure) => false;
            public IJourneyTreatment TryBeginTreatment(string clinician, string patient, ITravelPack donor, string procedure) => null;
            public void Record(string actor, string detail) { if (detail == "야영에서 수면을 마쳤다.") Completed++; }
        }
    }
}
