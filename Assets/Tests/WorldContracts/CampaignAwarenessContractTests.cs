using System;
using System.Collections.Generic;
using DungeonStory.World.Campaign;
using DungeonStory.World.Expeditions;
using DungeonStory.World.Industry;
using NUnit.Framework;

namespace DungeonStory.Tests.WorldContracts
{
    public sealed class CampaignAwarenessContractTests
    {
        private sealed class Forts : IFortCampaignQuery
        {
            public bool TryReadOutcome(string id,out FortOutcomeView outcome) { outcome=new(false); return id=="origin"; }
        }
        private sealed class Plans : IRaidPlanCommands, IRaidPlanQuery
        {
            internal readonly List<RaidPlanRequest> Accepted=new();
            internal bool Open;
            public int CommittedCount=>0;
            public int CountAwaitingMuster(string siteId,string source=null)=>0;
            public bool HasOpenPlan(string sourceId)=>Open;
            public bool TryReadPlan(long id,out RaidPlanView result){result=default;return false;}
            public void CopyPlans(List<RaidPlanView> output)=>output.Clear();
            public bool TryPlan(RaidPlanRequest request,out long id,out string reason)
            {Accepted.Add(request);Open=true;id=Accepted.Count;reason=null;return true;}
        }
        private static CampaignDefinition Definition(double decay=0)
        {
            var stage=new RaidStageDefinition(new[]{new RaidRosterEntry("engineer",2)},Array.Empty<string>(),minimumAwareness:10);
            var source=new RaidSourceDefinition("source","origin","party",new RaidPlanDefinition("goal","scout",default,2,0,1),0,1,stages:new[]{stage});
            return new(new[]{source},Array.Empty<CampaignEffectDefinition>(),Array.Empty<string>(),awareness:new(100,5,decay));
        }
        [Test]
        public void ConfirmedReportsSelectLaterRosterWithoutChangingAnAcceptedPlan()
        {
            double now=0;var plans=new Plans();var campaign=new CampaignSimulation(Definition(),new Forts(),plans,plans,()=>now);
            campaign.Advance();Assert.That(plans.Accepted[0].Definition.InvaderKind,Is.EqualTo("scout"));
            now=500;campaign.Advance();Assert.That(campaign.Query.ReadAwareness(),Is.Zero,"Time alone must not invent enemy knowledge.");
            campaign.ObserveGarrisonReturn("origin");campaign.ObserveGarrisonReturn("origin");campaign.Advance();
            Assert.That(plans.Accepted.Count,Is.EqualTo(1));Assert.That(plans.Accepted[0].Definition.InvaderKind,Is.EqualTo("scout"));
            plans.Open=false;now=502;campaign.Advance();Assert.That(plans.Accepted[1].Definition.InvaderKind,Is.EqualTo("engineer"));
        }
        [Test]
        public void AwarenessRestoreDoesNotReplayReportsAndDecayUsesRestoredTime()
        {
            double now=0;var plans=new Plans();var campaign=new CampaignSimulation(Definition(.5),new Forts(),plans,plans,()=>now);
            campaign.ObserveGarrisonReturn("origin");now=2;var saved=campaign.Capture();Assert.That(saved.awareness,Is.EqualTo(4));
            now=100;var restored=new CampaignSimulation(Definition(.5),new Forts(),plans,plans,()=>now);restored.Restore(saved);
            Assert.That(restored.Query.ReadAwareness(),Is.EqualTo(4));now=102;Assert.That(restored.Query.ReadAwareness(),Is.EqualTo(3));
            Assert.That(plans.Accepted,Is.Empty);
        }
        [Test]
        public void InvalidReportAndCheckpointLeaveAwarenessAndIssuanceUntouched()
        {
            var plans=new Plans();var campaign=new CampaignSimulation(Definition(),new Forts(),plans,plans,()=>0);
            campaign.ObserveGarrisonReturn("origin");
            Assert.Throws<ArgumentException>(()=>campaign.ObserveGarrisonReturn("missing"));
            var saved=campaign.Capture();saved.awareness=double.NaN;saved.sources[0].sequence=40;
            Assert.Throws<ArgumentException>(()=>campaign.Restore(saved));
            Assert.That(campaign.Query.ReadAwareness(),Is.EqualTo(5));Assert.That(campaign.Capture().sources[0].sequence,Is.Zero);
            saved=campaign.Capture();saved.hasAwareness=false;Assert.Throws<ArgumentException>(()=>campaign.Restore(saved));
            Assert.That(plans.Accepted,Is.Empty);
        }
    }
}
