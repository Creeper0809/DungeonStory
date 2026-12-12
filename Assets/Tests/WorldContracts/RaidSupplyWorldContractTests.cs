using System;
using System.Collections.Generic;
using System.Linq;
using DungeonStory.World.Content;
using DungeonStory.World.Environment;
using DungeonStory.World.Expeditions;
using DungeonStory.World.Industry;
using DungeonStory.World.Liquids;
using DungeonStory.World.ResourceSites;
using DungeonStory.World.Persistence;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Object=UnityEngine.Object;
namespace DungeonStory.Tests.WorldContracts
{
    public sealed class RaidSupplyWorldContractTests
    {
        private const string Root="Assets/Settings/World/Demo/CombatComposition/";
        private static readonly EnvironmentStepInputs Air=new(20,70);
        private static T Require<T>(string path) where T:Object=>AssetDatabase.LoadAssetAtPath<T>(path)??throw new InvalidOperationException("Run combat/shield/supply authoring before this actual-world contract: "+path);
        public static GridWorld Create(out string origin, int floorY=0, bool sharedDelivery=false)
        {
            var temporary=new List<Object>();T Clone<T>(T source) where T:Object{var value=Object.Instantiate(source);temporary.Add(value);return value;}
            try
            {
                var catalog=Clone(Require<WorldContentCatalogSO>("Assets/Settings/World/Demo/DemoCatalog.asset"));
                using var settings=new SerializedObject(catalog);settings.FindProperty("encounters").objectReferenceValue=null;
                var scenario=Clone((CampaignScenarioSO)settings.FindProperty("campaignScenario").objectReferenceValue);settings.FindProperty("campaignScenario").objectReferenceValue=scenario;settings.ApplyModifiedPropertiesWithoutUndo();
                var source=Clone(Require<RaidSourceSO>(Root+"Raids/Capital source.asset"));
                var troops=new[]{Require<InvaderBlueprintSO>(Root+"Raids/Troop 0.asset"),Require<InvaderBlueprintSO>(Root+"Raids/Troop 2.asset")};
                if(sharedDelivery)
                {
                    var originals=(InvaderBlueprintSO[])troops.Clone();
                    troops[0]=Clone(troops[0]);troops[1]=Clone(troops[1]);
                    var supplier=ScriptableObject.CreateInstance<SiegePlanPolicySO>();temporary.Add(supplier);
                    using(var policy=new SerializedObject(supplier))
                    {policy.FindProperty("actions").arraySize=0;policy.FindProperty("supplyOtherSites").boolValue=true;policy.ApplyModifiedPropertiesWithoutUndo();}
                    using(var basic=new SerializedObject(troops[0]))
                    {basic.FindProperty("siege").objectReferenceValue=supplier;basic.ApplyModifiedPropertiesWithoutUndo();}
                    using(var engineer=new SerializedObject(troops[1]))
                    {
                        var policy=Clone((SiegePlanPolicySO)engineer.FindProperty("siege").objectReferenceValue);
                        using(var values=new SerializedObject(policy))
                        {values.FindProperty("acceptExternalSupplies").boolValue=true;values.ApplyModifiedPropertiesWithoutUndo();}
                        engineer.FindProperty("siege").objectReferenceValue=policy;engineer.ApplyModifiedPropertiesWithoutUndo();
                    }
                    var kinds=settings.FindProperty("invaders");
                    for(int role=0;role<2;role++)
                    {
                        bool found=false;for(int i=0;i<kinds.arraySize;i++)if(kinds.GetArrayElementAtIndex(i).objectReferenceValue==originals[role])
                        {kinds.GetArrayElementAtIndex(i).objectReferenceValue=troops[role];found=true;}
                        Assert.That(found,Is.True,"The shared-delivery troop must replace its registered definition.");
                    }
                    settings.ApplyModifiedPropertiesWithoutUndo();
                }
                var roster=ScriptableObject.CreateInstance<RaidRosterSO>();temporary.Add(roster);
                using(var data=new SerializedObject(roster))
                {
                    var rows=data.FindProperty("entries");rows.arraySize=2;
                    var programs=new[]{Require<FortRecruitmentProfileSO>("Assets/Settings/World/SandboxContent/Campaign/Capital basic recruitment.asset"),Require<FortRecruitmentProfileSO>("Assets/Settings/World/SandboxContent/Campaign/Capital siege recruitment.asset")};
                    for(int i=0;i<2;i++){int role=sharedDelivery?1-i:i;var row=rows.GetArrayElementAtIndex(i);row.FindPropertyRelative("invader").objectReferenceValue=troops[role];row.FindPropertyRelative("count").intValue=1;row.FindPropertyRelative("recruitment").objectReferenceValue=programs[role];}data.ApplyModifiedPropertiesWithoutUndo();
                }
                using(var data=new SerializedObject(source))
                {
                    data.FindProperty("roster").objectReferenceValue=roster;data.FindProperty("stages").arraySize=0;data.FindProperty("recruitment").objectReferenceValue=null;
                    data.FindProperty("initialDelay").doubleValue=0;data.FindProperty("preparationWork").doubleValue=2;data.FindProperty("basePreparationRate").doubleValue=1;data.FindProperty("maximumPreparationRate").doubleValue=1;
                    data.FindProperty("retainedGuards").intValue=0;data.FindProperty("repeatInterval").doubleValue=10000;data.FindProperty("admissionInterval").doubleValue=1;
                    var objective=settings.FindProperty("raidObjectives");RaidObjectiveSO plunder=null;for(int i=0;i<objective.arraySize;i++){var item=objective.GetArrayElementAtIndex(i).objectReferenceValue as RaidObjectiveSO;if(item&&item.Id=="warehouse-raid")plunder=item;}
                    Assert.That(plunder,Is.Not.Null);data.FindProperty("objective").objectReferenceValue=plunder;
                    Assert.That(data.FindProperty("supplies").objectReferenceValue,Is.Not.Null);
                    using var route=new SerializedObject(data.FindProperty("route").objectReferenceValue);var originAsset=(WorldSiteSO)route.FindProperty("origin").objectReferenceValue;origin=originAsset.Id;
                    // The ordinary ration plate is durable (no preservation profile).
                    // Author one finite real perishable provision in this fixture's depot.
                    var ration=Require<WorldItemSO>("Assets/Settings/World/SandboxContent/PreservedFood.asset");
                    var battlefield=Clone(originAsset.Battlefield);
                    using(var fort=new SerializedObject(battlefield))
                    {
                        var economy=Clone((FortEconomyProfileSO)fort.FindProperty("economyProfile").objectReferenceValue);
                        using(var stock=new SerializedObject(economy))
                        {
                            var rows=stock.FindProperty("initialStock");int next=rows.arraySize++;
                            var row=rows.GetArrayElementAtIndex(next);row.FindPropertyRelative("item").objectReferenceValue=ration;row.FindPropertyRelative("units").intValue=1;
                            stock.ApplyModifiedPropertiesWithoutUndo();
                        }
                        fort.FindProperty("economyProfile").objectReferenceValue=economy;fort.ApplyModifiedPropertiesWithoutUndo();
                    }
                    WorldSiteSO suppliedOrigin=battlefield;
                    if(originAsset is WorldSettlementSO)
                    {
                        suppliedOrigin=Clone(originAsset);
                        using var site=new SerializedObject(suppliedOrigin);site.FindProperty("battlefieldTemplate").objectReferenceValue=battlefield;site.ApplyModifiedPropertiesWithoutUndo();
                    }
                    var map=Clone((WorldMapGenerationSO)settings.FindProperty("worldMapGeneration").objectReferenceValue);
                    using(var layout=new SerializedObject(map))
                    {
                        var placements=layout.FindProperty("placements");bool replaced=false;
                        for(int i=0;i<placements.arraySize;i++)
                        {
                            var site=placements.GetArrayElementAtIndex(i).FindPropertyRelative("site");
                            if(site.objectReferenceValue!=originAsset)continue;site.objectReferenceValue=suppliedOrigin;replaced=true;
                        }
                        var patrons=layout.FindProperty("patronRoutes");
                        for(int i=0;i<patrons.arraySize;i++)
                        {
                            var original=(PatronRouteSO)patrons.GetArrayElementAtIndex(i).objectReferenceValue;
                            using var selected=new SerializedObject(original);
                            if(selected.FindProperty("settlement").objectReferenceValue!=originAsset)continue;
                            var patron=Clone(original);using var edited=new SerializedObject(patron);
                            edited.FindProperty("settlement").objectReferenceValue=suppliedOrigin;edited.ApplyModifiedPropertiesWithoutUndo();patrons.GetArrayElementAtIndex(i).objectReferenceValue=patron;
                        }
                        Assert.That(replaced,Is.True,"The supplied depot must be the actual generated origin.");layout.ApplyModifiedPropertiesWithoutUndo();
                    }
                    settings.FindProperty("worldMapGeneration").objectReferenceValue=map;settings.ApplyModifiedPropertiesWithoutUndo();
                    var suppliedRoute=Clone((RaidRouteSO)data.FindProperty("route").objectReferenceValue);
                    using(var departure=new SerializedObject(suppliedRoute))
                    {departure.FindProperty("origin").objectReferenceValue=suppliedOrigin;departure.ApplyModifiedPropertiesWithoutUndo();}
                    data.FindProperty("route").objectReferenceValue=suppliedRoute;
                    using(var campaign=new SerializedObject(scenario))
                    {
                        campaign.FindProperty("map").objectReferenceValue=map;
                        var goals=campaign.FindProperty("goals");
                        for(int i=0;i<goals.arraySize;i++)
                        {
                            var original=(CampaignGoalSO)goals.GetArrayElementAtIndex(i).objectReferenceValue;
                            using var selected=new SerializedObject(original);
                            if(selected.FindProperty("site").objectReferenceValue!=originAsset)continue;
                            var goal=Clone(original);using var edited=new SerializedObject(goal);
                            edited.FindProperty("site").objectReferenceValue=suppliedOrigin;edited.ApplyModifiedPropertiesWithoutUndo();goals.GetArrayElementAtIndex(i).objectReferenceValue=goal;
                        }
                        campaign.ApplyModifiedPropertiesWithoutUndo();
                    }
                    var supplies=Clone((RaiderSupplySO)data.FindProperty("supplies").objectReferenceValue);
                    using(var provision=new SerializedObject(supplies))
                    {
                        var rows=provision.FindProperty("provisions");
                        if(sharedDelivery)
                        {
                            var wood=Require<WorldItemSO>("Assets/Settings/World/SandboxContent/Wood.asset");bool engineerWood=false;
                            for(int i=0;i<rows.arraySize;i++)
                            {
                                var entry=rows.GetArrayElementAtIndex(i);
                                if(entry.FindPropertyRelative("item").objectReferenceValue!=wood)continue;
                                entry.FindPropertyRelative("invader").objectReferenceValue=troops[1];entry.FindPropertyRelative("unitsPerMember").intValue=3;engineerWood=true;
                            }
                            Assert.That(engineerWood,Is.True,"The actual source must already provision engineer wood.");
                            var basic=rows.GetArrayElementAtIndex(rows.arraySize++);basic.FindPropertyRelative("invader").objectReferenceValue=troops[0];basic.FindPropertyRelative("item").objectReferenceValue=wood;basic.FindPropertyRelative("unitsPerMember").intValue=3;
                        }
                        int next=rows.arraySize++;var row=rows.GetArrayElementAtIndex(next);row.FindPropertyRelative("invader").objectReferenceValue=troops[1];row.FindPropertyRelative("item").objectReferenceValue=ration;row.FindPropertyRelative("unitsPerMember").intValue=1;
                        provision.ApplyModifiedPropertiesWithoutUndo();
                    }
                    data.FindProperty("supplies").objectReferenceValue=supplies;data.ApplyModifiedPropertiesWithoutUndo();
                }
                using(var data=new SerializedObject(scenario))
                {var rows=data.FindProperty("sources");rows.arraySize=1;rows.GetArrayElementAtIndex(0).objectReferenceValue=source;data.FindProperty("effects").arraySize=0;data.FindProperty("pacing").objectReferenceValue=null;data.FindProperty("firstRaid").objectReferenceValue=null;data.FindProperty("awareness").objectReferenceValue=null;data.ApplyModifiedPropertiesWithoutUndo();}
                var cells=new CellData[24*12];
                for(int y=0;y<12;y++)for(int x=0;x<24;x++)
                {
                    bool gap=floorY>0&&x>=10&&x<=12;
                    cells[y*24+x]=new CellData(TerrainKind.Ground,y<floorY?(gap?CellArea.Interior:CellArea.Blocked):CellArea.Exterior,isNaturalTerrain:y<floorY);
                }
                var world=catalog.CreateNewGame(24,12,new CellData(TerrainKind.Ground,CellArea.Interior),seed:111,initialCells:floorY>0?cells:null,
                    naturalEnvironment:new NaturalEnvironmentSetup(new LiquidDefinition("water",100,20,.1),Array.Empty<LiquidCellVolume>(),Array.Empty<ResourceSiteDefinition>(),Array.Empty<ResourceSitePlacement>()));
                var floors=new List<BoundaryEdit>();for(int x=0;x<24;x++)if(floorY==0||x<10||x>12)floors.Add(new(new BoundaryCoord(x,floorY,BoundaryAxis.Horizontal),new CellBoundary(BoundaryKind.Floor)));
                Assert.That(world.TryChangeBoundaries(floors,out _,out var failure),Is.True,failure.ToString());
                Assert.That(world.Facilities.TryPlaceForSetup("supply-contract-store","warehouse",new CellCoord(floorY==0?8:18,floorY),0,out var reason),Is.True,reason);
                Assert.That(world.Facilities.TryDepositItem("supply-contract-store","wood",6),Is.True);return world;
            }
            finally {foreach(var asset in temporary)Object.DestroyImmediate(asset);}
        }
        private static GridWorldSaveData Save(GridWorld world)=>JsonUtility.FromJson<GridWorldSaveData>(JsonUtility.ToJson(GridWorldPersistence.CaptureForSceneReload(world)));
        private static GridWorld Reload(GridWorld world,GridWorldSaveData saved)
        {Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved,world,out var loaded,out var reason),Is.True,reason);return loaded;}
        private static SavedFortGarrison[] Garrisons(GridWorldSaveData saved)=>(saved.campaign.otherGarrisons??Array.Empty<SavedFortGarrison>()).Concat(string.IsNullOrEmpty(saved.campaign.fort)?Array.Empty<SavedFortGarrison>():new[]{(SavedFortGarrison)saved.campaign}).ToArray();
        private static int DepotWood(GridWorldSaveData saved,string origin)=>Garrisons(saved).Single(row=>row.fort==origin).supplyStock.Where(row=>row.item=="wood").Sum(row=>row.units);
        private static int CarriedWood(GridWorldSaveData saved,string actor)=>saved.personalCountedStock.Single(row=>row.actor==actor).stock.Where(row=>row.item=="wood").Sum(row=>row.units);
        private static void Until(GridWorld world,Func<bool> condition,string message)
        {for(int i=0;i<2400&&!condition();i++)world.Tick(.1,Air);Assert.That(condition(),Is.True,message);}
        [Test]
        public void ActualOriginSupplierCarriesReservedWoodToAnotherRaidersBridgeAcrossDeliveryAndWorkJsonReload()
        {
            const int floor=4;
            var world=Create(out var origin,floorY:floor,sharedDelivery:true);
            int initial=DepotWood(Save(world),origin);
            Assert.That(initial,Is.EqualTo(24),"The original finite Capital wood stock must remain authored.");
            Until(world,()=>world.CaptureCheckpoint(false).defense.raidSchedule.Any(row=>row.dispatched&&row.remaining==2),"The actual two-member roster must depart.");
            var departed=Save(world);var plan=departed.defense.raidSchedule.Single();
            string engineer=plan.members.Single(row=>row.kind=="combat-invader:formation-2").character;
            string supplier=plan.members.Single(row=>row.kind=="combat-invader:formation-0").character;
            Assert.That(supplier,Is.Not.EqualTo(engineer));
            Assert.That(departed.travel.parties.Single(row=>row.id==plan.travellingParty).members,Is.EquivalentTo(new[]{engineer,supplier}));
            Assert.That(CarriedWood(departed,engineer),Is.EqualTo(3));Assert.That(CarriedWood(departed,supplier),Is.EqualTo(3));
            Assert.That(DepotWood(departed,origin),Is.EqualTo(initial-6));
            world=Reload(world,departed);
            Until(world,()=>world.CaptureCheckpoint(false).siegeWorks.Any(site=>site.deliveries.Any(row=>row.actor==supplier)),
                "The pure supplier must claim a real delivery for the engineer's insufficiently supplied work site.");
            var pending=Save(world);var project=pending.siegeWorks.Single(site=>site.deliveries.Any(row=>row.actor==supplier));
            Assert.That(world.Defense.Entered,Is.EqualTo(2));
            Assert.That(project.acceptExternalSupplies,Is.True);Assert.That(project.owner,Is.EqualTo(engineer));
            var delivery=project.deliveries.Single(row=>row.actor==supplier);
            Assert.That(delivery.item,Is.EqualTo("wood"));Assert.That(delivery.units,Is.EqualTo(3));
            Assert.That(project.completed,Is.False);Assert.That(project.work,Is.Zero);
            var carrierStart=pending.defense.invaders.Single(row=>row.characterId==supplier).cell.Coordinate;
            var workFace=new CellCoord(project.fromX,project.fromY);
            Assert.That(carrierStart,Is.Not.EqualTo(workFace),"The selected carrier must physically approach, not supply remotely.");
            Assert.That(CarriedWood(pending,supplier),Is.EqualTo(3),"Reservation keeps the physical wood in the supplier's bag until arrival.");
            Assert.That(CarriedWood(pending,supplier)+CarriedWood(pending,engineer)+project.stock.Where(row=>row.item=="wood").Sum(row=>row.units),Is.EqualTo(6));
            world=Reload(world,pending);
            var resumed=Save(world);var resumedProject=resumed.siegeWorks.Single();
            Assert.That(resumedProject.deliveries.Single().actor,Is.EqualTo(supplier));
            Assert.That(resumedProject.deliveries.Single().units,Is.EqualTo(3));
            Assert.That(CarriedWood(resumed,supplier),Is.EqualTo(3));
            Until(world,()=>
            {
                var saved=world.CaptureCheckpoint(false);
                return saved.siegeWorks.Any(site=>site.deliveries.All(row=>row.actor!=supplier))&&CarriedWood(saved,supplier)==0;
            },"The same supplier must walk to the actual work face and deliver its reserved bag stock.");
            var delivered=Save(world);
            Assert.That(delivered.defense.invaders.Single(row=>row.characterId==supplier).cell.Coordinate,Is.Not.EqualTo(carrierStart));
            Assert.That(delivered.defense.invaders.Single(row=>row.characterId==supplier).cell.Coordinate,Is.EqualTo(workFace));
            Until(world,()=>world.CaptureCheckpoint(false).siegeWorks.Any(site=>site.work>0&&!site.completed),"Only actual delivered material may enable bridge work.");
            var working=Save(world);double work=working.siegeWorks.Single().work;
            Assert.That(CarriedWood(working,supplier),Is.Zero);Assert.That(CarriedWood(working,engineer),Is.Zero);
            world=Reload(world,working);
            Assert.That(Save(world).siegeWorks.Single().work,Is.EqualTo(work).Within(1e-8));
            Until(world,()=>world.CaptureCheckpoint(false).siegeWorks.All(site=>site.completed)&&Enumerable.Range(10,3).All(x=>world.Grid.GetBoundary(new BoundaryCoord(x,floor,BoundaryAxis.Horizontal)).Kind==BoundaryKind.Floor),
                "The actual engineer must finish all three physical bridge floor cells.");
            for(int x=10;x<=12;x++)Assert.That(world.Grid.GetBoundary(new BoundaryCoord(x,floor,BoundaryAxis.Horizontal)).Kind,Is.EqualTo(BoundaryKind.Floor));
            Until(world,()=>world.CaptureCheckpoint(false).defense.invaders.Any(row=>row.characterId==engineer&&row.cell.Coordinate.X>=13&&row.cell.Coordinate.Y==floor),
                "The original engineer must cross its physically completed bridge.");
            var crossed=Save(world);Assert.That(DepotWood(crossed,origin),Is.EqualTo(initial-6));
            Assert.That(CarriedWood(crossed,supplier),Is.Zero);Assert.That(CarriedWood(crossed,engineer),Is.Zero);
        }

        [Test]
        public void ActualPreparedRaidTransfersFiniteWoodAndPreservesTheSameTravelMembersAndBagsAcrossJsonReloadAndAdmission()
        {
            var world=Create(out var origin);world.Tick(.1,Air);var prepared=Save(world);
            Assert.That(prepared.defense.raidSchedule.Single().preparationRemaining,Is.GreaterThan(0));int initial=DepotWood(prepared,origin);
            Assert.That(initial,Is.GreaterThanOrEqualTo(12));world=Reload(world,prepared);
            Until(world,()=>world.CaptureCheckpoint(false).defense.raidSchedule.Any(row=>row.dispatched&&row.remaining==2),"The actually equipped source roster must depart, with its real supply reservation.");
            var departed=Save(world);var plan=departed.defense.raidSchedule.Single();var members=departed.travel.parties.Single(row=>row.id==plan.travellingParty).members;
            Assert.That(members.Length,Is.EqualTo(2));Assert.That(plan.members.Select(row=>row.character),Is.EquivalentTo(members));
            var engineer=plan.members.Single(row=>row.kind=="combat-invader:formation-2").character;
            Assert.That(CarriedWood(departed,engineer),Is.EqualTo(12));Assert.That(DepotWood(departed,origin),Is.EqualTo(initial-12));
            var food=departed.personalCountedStock.Single(row=>row.actor==engineer).food;Assert.That(food.Length,Is.EqualTo(1));Assert.That(food[0].units,Is.EqualTo(1));
            var identity=departed.itemInstances.Where(row=>members.Any(actor=>row.container=="character:"+actor)).Select(row=>row.id).OrderBy(id=>id).ToArray();
            world=Reload(world,departed);var loaded=Save(world);
            Assert.That(CarriedWood(loaded,engineer),Is.EqualTo(12));Assert.That(DepotWood(loaded,origin),Is.EqualTo(initial-12));
            var loadedFood=loaded.personalCountedStock.Single(row=>row.actor==engineer).food.Single();Assert.That(loadedFood.id,Is.EqualTo(food[0].id));Assert.That(loadedFood.units,Is.EqualTo(1));Assert.That(loadedFood.remaining,Is.InRange(food[0].remaining,Math.Min(1000,food[0].remaining+1)));Assert.That(loaded.travel.parties.Single(row=>row.id==plan.travellingParty).members,Is.EquivalentTo(members));
            Assert.That(loaded.itemInstances.Where(row=>members.Any(actor=>row.container=="character:"+actor)).Select(row=>row.id).OrderBy(id=>id),Is.EqualTo(identity));
            Until(world,()=>world.Defense.Entered==2,"The same travellers must enter the flat local world.");
            var admitted=Save(world);Assert.That(admitted.defense.invaders.Select(row=>row.characterId),Is.EquivalentTo(members));Assert.That(CarriedWood(admitted,engineer),Is.EqualTo(12));
            world=Reload(world,admitted);Assert.That(CarriedWood(Save(world),engineer),Is.EqualTo(12));Assert.That(world.Defense.Entered,Is.EqualTo(2));
            var malformed=Save(world);malformed.personalCountedStock=malformed.personalCountedStock.Where(row=>row.actor!=engineer).ToArray();
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(malformed,world,out _,out var reason),Is.False);Assert.That(reason,Is.Not.Empty);
            Assert.That(CarriedWood(Save(world),engineer),Is.EqualTo(12),"Rejected restoration must preserve the live supplied bag.");
        }
    }
}
