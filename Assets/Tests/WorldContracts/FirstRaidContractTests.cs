using System;
using System.Collections.Generic;
using DungeonStory.World.Campaign;
using DungeonStory.World.Expeditions;
using DungeonStory.World.Industry;
using DungeonStory.World.Spatial;
using NUnit.Framework;

namespace DungeonStory.Tests.WorldContracts
{
    public static class FirstRaidContractTests
    {
        public static void Verify()
        {
            UnpreparedSettlementDoesNotIssueThreats();
            StableReadinessLatchesAndIssuesOneSmallWarnedWave();
            MaximumPeaceEventuallyReleasesAnUnpreparedSettlement();
            DisabledMaximumWaitsForReadinessBeyondOneThousandSeconds();
            RestoredActiveWaveDoesNotDuplicateAndRecoveryRebasesSources();
            MissingFirstRaidPayloadOrPresenceRejectsWithoutChangingTheGate();
            InvalidSourceOrGateStateDoesNotPartiallyRestore();
            RestoredFutureCheckReevaluatesReadinessWithoutDuplicateIssue();
            MaximumPeacePreemptsARebuiltFutureCheck();
            SavedRecoveryDeadlineSurvivesShorterCurrentPolicy();
        }
        private sealed class Forts : IFortCampaignQuery
        {
            public bool TryReadOutcome(string id,out FortOutcomeView outcome){outcome=new(false);return true;}
        }
        private sealed class Observation : ISettlementReadiness
        {
            internal SettlementReadinessView Value=new(4,0,0,0);
            public SettlementReadinessView ReadSettlementReadiness()=>Value;
        }
        private sealed class Plans : IRaidPlanCommands, IRaidPlanQuery
        {
            internal readonly List<RaidPlanRequest> Accepted=new();
            private readonly HashSet<string> open=new();
            public int CommittedCount {get;private set;}
            public bool TryPlan(RaidPlanRequest request,out long id,out string reason)
            {Accepted.Add(request);open.Add(request.SourceId);CommittedCount+=request.Definition.Count;id=Accepted.Count;reason=null;return true;}
            internal void Finish(){open.Clear();CommittedCount=0;}
            public int CountAwaitingMuster(string siteId,string source=null)=>0;
            public bool HasOpenPlan(string sourceId)=>open.Contains(sourceId);
            public bool TryReadPlan(long id,out RaidPlanView view){view=default;return false;}
            public void CopyPlans(List<RaidPlanView> output)=>output.Clear();
        }
        private sealed class Fixture
        {
            internal double Now;
            internal readonly Observation Observation=new();
            internal readonly Plans Plans=new();
            internal CampaignSimulation Create(double recheck=1,double maximumPeace=50)=>new(Definition(recheck,maximumPeace),new Forts(),Plans,Plans,()=>Now,settlementReadiness:Observation);
        }
        private static CampaignDefinition Definition(double recheck=1,double maximumPeace=50)=>new(new[]{Source("a"),Source("b")},Array.Empty<CampaignEffectDefinition>(),new[]{"goal"},
            firstRaid:new FirstRaidDefinition(10,maximumPeace,5,recheck,1,7,8,1,2,1));
        private static RaidSourceDefinition Source(string id)=>new(id,"fort","travel",new RaidPlanDefinition("objective","kind",new CellCoord(0,0),5,1,1),0,20,maximumPreparationRate:3);
        private static void Ready(Fixture f)=>f.Observation.Value=new(4,4,8,1);

        [Test]
        public static void UnpreparedSettlementDoesNotIssueThreats()
        {
            var f=new Fixture();var simulation=f.Create();
            simulation.Advance();f.Now=20;simulation.Advance();
            Assert.That(f.Plans.Accepted,Is.Empty);
            Assert.That(simulation.Query.ReadFirstRaid().Phase,Is.EqualTo(FirstRaidPhase.Waiting));
        }
        [Test]
        public static void StableReadinessLatchesAndIssuesOneSmallWarnedWave()
        {
            var f=new Fixture();var simulation=f.Create();Ready(f);
            f.Now=10;simulation.Advance();
            f.Now=14;simulation.Advance();Assert.That(f.Plans.Accepted,Is.Empty);
            f.Observation.Value=new(4,3,8,1);f.Now=15;simulation.Advance();
            Ready(f);f.Now=16;simulation.Advance();f.Now=20;simulation.Advance();Assert.That(f.Plans.Accepted,Is.Empty);
            f.Now=21;simulation.Advance();
            Assert.That(f.Plans.Accepted.Count,Is.EqualTo(1));
            Assert.That(f.Plans.Accepted[0].Definition.Count,Is.EqualTo(1));
            Assert.That(f.Plans.Accepted[0].Definition.PreparationWork,Is.GreaterThanOrEqualTo(21));
            f.Observation.Value=new(4,0,0,0);f.Now=25;simulation.Advance();
            Assert.That(f.Plans.Accepted.Count,Is.EqualTo(1));
            Assert.That(simulation.Query.ReadFirstRaid().Phase,Is.EqualTo(FirstRaidPhase.Active));
        }
        [Test]
        public static void MaximumPeaceEventuallyReleasesAnUnpreparedSettlement()
        {
            var f=new Fixture();var simulation=f.Create();f.Now=49;simulation.Advance();
            Assert.That(f.Plans.Accepted,Is.Empty);f.Now=50;simulation.Advance();
            Assert.That(f.Plans.Accepted.Count,Is.EqualTo(1));
        }
        [Test]
        public static void DisabledMaximumWaitsForReadinessBeyondOneThousandSeconds()
        {
            var f=new Fixture();var simulation=f.Create(maximumPeace:0);
            simulation.Advance();f.Now=1000;simulation.Advance();
            Assert.That(f.Plans.Accepted,Is.Empty);
            Assert.That(simulation.Query.ReadFirstRaid().Phase,Is.EqualTo(FirstRaidPhase.Waiting));
            Assert.That(simulation.Query.ReadFirstRaid().RemainingSeconds,Is.Zero);
            Ready(f);f.Now=1001;simulation.Advance();
            f.Now=1005;simulation.Advance();Assert.That(f.Plans.Accepted,Is.Empty);
            f.Now=1006;simulation.Advance();simulation.Advance();
            Assert.That(f.Plans.Accepted.Count,Is.EqualTo(1));
            Assert.That(simulation.Query.ReadFirstRaid().Phase,Is.EqualTo(FirstRaidPhase.Active));
        }

        [Test]
        public static void RestoredActiveWaveDoesNotDuplicateAndRecoveryRebasesSources()
        {
            var f=new Fixture();var simulation=f.Create();f.Now=50;simulation.Advance();
            var saved=simulation.Capture();var restored=f.Create();restored.Restore(saved);
            f.Now=60;restored.Advance();Assert.That(f.Plans.Accepted.Count,Is.EqualTo(1));
            f.Plans.Finish();restored.Advance();
            Assert.That(restored.Query.ReadFirstRaid().Phase,Is.EqualTo(FirstRaidPhase.Recovery));
            f.Now=68;restored.Advance();Assert.That(f.Plans.Accepted.Count,Is.EqualTo(1));
            f.Now=87;restored.Advance();Assert.That(f.Plans.Accepted.Count,Is.EqualTo(1));
            f.Now=88;restored.Advance();Assert.That(f.Plans.Accepted.Count,Is.EqualTo(3));
        }
        [Test]
        public static void MissingFirstRaidPayloadOrPresenceRejectsWithoutChangingTheGate()
        {
            var f=new Fixture();var simulation=f.Create();var saved=simulation.Capture();
            saved.firstRaid=null;saved.sources[0].sequence=1;
            Assert.Throws<ArgumentException>(()=>simulation.Restore(saved));
            Assert.That(simulation.Query.ReadFirstRaid().Phase,Is.EqualTo(FirstRaidPhase.Waiting));
            Assert.That(simulation.Capture().sources[0].sequence,Is.Zero);
            saved=simulation.Capture();saved.hasFirstRaid=false;
            Assert.Throws<ArgumentException>(()=>simulation.Restore(saved));
            Assert.That(simulation.Capture().hasFirstRaid,Is.True);
            Assert.That(f.Plans.Accepted,Is.Empty);
        }
        [Test]
        public static void RestoredFutureCheckReevaluatesReadinessWithoutDuplicateIssue()
        {
            var f=new Fixture();var simulation=f.Create();simulation.Advance();
            var saved=simulation.Capture();saved.firstRaid.nextCheck=1e100;
            Ready(f);var restored=f.Create();restored.Restore(saved);
            Assert.That(restored.Capture().firstRaid.nextCheck,Is.Zero);
            restored.Advance();
            Assert.That(restored.Capture().firstRaid.observing,Is.True,"The next Advance must observe current readiness.");
            f.Now=10;restored.Advance();restored.Advance();
            Assert.That(f.Plans.Accepted.Count,Is.EqualTo(1));
            Assert.That(restored.Query.ReadFirstRaid().Phase,Is.EqualTo(FirstRaidPhase.Active));
        }
        [Test]
        public static void MaximumPeacePreemptsARebuiltFutureCheck()
        {
            var f=new Fixture();var simulation=f.Create(100);simulation.Advance();
            var saved=simulation.Capture();saved.firstRaid.nextCheck=1e100;
            var restored=f.Create(100);restored.Restore(saved);restored.Advance();
            Assert.That(restored.Capture().firstRaid.nextCheck,Is.EqualTo(100));
            f.Now=50;restored.Advance();restored.Advance();
            Assert.That(f.Plans.Accepted.Count,Is.EqualTo(1),"The maximum peace deadline must precede the check timer.");
            Assert.That(restored.Query.ReadFirstRaid().Phase,Is.EqualTo(FirstRaidPhase.Active));
        }
        [Test]
        public static void SavedRecoveryDeadlineSurvivesShorterCurrentPolicy()
        {
            var f=new Fixture();var simulation=f.Create();f.Now=50;simulation.Advance();f.Plans.Finish();
            f.Now=60;simulation.Advance();var saved=simulation.Capture();saved.firstRaid.recoveryUntil=1060;
            var restored=f.Create();Assert.DoesNotThrow(()=>restored.Restore(saved));
            Assert.That(restored.Capture().firstRaid.recoveryUntil,Is.EqualTo(1060));
            f.Now=100;restored.Advance();
            Assert.That(restored.Query.ReadFirstRaid().Phase,Is.EqualTo(FirstRaidPhase.Recovery));
            Assert.That(f.Plans.Accepted.Count,Is.EqualTo(1));
            f.Now=1060;restored.Advance();
            Assert.That(restored.Query.ReadFirstRaid().Phase,Is.EqualTo(FirstRaidPhase.Complete));
            Assert.That(f.Plans.Accepted.Count,Is.EqualTo(1));
        }

        [Test]
        public static void InvalidSourceOrGateStateDoesNotPartiallyRestore()
        {
            var f=new Fixture();var simulation=f.Create();var saved=simulation.Capture();
            saved.sources[0].nextAt=999;saved.firstRaid.phase=FirstRaidPhase.Active;saved.firstRaid.planId=1;saved.firstRaid.source="missing";
            Assert.Throws<ArgumentException>(()=>simulation.Restore(saved));
            Assert.That(simulation.Capture().sources[0].nextAt,Is.Zero);
            Assert.That(simulation.Query.ReadFirstRaid().Phase,Is.EqualTo(FirstRaidPhase.Waiting));
            saved=simulation.Capture();saved.sources[0].nextAt=999;saved.sources[1].source="missing";
            Assert.Throws<ArgumentException>(()=>simulation.Restore(saved));
            Assert.That(simulation.Capture().sources[0].nextAt,Is.Zero);
        }
    }
}
