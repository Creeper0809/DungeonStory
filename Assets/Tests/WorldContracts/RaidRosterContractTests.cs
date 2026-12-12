using System;
using System.Collections.Generic;
using DungeonStory.World.Campaign;
using DungeonStory.World.Expeditions;
using DungeonStory.World.Industry;
using DungeonStory.World.Spatial;
using NUnit.Framework;
namespace DungeonStory.Tests.WorldContracts
{
    public sealed class RaidRosterContractTests
    {
        [Test]
        public void ReducedPlanKeepsDeterministicAuthoredProportionsAndDefinitionIsImmutable()
        {
            var entries=new[]{new RaidRosterEntry("renamed-a",6,"program-a"),new RaidRosterEntry("renamed-b",3,"program-b"),new RaidRosterEntry("renamed-c",1)};
            var plan=new RaidPlanDefinition("objective",entries,new CellCoord(0,0),4,1);
            entries[0]=new("different",99);
            var reduced=plan.ForCount(5).WithPreparationWork(9);
            Assert.That(plan.Count,Is.EqualTo(10));Assert.That(plan.Roster[0].InvaderKind,Is.EqualTo("renamed-a"));
            Assert.That(reduced.Count,Is.EqualTo(5));Assert.That(reduced.Roster[0].Count,Is.EqualTo(3));
            Assert.That(reduced.Roster[1].Count,Is.EqualTo(2));Assert.That(reduced.Roster[1].Recruitment,Is.EqualTo("program-b"));
            Assert.That(reduced.PreparationWork,Is.EqualTo(9));Assert.That(plan.PreparationWork,Is.EqualTo(4));
            Assert.Throws<ArgumentOutOfRangeException>(()=>plan.ForCount(11));
            Assert.Throws<ArgumentException>(()=>new RaidPlanDefinition("objective",new[]{new RaidRosterEntry("same",1),new RaidRosterEntry("same",2)},default,0,1));
        }
        private sealed class Forts : IFortCampaignQuery
        {
            internal bool Captured;
            public bool TryReadOutcome(string site,out FortOutcomeView outcome){outcome=new(site=="progression"&&Captured);return site=="origin"||site=="progression";}
        }
        private sealed class Plans : IRaidPlanCommands,IRaidPlanQuery
        {
            internal RaidPlanDefinition Last;
            public bool TryPlan(RaidPlanRequest request,out long id,out string reason){Last=request.Definition;id=request.Sequence;reason=null;return true;}
            public int CommittedCount=>0;
            public int CountAwaitingMuster(string siteId,string source=null)=>0;
            public bool HasOpenPlan(string sourceId)=>false;
            public bool TryReadPlan(long id,out RaidPlanView plan){plan=default;return false;}
            public void CopyPlans(List<RaidPlanView> output)=>output.Clear();
        }
        [Test]
        public void StageUsesActualCampaignOutcomeAndDoesNotChangeAnAlreadyAcceptedPlan()
        {
            var forts=new Forts();var plans=new Plans();double clock=0;
            var stage=new RaidStageDefinition(new[]{new RaidRosterEntry("another-role",2),new RaidRosterEntry("support-role",1)},new[]{"progression"});
            var source=new RaidSourceDefinition("source","origin","travel",new RaidPlanDefinition("objective","base-role",default,2,0,1),0,10,stages:new[]{stage});
            var simulation=new CampaignSimulation(new CampaignDefinition(new[]{source},Array.Empty<CampaignEffectDefinition>(),Array.Empty<string>()),forts,plans,plans,()=>clock);
            simulation.Advance();var accepted=plans.Last;Assert.That(accepted.InvaderKind,Is.EqualTo("base-role"));
            forts.Captured=true;clock=10;simulation.Advance();
            Assert.That(plans.Last.Roster.Count,Is.EqualTo(2));Assert.That(plans.Last.Count,Is.EqualTo(3));
            Assert.That(accepted.InvaderKind,Is.EqualTo("base-role"));Assert.That(accepted.Count,Is.EqualTo(2));
        }
    }
}
