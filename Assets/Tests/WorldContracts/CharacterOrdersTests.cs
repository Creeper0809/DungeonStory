using System;
using System.Collections.Generic;
using System.Linq;
using DungeonStory.World.CharacterOrders;
using DungeonStory.World.Construction;
using DungeonStory.World.Environment;
using DungeonStory.World.Persistence;
using DungeonStory.World.Residents;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEngine;

namespace DungeonStory.Tests.WorldContracts
{
    public sealed class CharacterOrdersTests
    {
        private sealed class Control : IOrderActorControl
        {
            internal bool Ready=true,Idle=true;internal int Finished;internal readonly List<string> Log=new();
            public bool Exists(string actor)=>actor=="actor";
            public bool CanIssue(string actor,out string reason){reason=Exists(actor)?null:"missing";return reason==null;}
            public bool CanStart(string actor,out string reason){reason=Ready?null:"urgent care";return Ready;}
            public bool CanResume(string actor)=>Idle;
            public bool TryPrepare(string actor,out string reason)=>CanStart(actor,out reason);
            public void Finish(string actor)=>Finished++;
            public void Record(string actor,string detail)=>Log.Add(detail);
        }
        private sealed class Source : IResumableOrderWorkSource
        {
            internal bool Running,Available=true,Releases=true,Retained;
            internal int StartCalls,ResumeCalls,EvaluateCalls;
            internal string WorkIdentity,LastResumeIdentity;
            public bool TryCaptureResume(string actor,OrderTarget target,out string workIdentity)
            {workIdentity=WorkIdentity;return !string.IsNullOrEmpty(workIdentity);}
            public bool CanResumeLater(string actor,OrderTarget target,string workIdentity)=>Retained && workIdentity==WorkIdentity;
            public bool TryResume(string actor,OrderTarget target,string workIdentity,out string reason)
            {ResumeCalls++;LastResumeIdentity=workIdentity;reason=Available?null:"reserved";if(!Available || !CanResumeLater(actor,target,workIdentity))return false;Running=true;return true;}
            public string Key=>"test";
            public void CollectOffers(string actor,OrderObject target,List<CharacterOrderOffer> output)=>output.Add(new CharacterOrderOffer(new OrderTarget(Key,target.Id),"work",Available?null:"reserved"));
            public bool Evaluate(string actor,OrderTarget target,out string reason){EvaluateCalls++;reason=Available?null:"reserved";return Available;}
            public bool TryStart(string actor,OrderTarget target,out string reason){WorkIdentity="work-"+(++StartCalls);Running=true;reason=null;return true;}
            public bool IsRunning(string actor,OrderTarget target)=>Running;
            public bool TryCancel(string actor,OrderTarget target,out string reason){reason=Releases?null:"release failed";if(Releases)Running=false;return Releases;}
            public string Describe(OrderTarget target)=>"work";
        }
        [Test] public void PendingCancelDoesNotInterruptTheCurrentActivity()
        {
            var control=new Control();var source=new Source();var orders=new DirectedOrders(control,source);
            Assert.That(orders.TryIssue("actor",new OrderTarget("test","task"),out _),Is.True);
            Assert.That(orders.TryCancel("actor",out _),Is.True);Assert.That(control.Finished,Is.Zero);
            Assert.That(source.Running,Is.False);
        }
        [TestCase(false)] [TestCase(true)]
        public void YieldedDirectiveRestoresWithoutInterruptingReplacementWork(bool cancel)
        {
            var control=new Control();var source=new Source{Retained=true};var orders=new DirectedOrders(control,source);
            Assert.That(orders.TryIssue("actor",new OrderTarget("test","task"),out _),Is.True);
            orders.Advance("actor");source.Running=false;source.Available=false;orders.Advance("actor");
            Assert.That(orders.HasOrder("actor"),Is.True);Assert.That(orders.Execution.BlocksRoutine("actor"),Is.False);
            Assert.That(control.Finished,Is.EqualTo(1));
            control.Idle=false;
            orders.Restore(JsonUtility.FromJson<DirectedOrdersSave>(JsonUtility.ToJson(orders.Capture())));
            source.Available=true;orders.Advance("actor");
            Assert.That(source.Running,Is.False,"A free station does not interrupt replacement work.");
            if(cancel)
            {
                Assert.That(orders.TryCancel("actor",out _),Is.True);
                Assert.That(control.Finished,Is.EqualTo(1),"Cancel only the deferred intent, not the replacement job.");
            }
            else
            {
                control.Idle=true;orders.Advance("actor");Assert.That(source.Running,Is.True);
                orders.Complete("actor","test","task");orders.Complete("actor","test","task");
                Assert.That(control.Log.Count(s=>s.StartsWith("지시 완료")),Is.EqualTo(1));
            }
            Assert.That(orders.HasOrder("actor"),Is.False);
        }
        [Test] public void NewDirectiveAtTheSameStationCapturesItsOwnWorkAndResumesExactlyThatWork()
        {
            var control=new Control();var source=new Source{Retained=true};var orders=new DirectedOrders(control,source);
            var target=new OrderTarget("test","same-station");
            Assert.That(orders.TryIssue("actor",target,out _),Is.True);orders.Advance("actor");
            string first=orders.Capture().orders.Single().resumeWork;
            source.Running=false;orders.Advance("actor");
            Assert.That(orders.TryCancel("actor",out _),Is.True);
            Assert.That(orders.TryIssue("actor",target,out _),Is.True);orders.Advance("actor");
            string second=orders.Capture().orders.Single().resumeWork;
            Assert.That(second,Is.Not.EqualTo(first),"A new directive must capture its newly started work.");
            source.Running=false;orders.Advance("actor");
            orders.Restore(JsonUtility.FromJson<DirectedOrdersSave>(JsonUtility.ToJson(orders.Capture())));
            source.Available=false;int evaluations=source.EvaluateCalls;
            orders.Advance("actor");
            Assert.That(orders.Execution.BlocksRoutine("actor"),Is.False);
            Assert.That(orders.HasOrder("actor"),Is.True,"A temporarily busy station keeps its deferred intent.");
            Assert.That(source.Running,Is.False);
            Assert.That(source.LastResumeIdentity,Is.EqualTo(second));
            Assert.That(source.EvaluateCalls,Is.EqualTo(evaluations),"Resume must bypass fresh work selection.");
            Assert.That(source.StartCalls,Is.EqualTo(2));
            Assert.That(control.Log.Any(row=>row.StartsWith("지시 중단")),Is.False);
            source.Available=true;orders.Advance("actor");
            Assert.That(source.Running,Is.True);Assert.That(source.LastResumeIdentity,Is.EqualTo(second));
            Assert.That(source.StartCalls,Is.EqualTo(2));
        }
        [TestCase(false)] [TestCase(true)]
        public void LegacyDeferredIdentityIsRecoveredOrFailsWithoutInterruptingReplacementWork(bool recover)
        {
            var control=new Control{Idle=false};var source=new Source{Retained=true};var orders=new DirectedOrders(control,source);
            Assert.That(orders.TryIssue("actor",new OrderTarget("test","station"),out _),Is.True);
            orders.Advance("actor");source.Running=false;orders.Advance("actor");
            var saved=orders.Capture();saved.orders.Single().resumeWork=null;
            if(!recover)source.WorkIdentity=null;
            int finished=control.Finished;
            orders.Restore(saved);
            Assert.That(control.Finished,Is.EqualTo(finished));
            Assert.That(source.Running,Is.False);
            Assert.That(orders.Execution.BlocksRoutine("actor"),Is.False);
            if(recover)Assert.That(orders.Capture().orders.Single().resumeWork,Is.EqualTo(source.WorkIdentity));
            else
            {
                Assert.That(orders.HasOrder("actor"),Is.False);
                Assert.That(orders.Query.TryRead("actor",out var failure),Is.True);
                Assert.That(failure.State,Is.EqualTo(DirectedOrderState.Failed));
                Assert.That(control.Log.Count(row=>row.StartsWith("지시 중단")),Is.EqualTo(1));
            }
        }
        [Test] public void QueryPortDoesNotExposeCommandsExecutionOrRestore()
        {
            var orders=new DirectedOrders(new Control(),new Source());
            Assert.That(orders.Query,Is.Not.InstanceOf<ICharacterOrderCommands>());
            Assert.That(orders.Query,Is.Not.InstanceOf<ICharacterOrderExecution>());
            Assert.That(orders.Query,Is.Not.InstanceOf<DirectedOrders>());
            Assert.That(orders.Commands,Is.Not.InstanceOf<ICharacterOrderExecution>());
        }
        [Test] public void SurvivalSuspendsAndOnlyAnActualCompletionFinishesTheOrder()
        {
            var control=new Control{Ready=false};var source=new Source();var orders=new DirectedOrders(control,source);
            Assert.That(orders.TryIssue("actor",new OrderTarget("test","task"),out _),Is.True);
            orders.Advance("actor");Assert.That(source.Running,Is.False);orders.TryRead("actor",out var waiting);Assert.That(waiting.State,Is.EqualTo(DirectedOrderState.Suspended));
            control.Ready=true;orders.Advance("actor");Assert.That(source.Running,Is.True);
            orders.Complete("actor","other","task");Assert.That(orders.HasOrder("actor"),Is.True);
            orders.Complete("actor","test","task");orders.Complete("actor","test","task");
            Assert.That(orders.HasOrder("actor"),Is.False);Assert.That(control.Log.Count(s=>s.StartsWith("지시 완료")),Is.EqualTo(1));
        }
        [Test] public void ReleaseFailureKeepsTheOrderAndInvalidRestoreDoesNotReplaceIt()
        {
            var source=new Source{Releases=false};var orders=new DirectedOrders(new Control(),source);
            orders.TryIssue("actor",new OrderTarget("test","task"),out _);orders.Advance("actor");
            Assert.That(orders.TryCancel("actor",out var reason),Is.False);Assert.That(reason,Does.Contain("release"));Assert.That(orders.HasOrder("actor"),Is.True);
            var saved=orders.Capture();saved.orders=new[]{saved.orders[0],saved.orders[0]};
            Assert.Throws<ArgumentException>(()=>orders.Restore(saved));Assert.That(orders.HasOrder("actor"),Is.True);
        }
        [Test] public void EquipmentDirectiveUsesRealPickupAndLogsItsCompletionOnce()
        {
            var world=EquipmentWorldTests.Create();var item=EquipmentWorldTests.CreateShirt(world);
            Assert.That(world.CharacterOrderCommands.TryIssue(EquipmentWorldTests.Actor,new OrderTarget("equip",item),out var why),Is.True,why);
            Until(world,()=>world.EquipmentQuery.TryReadTask(EquipmentWorldTests.Actor,out var task) && task.Progress>0);
            world=Reload(world);
            Until(world,()=>!world.CharacterOrderQuery.TryRead(EquipmentWorldTests.Actor,out _));
            Assert.That(world.EquipmentQuery.ReadLoadout(EquipmentWorldTests.Actor).Any(w=>w.Instance==item),Is.True);
            var entries=world.Residents.GetRecentActivity(EquipmentWorldTests.Actor);
            Assert.That(entries.Count(e=>e.Description.Contains("지시 완료")),Is.EqualTo(1));
            world=Reload(world);Tick(world,4);
            Assert.That(world.Residents.GetRecentActivity(EquipmentWorldTests.Actor).Count(e=>e.Description.Contains("지시 완료")),Is.EqualTo(1));
        }
        [Test] public void GroundDirectiveHonorsAnotherClaimAndRestoresTheActualLoadedTrip()
        {
            var world=EquipmentWorldTests.Create();var cell=new CellCoord(5,0);
            Assert.That(world.Construction.Ground.TryDrop(cell,"wood",4),Is.True);
            var target=new OrderTarget("ground",WorkforceSimulation.GroundPileKey(cell,"wood"));
            Assert.That(world.CharacterOrderCommands.TryIssue(EquipmentWorldTests.Actor,target,out var why),Is.True,why);
            Until(world,()=>world.Construction.Workforce.TryReadWorker(EquipmentWorldTests.Actor,out var worker) && worker.Stage==ConstructionWorkerStage.GroundPickup);
            var pile=world.Construction.Ground.ReadPilesAt(cell).Single(p=>p.Item=="wood");
            Assert.That(pile.Inventory.Count("wood"),Is.EqualTo(4));Assert.That(pile.Inventory.Available("wood"),Is.Zero);
            Assert.That(world.CharacterOrderCommands.TryIssue(EquipmentWorldTests.Other,target,out _),Is.False,"Another resident must not take already reserved stock before pickup.");
            Until(world,()=>world.Construction.Workforce.TryReadWorker(EquipmentWorldTests.Actor,out var worker) && worker.Stage==ConstructionWorkerStage.GroundDeposit);
            Assert.That(world.CharacterOrderCommands.TryIssue(EquipmentWorldTests.Other,target,out _),Is.False,"The original pile has been reserved/collected.");
            world=Reload(world);Until(world,()=>!world.CharacterOrderQuery.TryRead(EquipmentWorldTests.Actor,out _));
            Assert.That(world.Facilities.TryGetSnapshot(EquipmentWorldTests.Storage,out var store),Is.True);
            Assert.That(store.Inventory.Count("wood"),Is.EqualTo(4));
        }
        [Test] public void CancelledPickupReleasesTheActualPileForAnotherResident()
        {
            var world=EquipmentWorldTests.Create();var cell=new CellCoord(5,0);
            Assert.That(world.Construction.Ground.TryDrop(cell,"wood",4),Is.True);
            var target=new OrderTarget("ground",WorkforceSimulation.GroundPileKey(cell,"wood"));
            Assert.That(world.CharacterOrderCommands.TryIssue(EquipmentWorldTests.Actor,target,out var why),Is.True,why);
            Until(world,()=>world.Construction.Workforce.TryReadWorker(EquipmentWorldTests.Actor,out var worker) && worker.Stage==ConstructionWorkerStage.GroundPickup);
            Assert.That(world.CharacterOrderCommands.TryCancel(EquipmentWorldTests.Actor,out why),Is.True,why);
            Assert.That(world.Construction.Ground.ReadPilesAt(cell).Single(p=>p.Item=="wood").Inventory.Available("wood"),Is.EqualTo(4));
            Assert.That(world.CharacterOrderCommands.TryIssue(EquipmentWorldTests.Other,target,out why),Is.True,why);
            Until(world,()=>!world.CharacterOrderQuery.TryRead(EquipmentWorldTests.Other,out _));
            Assert.That(world.Facilities.TryGetSnapshot(EquipmentWorldTests.Storage,out var store) && store.Inventory.Count("wood")==4,Is.True);
            Assert.That(world.Residents.GetRecentActivity(EquipmentWorldTests.Actor).Any(e=>e.Description.Contains("지시 완료")),Is.False);
        }
        [Test] public void ProductionDirectiveReleasesOnlyTheWorkerWhenCancelled()
        {
            var world=ProductionOrderTests.CreateStaffedScene();Tick(world,1);
            var actor=ResidentNeedTests.Person;
            Assert.That(world.Residents.TrySetWorkPriority(actor,ResidentWorkKinds.Production,1),Is.True);
            Assert.That(world.Facilities.TryQueueProduction("kiln",2),Is.True);
            var offers=new List<CharacterOrderOffer>();world.CollectCharacterOrdersAt(actor,new CellCoord(8,0),offers);
            var offer=offers.Single(o=>o.Target.Source=="production");Assert.That(offer.Allowed,Is.True,offer.Reason);
            Assert.That(world.CharacterOrderCommands.TryIssue(actor,offer.Target,out var why),Is.True,why);
            Until(world,()=>world.Facilities.TryReadProduction("kiln",out var order) && order.InProgress>0);
            world=Reload(world);
            Assert.That(world.CharacterOrderCommands.TryCancel(actor,out why),Is.True,why);
            world.Facilities.TryReadProduction("kiln",out var retained);
            Assert.That(retained.QueuedOrders,Is.EqualTo(1));Assert.That(retained.Target,Is.EqualTo(2));Assert.That(retained.InProgress,Is.EqualTo(1));
        }
        [Test] public void CookingDirectiveUsesTheSpecifiedKitchenAndCompletesARealDish()
        {
            var world=BuffetPlanTests.CreateScene();var actor=ResidentNeedTests.Person;
            Assert.That(world.Shops.TrySetBuffetPlan(BuffetPlanTests.Counter,BuffetPlanTests.Menu,4,10),Is.True);
            var offers=new List<CharacterOrderOffer>();world.CollectCharacterOrdersAt(actor,world.Facilities.Snapshots.Single(s=>s.Id==BuffetPlanTests.Counter).Cell,offers);
            var offer=offers.Single(o=>o.Target.Source=="cooking");Assert.That(offer.Allowed,Is.True,offer.Reason);
            Assert.That(world.CharacterOrderCommands.TryIssue(actor,offer.Target,out var why),Is.True,why);
            Until(world,()=>!world.CharacterOrderQuery.TryRead(actor,out _));
            Assert.That(world.Facilities.Snapshots.Single(s=>s.Id==BuffetPlanTests.Counter).Inventory.Count("stew"),Is.GreaterThan(4));
            Assert.That(world.Residents.GetRecentActivity(actor).Any(e=>e.Description.Contains("지시 완료")),Is.True);
        }
        [Test] public void FixedStaffIsNotAdvertisedForAnotherManualJob()
        {
            var world=ProductionOrderTests.CreateStaffedScene();Tick(world,1);
            Assert.That(world.Shops.TryAssignCashier("checkout","relief-worker"),Is.True);
            Assert.That(world.Residents.TrySetWorkPriority("relief-worker",ResidentWorkKinds.Production,1),Is.True);
            Assert.That(world.Facilities.TryQueueProduction("kiln",1),Is.True);
            var offers=new List<CharacterOrderOffer>();world.CollectCharacterOrdersAt("relief-worker",new CellCoord(8,0),offers);
            var offer=offers.Single(o=>o.Target.Source=="production");
            Assert.That(offer.Allowed,Is.False);Assert.That(offer.Reason,Does.Contain("고정"));
            Assert.That(world.CharacterOrderCommands.TryIssue("relief-worker",offer.Target,out _),Is.False);
            Assert.That(world.Shops.TryReadFixedStaff("checkout",out var holder) && holder=="relief-worker",Is.True);
        }
        public static GridWorld Reload(GridWorld world)
        {
            string json=JsonUtility.ToJson(GridWorldPersistence.CaptureForSceneReload(world));
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(JsonUtility.FromJson<GridWorldSaveData>(json),world,out var restored,out var reason),Is.True,reason);
            return restored;
        }
        private static void Until(GridWorld world,Func<bool> complete)
        {
            for(int i=0;i<2400 && !complete();i++)
            {
                world.Tick(.1,new EnvironmentStepInputs(20,70));
                foreach(string actor in new[]{EquipmentWorldTests.Actor,ResidentNeedTests.Person})
                    if(world.CharacterOrderQuery.TryRead(actor,out var row) && row.State==DirectedOrderState.Failed)Assert.Fail(row.Label+": "+row.Reason);
            }
            Assert.That(complete(),Is.True,"The actual directed work must finish.");
        }
        private static void Tick(GridWorld world,int n){for(int i=0;i<n;i++)world.Tick(.1,new EnvironmentStepInputs(20,70));}
    }
}
