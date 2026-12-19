using System;
using System.Collections.Generic;
using System.Linq;
using DungeonStory.World.Campaign;
using DungeonStory.World.Expeditions;
using DungeonStory.World.Industry;
using DungeonStory.World.Inventory;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEngine;

namespace DungeonStory.Tests.WorldContracts
{
    // Exercises Campaign's public planning boundary. Defense/Travel own actual
    // muster, movement and observation delivery; these ports never invent troops.
    public static class AutonomousRaidContractTests
    {
        public static void Run()
        {
            ReturnedVisitorsAdvanceDiscoveryWithoutSettlementReadiness();
            ScoutingObservationAndSurvivingReturnPrecedeTheFirstAttack();
            FirstAttackIsNotClampedToTheLegacyOnePersonLimit();
            RefusedDeparturePreservesTheIssuingSequence();
            ScoutAndObservedScoutJsonRestoresDoNotDuplicatePlans();
            LegacyActiveAttackMigratesWithoutIssuingAnotherPlan();
            InvalidPolicyAndNegativeSavedVisitsRejectWithoutChangingTheCampaign();
            ObservedScoutWithoutItsReturningObserverDoesNotDeliverAReport();
            UnsuppliedFirstGarrisonDoesNotBlockTheOtherGarrison();
            GarrisonFoodChangesPatrolPriorityWithoutInventingDepartureStock();
            UnavailableSpecialistsDoNotBlockAnotherReadyGarrison();
            LostScoutPromptsAnotherSearchWithoutInventingAReport();
        }

        [Test]
        public static void ReturnedVisitorsAdvanceDiscoveryWithoutSettlementReadiness()
        {
            var quiet = new Fixture(searchRate: .00018);
            var visited = new Fixture(searchRate: .00018);
            quiet.Advance(); visited.Advance();
            Assert.That(quiet.Campaign.Query.ReadRaidSignal().Kind, Is.EqualTo(RaidSignalKind.None));
            // These are completed returns, not admissions or currently visiting guests.
            visited.CompletedVisits = 5;
            visited.Advance();
            Assert.That(visited.Campaign.Query.ReadRaidSignal().Kind, Is.Not.EqualTo(RaidSignalKind.None));
            visited.Until(() => visited.Plans.Accepted.Count == 1, "visitor-assisted scouting");
            double visitedAt = visited.Now;
            quiet.Until(() => quiet.Plans.Accepted.Count == 1, "passive scouting without visitors");
            Assert.That(visitedAt, Is.LessThan(quiet.Now));
            Assert.That(visited.Plans.Accepted[0].Request.Definition.ObjectiveId, Is.EqualTo("scout"));
            Assert.That(quiet.Plans.Accepted[0].Request.Definition.ObjectiveId, Is.EqualTo("scout"));
            Assert.That(quiet.Campaign.Query.ReadFirstRaid().Phase, Is.EqualTo(FirstRaidPhase.Waiting));
        }

        [Test]
        public static void ScoutingObservationAndSurvivingReturnPrecedeTheFirstAttack()
        {
            var fixture = new Fixture();
            var scout = fixture.Scout();
            Assert.That(fixture.Campaign.Query.ReadRaidSignal().Kind, Is.EqualTo(RaidSignalKind.Scouting));
            Assert.That(fixture.Campaign.Query.ReadFirstRaid().Phase, Is.EqualTo(FirstRaidPhase.Waiting));
            // An open accepted scout cannot be replaced by another scout or attack.
            fixture.Steps(20);
            Assert.That(fixture.Plans.Accepted.Count, Is.EqualTo(1));
            fixture.Campaign.ObserveScout(scout.Id, "surviving-scout");
            fixture.Steps(2);
            Assert.That(fixture.Plans.Accepted.Count, Is.EqualTo(1), "An observation has not yet returned to its garrison.");
            fixture.Plans.Finish(scout.Id);
            fixture.Campaign.ObserveGarrisonReturn("origin", scout.Request.SourceId, scout.Id, "surviving-scout");
            fixture.Until(() => fixture.Plans.Accepted.Any(p => p.Request.Definition.ObjectiveId == "attack"), "attack after scout report");
            Assert.That(fixture.Campaign.Query.ReadRaidSignal().Kind, Is.EqualTo(RaidSignalKind.Mobilizing));
            Assert.That(fixture.Plans.Accepted.Count(p => p.Request.Definition.ObjectiveId == "scout"), Is.EqualTo(1));
        }

        [Test]
        public static void FirstAttackIsNotClampedToTheLegacyOnePersonLimit()
        {
            var fixture = new Fixture();
            var scout = fixture.Scout();
            fixture.ReportScout(scout);
            fixture.Until(() => fixture.Plans.Accepted.Any(p => p.Request.Definition.ObjectiveId == "attack"), "full authored attack");
            var attack = fixture.Plans.Accepted.Single(p => p.Request.Definition.ObjectiveId == "attack");
            Assert.That(attack.Request.Definition.Count, Is.GreaterThan(1).And.LessThanOrEqualTo(Fixture.AuthoredCount));
            Assert.That(attack.Request.Sequence, Is.GreaterThan(scout.Request.Sequence));
        }

        [Test]
        public static void RefusedDeparturePreservesTheIssuingSequence()
        {
            var fixture = new Fixture();
            fixture.Plans.Refuse = true;
            fixture.Until(() => fixture.Plans.Attempts.Count > 0, "first refused scout request");
            Assert.That(fixture.Plans.Accepted, Is.Empty);
            Assert.That(fixture.Campaign.Capture().sources.Single().sequence, Is.Zero);
            fixture.Steps(3);
            Assert.That(fixture.Plans.Attempts.All(p => p.Sequence == 1), Is.True);
            Assert.That(fixture.Campaign.Capture().sources.Single().sequence, Is.Zero);
            fixture.Plans.Refuse = false;
            fixture.Until(() => fixture.Plans.Accepted.Count == 1, "retry accepted by the plan owner");
            Assert.That(fixture.Plans.Accepted[0].Request.Sequence, Is.EqualTo(1));
            Assert.That(fixture.Campaign.Capture().sources.Single().sequence, Is.EqualTo(1));
        }

        [Test]
        public static void ScoutAndObservedScoutJsonRestoresDoNotDuplicatePlans()
        {
            var fixture = new Fixture();
            var scout = fixture.Scout();
            fixture.Reload();
            fixture.Steps(3);
            Assert.That(fixture.Plans.Accepted.Count, Is.EqualTo(1));
            Assert.That(fixture.Campaign.Query.ReadFirstRaid().Phase, Is.EqualTo(FirstRaidPhase.Waiting));
            fixture.Campaign.ObserveScout(scout.Id, "surviving-scout");
            fixture.Reload();
            fixture.Steps(3);
            Assert.That(fixture.Plans.Accepted.Count, Is.EqualTo(1));
            fixture.Plans.Finish(scout.Id);
            fixture.Campaign.ObserveGarrisonReturn("origin", scout.Request.SourceId, scout.Id, "surviving-scout");
            fixture.Reload();
            fixture.Until(() => fixture.Plans.Accepted.Any(p => p.Request.Definition.ObjectiveId == "attack"), "reported scout survives reload");
            int accepted = fixture.Plans.Accepted.Count;
            long sequence = fixture.Campaign.Capture().sources.Single().sequence;
            fixture.Reload();
            fixture.Steps(5);
            Assert.That(fixture.Plans.Accepted.Count, Is.EqualTo(accepted));
            Assert.That(fixture.Campaign.Capture().sources.Single().sequence, Is.EqualTo(sequence));
        }

        [Test]
        public static void LegacyActiveAttackMigratesWithoutIssuingAnotherPlan()
        {
            var fixture = new Fixture(autonomous: false);
            fixture.Now = 1200; fixture.Advance();
            fixture.Now = 1210; fixture.Advance();
            Assert.That(fixture.Plans.Accepted.Count, Is.EqualTo(1));
            var saved = fixture.Campaign.Capture();
            Assert.That(saved.autonomyVersion, Is.Zero);
            Assert.That(saved.autonomy, Is.Null);
            long sequence = saved.sources.Single().sequence;
            fixture.Campaign = fixture.Create(autonomous: true);
            // Version zero is authoritative even if Unity JSON materializes an
            // absent optional reference as an empty object during decoding.
            fixture.Campaign.Restore(Clone(saved));
            fixture.Steps(20);
            Assert.That(fixture.Plans.Accepted.Count, Is.EqualTo(1), "An already accepted legacy attack remains owned by Defense.");
            Assert.That(fixture.Campaign.Capture().sources.Single().sequence, Is.EqualTo(sequence));
            Assert.That(fixture.Campaign.Capture().autonomyVersion, Is.GreaterThan(0));
        }

        [Test]
        public static void InvalidPolicyAndNegativeSavedVisitsRejectWithoutChangingTheCampaign()
        {
            Assert.Throws<ArgumentException>(() => new AutonomousRaidDefinition("", searchRate: .01, rumorPerVisit: .08));
            Assert.Throws<ArgumentException>(() => new AutonomousRaidDefinition("scout", searchRate: double.NaN, rumorPerVisit: .08));
            Assert.Throws<ArgumentException>(() => new AutonomousRaidDefinition("scout", searchRate: -.01, rumorPerVisit: .08));
            Assert.Throws<ArgumentException>(() => new AutonomousRaidDefinition("scout", searchRate: .01, rumorPerVisit: -.08));
            var fixture = new Fixture();
            fixture.CompletedVisits = 2; fixture.Advance();
            var before = fixture.Campaign.Capture();
            var broken = Clone(before);
            Assert.That(broken.autonomy, Is.Not.Null);
            broken.autonomy.completedVisits = -1;
            var signal = fixture.Campaign.Query.ReadRaidSignal().Kind;
            Assert.Throws<ArgumentException>(() => fixture.Campaign.Restore(broken));
            Assert.That(fixture.Campaign.Capture().sources.Single().sequence, Is.EqualTo(before.sources.Single().sequence));
            Assert.That(fixture.Campaign.Query.ReadRaidSignal().Kind, Is.EqualTo(signal));
            Assert.That(fixture.Plans.Accepted, Is.Empty);
        }

        private static CampaignCheckpoint Clone(CampaignCheckpoint value) =>
            JsonUtility.FromJson<CampaignCheckpoint>(JsonUtility.ToJson(value));

        [Test]
        public static void ObservedScoutWithoutItsReturningObserverDoesNotDeliverAReport()
        {
            var fixture = new Fixture();
            var scout = fixture.Scout();
            fixture.Campaign.ObserveScout(scout.Id, "actual-observer");
            fixture.Plans.Finish(scout.Id);
            fixture.Steps(2);
            Assert.That(fixture.Campaign.Query.ReadAwareness(), Is.Zero, "An observation still travelling home is not a report.");
            Assert.That(fixture.Campaign.Capture().autonomy.sites.Single().confidence, Is.Zero);
            Assert.That(fixture.Plans.Accepted.Any(p => p.Request.Definition.ObjectiveId == "attack"), Is.False);
            fixture.Campaign.ObserveGarrisonReturn("origin", scout.Request.SourceId, scout.Id + 100, "actual-observer");
            fixture.Campaign.ObserveGarrisonReturn("origin", scout.Request.SourceId, scout.Id, "different-returning-member");
            Assert.That(fixture.Campaign.Query.ReadAwareness(), Is.Zero, "An unrelated plan or member cannot deliver the observer's report.");
            Assert.That(fixture.Campaign.Capture().autonomy.sites.Single().confidence, Is.Zero);
            fixture.Steps(3);
            Assert.That(fixture.Plans.Accepted.Any(p => p.Request.Definition.ObjectiveId == "attack"), Is.False);
        }

        [Test]
        public static void UnsuppliedFirstGarrisonDoesNotBlockTheOtherGarrison()
        {
            var fixture = new Fixture(twoSites: true);
            fixture.AvailableProvisions = (site, item) => site == "other" && item == "wood" ? 100 : 0;
            var scout = fixture.Scout();
            Assert.That(scout.Request.SourceId, Is.EqualTo("west"));
            Assert.That(fixture.Campaign.Capture().sources.Single(s => s.source == "east").sequence, Is.Zero);
            Assert.That(fixture.Campaign.Capture().sources.Single(s => s.source == "west").sequence, Is.EqualTo(1));
            Assert.That(fixture.Plans.Accepted.Count, Is.EqualTo(1));
        }

        [Test]
        public static void GarrisonFoodChangesPatrolPriorityWithoutInventingDepartureStock()
        {
            var supplied = new Fixture(twoSites: true);
            supplied.Meals = site => site == "origin" ? 0 : 50;
            Assert.That(supplied.Scout().Request.SourceId, Is.EqualTo("west"));
            var isolated = new Fixture();
            isolated.Meals = _ => 0;
            Assert.That(isolated.Scout().Request.SourceId, Is.EqualTo("east"));
            Assert.That(isolated.Now, Is.GreaterThan(supplied.Now));
        }

        [Test]
        public static void UnavailableSpecialistsDoNotBlockAnotherReadyGarrison()
        {
            var fixture = new Fixture(twoSites: true);
            fixture.Guards.MissingAt = "origin";
            Assert.That(fixture.Scout().Request.SourceId, Is.EqualTo("west"));
            Assert.That(fixture.Plans.Attempts.Any(p => p.SourceId == "east"), Is.False);
        }

        [Test]
        public static void LostScoutPromptsAnotherSearchWithoutInventingAReport()
        {
            var fixture = new Fixture();
            var scout = fixture.Scout();
            fixture.Campaign.ObserveScout(scout.Id, "missing");
            fixture.Plans.Finish(scout.Id);
            fixture.Steps(3);
            fixture.Reload();
            fixture.Until(() => fixture.Plans.Accepted.Count > 1, "resumed search after lost contact");
            Assert.That(fixture.Plans.Accepted.Last().Request.Definition.ObjectiveId, Is.EqualTo("scout"));
            Assert.That(fixture.Campaign.Query.ReadFirstRaid().Phase, Is.EqualTo(FirstRaidPhase.Waiting));
            Assert.That(fixture.Campaign.Query.ReadAwareness(), Is.Zero);
        }

        private sealed class Fixture : IRaidOriginSupply
        {
            internal const int AuthoredCount = 6;
            internal double Now;
            internal int CompletedVisits;
            private readonly double searchRate;
            private readonly bool twoSites;
            internal Func<string, string, int> AvailableProvisions;
            internal Func<string, int> Meals;
            public int AvailableRations(string site) => Meals?.Invoke(site) ?? 100;
            public int Available(string site, string item) => AvailableProvisions?.Invoke(site, item) ?? int.MaxValue;
            public bool TryPrepare(string site, string owner, IReadOnlyList<StockTransferTarget> targets,
                out StockInventory.TransferBatch batch, out string reason) => throw new InvalidOperationException("Only actual departure may reserve stock.");
            internal readonly Plans Plans = new();
            internal readonly Troops Guards = new();
            internal CampaignSimulation Campaign;
            internal Fixture(double searchRate = .01, bool autonomous = true, bool twoSites = false)
            { this.searchRate = searchRate; this.twoSites = twoSites; Campaign = Create(autonomous); }
            internal CampaignSimulation Create(bool autonomous)
            {
                RaidSourceDefinition Source(string id, string site) => new(id, site, "march",
                    new RaidPlanDefinition("attack", new[] { new RaidRosterEntry("raider", AuthoredCount, twoSites ? "patrol" : null) }, new CellCoord(1, 0), 3, 1,
                        twoSites ? new[] { new RaidProvision("raider", "wood", 1) } : Array.Empty<RaidProvision>()), 0, 10);
                var sources = twoSites ? new[] { Source("east", "origin"), Source("west", "other") } : new[] { Source("east", "origin") };
                var definition = new CampaignDefinition(sources, Array.Empty<CampaignEffectDefinition>(), Array.Empty<string>(),
                    pacing: new RaidPacingDefinition(),
                    firstRaid: new FirstRaidDefinition(1200, 0, 10, 1, 1, 2, 5, 1, 2, 1),
                    awareness: new CampaignAwarenessDefinition(100, 10, 0),
                    autonomy: autonomous ? new AutonomousRaidDefinition("scout", searchRate: searchRate, rumorPerVisit: .08) : null);
                return new CampaignSimulation(definition, new Forts(), Plans, Plans, () => Now,
                    recovery: new Recovery(), troops: Guards, settlementReadiness: autonomous ? null : new ReadySettlement(),
                    completedVisits: () => CompletedVisits, supply: this);
            }
            internal void Advance() => Campaign.Advance();
            internal void Steps(int count)
            { for (int i = 0; i < count; i++) { Now += 5; Advance(); } }
            internal void Until(Func<bool> ready, string reason)
            {
                for (int i = 0; i < 4000 && !ready(); i++) Steps(1);
                Assert.That(ready(), Is.True, reason + "; clock=" + Now + "; signal=" + Campaign.Query.ReadRaidSignal().Kind);
            }
            internal AcceptedPlan Scout()
            {
                Until(() => Plans.Accepted.Count == 1, "accepted scout");
                var result = Plans.Accepted.Single();
                Assert.That(result.Request.Definition.ObjectiveId, Is.EqualTo("scout"));
                return result;
            }
            internal void ReportScout(AcceptedPlan scout)
            {
                Campaign.ObserveScout(scout.Id, "surviving-scout");
                Plans.Finish(scout.Id);
                Campaign.ObserveGarrisonReturn("origin", scout.Request.SourceId, scout.Id, "surviving-scout");
            }
            internal void Reload()
            {
                var saved = Clone(Campaign.Capture());
                var restored = Create(autonomous: true);
                restored.Restore(saved);
                Campaign = restored;
            }
        }
        private readonly struct AcceptedPlan
        {
            internal readonly long Id;
            internal readonly RaidPlanRequest Request;
            internal AcceptedPlan(long id, RaidPlanRequest request) { Id = id; Request = request; }
        }
        private sealed class Plans : IRaidPlanCommands, IRaidPlanQuery
        {
            internal bool Refuse;
            internal readonly List<RaidPlanRequest> Attempts = new();
            internal readonly List<AcceptedPlan> Accepted = new();
            private readonly Dictionary<long, RaidPlanRequest> open = new();
            public int CommittedCount => open.Values.Sum(p => p.Definition.Count);
            public int CountAwaitingMuster(string siteId, string source = null) => 0;
            public bool HasOpenPlan(string sourceId) => open.Values.Any(p => p.SourceId == sourceId);
            public bool TryReadPlan(long planId, out RaidPlanView plan) { plan = default; return false; }
            public void CopyPlans(List<RaidPlanView> output) => output.Clear();
            public bool TryPlan(RaidPlanRequest request, out long planId, out string reason)
            {
                Attempts.Add(request);
                if (Refuse) { planId = 0; reason = "The plan owner refused departure."; return false; }
                planId = Accepted.Count + 1; reason = null;
                Accepted.Add(new AcceptedPlan(planId, request)); open.Add(planId, request);
                return true;
            }
            internal void Finish(long planId) => Assert.That(open.Remove(planId), Is.True);
        }
        private sealed class Forts : IFortCampaignQuery
        {
            public bool TryReadOutcome(string siteId, out FortOutcomeView outcome)
            { outcome = new(false); return siteId == "origin" || siteId == "other"; }
        }
        private sealed class Recovery : ICampaignRecovery
        {
            public CampaignRecoveryView ReadRecovery() => new(10, 10, 10, 0);
        }
        private sealed class ReadySettlement : ISettlementReadiness
        {
            public SettlementReadinessView ReadSettlementReadiness() => new(10, 10, 20, 10);
        }
        private sealed class Troops : IGarrisonMobilization
        {
            internal string MissingAt;
            public bool TryReadAvailable(string siteId, out int count, out string reason, string recruitment = null)
            { count = recruitment == "patrol" && siteId == MissingAt ? 0 : 100; reason = null; return siteId == "origin" || siteId == "other"; }
            public bool TryReserve(string siteId, string sourceId, long planId, int count, out IGarrisonMuster muster,
                out string reason, int minimumRemaining = 0, string recruitment = null) => throw new InvalidOperationException("Campaign planning must not reserve or manufacture troops.");
            public bool TryReadDeployment(string actor, out GarrisonDeploymentView deployment)
            { deployment = default; return false; }
            public bool TryReceiveReturn(string actor, string siteId, out string reason) => throw new InvalidOperationException("The garrison owns returning troop membership.");
        }
    }
}
