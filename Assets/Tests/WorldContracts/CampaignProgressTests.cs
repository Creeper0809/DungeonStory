using System;
using System.Collections.Generic;
using System.Linq;
using DungeonStory.World.Campaign;
using DungeonStory.World.Expeditions;
using DungeonStory.World.Industry;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEngine;

namespace DungeonStory.Tests.WorldContracts
{
    public static class CampaignProgressTests
    {
        private const string East = "east-source", West = "west-source";
        private const string EastFort = "east-fort", WestFort = "west-fort";
        private const string FirstSupport = "supply-one", SecondSupport = "supply-two";
        private const string Capital = "capital", Keep = "keep";

        private sealed class Forts : IFortCampaignQuery
        {
            private readonly Dictionary<string, bool> outcomes = new(StringComparer.Ordinal)
            {
                [EastFort] = false, [WestFort] = false, [FirstSupport] = false,
                [SecondSupport] = false, [Capital] = false, [Keep] = false
            };

            internal void Capture(string site) => outcomes[site] = true;
            public bool TryReadOutcome(string siteId, out FortOutcomeView outcome)
            {
                bool found = outcomes.TryGetValue(siteId, out bool captured);
                outcome = new FortOutcomeView(captured);
                return found;
            }
        }

        private sealed class Plans : IRaidPlanCommands, IRaidPlanQuery
        {
            public int CommittedCount => 0;
            public int CountAwaitingMuster(string siteId,string source=null) => 0;
            private readonly HashSet<string> open = new(StringComparer.Ordinal);
            private readonly HashSet<string> rejectOnce = new(StringComparer.Ordinal);
            internal readonly List<RaidPlanRequest> Attempts = new();
            internal readonly List<RaidPlanRequest> Accepted = new();

            internal void RejectNext(string source) => rejectOnce.Add(source);
            internal void Finish(string source) => open.Remove(source);
            public bool HasOpenPlan(string sourceId) => open.Contains(sourceId);
            public bool TryPlan(RaidPlanRequest request, out long planId, out string reason)
            {
                Attempts.Add(request);
                planId = 0;
                if (rejectOnce.Remove(request.SourceId))
                {
                    reason = "The destination currently refuses this raid.";
                    return false;
                }
                if (!open.Add(request.SourceId))
                    throw new InvalidOperationException("A source already has an open raid plan.");
                Accepted.Add(request);
                planId = Accepted.Count;
                reason = null;
                return true;
            }

            // This fixture observes issued commands and open-plan ownership; Defense owns plan views.
            public bool TryReadPlan(long planId, out RaidPlanView plan)
            {
                plan = default;
                return false;
            }
            public void CopyPlans(List<RaidPlanView> output) => output.Clear();
        }

        private sealed class Fixture
        {
            internal readonly Forts Sites;
            internal readonly Plans Raids = new();
            internal readonly CampaignSimulation Campaign;
            internal readonly RaidSourceDefinition Eastern;
            internal double Now;

            internal Fixture(double now = 0, Forts sites = null)
            {
                Now = now;
                Sites = sites ?? new Forts();
                var mission = new RaidPlanDefinition("core-siege", "human-invader", new CellCoord(0, 0), 2, 30, 1);
                Eastern = new RaidSourceDefinition(East, EastFort, "marching-party", mission,
                    initialDelay: 5, repeatInterval: 20, retryInterval: 3,
                    basePreparationRate: .5, maximumPreparationRate: 1);
                var western = new RaidSourceDefinition(West, WestFort, "marching-party", mission,
                    initialDelay: 5, repeatInterval: 20, retryInterval: 3,
                    basePreparationRate: .75, maximumPreparationRate: 1);
                var definition = new CampaignDefinition(new[] { Eastern, western },
                    new CampaignEffectDefinition[]
                    {
                        new RaidPreparationSupport(FirstSupport, new[] { East }, .3),
                        new RaidPreparationSupport(SecondSupport, new[] { East }, .2)
                    }, new[] { Capital, Keep });
                Campaign = new CampaignSimulation(definition, Sites, Raids, Raids, () => Now);
            }

            internal void AdvanceTo(double now)
            {
                Now = now;
                Campaign.Advance();
            }
            internal Fixture Reload(double now)
            {
                var restored = new Fixture(now, Sites);
                restored.Campaign.Restore(JsonRoundTrip(Campaign.Capture()));
                return restored;
            }
        }

        private static CampaignCheckpoint JsonRoundTrip(CampaignCheckpoint state) =>
            JsonUtility.FromJson<CampaignCheckpoint>(JsonUtility.ToJson(state));

        [TestCase(false)]
        [TestCase(true)]
        public static void SupplyCaptureOrderKeepsTheSameFinalReadinessAndLeavesOtherSourcesIndependent(bool reverse)
        {
            var f = new Fixture();
            Assert.That(f.Campaign.Readiness.Read(East).PreparationRate, Is.EqualTo(1).Within(1e-9));
            Assert.That(f.Campaign.Readiness.Read(West).PreparationRate, Is.EqualTo(.75).Within(1e-9));
            f.Sites.Capture(reverse ? SecondSupport : FirstSupport);
            Assert.That(f.Campaign.Readiness.Read(East).PreparationRate, Is.EqualTo(reverse ? .8 : .7).Within(1e-9));
            Assert.That(f.Campaign.Readiness.Read(West).PreparationRate, Is.EqualTo(.75).Within(1e-9));
            f.Sites.Capture(reverse ? FirstSupport : SecondSupport);
            var east = f.Campaign.Readiness.Read(East);
            Assert.That(east.Available, Is.True);
            Assert.That(east.PreparationRate, Is.EqualTo(.5).Within(1e-9));
            Assert.That(f.Campaign.Readiness.Read(West).PreparationRate, Is.EqualTo(.75).Within(1e-9));
        }

        [Test]
        public static void CapturedSourceStopsIssuingWhileAnotherSourceContinues()
        {
            var f = new Fixture();
            f.AdvanceTo(f.Eastern.InitialDelay);
            Assert.That(f.Raids.Accepted.Select(r => r.SourceId), Is.EquivalentTo(new[] { East, West }));
            f.Raids.Finish(East);
            f.Raids.Finish(West);
            f.Sites.Capture(EastFort);
            var unavailable = f.Campaign.Readiness.Read(East);
            Assert.That(unavailable.Available, Is.False);
            Assert.That(unavailable.Reason, Is.Not.Null.And.Not.Empty);
            f.AdvanceTo(f.Now + f.Eastern.RepeatInterval);
            f.Raids.Finish(West);
            f.AdvanceTo(f.Now + f.Eastern.RepeatInterval);
            Assert.That(f.Raids.Accepted.Count(r => r.SourceId == East), Is.EqualTo(1));
            Assert.That(f.Raids.Accepted.Count(r => r.SourceId == West), Is.EqualTo(3));
            Assert.That(f.Campaign.Query.ReadProgress().Completed, Is.False);
        }

        [Test]
        public static void RejectedIssueRetriesTheSameSequenceAndAcceptedIssueAdvancesIt()
        {
            var f = new Fixture();
            f.Raids.RejectNext(East);
            f.AdvanceTo(f.Eastern.InitialDelay);
            var rejected = f.Raids.Attempts.Single(r => r.SourceId == East);
            Assert.That(f.Raids.Accepted.Any(r => r.SourceId == East), Is.False);
            Assert.That(f.Raids.Accepted.Any(r => r.SourceId == West), Is.True);
            f.AdvanceTo(f.Now + f.Eastern.RetryInterval / 2);
            Assert.That(f.Raids.Attempts.Count(r => r.SourceId == East), Is.EqualTo(1));
            f.AdvanceTo(f.Eastern.InitialDelay + f.Eastern.RetryInterval);
            var accepted = f.Raids.Accepted.Single(r => r.SourceId == East);
            Assert.That(accepted.Sequence, Is.EqualTo(rejected.Sequence));
            f.Raids.Finish(East);
            f.AdvanceTo(f.Now + f.Eastern.RepeatInterval);
            Assert.That(f.Raids.Accepted.Last(r => r.SourceId == East).Sequence, Is.EqualTo(accepted.Sequence + 1));
        }

        [Test]
        public static void JsonReloadPreservesTheNextDeadlineAndContinuesTheAcceptedSequence()
        {
            var f = new Fixture();
            f.AdvanceTo(f.Eastern.InitialDelay);
            var previous = f.Raids.Accepted.Single(r => r.SourceId == East);
            f.Raids.Finish(East);
            f.Raids.Finish(West);
            f.AdvanceTo(f.Now + 2);
            var restored = f.Reload(f.Now);
            double due = f.Eastern.InitialDelay + f.Eastern.RepeatInterval;
            restored.AdvanceTo(due - .1);
            Assert.That(restored.Raids.Attempts, Is.Empty, "Reload must preserve the remaining wait before the next issue.");
            restored.AdvanceTo(due);
            Assert.That(restored.Raids.Accepted.Select(r => r.SourceId), Is.EquivalentTo(new[] { East, West }));
            Assert.That(restored.Raids.Accepted.Single(r => r.SourceId == East).Sequence, Is.EqualTo(previous.Sequence + 1));
            restored.Campaign.Advance();
            Assert.That(restored.Raids.Accepted.Count, Is.EqualTo(2), "An already issued plan must not be duplicated.");
        }

        [Test]
        public static void CompletionTimeAndNotificationAcknowledgementSurviveJsonReload()
        {
            var f = new Fixture();
            Assert.That(f.Campaign.Notifications.TryAcknowledgeCompletion(out var reason), Is.False);
            Assert.That(reason, Is.Not.Null.And.Not.Empty);
            f.Sites.Capture(Capital);
            f.AdvanceTo(40);
            Assert.That(f.Campaign.Query.ReadProgress().Completed, Is.False, "Every authored goal is required.");
            f.Sites.Capture(Keep);
            f.AdvanceTo(47);
            var won = f.Campaign.Query.ReadProgress();
            Assert.That(won.Completed, Is.True);
            Assert.That(won.CompletionAcknowledged, Is.False);
            Assert.That(won.CompletedAt, Is.EqualTo(f.Now));
            var restored = f.Reload(70);
            restored.Campaign.Advance();
            Assert.That(restored.Campaign.Query.ReadProgress().CompletedAt, Is.EqualTo(won.CompletedAt));
            Assert.That(restored.Campaign.Query.ReadProgress().CompletionAcknowledged, Is.False);
            Assert.That(restored.Raids.Attempts, Is.Empty);
            Assert.That(restored.Campaign.Notifications.TryAcknowledgeCompletion(out reason), Is.True, reason);
            restored = restored.Reload(90);
            restored.Campaign.Advance();
            var acknowledged = restored.Campaign.Query.ReadProgress();
            Assert.That(acknowledged.Completed, Is.True);
            Assert.That(acknowledged.CompletionAcknowledged, Is.True);
            Assert.That(acknowledged.CompletedAt, Is.EqualTo(won.CompletedAt));
            Assert.That(restored.Raids.Attempts, Is.Empty);
        }

        [Test]
        public static void CompletionConflictingWithFortressOutcomesRejectsWithoutReplacingLiveProgress()
        {
            var f = new Fixture();
            f.AdvanceTo(f.Eastern.InitialDelay);
            var original = f.Campaign.Capture();
            var invalid = JsonRoundTrip(original);
            invalid.completed = true;
            invalid.acknowledged = true;
            invalid.completedAt = f.Now;
            f.Sites.Capture(Capital);
            Assert.Throws<ArgumentException>(() => f.Campaign.Restore(invalid));
            var progress = f.Campaign.Query.ReadProgress();
            Assert.That(progress.Completed, Is.False);
            Assert.That(progress.CompletionAcknowledged, Is.False);
            Assert.That(progress.CompletedAt, Is.Zero);
            f.Raids.Finish(East);
            f.Raids.Finish(West);
            f.AdvanceTo(f.Now + f.Eastern.RepeatInterval);
            Assert.That(f.Raids.Accepted.Count(r => r.SourceId == East), Is.EqualTo(2));
            Assert.That(f.Raids.Accepted.Last(r => r.SourceId == East).Sequence,
                Is.EqualTo(original.sources.Single(s => s.source == East).sequence + 1));
        }
    }
}
