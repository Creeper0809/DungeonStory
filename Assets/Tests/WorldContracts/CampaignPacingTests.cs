using System;
using System.Collections.Generic;
using System.Diagnostics;
using DungeonStory.World.Campaign;
using DungeonStory.World.Expeditions;
using DungeonStory.World.Industry;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEngine;

namespace DungeonStory.Tests.WorldContracts
{
    public static class CampaignPacingTests
    {
        private sealed class Recovery : ICampaignRecovery
        {
            internal CampaignRecoveryView Value = new(100, 100, 10, 0);
            public CampaignRecoveryView ReadRecovery() => Value;
        }

        private sealed class Forts : IFortCampaignQuery
        {
            public bool TryReadOutcome(string siteId, out FortOutcomeView outcome)
            { outcome = new(false); return siteId == "fort" || siteId == "other" || siteId == "goal"; }
        }

        private sealed class Troops : IGarrisonMobilization
        {
            internal int Available = 100;
            public bool TryReadAvailable(string siteId, out int count, out string reason, string recruitment=null)
            { count = Available; reason = null; return true; }
            public bool TryReserve(string siteId, string sourceId, long planId, int count, out IGarrisonMuster muster, out string reason,int minimumRemaining=0,string recruitment=null)
            { throw new InvalidOperationException("Pacing must only observe troop availability."); }
            public bool TryReadDeployment(string actor, out GarrisonDeploymentView deployment)
            { deployment = default; return false; }
            public bool TryReceiveReturn(string actor, string siteId, out string reason)
            { throw new InvalidOperationException("Pacing must not change troop membership."); }
        }

        private sealed class Plans : IRaidPlanCommands, IRaidPlanQuery
        {
            internal readonly List<RaidPlanRequest> Accepted = new();
            internal int Committed, Awaiting, AcceptedCount;
            internal bool CommitAccepted, RetainRequests = true;
            public int CommittedCount => Committed;
            public int CountAwaitingMuster(string siteId,string source=null) => Awaiting;
            public bool HasOpenPlan(string sourceId) => false;
            public bool TryReadPlan(long planId, out RaidPlanView plan) { plan = default; return false; }
            public void CopyPlans(List<RaidPlanView> output) => output.Clear();
            public bool TryPlan(RaidPlanRequest request, out long planId, out string reason)
            {
                planId = ++AcceptedCount; reason = null;
                if (RetainRequests) Accepted.Add(request);
                if (CommitAccepted) Committed += request.Definition.Count;
                return true;
            }
        }

        private sealed class Fixture
        {
            internal double Time;
            internal readonly Recovery Recovery = new();
            internal readonly Troops Troops = new();
            internal readonly Plans Plans = new();
            internal readonly CampaignSimulation Simulation;
            internal Fixture(int retained = 0, bool twoSources = false)
            {
                var sources = twoSources ? new[] { Source("east", "fort", retained), Source("west", "other", retained) } :
                    new[] { Source("east", "fort", retained) };
                var definition = new CampaignDefinition(sources, Array.Empty<CampaignEffectDefinition>(), new[] { "goal" }, new RaidPacingDefinition());
                Simulation = new(definition, new Forts(), Plans, Plans, () => Time, recovery: Recovery, troops: Troops);
            }
            internal void At(double time) { Time = time; Simulation.Advance(); }
        }

        private static RaidSourceDefinition Source(string id, string site, int retained) => new(id, site, "march",
            new RaidPlanDefinition("plunder", "raider", new CellCoord(1, 2), 10, 12, .25), 0, 20, retainedGuards: retained);
        private static CampaignCheckpoint Clone(CampaignCheckpoint value) =>
            JsonUtility.FromJson<CampaignCheckpoint>(JsonUtility.ToJson(value));

        [Test]
        public static void HealthyRecovery_UsesAuthoredCountAndRepeatInterval()
        {
            var f = new Fixture(); f.At(0);
            Assert.That(f.Plans.Accepted[0].Definition.Count, Is.EqualTo(10));
            Assert.That(f.Plans.Accepted[0].Definition.PreparationWork, Is.EqualTo(12));
            Assert.That(f.Plans.Accepted[0].Definition.AdmissionInterval, Is.EqualTo(.25));
            Assert.That(f.Simulation.Capture().sources[0].nextAt, Is.EqualTo(20));
            f.At(19); Assert.That(f.Plans.Accepted.Count, Is.EqualTo(1));
            f.At(20); Assert.That(f.Plans.Accepted[1].Sequence, Is.EqualTo(2));
        }

        [Test]
        public static void StrainedRecovery_ReducesCountAndExtendsRepeatInterval()
        {
            var f = new Fixture(); f.Recovery.Value = new(100, 80, 10, 0); f.At(0);
            Assert.That(f.Plans.Accepted[0].Definition.Count, Is.EqualTo(5));
            Assert.That(f.Plans.Accepted[0].Definition.AdmissionInterval, Is.EqualTo(.25));
            Assert.That(f.Simulation.Capture().sources[0].nextAt, Is.EqualTo(30));
            f.At(29); Assert.That(f.Plans.Accepted.Count, Is.EqualTo(1));
            f.At(30); Assert.That(f.Plans.Accepted.Count, Is.EqualTo(2));
        }

        [Test]
        public static void SevereRecovery_EndsAfterBoundedRespiteAndHonorsCooldown()
        {
            var f = new Fixture(); f.Recovery.Value = new(100, 100, 10, 5); f.At(0);
            Assert.That(f.Plans.Accepted, Is.Empty);
            Assert.That(f.Simulation.Capture().raidPacing.recoveryUntil, Is.EqualTo(60));
            f.At(55); Assert.That(f.Plans.Accepted, Is.Empty);
            f.At(60); Assert.That(f.Plans.Accepted[0].Definition.Count, Is.EqualTo(5));
            f.At(90); Assert.That(f.Plans.Accepted.Count, Is.EqualTo(2));
            Assert.That(f.Simulation.Capture().raidPacing.recoveryUntil, Is.EqualTo(60));
            f.At(660); Assert.That(f.Plans.Accepted.Count, Is.EqualTo(2));
            Assert.That(f.Simulation.Capture().raidPacing.recoveryUntil, Is.EqualTo(720));
            f.At(720); Assert.That(f.Plans.Accepted.Count, Is.EqualTo(3));
        }

        [Test]
        public static void AvailableTroops_ExcludeRetainedGuardsAndAwaitingMuster()
        {
            var f = new Fixture(retained: 2); f.Troops.Available = 9; f.Plans.Awaiting = 3; f.At(0);
            Assert.That(f.Plans.Accepted[0].Definition.Count, Is.EqualTo(4));
            Assert.That(f.Troops.Available, Is.EqualTo(9));
            Assert.That(f.Plans.Awaiting, Is.EqualTo(3));
        }

        [Test]
        public static void ConcurrentSources_ShareCommittedThreatLimit()
        {
            var f = new Fixture(twoSources: true); f.Recovery.Value = new(5, 5, 10, 0);
            f.Plans.Committed = 7; f.Plans.CommitAccepted = true; f.At(0);
            Assert.That(f.Plans.Accepted.Count, Is.EqualTo(1));
            Assert.That(f.Plans.Accepted[0].Definition.Count, Is.EqualTo(3));
            Assert.That(f.Plans.Committed, Is.EqualTo(10));
            Assert.That(f.Simulation.Capture().sources[1].sequence, Is.Zero);
        }

        [Test]
        public static void RecoveryChange_DoesNotMutateAcceptedRequest()
        {
            var f = new Fixture(); f.At(0); var first = f.Plans.Accepted[0];
            f.Recovery.Value = new(100, 80, 10, 0); f.At(20);
            Assert.That(f.Plans.Accepted[1].Definition.Count, Is.EqualTo(5));
            Assert.That(first.Definition.Count, Is.EqualTo(10));
            Assert.That(first.Definition.PreparationWork, Is.EqualTo(12));
            Assert.That(first.Definition.AdmissionInterval, Is.EqualTo(.25));
            Assert.That(first.Sequence, Is.EqualTo(1));
        }

        [Test]
        public static void RecoveryCheckpoint_JsonRestoreWithResetClockPreservesRespiteAndSequence()
        {
            var original = new Fixture(); original.At(0);
            original.Recovery.Value = new(100, 50, 10, 0); original.At(20); original.At(40);
            var saved = Clone(original.Simulation.Capture());
            var restored = new Fixture(); restored.Recovery.Value = original.Recovery.Value;
            restored.Simulation.Restore(saved);
            Assert.That(restored.Simulation.Capture().now, Is.EqualTo(40));
            Assert.That(restored.Simulation.Capture().sources[0].sequence, Is.EqualTo(1));
            restored.At(35); Assert.That(restored.Plans.Accepted, Is.Empty);
            restored.At(40);
            Assert.That(restored.Plans.Accepted[0].Sequence, Is.EqualTo(2));
            Assert.That(restored.Plans.Accepted[0].Definition.Count, Is.EqualTo(5));
            Assert.That(restored.Simulation.Capture().raidPacing.recoveryUntil, Is.EqualTo(80));
        }

        [Test]
        public static void LegacyCheckpointWithoutPacing_KeepsFixedScheduling()
        {
            var f = new Fixture(); f.Recovery.Value = new(100, 50, 10, 5);
            var legacy = JsonUtility.FromJson<CampaignCheckpoint>(
                "{\"completed\":false,\"acknowledged\":false,\"completedAt\":0,\"now\":10," +
                "\"sources\":[{\"source\":\"east\",\"sequence\":3,\"nextAt\":10}]}");
            f.Simulation.Restore(legacy); f.At(0);
            Assert.That(f.Plans.Accepted[0].Sequence, Is.EqualTo(4));
            Assert.That(f.Plans.Accepted[0].Definition.Count, Is.EqualTo(10));
            Assert.That(f.Simulation.Capture().hasRaidPacing, Is.False);
            Assert.That(f.Simulation.Capture().sources[0].nextAt, Is.EqualTo(30));
        }

        [Test]
        public static void MalformedPacingRestore_PreservesExistingState()
        {
            var f = new Fixture(); f.At(0);
            string before = JsonUtility.ToJson(f.Simulation.Capture());
            var malformed = Clone(f.Simulation.Capture());
            malformed.sources[0].sequence = 99; malformed.sources[0].nextAt = 999;
            malformed.raidPacing.recoveryUntil = double.NaN;
            Assert.Throws<ArgumentException>(() => f.Simulation.Restore(malformed));
            Assert.That(JsonUtility.ToJson(f.Simulation.Capture()), Is.EqualTo(before));
            f.At(20); Assert.That(f.Plans.Accepted[1].Sequence, Is.EqualTo(2));
        }

        [Test]
        public static void PolicySimulation_ReportsTenThousandDecisionsSeparatelyFromPlayerTiming()
        {
            var f = new Fixture(); f.Plans.RetainRequests = false;
            f.At(0); f.At(20);
            long counterBefore=GC.GetAllocatedBytesForCurrentThread();
            var control=new byte[65536];GC.KeepAlive(control);
            bool allocationCounterVerified=GC.GetAllocatedBytesForCurrentThread()-counterBefore>=65536;
            int before = f.Plans.AcceptedCount;
            long allocated = GC.GetAllocatedBytesForCurrentThread();
            var watch = Stopwatch.StartNew();
            for (int i = 1; i <= 10000; i++) f.At(20 + i * 20);
            watch.Stop(); allocated = GC.GetAllocatedBytesForCurrentThread() - allocated;
            Assert.That(f.Plans.AcceptedCount - before, Is.EqualTo(10000));
            UnityEngine.Debug.Log($"Policy-only simulation: 10000 decisions, {watch.Elapsed.TotalMilliseconds:F3} ms; thread allocation counter verified={allocationCounterVerified}, raw allocated={allocated} bytes. Includes test fakes; excludes world observation and Player frame time.");
        }
        [Test]
        public static void EqualDeadlinesPreferTheSourceThatHasIssuedFewerPlans()
        {
            var f=new Fixture(twoSources:true);
            f.Recovery.Value=new(5,5,0,0);f.Plans.CommitAccepted=true;
            f.At(0);
            Assert.That(f.Plans.Accepted.Count,Is.EqualTo(1));
            Assert.That(f.Plans.Accepted[0].SourceId,Is.EqualTo("east"));
            f.At(15); // The second source retries while the first issue waits for its regular deadline.
            f.Plans.Committed=0;f.At(20);
            Assert.That(f.Plans.Accepted[1].SourceId,Is.EqualTo("west"));
        }
        [Test]
        public static void MinorFacilityDamageDoesNotBecomeAWholeRuinedBuilding()
        {
            var f=new Fixture();f.Recovery.Value=new(100,100,1,.01);
            f.At(0);Assert.That(f.Plans.Accepted[0].Definition.Count,Is.EqualTo(10));
            Assert.That(f.Simulation.Capture().raidPacing.recoveryUntil,Is.Zero);
        }
        [Test]
        public static void NoReadyResidentsCannotPostponeEveryNewRaidForever()
        {
            var f=new Fixture();f.Recovery.Value=new(4,0,0,0);
            f.At(0);Assert.That(f.Plans.Accepted,Is.Empty);
            f.At(60);Assert.That(f.Plans.Accepted[0].Definition.Count,Is.EqualTo(1));
            Assert.That(f.Simulation.Capture().raidPacing.nextRecoveryAt,Is.EqualTo(660));
        }
    }
}
