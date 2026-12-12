using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using DungeonStory.World.Construction;
using DungeonStory.World.Environment;
using DungeonStory.World.Industry;
using DungeonStory.World.Inventory;
using DungeonStory.World.Navigation;
using DungeonStory.World.Spatial;
using NUnit.Framework;
namespace DungeonStory.Tests.WorldContracts
{
    public static class SiegeWorksContractTests
    {
        internal sealed class Materials : IRaidSiegeMaterials
        {
            internal readonly StockInventory Pack=new(20);
            public long Revision=>Pack.Revision;
            public long ReadRevision(string actor)=>Pack.Revision;
            public int Available(string actor,string item)=>Pack.Available(item);
            public bool TryReserve(string actor,string owner,string item,int units,out StockReservation reservation)=>Pack.TryReserve(owner,item,units,out reservation);
            public bool HasTool(string actor,string item)=>true;
        }
        internal sealed class Space : ISiegeConstructionSpace
        {
            internal readonly WorldGridSimulation World;
            internal Space(WorldGridSimulation world)=>World=world;
            public bool CanBuildDeck(IReadOnlyList<BoundaryEdit> edits)=>World.Grid.CanChangeBoundaries(edits,out _);
            public bool TryBuildDeck(IReadOnlyList<BoundaryEdit> edits)=>World.TryChangeBoundaries(edits,out _,out _);
            public bool TryInstallLink(TraversalLink link)=>World.TryAddTraversalLink(link,out _);
            public bool TryRemoveLink(string id)=>World.TryRemoveTraversalLink(id,out _);
            public bool TryReadExcavationWork(CellCoord cell,string source,out double seconds){seconds=0;return false;}
            public bool CanExcavate(CellCoord cell,string source,CellCoord from,TraversalPolicy policy)=>false;
            public bool TryClaimExcavation(CellCoord cell,string source,string worksite,string actor)=>false;
            public bool TryWorkExcavation(CellCoord cell,string source,string worksite,string actor,double seconds,out bool complete){complete=false;return false;}
            public void ReleaseExcavation(CellCoord cell,string source,string worksite,string actor) { }
        }
        internal static (WorldGridSimulation world,SiegeWorks works,Materials materials,SiegeDeckDefinition action) Setup(int units)
        {
            var world=new WorldGridSimulation(8,6,new CellData(TerrainKind.Ground,CellArea.Interior),Array.Empty<GasDefinition>());
            var edges=new List<BoundaryEdit>();
            foreach(int x in new[]{1,2,5,6})edges.Add(new BoundaryEdit(new BoundaryCoord(x,2,BoundaryAxis.Horizontal),new CellBoundary(BoundaryKind.Floor)));
            Assert.That(world.TryChangeBoundaries(edges,out _,out _),Is.True);
            var materials=new Materials();if(units>0)Assert.That(materials.Pack.TryAdd("plank",units),Is.True);
            var action=new SiegeDeckDefinition("test:deck",null,2,1,100,new[]{new SiegeMaterial("plank",2)},BoundaryProfile.Standard("test:deck-floor",BoundaryKind.Floor));
            var works=new SiegeWorks(world.Grid,world.Navigation,new Space(world),materials,new SiegeActionDefinition[]{action});
            return(world,works,materials,action);
        }
        private sealed class ActorMaterials : IRaidSiegeMaterials,IRaidSiegeSupplyDirectory
        {
            private readonly Dictionary<string,StockInventory> packs=new(StringComparer.Ordinal);
            internal StockInventory Pack(string actor)
            {if(!packs.TryGetValue(actor,out var pack))packs.Add(actor,pack=new StockInventory(20));return pack;}
            internal ActorMaterials(int courierUnits=4,int workerUnits=0,int outsiderUnits=4)
            {
                if(courierUnits>0)Assert.That(Pack("courier").TryAdd("plank",courierUnits),Is.True);
                if(workerUnits>0)Assert.That(Pack("worker").TryAdd("plank",workerUnits),Is.True);
                if(outsiderUnits>0)Assert.That(Pack("outsider").TryAdd("plank",outsiderUnits),Is.True);
            }
            public long Revision{get{long value=0;foreach(var pack in packs.Values)value+=pack.Revision;return value;}}
            public long ReadRevision(string actor)=>Pack(actor).Revision;
            public int Available(string actor,string item)=>Pack(actor).Available(item);
            public bool TryReserve(string actor,string owner,string item,int units,out StockReservation claim)=>Pack(actor).TryReserve(owner,item,units,out claim);
            public bool HasTool(string actor,string item)=>true;
            public bool CanSupplyGroup(string actor,string group)=>actor=="courier"&&group=="raid";
            public void CollectSuppliers(string group,string worker,CellCoord face,List<string> output)
            {output.Clear();if(worker!="courier"&&CanSupplyGroup("courier",group))output.Add("courier");}
        }
        [Serializable] private sealed class SupplySave
        {
            public SavedSiegeWork[] sites;
            public int courierUnits,workerUnits;
        }
        private static (WorldGridSimulation world,SiegeWorks works,ActorMaterials materials,SiegeDeckDefinition action,SiegeWorkPlan plan) ExternalSupply()
        {
            var (world,_,_,action)=Setup(0);var materials=new ActorMaterials();
            var works=new SiegeWorks(world.Grid,world.Navigation,new Space(world),materials,new SiegeActionDefinition[]{action});
            var policy=new SiegePlanPolicyDefinition(new SiegeActionDefinition[]{action},acceptExternalSupplies:true);
            Assert.That(works.TryPlan("worker","raid",new CellCoord(1,2),new CellCoord(6,2),new TraversalPolicy(),policy,out var plan,out var reason),Is.True,reason);
            Assert.That(works.TryClaim("worker",plan,out reason),Is.True,reason);
            return(world,works,materials,action,plan);
        }
        private static int Delivered(SiegeWorks works)=>works.Capture().Sum(site=>site.stock.Sum(row=>row.units));
        private static void BuildExternal(WorldGridSimulation world,SiegeWorks works,string worker,CellCoord face)
        {
            Assert.That(works.Advance(worker,face,BuilderQualifications.None,2,out bool complete,out var reason),Is.True,reason);
            Assert.That(complete,Is.True);
            Assert.That(world.Navigation.FindPath(new CellCoord(1,2),new CellCoord(6,2),new TraversalPolicy()).Status,Is.EqualTo(PathStatus.Success));
        }
        [Test]
        public static void ExternalCourierMustReachTheActualFaceBeforeStockCanBecomeLabour()
        {
            var (world,works,materials,_,plan)=ExternalSupply();IRaidSiegeDeliveries delivery=works;
            Assert.That(works.Advance("worker",plan.From,BuilderQualifications.None,100,out bool complete,out var reason),Is.True,reason);
            Assert.That(complete,Is.False);Assert.That(works.Capture().Single().work,Is.Zero);Assert.That(Delivered(works),Is.Zero);
            Assert.That(delivery.TryClaimDelivery("courier","wrong-group",new CellCoord(1,2),new TraversalPolicy(),out _),Is.False);
            Assert.That(delivery.TryClaimDelivery("outsider","raid",new CellCoord(1,2),new TraversalPolicy(),out _),Is.False,"Knowing a group string does not grant membership or the authored supply role.");
            Assert.That(materials.Pack("outsider").Available("plank"),Is.EqualTo(4));
            Assert.That(delivery.TryClaimDelivery("courier","raid",new CellCoord(1,2),new TraversalPolicy(),out var route),Is.True);
            Assert.That(route.WorkFace,Is.EqualTo(plan.From));Assert.That(route.Units,Is.EqualTo(4));
            Assert.That(materials.Pack("courier").Count("plank"),Is.EqualTo(4));Assert.That(materials.Pack("courier").Available("plank"),Is.Zero);
            Assert.That(delivery.TryDeliver("courier",new CellCoord(1,2),out _),Is.False);
            Assert.That(Delivered(works),Is.Zero);Assert.That(materials.Pack("courier").Count("plank"),Is.EqualTo(4));
            Assert.That(delivery.TryDeliver("courier",route.WorkFace,out reason),Is.True,reason);
            Assert.That(materials.Pack("courier").Count("plank"),Is.Zero);Assert.That(Delivered(works),Is.EqualTo(4));
            Assert.That(works.Capture().Single().work,Is.Zero);
            BuildExternal(world,works,"worker",plan.From);Assert.That(works.Capture(),Is.Empty);
        }
        [TestCase(false)] [TestCase(true)]
        public static void WorkerAndCourierCancellationReleaseOnlyTheirOwnReservations(bool cancelWorker)
        {
            var (world,works,materials,action,plan)=ExternalSupply();IRaidSiegeDeliveries delivery=works;
            Assert.That(delivery.TryClaimDelivery("courier","raid",new CellCoord(1,2),new TraversalPolicy(),out var route),Is.True);
            string builder="worker";
            if(cancelWorker)
            {
                works.Release("worker");
                Assert.That(materials.Pack("courier").Available("plank"),Is.Zero,"The separate courier's accepted delivery survives replacement of the builder.");
                Assert.That(works.TryReadAssignment("worker",out _),Is.False);builder="replacement";
                Assert.That(works.TryPlan(builder,"raid",new CellCoord(1,2),new CellCoord(6,2),new TraversalPolicy(),
                    new SiegePlanPolicyDefinition(new SiegeActionDefinition[]{action},acceptExternalSupplies:true),out var replacement,out var why),Is.True,why);
                Assert.That(works.TryClaim(builder,replacement,out why),Is.True,why);
            }
            else
            {
                delivery.ReleaseDelivery("courier");
                Assert.That(materials.Pack("courier").Available("plank"),Is.EqualTo(4));Assert.That(works.TryReadAssignment("worker",out _),Is.True);
                Assert.That(works.Advance("worker",plan.From,BuilderQualifications.None,100,out bool done,out var why),Is.True,why);
                Assert.That(done,Is.False);Assert.That(works.Capture().Single().work,Is.Zero);
                Assert.That(delivery.TryClaimDelivery("courier","raid",new CellCoord(1,2),new TraversalPolicy(),out route),Is.True);
            }
            Assert.That(delivery.TryDeliver("courier",route.WorkFace,out var reason),Is.True,reason);
            BuildExternal(world,works,builder,route.WorkFace);
            Assert.That(materials.Pack("courier").Count("plank"),Is.Zero);
        }
        [TestCase(false)] [TestCase(true)]
        public static void DeliveryJsonResumeRestoresTheCourierClaimOrDeliveredStockExactlyOnce(bool delivered)
        {
            var (world,works,materials,action,plan)=ExternalSupply();IRaidSiegeDeliveries delivery=works;
            Assert.That(delivery.TryClaimDelivery("courier","raid",new CellCoord(1,2),new TraversalPolicy(),out var route),Is.True);
            if(delivered)Assert.That(delivery.TryDeliver("courier",route.WorkFace,out _),Is.True);
            var json=JsonUtility.ToJson(new SupplySave{sites=works.Capture(),courierUnits=materials.Pack("courier").Count("plank"),workerUnits=materials.Pack("worker").Count("plank")});
            var saved=JsonUtility.FromJson<SupplySave>(json);var restoredMaterials=new ActorMaterials(saved.courierUnits,saved.workerUnits);
            var resumed=new SiegeWorks(world.Grid,world.Navigation,new Space(world),restoredMaterials,new SiegeActionDefinition[]{action});
            Assert.DoesNotThrow(()=>resumed.Restore(saved.sites,actor=>actor=="worker"||actor=="courier"?new TraversalPolicy():null));
            IRaidSiegeDeliveries resumedDelivery=resumed;
            Assert.That(restoredMaterials.Pack("worker").Count("plank"),Is.Zero);
            Assert.That(restoredMaterials.Pack("courier").Count("plank")+Delivered(resumed),Is.EqualTo(4));
            if(!delivered)
            {
                Assert.That(restoredMaterials.Pack("courier").Available("plank"),Is.Zero,"Restore must reserve the courier's physical inventory, not the builder's empty bag.");
                Assert.That(resumedDelivery.TryClaimDelivery("courier","raid",new CellCoord(1,2),new TraversalPolicy(),out var restoredRoute),Is.True);
                Assert.That(restoredRoute.Site,Is.EqualTo(route.Site));Assert.That(restoredRoute.Units,Is.EqualTo(4));
                Assert.That(resumedDelivery.TryDeliver("courier",restoredRoute.WorkFace,out _),Is.True);
            }
            Assert.That(resumedDelivery.TryDeliver("courier",plan.From,out _),Is.False,"A completed physical transfer cannot be repeated after restore.");
            Assert.That(Delivered(resumed),Is.EqualTo(4));Assert.That(restoredMaterials.Pack("courier").Count("plank"),Is.Zero);
            BuildExternal(world,resumed,"worker",plan.From);
            Assert.That(resumed.Capture(),Is.Empty);
        }

        [Test]
        public static void InterruptedExternalSupplyRestoresItsPendingSiteAndReportsTheRealMaterialLoss()
        {
            var (world,works,materials,action,plan)=ExternalSupply();IRaidSiegeDeliveries delivery=works;
            Assert.That(delivery.TryClaimDelivery("courier","raid",new CellCoord(1,2),new TraversalPolicy(),out _),Is.True);
            delivery.ReleaseDelivery("courier");
            Assert.That(materials.Pack("courier").Available("plank"),Is.EqualTo(4));
            Assert.That(materials.Pack("courier").TryTake("plank",4),Is.True,"Consume the released physical supplies through their actual inventory owner.");
            Assert.That(works.TryReadAssignment("worker",out _),Is.True);
            var captured=works.Capture();Assert.That(captured.Single().work,Is.Zero);Assert.That(captured.Single().deliveries,Is.Empty);
            var json=JsonUtility.ToJson(new SupplySave{sites=captured,courierUnits=materials.Pack("courier").Count("plank"),workerUnits=materials.Pack("worker").Count("plank")});
            var saved=JsonUtility.FromJson<SupplySave>(json);var emptyMaterials=new ActorMaterials(saved.courierUnits,saved.workerUnits,0);
            var resumed=new SiegeWorks(world.Grid,world.Navigation,new Space(world),emptyMaterials,new SiegeActionDefinition[]{action});
            Assert.DoesNotThrow(()=>resumed.Restore(saved.sites,actor=>actor=="worker"||actor=="courier"?new TraversalPolicy():null));
            Assert.That(resumed.TryReadAssignment("worker",out var waiting),Is.True);
            Assert.That(waiting.Id,Is.EqualTo(plan.Id));Assert.That(waiting.AcceptExternalSupplies,Is.True);
            Assert.That(resumed.Capture().Single().work,Is.Zero);Assert.That(Delivered(resumed),Is.Zero);
            Assert.That(emptyMaterials.Pack("worker").Count("plank")+emptyMaterials.Pack("courier").Count("plank"),Is.Zero);
            Assert.That(resumed.Advance("worker",waiting.From,BuilderQualifications.None,100,out bool complete,out var reason),Is.False);
            Assert.That(complete,Is.False);Assert.That(reason,Does.Contain("No reachable group member retains the remaining siege supplies"));
            Assert.That(resumed.Capture().Single().work,Is.Zero);Assert.That(Delivered(resumed),Is.Zero);
            resumed.Release("worker");
            Assert.That(resumed.TryClaim("worker",waiting,out _),Is.False,"Only restoration preserves an already accepted site; a new public claim still requires real supplies.");
        }

        [Test]
        public static void FiniteDeliveredMaterialsBuildAnActualWalkableDeck()
        {
            var (world,works,materials,action)=Setup(4);var policy=new TraversalPolicy();
            var from=new CellCoord(1,2);var destination=new CellCoord(6,2);
            Assert.That(world.Navigation.FindPath(from,destination,policy).Status,Is.Not.EqualTo(PathStatus.Success));
            Assert.That(works.TryPlan("engineer","raid",from,destination,policy,new SiegePlanPolicyDefinition(new SiegeActionDefinition[]{action}),out var plan,out var reason),Is.True,reason);
            Assert.That(works.TryClaim("engineer",plan,out reason),Is.True,reason);
            Assert.That(materials.Pack.Available("plank"),Is.Zero,"Held construction material cannot be spent elsewhere.");
            Assert.That(works.Advance("engineer",from,BuilderQualifications.None,10,out _,out _),Is.False,"Work cannot be credited before reaching the reserved work face.");
            Assert.That(works.Advance("engineer",plan.From,BuilderQualifications.None,1,out bool done,out reason),Is.True,reason);
            Assert.That(done,Is.False);Assert.That(world.Grid.GetBoundary(new BoundaryCoord(3,2,BoundaryAxis.Horizontal)).Kind,Is.EqualTo(BoundaryKind.Open));
            Assert.That(works.Advance("engineer",plan.From,BuilderQualifications.None,1,out done,out reason),Is.True,reason);
            Assert.That(done,Is.True);Assert.That(materials.Pack.Count("plank"),Is.Zero);
            var path=world.Navigation.FindPath(from,destination,policy);
            Assert.That(path.Status,Is.EqualTo(PathStatus.Success));
            foreach(var step in path.Steps)Assert.That(world.Navigation.IsStepCurrent(step,policy),Is.True);
        }
        [Test]
        public static void ShortSupplyCannotReserveOrCreateASite()
        {
            var (_,works,materials,action)=Setup(3);
            Assert.That(works.TryPlan("engineer","raid",new CellCoord(1,2),new CellCoord(6,2),new TraversalPolicy(),
                new SiegePlanPolicyDefinition(new SiegeActionDefinition[]{action}),out _,out _),Is.False);
            Assert.That(materials.Pack.Count("plank"),Is.EqualTo(3));Assert.That(works.Capture(),Is.Empty);
        }
        [Test]
        public static void InterruptedConstructionRetainsMaterialAndProgressAcrossRestoreForAnotherWorker()
        {
            var (world,works,materials,action)=Setup(4);var policy=new TraversalPolicy();var planning=new SiegePlanPolicyDefinition(new SiegeActionDefinition[]{action});
            Assert.That(works.TryPlan("first","raid",new CellCoord(1,2),new CellCoord(6,2),policy,planning,out var plan,out _),Is.True);
            Assert.That(works.TryClaim("first",plan,out _),Is.True);
            Assert.That(works.Advance("first",plan.From,BuilderQualifications.None,1,out _,out _),Is.True);
            works.Release("first");var saved=works.Capture();
            Assert.That(saved.Length,Is.EqualTo(1));Assert.That(saved[0].work,Is.EqualTo(1));
            Assert.That(materials.Pack.Count("plank"),Is.Zero);
            var resumed=new SiegeWorks(world.Grid,world.Navigation,new Space(world),materials,new SiegeActionDefinition[]{action});
            resumed.Restore(saved,_=>policy);
            Assert.That(resumed.TryPlan("second","raid",new CellCoord(1,2),new CellCoord(6,2),policy,planning,out var next,out _),Is.True);
            Assert.That(resumed.TryClaim("second",next,out _),Is.True);
            Assert.That(resumed.Advance("second",next.From,BuilderQualifications.None,1,out bool completed,out _),Is.True);
            Assert.That(completed,Is.True);Assert.That(resumed.Capture(),Is.Empty);
            Assert.That(world.Navigation.FindPath(new CellCoord(1,2),new CellCoord(6,2),policy).Status,Is.EqualTo(PathStatus.Success));
        }
        [Test]
        public static void RestoredOwnerReservationIsDiscoverableAndReleasedWhenTheOwnerCannotWork()
        {
            var (world,works,_,action)=Setup(4);var policy=new TraversalPolicy();
            Assert.That(works.TryPlan("first","raid",new CellCoord(1,2),new CellCoord(6,2),policy,new SiegePlanPolicyDefinition(new SiegeActionDefinition[]{action}),out var plan,out _),Is.True);
            Assert.That(works.TryClaim("first",plan,out _),Is.True);
            var saved=works.Capture();var restoredMaterials=new Materials();Assert.That(restoredMaterials.Pack.TryAdd("plank",4),Is.True);
            var restored=new SiegeWorks(world.Grid,world.Navigation,new Space(world),restoredMaterials,new SiegeActionDefinition[]{action});
            restored.Restore(saved,_=>policy);
            Assert.That(restored.TryReadAssignment("first",out var resumed),Is.True);
            Assert.That(resumed.Id,Is.EqualTo(plan.Id));Assert.That(restoredMaterials.Pack.Available("plank"),Is.Zero);
            Assert.That(restored.TryClaim("first",resumed,out _),Is.True,"An existing owner must not acquire a second reservation.");
            restored.Reconcile(_=>false);
            Assert.That(restored.TryReadAssignment("first",out _),Is.False);Assert.That(restoredMaterials.Pack.Available("plank"),Is.EqualTo(4));
            Assert.That(restored.Capture().Length,Is.EqualTo(1),"The site survives its unavailable owner.");
        }
    }
}
