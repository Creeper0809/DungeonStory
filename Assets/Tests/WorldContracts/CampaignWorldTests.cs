using System;
using System.Collections.Generic;
using System.Linq;
using DungeonStory.World.Content;
using DungeonStory.World.Environment;
using DungeonStory.World.Expeditions;
using DungeonStory.World.Industry;
using DungeonStory.World.Runtime;
using DungeonStory.World.Persistence;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace DungeonStory.Tests.WorldContracts
{
    public static class CampaignWorldTests
    {
        private static readonly EnvironmentStepInputs Air = new(20,70);
        public static GridWorld CreateWorld(int unitCount=2,double admissionInterval=1,bool encounters=true,bool pacing=false,bool sharedSource=false)
        {
            // Author content through the same serialized SO fields as the Inspector. No runtime state is injected.
            var temporary = new List<Object>();
            T Clone<T>(T original) where T : Object { var c=Object.Instantiate(original);temporary.Add(c);return c; }
            try
            {
                var catalog=Clone(AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>("Assets/Settings/World/SandboxContent/WorldCatalog.asset"));
                using var settings=new SerializedObject(catalog);
                if(!encounters)settings.FindProperty("encounters").objectReferenceValue=null;
                var field=settings.FindProperty("campaignScenario");
                Assert.That(field.objectReferenceValue,Is.Not.Null,"Author the registered campaign scenario before this integration check.");
                var scenario=Clone((CampaignScenarioSO)field.objectReferenceValue);
                field.objectReferenceValue=scenario;settings.ApplyModifiedPropertiesWithoutUndo();
                var objective=AssetDatabase.FindAssets("t:WarehousePlunderObjectiveSO").Select(AssetDatabase.GUIDToAssetPath)
                    .Select(AssetDatabase.LoadAssetAtPath<RaidObjectiveSO>).Single(o=>o.Id=="warehouse-raid");
                using var definition=new SerializedObject(scenario);
                var sources=definition.FindProperty("sources");
                Object firstRoute=null;
                for(int i=0;i<sources.arraySize;i++)
                {
                    var source=Clone((RaidSourceSO)sources.GetArrayElementAtIndex(i).objectReferenceValue);
                    sources.GetArrayElementAtIndex(i).objectReferenceValue=source;
                    using var values=new SerializedObject(source);
                    firstRoute??=values.FindProperty("route").objectReferenceValue;
                    if(sharedSource)values.FindProperty("route").objectReferenceValue=firstRoute;
                    values.FindProperty("objective").objectReferenceValue=objective;
                    values.FindProperty("count").intValue=unitCount;
                    values.FindProperty("initialDelay").doubleValue=0;
                    values.FindProperty("preparationWork").doubleValue=2;
                    values.FindProperty("repeatInterval").doubleValue=10000;
                    values.FindProperty("admissionInterval").doubleValue=admissionInterval;
                    values.ApplyModifiedPropertiesWithoutUndo();
                }
                // Support effects refer to the registered source definitions; this controlled fixture omits support.
                definition.FindProperty("effects").arraySize=0;
                if(!pacing)definition.FindProperty("pacing").objectReferenceValue=null;
                else Assert.That(definition.FindProperty("pacing").objectReferenceValue,Is.Not.Null,"Author the pacing policy first.");
                definition.ApplyModifiedPropertiesWithoutUndo();
                var world=catalog.CreateNewGame(24,12,new CellData(TerrainKind.Ground,CellArea.Interior),seed:111);
                Assert.That(world.Facilities.TryPlaceForSetup("campaign-store","warehouse",new CellCoord(6,0),0,out var reason),Is.True,reason);
                Assert.That(world.Facilities.TryDepositItem("campaign-store","wood",6),Is.True);
                return world;
            }
            finally { foreach(var asset in temporary)Object.DestroyImmediate(asset); }
        }
        [TestCase(0,6)]
        [TestCase(1,4)]
        [TestCase(2,0)]
        public static void ActualResidentBodiesChangeOnlyTheNextPlansAndSurviveReload(int downed,int expected)
        {
            var world=CreateWorld(4,encounters:false,pacing:true);
            for(int i=0;i<4;i++)
            {
                string id="pacing-resident-"+i;
                Assert.That(world.Construction.Workforce.TryAdd(id,new CellCoord(2+i,0),4),Is.True);
                Assert.That(world.Residents.TryEnroll(id),Is.True);
                if(i<downed)
                {
                    Assert.That(world.Bodies.TryInjure(id,"leg:left",100),Is.True);
                    Assert.That(world.Bodies.TryInjure(id,"leg:right",100),Is.True);
                }
            }
            world.Tick(.1,Air);
            Assert.That(world.Defense.PlanQuery.CommittedCount,Is.EqualTo(expected));
            var saved=world.CaptureCheckpoint(false);
            Assert.That(saved.strategicCampaign.hasRaidPacing,Is.True);
            if(downed==2)Assert.That(saved.strategicCampaign.raidPacing.recoveryUntil,Is.GreaterThan(50));
            world=HexCampaignTests.Reload(world);
            world.Tick(.1,Air);
            Assert.That(world.Defense.PlanQuery.CommittedCount,Is.EqualTo(expected),"Restore must preserve accepted plans and recovery waiting.");
        }
        [Test]
        public static void TwoSourcesAtTheSameFortDoNotPromiseTheSameUnreservedGuards()
        {
            var world=CreateWorld(4,encounters:false,pacing:true,sharedSource:true);
            for(int i=0;i<4;i++)
            {
                string id="shared-source-resident-"+i;
                Assert.That(world.Construction.Workforce.TryAdd(id,new CellCoord(2+i,0),4),Is.True);
                Assert.That(world.Residents.TryEnroll(id),Is.True);
            }
            world.Tick(.1,Air);
            Assert.That(world.Defense.PlanQuery.CommittedCount,Is.EqualTo(3));
            Assert.That(world.Defense.PlanQuery.CountAwaitingMuster("fort:east-watch"),Is.EqualTo(3));
            var plans=new List<RaidPlanView>();world.Defense.PlanQuery.CopyPlans(plans);
            Assert.That(plans.Count,Is.EqualTo(1));
            world=HexCampaignTests.Reload(world);
            world.Tick(.1,Air);
            Assert.That(world.Defense.PlanQuery.CommittedCount,Is.EqualTo(3));
        }
        private static void Until(GridWorld world,Func<bool> condition,string message)
        {
            for(int i=0;i<2400&&!condition();i++)world.Tick(.1,Air);
            Assert.That(condition(),Is.True,message+"; expedition="+world.Campaign.Phase+", entered="+world.Defense.Entered+", active="+world.Defense.ActiveCount);
        }
        private static SavedFortGarrison[] Garrisons(GridWorldSaveData save) =>
            (save.campaign.otherGarrisons??Array.Empty<SavedFortGarrison>()).Concat(
                string.IsNullOrEmpty(save.campaign.fort)?Array.Empty<SavedFortGarrison>():new[]{(SavedFortGarrison)save.campaign}).ToArray();

        [Test]
        public static void TwoSourcesUseTheirActualGuardsAndReturnAfterSequentialAdmissionAndReload()
        {
            var world=CreateWorld();
            Until(world,()=>world.CaptureCheckpoint(false).travel.parties.Count(p=>p.members.Any(id=>id.StartsWith("fort-guard:",StringComparison.Ordinal)))==2,"Both source garrisons must actually depart.");
            var saved=world.CaptureCheckpoint(false);
            var missions=saved.travel.parties.Where(p=>p.members.Any(id=>id.StartsWith("fort-guard:",StringComparison.Ordinal))).ToArray();
            Assert.That(missions.Length,Is.EqualTo(2));
            var ids=missions.SelectMany(p=>p.members).ToArray();
            Assert.That(ids.Length,Is.EqualTo(4));Assert.That(ids.Distinct().Count(),Is.EqualTo(4));
            Assert.That(Garrisons(saved).SelectMany(g=>g.guards).Where(g=>g.awayPlan>0).Select(g=>g.actor),Is.EquivalentTo(ids));
            Assert.That(ids.All(id=>saved.fortBodies.Count(b=>b.id==id)==1),Is.True);
            var equipment=saved.equipment.Where(e=>ids.Contains(e.character)).ToDictionary(e=>e.character,e=>e.items);
            world=HexCampaignTests.Reload(world);
            Until(world,()=>world.Defense.Entered>0,"First actual guard must enter.");
            Assert.That(Enumerable.Range(0,world.Defense.ActiveCount).All(i=>ids.Contains(world.Defense.ReadInvader(i).CharacterId)),Is.True);
            world=HexCampaignTests.Reload(world);
            Until(world,()=>world.Defense.Entered==4,"Exactly the planned four people enter, including after reload.");
            world=HexCampaignTests.Reload(world);
            Until(world,()=>!world.Defense.RaidInProgress&&Garrisons(world.CaptureCheckpoint(false)).All(g=>g.guards.All(guard=>guard.awayPlan==0)),"The same surviving people must return to garrison.");
            var end=world.CaptureCheckpoint(false);
            Assert.That(Garrisons(end).SelectMany(g=>g.guards).Count(g=>ids.Contains(g.actor)),Is.EqualTo(4));
            Assert.That(ids.All(id=>end.fortBodies.Count(b=>b.id==id)==1),Is.True);
            foreach(var pair in equipment)Assert.That(end.equipment.Single(e=>e.character==pair.Key).items,Is.EquivalentTo(pair.Value));
            foreach(var person in ids)
                Assert.That(world.Residents.GetRecentActivity(person).Where(e=>e.Description.Contains("주둔 거점으로 귀환했다")).Sum(e=>e.Count),Is.EqualTo(1),person);
            Assert.That(world.Defense.Entered,Is.EqualTo(4));
            world=HexCampaignTests.Reload(world);
            Assert.That(world.Defense.Entered,Is.EqualTo(4));
        }

        [Test]
        public static void DuplicatePlanIsIdempotentAndChangedReceiptOrUnknownSourceIsRejected()
        {
            var world=CreateWorld();world.Tick(.1,Air);
            var plans=new List<RaidPlanView>();world.Defense.PlanQuery.CopyPlans(plans);
            Assert.That(plans.Count,Is.EqualTo(2));
            var plan=plans[0];var saved=world.CaptureCheckpoint(false);
            var receipt=saved.defense.raidReceipts.Single(r=>r.source==plan.SourceId);
            var definition=new RaidPlanDefinition(receipt.objective,receipt.kind,receipt.entry.Coordinate,receipt.count,receipt.preparation,receipt.interval);
            Assert.That(world.Defense.PlanCommands.TryPlan(new(plan.SourceId,receipt.sequence,definition),out var id,out var reason),Is.True,reason);
            Assert.That(id,Is.EqualTo(plan.PlanId));
            Assert.That(world.Defense.PlanCommands.TryPlan(new(plan.SourceId,receipt.sequence,new RaidPlanDefinition(receipt.objective,receipt.kind,receipt.entry.Coordinate,receipt.count+1,receipt.preparation,receipt.interval)),out _,out reason),Is.False);
            Assert.That(reason,Is.Not.Empty);
            Assert.That(world.Defense.PlanCommands.TryPlan(new("unknown-source",1,definition),out _,out reason),Is.False);
            world.Defense.PlanQuery.CopyPlans(plans);Assert.That(plans.Count,Is.EqualTo(2));
            saved.defense.raidReceipts[0].sequence++;
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved,world,out _,out reason),Is.False);
            Assert.That(reason,Is.Not.Empty);
            saved=world.CaptureCheckpoint(false);saved.strategicCampaign.sources[0].sequence++;
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved,world,out _,out reason),Is.False);
            Assert.That(reason,Does.Contain("sequence"));
            saved=world.CaptureCheckpoint(false);
            Assert.That(saved.strategicCampaign.sources.All(s=>s.sequence==1),Is.True,"Rejected restore preserves the live campaign.");
            saved.hasStrategicCampaign=false;
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved,world,out _,out reason),Is.False);
            Assert.That(reason,Is.Not.Empty);
        }

        [Test]
        public static void CapturingTheSourceKeepsDepartedPeopleAndPersistsVictory()
        { foreach(var frame in CaptureFrames()) { } }

        [Test]
        public static void EarlierRegionDoesNotGainTheNewSupplySiteAndModernCampaignCannotLoseItsRequiredSite()
        {
            const string supply="fort:campaign-supply";
            var world=CreateWorld();var saved=world.CaptureCheckpoint(false);
            saved.version=83;saved.hasStrategicCampaign=false;saved.strategicCampaign=null;
            saved.campaign.region.Sites=saved.campaign.region.Sites.Where(s=>s.Id!=supply).ToArray();
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved,world,out var old,out var reason),Is.True,reason);
            Assert.That(old.Campaign.Region.TryGetSite(supply,out _),Is.False);
            Assert.That(old.CampaignProgress,Is.Null);
            old=HexCampaignTests.Reload(old);
            Assert.That(old.Campaign.Region.TryGetSite(supply,out _),Is.False);
            saved=world.CaptureCheckpoint(false);
            saved.campaign.region.Sites=saved.campaign.region.Sites.Where(s=>s.Id!=HexCampaignTests.Fort).ToArray();
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved,world,out _,out reason),Is.False);
            Assert.That(reason,Does.Contain("campaign site"));
            Assert.That(world.Campaign.Region.TryGetSite(supply,out _),Is.True);
        }

        [Test]
        public static void FullControlCannotCaptureWhileASeparateRoomStillHasResistanceEvenAfterReload()
        {
            var original = CreateWorld().Campaign.Forts.First(f => f.Id == HexCampaignTests.Fort);
            var floors=Enumerable.Range(0,8).SelectMany(x=>new[]{new CellCoord(x,0),new CellCoord(x,2)}).ToArray();
            var entry=new FortEntrance("open","Open approach",new CellCoord(0,0),new CellCoord(6,2),false,false,1,1,.01);
            var layout=new FortLayout(8,4,floors,Array.Empty<BoundaryCoord>(),Array.Empty<DungeonStory.World.Navigation.TraversalLink>(),Array.Empty<CellCoord>(),
                new CellCoord(2,0),new CellCoord(3,0),new CellCoord(0,0),new CellCoord(1,0),new CellCoord(0,2),new CellCoord(1,2),1,.1,.1,.1,new[]{entry},
                shell: Enumerable.Repeat(CellArea.Interior, 32).ToArray());
            var fort=new FortDefinition(HexCampaignTests.Fort,"Resistance contract",.5,.5,1,1,.2,layout,new CellCoord(6,2),"rations",0,
                guardSpecies: original.GuardSpecies, ownerFaction: original.OwnerFaction);
            var f=new GuardDisplacementTests.Fixture(new[]{fort});f.Depart();
            Assert.That(f.Map.TryDeploy("open",ExpeditionContractTests.ScoutCompany,ExpeditionOrder.Assault,out var reason),Is.True,reason);
            for(int i=0;i<30;i++)f.Advance(.1);
            Assert.That(f.Map.ObjectiveProgress,Is.EqualTo(1));Assert.That(f.Map.IsCaptured(fort.Id),Is.False);
            f=f.Reload();Assert.That(f.Map.ObjectiveProgress,Is.EqualTo(1));Assert.That(f.Map.IsCaptured(fort.Id),Is.False);
            // The fake body owner reports incapacitation through the same query contract as actual bodies.
            f.DefeatGuards();f.Advance(.1);
            Assert.That(f.Map.IsCaptured(fort.Id),Is.True);
        }

        [Test]
        public static void MusterRejectsOverbookingAndReleasesWhenTravelRefuses()
        {
            var actual=CreateWorld().Campaign.Forts.First(f=>f.Id==HexCampaignTests.Fort);
            var definition=new FortDefinition(actual.Id,actual.Label,actual.MapX,actual.MapY,1,1,1,
                actual.Layout,actual.DiningCell,actual.RationItem,0, guardSpecies: actual.GuardSpecies, ownerFaction: actual.OwnerFaction);
            var fixture=new GuardDisplacementTests.Fixture(new[]{definition});
            var port=fixture.Simulation.Mobilization;
            Assert.That(port.TryReadAvailable(actual.Id,out int available,out var availableReason),Is.True,availableReason);
            Assert.That(available,Is.EqualTo(2));
            Assert.That(port.TryReserve(actual.Id,"source",1,2,out _,out _,minimumRemaining:1),Is.False,"A full party cannot consume the last retained guard.");
            Assert.That(port.TryReadAvailable(actual.Id,out available,out _),Is.True);Assert.That(available,Is.EqualTo(2),"Rejected reservation must not claim a partial party.");
            Assert.That(port.TryReserve(actual.Id,"source",1,2,out var first,out var reason),Is.True,reason);
            var identities=first.Members.ToArray();
            Assert.That(port.TryReserve(actual.Id,"other-source",2,1,out _,out reason),Is.False);
            Assert.That(first.TryDepart(Refuse,out _,out reason),Is.False);
            Assert.That(reason,Is.EqualTo("The route refused this departure."));
            Assert.That(port.TryReserve(actual.Id,"source",1,2,out var retry,out reason),Is.True,reason);
            Assert.That(retry.Members,Is.EquivalentTo(identities));retry.Release();
            Assert.That(port.TryReserve(actual.Id,"source",1,2,out retry,out reason),Is.True,reason);
            Assert.Throws<InvalidOperationException>(()=>retry.TryDepart(Throw,out _,out _));
            Assert.That(port.TryReserve(actual.Id,"source",1,2,out retry,out reason),Is.True,reason);retry.Release();
            Assert.That(port.TryReserve(actual.Id,"source",1,2,out retry,out reason),Is.True,reason);
            Assert.Throws<InvalidOperationException>(()=>retry.TryDepart(MissingIdentity,out _,out _));
            Assert.That(port.TryReserve(actual.Id,"source",1,2,out retry,out reason),Is.True,reason);retry.Release();
            static bool Refuse(IReadOnlyList<string> members,out string party,out string reason)
            {party=null;reason="The route refused this departure.";return false;}
            static bool Throw(IReadOnlyList<string> members,out string party,out string reason)
            {party=reason=null;throw new InvalidOperationException("Travel failed.");}
            static bool MissingIdentity(IReadOnlyList<string> members,out string party,out string reason)
            {party=reason=null;return true;}
        }
        [Test]
        public static void LegacyCampaignSnapshotKeepsFullMusterEvenWhenTheCurrentCatalogHasPacing()
        {
            var world=CreateWorld(4,encounters:false,pacing:true);
            var modern=world.CaptureCheckpoint(false);
            var old=world.CaptureCheckpoint(false);old.strategicCampaign.hasRaidPacing=false;old.strategicCampaign.raidPacing=null;
            Assert.That(GridWorld.TryRecreate(old,world,null,out var restored,out var failure),Is.True,failure);
            restored.Tick(.1,Air);
            Assert.That(restored.Defense.PlanQuery.CommittedCount,Is.EqualTo(8));
            Until(restored,()=>restored.Defense.Entered==8,"Existing fixed plans must not acquire the new retention rule on reload.");
            Assert.That(restored.CaptureCheckpoint(false).strategicCampaign.hasRaidPacing,Is.False);
            Assert.That(GridWorld.TryRecreate(modern,restored,null,out var modernAgain,out failure),Is.True,failure);
            Assert.That(modernAgain.CaptureCheckpoint(false).strategicCampaign.hasRaidPacing,Is.True,
                "Loading a legacy slot must retain the catalog definitions needed to open a modern slot afterwards.");
        }
        [Test]
        public static void PacedPlansMusterSixActualPeopleRetainTwoAndReturnWithoutDuplicateLogs()
        {
            var world=CreateWorld(4,encounters:false,pacing:true);
            for(int i=0;i<4;i++)
            {
                string id="paced-home-"+i;
                Assert.That(world.Construction.Workforce.TryAdd(id,new CellCoord(2+i,0),4),Is.True);
                Assert.That(world.Residents.TryEnroll(id),Is.True);
            }
            Until(world,()=>Garrisons(world.CaptureCheckpoint(false)).SelectMany(g=>g.guards).Count(g=>g.awayPlan>0)==6,
                "Reduced plans must actually muster six original guards.");
            var save=world.CaptureCheckpoint(false);var garrisons=Garrisons(save);
            Assert.That(garrisons.Length,Is.EqualTo(2));
            foreach(var garrison in garrisons)
            {
                Assert.That(garrison.guards.Length,Is.EqualTo(4));
                Assert.That(garrison.guards.Count(g=>g.awayPlan>0),Is.EqualTo(3));
            }
            var ids=garrisons.SelectMany(g=>g.guards).Where(g=>g.awayPlan>0).Select(g=>g.actor).ToArray();
            world=HexCampaignTests.Reload(world);
            Until(world,()=>world.Defense.Entered==6,"Exactly six planned original characters must enter after reload.");
            Until(world,()=>!world.Defense.RaidInProgress&&Garrisons(world.CaptureCheckpoint(false)).All(g=>g.guards.All(a=>a.awayPlan==0)),
                "The same survivors must return without a second muster.");
            Assert.That(world.Defense.Entered,Is.EqualTo(6));
            foreach(var id in ids)
                Assert.That(world.Residents.GetRecentActivity(id).Where(e=>e.Description.Contains("주둔 거점으로 귀환했다")).Sum(e=>e.Count),Is.EqualTo(1));
        }

        public static IEnumerable<(GridWorld world,string moment)> CaptureFrames(Action acknowledge=null)
        {
            // Fort campaign boundaries are isolated from optional field-encounter rules in this fixture.
            var world=CreateWorld(4,10,false);
            string[] troops={"campaign-scout-one","campaign-scout-two"};
            foreach(var id in troops)
            {
                Assert.That(world.Construction.Workforce.TryAdd(id,new CellCoord(2,0),4),Is.True);
                Assert.That(world.Residents.TryEnroll(id),Is.True);
            }
            Until(world,()=>Garrisons(world.CaptureCheckpoint(false)).SelectMany(g=>g.guards).Count(g=>g.awayPlan>0)==8,"Both actual garrisons leave their posts.");
            var departing=Garrisons(world.CaptureCheckpoint(false)).SelectMany(g=>g.guards).Select(g=>g.actor).ToArray();
            yield return(world,"01-actual-garrisons-departed");
            string destination=world.Campaign.Region.Sites.Single(site=>site.IsPrimary).Id;
            Assert.That(world.Campaign.TryDepart(destination,troops,ExpeditionMode.Direct,out var reason),Is.True,reason);
            Until(world,()=>world.Campaign.Phase==ExpeditionPhase.Siege,"The commanded expedition must reach the real fortress grid.");
            Assert.That(world.Campaign.Guards.All(g=>g.Away),Is.True,"Mobilized guards must not be recreated at their posts.");
            yield return(world,"02-empty-posts-and-arrived-scouts");
            var fort=world.Campaign.Forts.Single(f=>f.Id==destination);
            var entry=fort.Entrances.First(e=>!e.RequiresGate);
            Assert.That(world.Campaign.TryDeploy(entry.Id,troops,ExpeditionOrder.Assault,out reason),Is.True,reason);
            for(int i=0;i<1800&&!world.Campaign.IsCaptured(fort.Id);i++)
            {
                world.Tick(.1,Air);
                if(i%20==0)yield return(world,"03-control-"+i.ToString("D4"));
            }
            Assert.That(world.Campaign.IsCaptured(fort.Id),Is.True,"An unguarded fortress still requires actual control work at its objective.");
            world.Tick(.1,Air);
            Assert.That(world.CampaignProgress.ReadProgress().Completed,Is.True);
            Assert.That(world.CampaignProgress.ReadProgress().CompletionAcknowledged,Is.False);
            yield return(world,"04-victory-source-captured");
            world=HexCampaignTests.Reload(world);
            Assert.That(world.CampaignProgress.ReadProgress().Completed,Is.True);
            yield return(world,"05-victory-json-restored");
            if(acknowledge==null)Assert.That(world.CampaignNotifications.TryAcknowledgeCompletion(out reason),Is.True,reason);
            else {acknowledge();Assert.That(world.CampaignProgress.ReadProgress().CompletionAcknowledged,Is.True);}
            world=HexCampaignTests.Reload(world);
            Assert.That(world.CampaignProgress.ReadProgress().CompletionAcknowledged,Is.True);
            Until(world,()=>world.Defense.Entered==8,"Capturing the origin must not erase the eight already departed people.");
            Assert.That(Enumerable.Range(0,world.Defense.ActiveCount).All(i=>departing.Contains(world.Defense.ReadInvader(i).CharacterId)),Is.True);
            yield return(world,"06-departed-armies-still-arrive");
            Until(world,()=>!world.Defense.RaidInProgress&&Garrisons(world.CaptureCheckpoint(false)).All(g=>g.guards.All(g=>g.awayPlan==0)),"Survivors redirect to a living garrison after their original capital falls.");
            Assert.That(Garrisons(world.CaptureCheckpoint(false)).SelectMany(g=>g.guards).Count(g=>departing.Contains(g.actor)),Is.EqualTo(8));
            world=HexCampaignTests.Reload(world);
            yield return(world,"07-survivors-return-to-living-fort");
        }
    }
}
