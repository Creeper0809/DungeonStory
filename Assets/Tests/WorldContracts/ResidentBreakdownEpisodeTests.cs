using System;
using System.Collections.Generic;
using System.Linq;
using DungeonStory.World.Content;
using DungeonStory.World.Environment;
using DungeonStory.World.Industry;
using DungeonStory.World.Liquids;
using DungeonStory.World.Navigation;
using DungeonStory.World.Persistence;
using DungeonStory.World.Relationships;
using DungeonStory.World.Residents;
using DungeonStory.World.ResourceSites;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Object=UnityEngine.Object;

namespace DungeonStory.Tests.WorldContracts
{
    public sealed class ResidentBreakdownEpisodeTests
    {
        private const string Person="episode-resident", Helper="episode-helper", Neighbour="episode-neighbour";
        private static readonly string[] Needs={"need:hunger","need:thirst","need:sleep","need:excretion","need:hygiene","need:fun"};
        private static readonly EnvironmentStepInputs Ambient=new(20,70);
        public static IEnumerable<ResidentBreakdownKind> Kinds => Enum.GetValues(typeof(ResidentBreakdownKind)).Cast<ResidentBreakdownKind>().Where(k=>k!=ResidentBreakdownKind.None);

        [Test]
        public void SettlementQueriesUseAuthoredMealAndSleepingActivities()
        {
            var world=Create(ResidentBreakdownKind.FoodBinge);
            Assert.That(world.Residents.IsMealItem("food:grain",world.Facilities.MatchesItem),Is.True);
            Assert.That(world.Residents.IsMealItem("item:missing",world.Facilities.MatchesItem),Is.False);
            var sleeping=new List<ServiceLocation>();
            world.Residents.CopySleepLocations(sleeping);
            Assert.That(sleeping.Any(place=>place.Id=="episode-bed"),Is.True);
            Assert.That(sleeping.Any(place=>place.Id=="episode-table"),Is.False);
            int count=sleeping.Count;
            world.Residents.CopySleepLocations(sleeping);
            Assert.That(sleeping.Count,Is.EqualTo(count),"Copy replaces the output and does not duplicate shared sleep services.");
        }

        public static void VerifyWaterSourceReevaluation()
        {
            var tests=new ResidentBreakdownEpisodeTests();
            tests.DepletedAttachedWaterSourceIsReplacedAndDrinkingSurvivesMidRouteReload();
            tests.DepletedAttachedWaterSourceWithoutReplacementDoesNotRelieveThirst();
        }

        [Test]
        public void DepletedAttachedWaterSourceIsReplacedAndDrinkingSurvivesMidRouteReload()
        {
            var world=Create(ResidentBreakdownKind.WaterSourceAttachment,secondBasin:true);
            world.Tick(.1,Ambient);
            var checkpoint=GridWorldPersistence.CaptureForSceneReload(world);
            Assert.That(checkpoint.residents.actors.Single(a=>a.id==Person).breakdown.hasCell,Is.True,"Select a real original water bank before it dries.");
            var replacement=new LiquidSimulation(world.Grid,new LiquidDefinition("water"),new[]{new LiquidCellVolume(new CellCoord(18,0), "water", 1000)});
            checkpoint.environment.Single(e=>e.id==LiquidSimulation.ModuleId).payload=replacement.CaptureCheckpoint();
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(checkpoint,world,out var loaded,out var error),Is.True,error);world=loaded;
            double thirst=Need(world,"need:thirst"); long water=world.Liquids.TotalUnits;
            var origin=Worker(world).Cell;
            for(int i=0;i<100 && !Worker(world).NextCell.HasValue;i++)world.Tick(.1,Ambient);
            Assert.That(Worker(world).NextCell.HasValue,Is.True,"The resident must physically travel toward the replacement source.");
            Assert.That(world.Liquids.TotalUnits,Is.EqualTo(water),"Walking cannot consume water remotely.");
            checkpoint=JsonUtility.FromJson<GridWorldSaveData>(JsonUtility.ToJson(GridWorldPersistence.CaptureForSceneReload(world)));
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(checkpoint,world,out loaded,out error),Is.True,error);world=loaded;
            Assert.That(Need(world,"need:thirst"),Is.EqualTo(thirst).Within(1e-9));
            for(int i=0;i<2500 && Read(world).FixationCause!=null;i++)world.Tick(.1,Ambient);
            Assert.That(Read(world).FixationCause,Is.Null,Read(world).Action);
            Assert.That(Worker(world).Cell,Is.Not.EqualTo(origin));
            Assert.That(Need(world,"need:thirst"),Is.GreaterThanOrEqualTo(.9-1e-5));
            Assert.That(world.Liquids.TotalUnits,Is.EqualTo(water-2),"Two actual .65 drinks recover the initial .03 thirst without duplicating consumption after reload.");
        }

        [Test]
        public void DepletedAttachedWaterSourceWithoutReplacementDoesNotRelieveThirst()
        {
            var world=Create(ResidentBreakdownKind.WaterSourceAttachment);
            world.Tick(.1,Ambient);
            var checkpoint=GridWorldPersistence.CaptureForSceneReload(world);
            Assert.That(checkpoint.residents.actors.Single(a=>a.id==Person).breakdown.hasCell,Is.True);
            checkpoint.environment.Single(e=>e.id==LiquidSimulation.ModuleId).payload=new LiquidSimulation(world.Grid,new LiquidDefinition("water")).CaptureCheckpoint();
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(checkpoint,world,out var loaded,out var error),Is.True,error);world=loaded;
            double thirst=Need(world,"need:thirst");
            for(int i=0;i<200;i++)world.Tick(.1,Ambient);
            Assert.That(Read(world).BreakdownKind,Is.EqualTo(ResidentBreakdownKind.WaterSourceAttachment));
            Assert.That(Need(world,"need:thirst"),Is.EqualTo(thirst).Within(1e-9),"An unavailable source must not grant free relief.");
            Assert.That(world.Liquids.TotalUnits,Is.Zero);
        }

        [TestCase(ResidentBreakdownKind.FoodBinge)]
        [TestCase(ResidentBreakdownKind.FoodSecurityFixation)]
        [TestCase(ResidentBreakdownKind.MealProtest)]
        [TestCase(ResidentBreakdownKind.ImpulsiveDrink)]
        [TestCase(ResidentBreakdownKind.WaterSourceAttachment)]
        [TestCase(ResidentBreakdownKind.WaterSearchPanic)]
        [TestCase(ResidentBreakdownKind.ExhaustionCollapse)]
        [TestCase(ResidentBreakdownKind.BedFixation)]
        [TestCase(ResidentBreakdownKind.HypervigilantSleep)]
        [TestCase(ResidentBreakdownKind.ReliefPanic)]
        [TestCase(ResidentBreakdownKind.AccidentWithdrawal)]
        [TestCase(ResidentBreakdownKind.ToiletFixation)]
        [TestCase(ResidentBreakdownKind.CompulsiveWash)]
        [TestCase(ResidentBreakdownKind.ContaminationAvoidance)]
        [TestCase(ResidentBreakdownKind.CleaningFixation)]
        [TestCase(ResidentBreakdownKind.LeisureFixation)]
        [TestCase(ResidentBreakdownKind.SocialWithdrawal)]
        [TestCase(ResidentBreakdownKind.SeekComfort)]
        public void EpisodeRunsItsRealActionAcrossRestoreAndReleasesControl(ResidentBreakdownKind kind)
        {
            var world=Create(kind);
            var initial=Read(world); Assert.That(initial.BreakdownKind,Is.EqualTo(kind));
            Assert.That(world.Construction.Workforce.SetPaused(Person,true),Is.False);
            double pollution=Pollution(world); long water=world.Liquids.TotalUnits;
            int food=Food(world), affinity=world.Residents.AffinityBetween(Person,Helper);
            int helperAffinity=world.Residents.AffinityBetween(Helper,Person);
            var start=Worker(world).Cell;
            bool executed=false, held=false, usedCleanBypass=false;
            void Step()
            {
                world.Tick(.1,Ambient);
                if(kind!=ResidentBreakdownKind.ContaminationAvoidance || Read(world).FixationCause==null)return;
                var worker=Worker(world);
                usedCleanBypass |= worker.Cell.Y==2 || worker.NextCell?.Y==2;
                Assert.That(((ILiquidPollutionQuery)world.Liquids).PollutionMassAt(worker.Cell),Is.Zero,"Avoidance cannot enter a polluted cell.");
                if(worker.NextCell is {} next)
                    Assert.That(((ILiquidPollutionQuery)world.Liquids).PollutionMassAt(next),Is.Zero,"Every queued traversal endpoint must remain clean.");
            }
            bool Midpoint(ResidentSnapshot actor) => kind switch {
                ResidentBreakdownKind.FoodBinge => actor.EatingStockedMeal && actor.StockedMealProgress>0,
                ResidentBreakdownKind.BedFixation or ResidentBreakdownKind.ToiletFixation => actor.UsingFacility && actor.FacilityUseSeconds>0,
                ResidentBreakdownKind.SeekComfort or ResidentBreakdownKind.ReliefPanic or ResidentBreakdownKind.CleaningFixation or
                    ResidentBreakdownKind.AccidentWithdrawal or ResidentBreakdownKind.SocialWithdrawal or ResidentBreakdownKind.ContaminationAvoidance => actor.BreakdownElapsed>=1,
                _ => true };
            Step();
            for(int i=0;i<2500 && !Midpoint(Read(world));i++)Step();
            {
                var actor=Read(world);
                executed=actor.ActivityId!=null || actor.Action!=initial.Action || actor.BreakdownElapsed>0;
                held=actor.UsingFacility;
                Assert.That(Midpoint(actor),Is.True,$"{kind} must reach a real leased/using/action midpoint: {actor.Action}");
            }
            Assert.That(executed,Is.True,"The selected episode must execute a real phase.");
            var save=GridWorldPersistence.CaptureForSceneReload(world);
            var saved=save.residents.actors.Single(a=>a.id==Person);
            Assert.That(saved.breakdown,Is.Not.Null);
            double beforeNeed=Need(world,Needs[((int)kind-1)/3]);
            double beforePollution=Pollution(world); long beforeWater=world.Liquids.TotalUnits; int beforeFood=Food(world);
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(save,world,out var loaded,out var error),Is.True,error);
            world=loaded;
            Assert.That(Need(world,Needs[((int)kind-1)/3]),Is.EqualTo(beforeNeed).Within(1e-9));
            Assert.That(Pollution(world),Is.EqualTo(beforePollution).Within(1e-9));
            Assert.That(world.Liquids.TotalUnits,Is.EqualTo(beforeWater)); Assert.That(Food(world),Is.EqualTo(beforeFood));
            for(int i=0;i<7000 && Read(world).FixationCause!=null;i++)
            {
                Step(); held |= Read(world).UsingFacility;
                if(kind==ResidentBreakdownKind.ExhaustionCollapse && Read(world).IncapacitatedByBreakdown)
                    Assert.That(Worker(world).Cell,Is.EqualTo(start),"Collapse cannot advance the worker's logical position.");
            }
            Assert.That(Read(world).FixationCause,Is.Null,$"{kind}: {Read(world).Action} at {Worker(world).Cell}");
            if(kind is ResidentBreakdownKind.CompulsiveWash or ResidentBreakdownKind.ContaminationAvoidance or ResidentBreakdownKind.CleaningFixation)
            {
                Assert.That(world.Residents.TryReadHygiene(Person,out var hygiene),Is.True);
                Assert.That(hygiene.DirtyHands,Is.False);
                Assert.That((int)hygiene.Body,Is.LessThan((int)BodyCleanliness.Dusty));
            }
            else if(kind!=ResidentBreakdownKind.AccidentWithdrawal && kind!=ResidentBreakdownKind.SocialWithdrawal)
                Assert.That(Need(world,Needs[((int)kind-1)/3]),Is.GreaterThanOrEqualTo(.9-1e-5));
            switch(kind)
            {
                case ResidentBreakdownKind.FoodBinge:case ResidentBreakdownKind.FoodSecurityFixation:case ResidentBreakdownKind.MealProtest:
                    Assert.That(Read(world).Meals,Is.GreaterThan(0)); Assert.That(Food(world),Is.LessThan(food)); break;
                case ResidentBreakdownKind.ImpulsiveDrink:case ResidentBreakdownKind.WaterSourceAttachment:case ResidentBreakdownKind.WaterSearchPanic:
                    Assert.That(world.Liquids.TotalUnits,Is.LessThan(water),"Natural drinking removes actual water."); break;
                case ResidentBreakdownKind.ReliefPanic:
                    Assert.That(Pollution(world),Is.GreaterThan(pollution),"The accident publishes real pollution once."); break;
                case ResidentBreakdownKind.ContaminationAvoidance:
                    Assert.That(usedCleanBypass,Is.True,"The live actor must traverse the supported upper walkway around pollution."); break;
                case ResidentBreakdownKind.CleaningFixation:
                    Assert.That(Pollution(world),Is.LessThan(pollution),"Cleaning removes physical pollution."); break;
                case ResidentBreakdownKind.BedFixation:case ResidentBreakdownKind.ToiletFixation:
                    Assert.That(held,Is.True,"Venue fixation must actually occupy its reserved place."); break;
                case ResidentBreakdownKind.SeekComfort:
                    Assert.That(world.Residents.AffinityBetween(Person,Helper),Is.GreaterThan(affinity));
                    Assert.That(world.Residents.AffinityBetween(Helper,Person),Is.EqualTo(helperAffinity));
                    Assert.That(world.Residents.LastAffinityChange(Person,Helper),Is.EqualTo(AffinityCause.Comfort));
                    break;
            }
            Assert.That(world.Facilities.Snapshots.All(f=>Enumerable.Range(0,f.Definition.Seats).All(slot=>f.SeatHolder(slot)!=Person)),Is.True,"Completed episodes release their seats.");
            Assert.That(world.Construction.Workforce.SetPaused(Person,true),Is.True);
            Assert.That(world.Construction.Workforce.SetPaused(Person,false),Is.True);
        }

        [Test]
        public void CommittedAccidentSurvivesJsonReloadWithoutRepeatingPollutionOrPersonalMemory()
        {
            var world=Create(ResidentBreakdownKind.ReliefPanic);
            double initialPollution=Pollution(world);
            int Memories(GridWorld current)=>current.Residents.GetRecentActivity(Person)
                .Where(row=>row.Description.Contains("배변 사고") && !row.Description.Contains("목격")).Sum(row=>row.Count);
            for(int i=0;i<1000 && Pollution(world)==initialPollution;i++)world.Tick(.1,Ambient);
            Assert.That(Pollution(world),Is.EqualTo(initialPollution+8).Within(1e-8));
            Assert.That(Memories(world),Is.EqualTo(1));
            var saved=GridWorldPersistence.CaptureForSceneReload(world);
            var episode=saved.residents.actors.Single(a=>a.id==Person).breakdown;
            Assert.That(episode.hadAccident,Is.True);
            Assert.That(episode.definition,Is.EqualTo("breakdown:ReliefPanic"),"Capture after the physical commit and before the follow-up transition.");
            saved=JsonUtility.FromJson<GridWorldSaveData>(JsonUtility.ToJson(saved));
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved,world,out var loaded,out var error),Is.True,error);world=loaded;
            Assert.That(Pollution(world),Is.EqualTo(initialPollution+8).Within(1e-8));
            Assert.That(Memories(world),Is.EqualTo(1));
            for(int i=0;i<7000 && Read(world).FixationCause!=null;i++)world.Tick(.1,Ambient);
            Assert.That(Read(world).FixationCause,Is.Null,Read(world).Action);
            Assert.That(Pollution(world),Is.EqualTo(initialPollution+8).Within(1e-8),"The committed accident must not discharge again after reload.");
            Assert.That(Memories(world),Is.EqualTo(1),"The personal accident event is published exactly once.");
        }

        [Test]
        public void SustainedNeedNaturallySelectsAnAuthoredEpisode()
        {
            var world=Create(ResidentBreakdownKind.FoodBinge,natural:true);
            Assert.That(Read(world).FixationCause,Is.Null);
            for(int i=0;i<100 && Read(world).BreakdownKind==ResidentBreakdownKind.None;i++)world.Tick(.1,Ambient);
            Assert.That(Read(world).BreakdownKind,Is.EqualTo(ResidentBreakdownKind.FoodBinge));
            Assert.That(Read(world).FixationCause,Is.Not.Null);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void BreakdownInterruptsDeliveryBeforePlanningCareAndPreservesCargo(bool afterPickup)
        {
            var world=InterruptWoodDelivery(ResidentBreakdownKind.FoodBinge,afterPickup,out int held);
            var saved=JsonUtility.FromJson<GridWorldSaveData>(JsonUtility.ToJson(GridWorldPersistence.CaptureForSceneReload(world)));
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved,world,out var restored,out var reason),Is.True,reason);
            world=restored;
            Assert.That(Worker(world).Bag.Count("wood"),Is.EqualTo(held));
            for(int i=0;i<300 && Read(world).Meals==0;i++)world.Tick(.1,Ambient);
            Assert.That(Read(world).Meals,Is.Positive,"The interrupted carrier physically reaches and consumes its recovery meal.");
            Assert.That(Worker(world).Bag.Count("wood"),Is.EqualTo(held),"Eating must not consume the delivery cargo.");
        }

        [Test]
        public void FoodSecurityResumesCargoCleanupBeforeCollectingOwnFood()
        {
            var world=InterruptWoodDelivery(ResidentBreakdownKind.FoodSecurityFixation,true,out int held);
            for(int i=0;i<100 && Worker(world).SiteId==null;i++)world.Tick(.1,Ambient);
            Assert.That(Read(world).BreakdownKind,Is.EqualTo(ResidentBreakdownKind.FoodSecurityFixation));
            Assert.That(Read(world).BreakdownPhase,Is.Zero);
            Assert.That(Worker(world).SiteId,Is.EqualTo("breakdown-build"));
            var saved=JsonUtility.FromJson<GridWorldSaveData>(JsonUtility.ToJson(GridWorldPersistence.CaptureForSceneReload(world)));
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved,world,out var restored,out var reason),Is.True,reason);
            Assert.That(Worker(restored).Bag.Count("wood"),Is.EqualTo(held));
            Assert.That(Worker(restored).SiteId,Is.EqualTo("breakdown-build"));

            // A completed food delivery phase cannot own another work assignment.
            saved.residents.actors.Single(a=>a.id==Person).breakdown.phase=5;
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved,world,out _,out reason),Is.False);
            Assert.That(reason,Does.Contain("Fixation still owns an unrelated job"));

            for(int i=0;i<1000 && Worker(restored).Bag.Count("wood")>0;i++)restored.Tick(.1,Ambient);
            Assert.That(Worker(restored).Bag.Count("wood"),Is.Zero);
            Assert.That(restored.Construction.SiteSnapshots.Single().Delivered.Count("wood"),Is.EqualTo(held));
            for(int i=0;i<4000 && Read(restored).BreakdownPhase<3;i++)restored.Tick(.1,Ambient);
            Assert.That(Read(restored).BreakdownPhase,Is.EqualTo(3),Read(restored).Action);
            Assert.That(Worker(restored).Bag.Count("food:grain"),Is.EqualTo(1));
        }

        private static GridWorld InterruptWoodDelivery(ResidentBreakdownKind kind,bool afterPickup,out int held)
        {
            var world=Create(kind,natural:true);
            var initial=GridWorldPersistence.CaptureForSceneReload(world);
            initial.residents.actors.Single(a=>a.id==Person).needs.Single(n=>n.id=="need:hunger").value=1;
            foreach(var worker in initial.construction.workers)if(worker.id!=Person)worker.paused=true;
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(initial,world,out var restored,out var reason),Is.True,reason);
            world=restored;
            Assert.That(world.TryChangeBoundary(new BoundaryCoord(16,1,BoundaryAxis.Horizontal),new CellBoundary(BoundaryKind.Floor),out _,out var bridgeError),Is.True,bridgeError.ToString());
            Assert.That(world.Residents.TrySetSchedule(Person,0,24,ResidentScheduleSlot.Work),Is.True);
            foreach(var work in world.Residents.WorkDefinitions)
                Assert.That(world.Residents.TrySetWorkPriority(Person,work.Id,work.Id==ResidentWorkKinds.Hauling || work.Id==ResidentWorkKinds.Construction?1:0),Is.True);
            Assert.That(world.Construction.TryAddSupply("breakdown-wood",new CellCoord(3,1),12,out reason),Is.True,reason);
            Assert.That(world.Construction.TryDepositSupply("breakdown-wood","wood",8),Is.True);
            Assert.That(world.Construction.TryStart("breakdown-build","demo-commons-table",new CellCoord(17,1),0,out reason),Is.True,reason);
            for(int i=0;i<300 && (Worker(world).SiteId==null || afterPickup && Worker(world).Bag.Count("wood")==0);i++)world.Tick(.1,Ambient);
            Assert.That(Worker(world).SiteId,Is.EqualTo("breakdown-build"),$"pickup={afterPickup}, action={Read(world).Action}, worker={JsonUtility.ToJson(GridWorldPersistence.CaptureForSceneReload(world).construction.workers.Single(w=>w.id==Person))}");
            held=Worker(world).Bag.Count("wood");
            Assert.That(held>0,Is.EqualTo(afterPickup),"Exercise both a reserved pickup and an actual carried delivery.");
            var hungry=GridWorldPersistence.CaptureForSceneReload(world);
            hungry.residents.actors.Single(a=>a.id==Person).needs.Single(n=>n.id=="need:hunger").value=0;
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(hungry,world,out restored,out reason),Is.True,reason);
            world=restored;
            for(int i=0;i<50 && Read(world).FixationCause==null;i++)world.Tick(.1,Ambient);
            Assert.That(Read(world).FixationCause,Is.Not.Null);
            Assert.That(Worker(world).SiteId,Is.Null,"The breakdown must release the job before testing activity readiness.");
            Assert.That(Worker(world).Bag.Count("wood"),Is.EqualTo(held));
            return world;
        }

        [Test]
        public void FoodSecurityCarriesAndPlacesActualGroundFoodWithoutDuplicatingIt()
        {
            var world=Create(ResidentBreakdownKind.FoodSecurityFixation,groundOnly:true);
            Assert.That(world.Facilities.Snapshots.Sum(f=>f.Inventory.Count("food:grain")),Is.Zero);
            for(int i=0;i<4000 && Read(world).BreakdownPhase<3;i++)world.Tick(.1,Ambient);
            Assert.That(Read(world).BreakdownPhase,Is.EqualTo(3),Read(world).Action);
            Assert.That(Worker(world).Bag.Count("food:grain"),Is.GreaterThan(0));
            int securedTotal=Food(world);
            for(int i=0;i<1000 && Read(world).BreakdownPhase<5;i++)world.Tick(.1,Ambient);
            Assert.That(Read(world).BreakdownPhase,Is.GreaterThanOrEqualTo(5),Read(world).Action);
            Assert.That(Worker(world).Bag.Count("food:grain"),Is.Zero,"The actual carried unit is put on the ground.");
            Assert.That(Food(world),Is.EqualTo(securedTotal),"Carrying and placing conserve the existing food; consumed meals stay consumed.");
            Assert.That(world.Construction.Ground.PileSnapshots.Any(p=>p.Cell==Worker(world).Cell && p.Inventory.Count("food:grain")>0),Is.True);
        }

        [Test]
        public void FoodSecurityPreservesTheCollectedItemThroughReloadAndDanger()
        {
            var world=Create(ResidentBreakdownKind.FoodSecurityFixation);
            for(int i=0;i<4000 && Read(world).BreakdownPhase<3;i++)world.Tick(.1,Ambient);
            Assert.That(Read(world).BreakdownPhase,Is.EqualTo(3),Read(world).Action);
            Assert.That(Worker(world).Bag.Count("food:grain"),Is.GreaterThan(0),"Security food is physically carried.");
            int total=Food(world), carried=Worker(world).Bag.Count("food:grain");
            var save=GridWorldPersistence.CaptureForSceneReload(world);
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(save,world,out var loaded,out var error),Is.True,error);world=loaded;
            Assert.That(Food(world),Is.EqualTo(total)); Assert.That(Worker(world).Bag.Count("food:grain"),Is.EqualTo(carried));
            Assert.That(world.Environment.TryAddDebugValue(EnvironmentChannels.ToxicGas,Worker(world).Cell,100,out _,out error),Is.True,error);
            for(int i=0;i<100 && !Read(world).Evacuating;i++)world.Tick(.1,Ambient);
            Assert.That(Read(world).Evacuating,Is.True,"Actual danger interrupts the episode.");
            Assert.That(Food(world),Is.EqualTo(total),"Evacuation cannot consume or duplicate secured food.");
            Assert.That(Worker(world).Bag.Count("food:grain"),Is.EqualTo(carried));
        }

        [Test]
        public void FoodSecurityRestoredSpoiledCargoDropsItsOriginalLotWithoutRefreshingOrDuplicatingIt()
        {
            var world=Create(ResidentBreakdownKind.FoodSecurityFixation);
            for(int i=0;i<4000 && Read(world).BreakdownPhase<3;i++)world.Tick(.1,Ambient);
            Assert.That(Read(world).BreakdownPhase,Is.EqualTo(3),Read(world).Action);
            var saved=GridWorldPersistence.CaptureForSceneReload(world);
            var bag=saved.construction.workers.Single(w=>w.id==Person);
            var cargo=bag.food.Single(lot=>lot.item=="food:grain");
            long originalLot=cargo.id; int originalUnits=cargo.units;
            // Valid save input after a long interruption: ageing retains the SKU and marks its lot spoiled.
            cargo.spoiled=true;cargo.remaining=0;
            int total=Food(world);
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved,world,out var loaded,out var error),Is.True,error);world=loaded;
            Assert.That(Worker(world).Bag.SpoiledCount("food:grain"),Is.EqualTo(originalUnits));
            for(int i=0;i<200 && Read(world).BreakdownPhase<5;i++)world.Tick(.1,Ambient);
            Assert.That(Read(world).BreakdownPhase,Is.GreaterThanOrEqualTo(5),Read(world).Action);
            Assert.That(Worker(world).Bag.Count("food:grain"),Is.Zero);
            Assert.That(Food(world),Is.EqualTo(total));
            var after=GridWorldPersistence.CaptureForSceneReload(world);
            var dropped=after.construction.groundStock.SelectMany(p=>p.food??Array.Empty<DungeonStory.World.Inventory.SavedStockLot>()).Single(lot=>lot.id==originalLot);
            Assert.That(dropped.units,Is.EqualTo(originalUnits));Assert.That(dropped.spoiled,Is.True);Assert.That(dropped.remaining,Is.Zero);
        }

        [Test]
        public void HypervigilantSleepActuallyWakesAtNearbyCrowdsAndMovesAway()
        {
            var world=Create(ResidentBreakdownKind.HypervigilantSleep);
            var saved=GridWorldPersistence.CaptureForSceneReload(world);
            foreach(var worker in saved.construction.workers)
            {
                worker.cell=new SavedCell(new CellCoord(worker.id==Person?9:worker.id==Helper?8:10,1));
                if(worker.id!=Person)worker.paused=true;
            }
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved,world,out var loaded,out var error),Is.True,error);world=loaded;
            bool used=false,woke=false,moved=false;
            for(int i=0;i<800 && !moved;i++)
            {
                world.Tick(.1,Ambient);var actor=Read(world);
                used|=actor.UsingFacility;
                woke|=actor.BreakdownPhase==1;
                moved|=woke && Worker(world).Cell!=new CellCoord(9,1);
            }
            Assert.That(used,Is.True,"The resident must actually begin sleeping before waking.");
            Assert.That(woke,Is.True,"Two actual nearby residents interrupt sleep.");
            Assert.That(moved,Is.True,"After waking the resident actually moves away from the crowd.");
        }

        [Test]
        public void ComfortMeetingRetainsItsRouteAndRechecksRelocatedHelperAndBlockedAccess()
        {
            var world=Create(ResidentBreakdownKind.SeekComfort);
            var saved=GridWorldPersistence.CaptureForSceneReload(world);
            var bond=saved.residents.relationships.Single(row=>row.first==Helper && row.second==Person);
            bond.directional=true;
            bond.affinity=0;
            bond.reverseAffinity=10;
            saved.construction.workers.Single(w=>w.id==Helper).cell=new SavedCell(new CellCoord(12,1));
            saved.construction.workers.Single(w=>w.id==Neighbour).paused=true;
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved,world,out var loaded,out var error),Is.True,error);world=loaded;
            world.Tick(.1,Ambient);
            var episode=GridWorldPersistence.CaptureForSceneReload(world).residents.actors.Single(a=>a.id==Person).breakdown;
            Assert.That(episode.helper,Is.EqualTo(Helper)); Assert.That(episode.hasCell,Is.True);
            var originalMeeting=new CellCoord(episode.x,episode.y);
            long expanded=world.Navigation.ExpandedNodes;
            for(int i=0;i<3;i++)world.Tick(.1,Ambient);
            Assert.That(world.Navigation.ExpandedNodes,Is.EqualTo(expanded),"A stable held helper and meeting retain the active route.");
            saved=GridWorldPersistence.CaptureForSceneReload(world);
            saved.construction.workers.Single(w=>w.id==Helper).cell=new SavedCell(new CellCoord(17,1));
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved,world,out loaded,out error),Is.True,error);world=loaded;
            world.Tick(.1,Ambient);
            episode=GridWorldPersistence.CaptureForSceneReload(world).residents.actors.Single(a=>a.id==Person).breakdown;
            Assert.That(episode.hasCell,Is.True);
            Assert.That(new CellCoord(episode.x,episode.y),Is.Not.EqualTo(originalMeeting));
            Assert.That(Math.Abs(episode.x-17)+Math.Abs(episode.y-1),Is.LessThanOrEqualTo(1));
            var wall=new BoundaryCoord(8,1,BoundaryAxis.Vertical);
            Assert.That(world.TryChangeBoundary(wall,new CellBoundary(BoundaryKind.Wall),out _,out var failure),Is.True,failure.ToString());
            double before=Need(world,"need:fun");
            for(int i=0;i<120;i++)world.Tick(.1,Ambient);
            Assert.That(Need(world,"need:fun"),Is.EqualTo(before).Within(1e-9),"A blocked meeting cannot grant comfort remotely.");
            Assert.That(world.Residents.AffinityBetween(Person,Helper),Is.EqualTo(10));
            Assert.That(world.Residents.AffinityBetween(Helper,Person),Is.Zero);
            Assert.That(Read(world).BreakdownKind,Is.EqualTo(ResidentBreakdownKind.SeekComfort));
            Assert.That(world.TryChangeBoundary(wall,new CellBoundary(BoundaryKind.Open),out _,out failure),Is.True,failure.ToString());
            for(int i=0;i<1800 && Read(world).FixationCause!=null;i++)world.Tick(.1,Ambient);
            Assert.That(Read(world).FixationCause,Is.Null,Read(world).Action);
            Assert.That(Worker(world).Cell.X,Is.GreaterThanOrEqualTo(16),"Recovery follows the actual moved helper.");
        }

        [Test]
        public void QuietSearchRechecksMovedCrowdsUsingTheSameManhattanThreshold()
        {
            var world=Create(ResidentBreakdownKind.SocialWithdrawal);
            var saved=GridWorldPersistence.CaptureForSceneReload(world);
            saved.construction.workers.Single(w=>w.id==Helper).cell=new SavedCell(new CellCoord(8,1));
            saved.construction.workers.Single(w=>w.id==Neighbour).cell=new SavedCell(new CellCoord(10,1));
            foreach(var worker in saved.construction.workers.Where(w=>w.id!=Person))worker.paused=true;
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved,world,out var loaded,out var error),Is.True,error);world=loaded;
            world.Tick(.1,Ambient);
            var episode=GridWorldPersistence.CaptureForSceneReload(world).residents.actors.Single(a=>a.id==Person).breakdown;
            Assert.That(episode.hasCell,Is.True);
            var quiet=new CellCoord(episode.x,episode.y);
            saved=GridWorldPersistence.CaptureForSceneReload(world);
            saved.construction.workers.Single(w=>w.id==Helper).cell=new SavedCell(new CellCoord(quiet.X+1,1));
            saved.construction.workers.Single(w=>w.id==Neighbour).cell=new SavedCell(new CellCoord(quiet.X+2,1));
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved,world,out loaded,out error),Is.True,error);world=loaded;
            world.Tick(.1,Ambient);
            episode=GridWorldPersistence.CaptureForSceneReload(world).residents.actors.Single(a=>a.id==Person).breakdown;
            Assert.That(episode.hasCell,Is.True);
            var changed=new CellCoord(episode.x,episode.y);
            Assert.That(changed,Is.Not.EqualTo(quiet),"A previous target cannot cache a crowd that moved into its radius.");
            int nearby=world.Construction.Workforce.WorkerSnapshots.Count(w=>w.Id!=Person && Math.Abs(w.Cell.X-changed.X)+Math.Abs(w.Cell.Y-changed.Y)<=3);
            Assert.That(nearby,Is.LessThan(2),"The exact existing radius/count rule applies after relocation, including paused residents.");
            for(int i=0;i<1800 && Read(world).FixationCause!=null;i++)world.Tick(.1,Ambient);
            Assert.That(Read(world).FixationCause,Is.Null,Read(world).Action);
        }

        [Test]
        public void FailedEpisodeIntakeRetriesWithoutSearchingEveryWorkStepAndResumesAfterRestock()
        {
            var world=Create(ResidentBreakdownKind.FoodBinge);
            RemoveFixtureFood(world);
            world=PauseFixtureHelpers(world);
            world.Tick(.1,Ambient);
            Assert.That(Read(world).ActivityId,Is.Null);
            long afterFailure=world.Navigation.ExpandedNodes;
            for(int i=0;i<5;i++)world.Tick(.1,Ambient);
            Assert.That(world.Navigation.ExpandedNodes,Is.EqualTo(afterFailure),"A failed full intake search uses the existing retry clock.");
            Assert.That(Read(world).Meals,Is.Zero);Assert.That(Need(world,"need:hunger"),Is.LessThan(.1));
            Assert.That(world.Facilities.TryDepositItem("episode-table","food:grain",4),Is.True);
            for(int i=0;i<1000 && Read(world).Meals==0;i++)world.Tick(.1,Ambient);
            Assert.That(Read(world).Meals,Is.GreaterThan(0),"Real restocked food must still be reserved, reached and consumed.");
            Assert.That(Food(world),Is.LessThan(4));
        }

        [Test]
        public void FoodSecurityRejectsEmptySuppliesBeforeRoutingAndResumesItsPhysicalPickup()
        {
            var world=Create(ResidentBreakdownKind.FoodSecurityFixation);
            RemoveFixtureFood(world);
            Assert.That(world.Construction.TryAddSupply("episode-supply",new CellCoord(4,1),8,out var supplyError),Is.True,supplyError);
            var saved=GridWorldPersistence.CaptureForSceneReload(world);
            saved.residents.actors.Single(a=>a.id==Person).needs.Single(n=>n.id=="need:hunger").value=.5;
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved,world,out var loaded,out var error),Is.True,error);world=PauseFixtureHelpers(loaded);
            long before=world.Navigation.ExpandedNodes;
            for(int i=0;i<5;i++)world.Tick(.1,Ambient);
            Assert.That(Read(world).BreakdownPhase,Is.EqualTo(1));
            Assert.That(world.Navigation.ExpandedNodes,Is.EqualTo(before),"Empty warehouses and absent ground food require no route query.");
            // The dining table offers meals, not loose haul stock. Refill the real pickup source.
            Assert.That(world.Construction.TryDepositSupply("episode-supply","food:grain",1),Is.True);
            for(int i=0;i<300 && Read(world).BreakdownPhase<3;i++)world.Tick(.1,Ambient);
            Assert.That(Read(world).BreakdownPhase,Is.EqualTo(3),Read(world).Action);
            Assert.That(Worker(world).Bag.Count("food:grain"),Is.EqualTo(1));Assert.That(Food(world),Is.EqualTo(1));
            Assert.That(world.Construction.SupplySnapshots.Single(s=>s.Id=="episode-supply").Inventory.Count("food:grain"),Is.Zero);
        }

        private static void RemoveFixtureFood(GridWorld world)
        {
            Assert.That(world.Facilities.TryWithdrawItem("episode-table","food:grain",4),Is.True);
            for(int i=0;i<10;i++)
            {
                Assert.That(world.Construction.Ground.TryReserveConsumption(new CellCoord(4,1),"food:grain","fixture-remove",out var food),Is.True);
                Assert.That(food.TryConsumeIf(()=>true),Is.True);
            }
        }
        [Test]
        public void FoodSecuritySharesOneSearchAcrossBlockedStoresAndRechecksAfterOpening()
        {
            var world=Create(ResidentBreakdownKind.FoodSecurityFixation);
            RemoveFixtureFood(world);
            var saved=GridWorldPersistence.CaptureForSceneReload(world);
            saved.residents.actors.Single(a=>a.id==Person).needs.Single(n=>n.id=="need:hunger").value=.5;
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved,world,out var loaded,out var error),Is.True,error);
            world=PauseFixtureHelpers(loaded);
            for(int i=0;i<5;i++)world.Tick(.1,Ambient);
            Assert.That(Read(world).BreakdownPhase,Is.EqualTo(1));
            foreach(int x in new[]{8,12,18})
            {
                Assert.That(world.Construction.TryAddSupply("blocked-food-"+x,new CellCoord(x,1),8,out var failure),Is.True,failure);
                Assert.That(world.Construction.TryDepositSupply("blocked-food-"+x,"food:grain",1),Is.True);
            }
            var door=new BoundaryCoord(4,1,BoundaryAxis.Vertical);
            Assert.That(world.TryChangeBoundary(door,new CellBoundary(BoundaryKind.Wall),out _,out var boundaryFailure),Is.True,boundaryFailure.ToString());
            long before=world.Navigation.ExpandedNodes;
            for(int i=0;i<20 && world.Navigation.ExpandedNodes==before;i++)world.Tick(.1,Ambient);
            long expanded=world.Navigation.ExpandedNodes-before;
            Assert.That(expanded,Is.InRange(1,8),"Three unreachable warehouses share one search of the four-cell room.");
            int TotalFood()=>Food(world)+world.Construction.SupplySnapshots.Where(s=>s.Id.StartsWith("blocked-food-",StringComparison.Ordinal)).Sum(s=>s.Inventory.Count("food:grain"));
            Assert.That(TotalFood(),Is.EqualTo(3));
            saved=GridWorldPersistence.CaptureForSceneReload(world);
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved,world,out loaded,out error),Is.True,error);world=loaded;
            Assert.That(world.TryChangeBoundary(door,new CellBoundary(BoundaryKind.Open),out _,out boundaryFailure),Is.True,boundaryFailure.ToString());
            for(int i=0;i<300 && Read(world).BreakdownPhase<3;i++)world.Tick(.1,Ambient);
            Assert.That(Read(world).BreakdownPhase,Is.EqualTo(3),Read(world).Action);
            Assert.That(Worker(world).Bag.Count("food:grain"),Is.EqualTo(1));
            Assert.That(TotalFood(),Is.EqualTo(3));
            Assert.That(world.Construction.SupplySnapshots.Single(s=>s.Id=="blocked-food-8").Inventory.Count("food:grain"),Is.Zero,"The cheapest reachable warehouse still wins.");
        }
        private static GridWorld PauseFixtureHelpers(GridWorld world)
        {
            var saved=GridWorldPersistence.CaptureForSceneReload(world);
            foreach(var worker in saved.construction.workers)if(worker.id!=Person)worker.paused=true;
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved,world,out var loaded,out var error),Is.True,error);
            return loaded;
        }

        [Test]
        public void InvalidEpisodePayloadIsRejectedWithoutChangingTheLiveWorld()
        {
            var world=Create(ResidentBreakdownKind.FoodBinge);
            var save=GridWorldPersistence.CaptureForSceneReload(world);
            save.residents.actors.Single(a=>a.id==Person).breakdown.definition="breakdown:unknown";
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(save,world,out var rejected,out _),Is.False);
            Assert.That(rejected,Is.Null); Assert.That(Read(world).BreakdownKind,Is.EqualTo(ResidentBreakdownKind.FoodBinge));
            save=GridWorldPersistence.CaptureForSceneReload(world);
            save.residents.actors.Single(a=>a.id==Person).breakdown.phase=1;
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(save,world,out rejected,out _),Is.False);
            Assert.That(rejected,Is.Null);Assert.That(Read(world).BreakdownPhase,Is.Zero);
        }

        // Editor film input only; the returned world still runs through the actual host and owners.
        public static GridWorld CreateScenario(ResidentBreakdownKind kind,bool natural=false) => Create(kind,natural,visual:true);
        public const string ScenarioActor=Person;

        internal static GridWorld Create(ResidentBreakdownKind kind,bool natural=false,bool visual=false,bool groundOnly=false,bool secondBasin=false,
            Action<ResidentDistressSO> configureEpisodes=null,bool tableOnly=false)
        {
            string need=Needs[((int)kind-1)/3];
            var catalog=Object.Instantiate(AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>("Assets/Settings/World/Demo/DemoCatalog.asset"));
            ResidentRoutineSO routine;
            using(var content=new SerializedObject(catalog))routine=Object.Instantiate((ResidentRoutineSO)content.FindProperty("residentRoutine").objectReferenceValue);
            ResidentDistressSO cause=null; string causeId=null;
            try
            {
                using(var settings=new SerializedObject(routine))
                {
                    ResidentNeedTests.HoldNeedsAtFraction(settings,.8f); ResidentNeedTests.ConfigureNeed(settings,need,.03f,0);
                    settings.FindProperty("maxBreakdownChance").floatValue=natural?1:0;
                    settings.FindProperty("baseMood").floatValue=natural?0:.6f;
                    settings.FindProperty("startingTraitGroups").arraySize=0;
                    var causes=settings.FindProperty("sustainedNeeds"); ResidentBreakdownSO episode=null;
                    for(int i=0;i<causes.arraySize && !episode;i++)
                    {
                        var source=causes.GetArrayElementAtIndex(i).objectReferenceValue;
                        using var entry=new SerializedObject(source); var episodes=entry.FindProperty("breakdowns");
                        for(int j=0;j<episodes.arraySize;j++)
                        {
                            var candidate=episodes.GetArrayElementAtIndex(j).objectReferenceValue as ResidentBreakdownSO;
                            if(!candidate)continue; using var data=new SerializedObject(candidate);
                            if(data.FindProperty("kind").enumValueIndex!=(int)kind)continue;
                            episode=candidate; cause=Object.Instantiate((ResidentDistressSO)source); causeId=entry.FindProperty("id").stringValue; break;
                        }
                    }
                    Assert.That(episode,Is.Not.Null,"Install the actual episode catalogue before these tests.");
                    if(natural)
                    {
                        using var edit=new SerializedObject(cause); var variants=edit.FindProperty("breakdowns"); variants.arraySize=1;
                        variants.GetArrayElementAtIndex(0).objectReferenceValue=episode;
                        edit.FindProperty("secondsPerEvent").floatValue=.1f; edit.FindProperty("moodLoss").floatValue=1;
                        edit.ApplyModifiedPropertiesWithoutUndo();
                    }
                    causes.arraySize=1; causes.GetArrayElementAtIndex(0).objectReferenceValue=cause;
                    settings.ApplyModifiedPropertiesWithoutUndo();
                }
                configureEpisodes?.Invoke(cause);
                using(var content=new SerializedObject(catalog)){content.FindProperty("residentRoutine").objectReferenceValue=routine;content.ApplyModifiedPropertiesWithoutUndo();}
                int height=kind==ResidentBreakdownKind.ContaminationAvoidance?4:3;
                var cells=new CellData[20*height];
                for(int x=0;x<20;x++)
                {
                    cells[x]=new CellData(TerrainKind.Ground,x==16 || secondBasin && x==18?CellArea.Interior:CellArea.Blocked);
                    for(int y=1;y<height;y++)cells[x+20*y]=new CellData(TerrainKind.Ground,CellArea.Interior);
                }
                var volumes=new[]{new LiquidCellVolume(new CellCoord(16,0), "water", 1000)};
                var world=catalog.CreateWorld(20,height,new CellData(TerrainKind.Ground,CellArea.Interior),null,Array.Empty<BuilderProfileSO>(),cells,
                    new NaturalEnvironmentSetup(new LiquidDefinition("water"),volumes,Array.Empty<ResourceSiteDefinition>(),Array.Empty<ResourceSitePlacement>()));
                for(int x=0;x<20;x++)
                    if(x!=16 && (!secondBasin || x!=18))
                        Assert.That(world.TryChangeBoundary(new BoundaryCoord(x,1,BoundaryAxis.Horizontal),
                            new CellBoundary(BoundaryKind.Floor),out _,out var baseError),Is.True,baseError.ToString());
                if(kind==ResidentBreakdownKind.ContaminationAvoidance)
                {
                    // A supported upper walkway is a real alternative to the dirty
                    // lower corridor. Both one-cell stair edges retain normal traversal.
                    for(int x=2;x<=4;x++)
                        Assert.That(world.TryChangeBoundary(new BoundaryCoord(x,2,BoundaryAxis.Horizontal),new CellBoundary(BoundaryKind.Floor),out _,out var floorError),Is.True,floorError.ToString());
                    Assert.That(world.TryAddTraversalLink(new TraversalLink("clean-walkway-up",new CellCoord(1,1),new CellCoord(2,2),TraversalKind.Stairs,200),out var upError),Is.True,upError.ToString());
                    Assert.That(world.TryAddTraversalLink(new TraversalLink("clean-walkway-down",new CellCoord(4,2),new CellCoord(5,1),TraversalKind.Stairs,200),out var downError),Is.True,downError.ToString());
                }
                foreach(var person in new[]{(Person,1),(Helper,2),(Neighbour,3)})
                {
                    var origin=visual?new CharacterOriginProfile(42+person.Item2,Array.Empty<InitialProficiency>(),person.Item1==Person?"주민":person.Item1==Helper?"동료":"이웃","beastfolk"):null;
                    Assert.That(world.Construction.Workforce.TryAdd(person.Item1,new CellCoord(person.Item2,1),12,bodyPlanId:"body:human",origin:origin),Is.True);
                    Assert.That(world.Residents.TryEnroll(person.Item1),Is.True);
                    Assert.That(world.Residents.TrySetSchedule(person.Item1,0,24,ResidentScheduleSlot.Anything),Is.True);
                    if(visual)Assert.That(world.TryGrantStartingEquipmentForSetup(person.Item1,new[]{"equipment-item:clothing:underwear","equipment-item:clothing:shirt","equipment-item:clothing:trousers"}),Is.True);
                }
                foreach(var fixture in new[]{("episode-table","demo-commons-table",5),("episode-bed","bed",9),("episode-toilet","toilet",13),("episode-wash","wash-tub",0)})
                    Assert.That(world.Facilities.TryPlaceForSetup(fixture.Item1,fixture.Item2,new CellCoord(fixture.Item3,1),0,out var reason),Is.True,fixture.Item1+": "+reason);
                if(!tableOnly)Assert.That(world.Construction.Ground.TryDrop(new CellCoord(4,1),"food:grain",10),Is.True);
                if(!groundOnly)Assert.That(world.Facilities.TryDepositItem("episode-table","food:grain",4),Is.True);
                var saved=GridWorldPersistence.CaptureForSceneReload(world); saved.residents.breakdownRandom=1;
                foreach(var helper in saved.residents.actors.Where(a=>a.id!=Person))
                    foreach(var value in helper.needs)value.value=value.id=="need:fun"?.55:.8;
                // The public checkpoint contract stores each pair in ordinal ID order.
                Assert.That(saved.residents.relationships.Any(b=>b.first==Helper && b.second==Person),Is.False,"The new scenario has no prior helper bond.");
                saved.residents.relationships=saved.residents.relationships.Concat(new[]{new SavedResidentAffinity {
                    first=Helper,second=Person,affinity=10,contactHistoryRecorded=true,personalContact=true }}).ToArray();
                if(kind==ResidentBreakdownKind.CleaningFixation || kind==ResidentBreakdownKind.ContaminationAvoidance || kind==ResidentBreakdownKind.AccidentWithdrawal)
                {
                    var liquid=new LiquidSimulation(world.Grid,new LiquidDefinition("water"),volumes);
                    Assert.That(liquid.TryAddPollution(new CellCoord(3,1),8),Is.True);
                    saved.environment.Single(e=>e.id==LiquidSimulation.ModuleId).payload=liquid.CaptureCheckpoint();
                }
                if(!natural)
                {
                    var row=saved.residents.actors.Single(a=>a.id==Person); row.fixationCause=causeId;
                    row.breakdown=new SavedResidentBreakdown{definition="breakdown:"+kind,hadAccident=kind==ResidentBreakdownKind.AccidentWithdrawal};
                    if(kind is ResidentBreakdownKind.CompulsiveWash or ResidentBreakdownKind.ContaminationAvoidance or ResidentBreakdownKind.CleaningFixation or ResidentBreakdownKind.AccidentWithdrawal)
                        row.hygiene=new SavedHygiene{hands=true,soil=.9};
                    if(kind==ResidentBreakdownKind.AccidentWithdrawal)
                    {
                        row.needs.Single(n=>n.id=="need:excretion").value=.93;
                        row.needs.Single(n=>n.id=="need:hygiene").value=.55;
                    }
                }
                Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved,world,out var loaded,out var error),Is.True,error);
                if(kind==ResidentBreakdownKind.ContaminationAvoidance)
                {
                    var pollutionQuery=(ILiquidPollutionQuery)loaded.Liquids;
                    var route=loaded.Navigation.FindPathAvoiding(new CellCoord(1,1),new CellCoord(15,1),new TraversalPolicy(),c=>pollutionQuery.PollutionMassAt(c)==0);
                    Assert.That(route.Status,Is.EqualTo(PathStatus.Success),"The avoidance fixture must offer an actually navigable clean route to washing.");
                    Assert.That(route.Steps.Any(step=>step.To.Y==2),Is.True,"The clean route physically uses the elevated bypass.");
                    Assert.That(route.Steps.All(step=>step.From!=new CellCoord(3,1) && step.To!=new CellCoord(3,1)),Is.True);
                }
                return loaded;
            }
            finally{Object.DestroyImmediate(cause);Object.DestroyImmediate(routine);Object.DestroyImmediate(catalog);}
        }
        private static ResidentSnapshot Read(GridWorld world){Assert.That(world.Residents.TryRead(Person,out var row),Is.True);return row;}
        private static DungeonStory.World.Construction.ConstructionWorkerSnapshot Worker(GridWorld world){Assert.That(world.Construction.Workforce.TryReadWorker(Person,out var row),Is.True);return row;}
        private static double Need(GridWorld world,string need){Assert.That(world.Residents.TryReadNeed(Person,need,out var value),Is.True);return value;}
        private static double Pollution(GridWorld world)=>((ILiquidPollutionQuery)world.Liquids).TotalPollutionMass;
        private static int Food(GridWorld world)=>world.Construction.Ground.PileSnapshots.Sum(p=>p.Inventory.Count("food:grain"))+world.Facilities.Snapshots.Sum(f=>f.Inventory.Count("food:grain"))+world.Construction.Workforce.WorkerSnapshots.Sum(w=>w.Bag.Count("food:grain"));
    }
}
