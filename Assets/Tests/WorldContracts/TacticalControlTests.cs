using System;
using System.Collections.Generic;
using System.Linq;
using DungeonStory.World.CharacterOrders;
using DungeonStory.World.Combat;
using DungeonStory.World.Construction;
using DungeonStory.World.Environment;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using DungeonStory.World.Tactics;
using NUnit.Framework;

namespace DungeonStory.Tests.WorldContracts
{
    public sealed class TacticalControlTests
    {
        private const string Actor=EquipmentWorldTests.Actor;
        private static readonly EnvironmentStepInputs Ambient=new(20,70);
        public static void Tick(GridWorld world)=>world.Tick(.1,Ambient);
        public static void Until(GridWorld world,Func<bool> condition,int limit=1800)
        {
            for(int i=0;i<limit && !condition();i++)
            {
                Tick(world);
                if(world.CharacterOrderQuery.TryRead(Actor,out var order) && order.State==DirectedOrderState.Failed)Assert.Fail(order.Reason);
            }
            Assert.That(condition(),Is.True,"Actual tactical work did not reach its expected state.");
        }
        public static GridWorld ArmedCarrier(out string ammunition)
        {
            var world=EquipmentWorldTests.Create();
            var gun=world.EquipmentQuery.Definitions.Where(d=>d.Features.Any(f=>f.Weapon is {MagazineCapacity:>=1,EffectiveRange:>=8}))
                .OrderByDescending(d=>d.Features.First(f=>f.Weapon!=null).Weapon.MagazineCapacity).ThenBy(d=>d.Features.First(f=>f.Weapon!=null).Weapon.Verbs[0].Seconds).First();
            var spec=gun.Features.First(f=>f.Weapon!=null).Weapon;ammunition=spec.Ammunition[0].Item;
            Assert.That(world.TryGrantStartingEquipmentForSetup(Actor,new[]{gun.Item}),Is.True,"Fixture weapon must fit the actual body/bag.");
            Assert.That(world.Construction.Ground.TryDrop(new CellCoord(3,0),ammunition,32),Is.True);
            var load=new OrderTarget("ground",WorkforceSimulation.GroundPileKey(new CellCoord(3,0),ammunition));
            Assert.That(world.CharacterOrderCommands.TryIssue(Actor,load,out var reason),Is.True,reason);
            Until(world,()=>world.Construction.Workforce.TryReadWorker(Actor,out var worker) && worker.Stage==ConstructionWorkerStage.GroundDeposit);
            Assert.That(world.CharacterOrderCommands.TrySetDrafted(Actor,true,out reason),Is.True,reason);
            Until(world,()=>world.CharacterOrderQuery.TryRead(Actor,out var view) && view.Label=="징집" && view.State==DirectedOrderState.Active);
            return world;
        }
        public static string EnterOpponent(GridWorld world)
        {
            Assert.That(world.Defense.TryEnter(world.Defense.InvaderKinds[0],new CellCoord(12,0),new CellCoord(0,0)),Is.True);
            string actor=world.Defense.ReadInvader(world.Defense.ActiveCount-1).CharacterId;
            Until(world,()=>world.Defense.ReadInvader(world.Defense.ActiveCount-1).ArrivalOffsetX==0);
            return actor;
        }
        public static double BodyHealth(GridWorld world,string actor)
        {double health=0;for(int i=0;world.Bodies.TryReadPart(actor,i,out var part);i++)health+=part.Health;return health;}
        [TestCase(false)] [TestCase(true)]
        public void RetargetingMidStridePreservesPhysicalProgressAndWaitsForRealArrival(bool reload)
        {
            var world=EquipmentWorldTests.Create();
            Assert.That(world.CharacterOrderCommands.TrySetDrafted(Actor,true,out var reason),Is.True,reason);
            Assert.That(world.CharacterOrderCommands.TryIssue(Actor,new OrderTarget("tactics","6:0","move"),out reason),Is.True,reason);
            Until(world,()=>world.Construction.Workforce.TryReadWorker(Actor,out var w) && w.NextCell.HasValue && w.TravelFraction>=.35f && w.TravelFraction<.65f);
            Assert.That(world.Construction.Workforce.TryReadWorker(Actor,out var before),Is.True);
            double Point(ConstructionWorkerSnapshot w)=>w.Cell.X+(w.NextCell.HasValue?(w.NextCell.Value.X-w.Cell.X)*w.TravelFraction:0);
            double position=Point(before);
            Assert.That(world.CharacterOrderCommands.TryIssue(Actor,new OrderTarget("tactics",$"{before.Cell.X}:{before.Cell.Y}","move"),out reason),Is.True,reason);
            Assert.That(world.Construction.Workforce.TryReadWorker(Actor,out var after),Is.True);
            Assert.That(Point(after),Is.EqualTo(position).Within(1e-7),"Cancel and replacement cannot rewind an unfinished traversal.");
            Tick(world);
            Assert.That(world.Construction.Workforce.TryReadWorker(Actor,out after),Is.True);
            Assert.That(after.NextCell,Is.Not.Null);
            Assert.That(world.CharacterOrderQuery.TryRead(Actor,out var moving),Is.True);
            Assert.That(moving.Label,Is.Not.EqualTo("징집"),"The origin Cell is not an arrival while its outgoing stride is in progress.");
            if(reload)
            {
                world=CharacterOrdersTests.Reload(world);
                Assert.That(world.CharacterOrderQuery.IsDrafted(Actor),Is.True);
                // Saves resume from the durable logical cell; fractional presentation is transient.
                Until(world,()=>world.CharacterOrderQuery.TryRead(Actor,out var row) && row.Label=="징집");
            }
            else
            {
                bool completedFirstEdge=false;
                for(int i=0;i<100;i++)
                {
                    Assert.That(world.Construction.Workforce.TryReadWorker(Actor,out var previous),Is.True);
                    Tick(world);Assert.That(world.Construction.Workforce.TryReadWorker(Actor,out var current),Is.True);
                    Assert.That(Math.Abs(Point(current)-Point(previous)),Is.LessThanOrEqualTo(Math.Max(previous.WalkingCellsPerSecond,current.WalkingCellsPerSecond)*.1+1e-6),"Physical movement uses the real walking budget.");
                    completedFirstEdge |= current.Cell==before.NextCell.Value;
                    if(current.Cell==before.Cell && !current.NextCell.HasValue && world.CharacterOrderQuery.TryRead(Actor,out var row) && row.Label=="징집")break;
                }
                Assert.That(completedFirstEdge,Is.True,"The already-started valid edge completes before the replacement route.");
            }
            Assert.That(world.Construction.Workforce.TryReadWorker(Actor,out var final),Is.True);
            Assert.That(final.Cell,Is.EqualTo(before.Cell));Assert.That(final.NextCell,Is.Null);
            Assert.That(final.Bag.CountedTotal,Is.EqualTo(before.Bag.CountedTotal));
        }

        [Test] public void CancelledStrideCannotCrossANewWallAndResumesAfterTheRealEdgeReopens()
        {
            var world=EquipmentWorldTests.Create();
            Assert.That(world.CharacterOrderCommands.TrySetDrafted(Actor,true,out var reason),Is.True,reason);
            Assert.That(world.CharacterOrderCommands.TryIssue(Actor,new OrderTarget("tactics","6:0","move"),out reason),Is.True,reason);
            Until(world,()=>world.Construction.Workforce.TryReadWorker(Actor,out var w) && w.NextCell.HasValue && w.TravelFraction>=.35f && w.TravelFraction<.65f);
            Assert.That(world.Construction.Workforce.TryReadWorker(Actor,out var before),Is.True);
            Assert.That(world.CharacterOrderCommands.TryIssue(Actor,new OrderTarget("tactics","0:0","move"),out reason),Is.True,reason);
            var edge=new BoundaryCoord(1,0,BoundaryAxis.Vertical);
            Assert.That(world.TryChangeBoundary(edge,new CellBoundary(BoundaryKind.Wall),out _,out var error),Is.True,error.ToString());
            Tick(world);Assert.That(world.Construction.Workforce.TryReadWorker(Actor,out var blocked),Is.True);
            Assert.That(blocked.Cell,Is.EqualTo(before.Cell));
            Assert.That(blocked.TravelFraction,Is.EqualTo(before.TravelFraction).Within(1e-7),"A cancelled stride must retain its position when actual traversal is refused.");
            Assert.That(world.TryChangeBoundary(edge,new CellBoundary(BoundaryKind.Open),out _,out error),Is.True,error.ToString());
            Assert.That(world.CharacterOrderCommands.TryIssue(Actor,new OrderTarget("tactics","6:0","move"),out reason),Is.True,reason);
            Until(world,()=>world.Construction.Workforce.TryReadWorker(Actor,out var current) && current.Cell==new CellCoord(6,0) && !current.NextCell.HasValue);
            Assert.That(world.Grid.GetBoundary(edge).Kind,Is.EqualTo(BoundaryKind.Open));
        }

        [Test] public void CarriedMaterialsSurviveDraftMoveReloadAndUndraft()
        {
            var world=EquipmentWorldTests.Create();var cell=new CellCoord(3,0);
            Assert.That(world.Construction.Ground.TryDrop(cell,"wood",4),Is.True);
            Assert.That(world.CharacterOrderCommands.TryIssue(Actor,new OrderTarget("ground",WorkforceSimulation.GroundPileKey(cell,"wood")),out var reason),Is.True,reason);
            Until(world,()=>world.Construction.Workforce.TryReadWorker(Actor,out var w) && w.Stage==ConstructionWorkerStage.GroundDeposit);
            Assert.That(world.CharacterOrderCommands.TrySetDrafted(Actor,true,out reason),Is.True,reason);
            Until(world,()=>world.CharacterOrderQuery.TryRead(Actor,out var row) && row.Label=="징집" && row.State==DirectedOrderState.Active);
            Assert.That(world.Construction.Workforce.TryReadWorker(Actor,out var carrying) && carrying.Bag.Count("wood")==4,Is.True);
            Assert.That(world.CharacterOrderCommands.TryIssue(Actor,new OrderTarget("tactics","1:0","move"),out reason),Is.True,reason);
            Tick(world);world=CharacterOrdersTests.Reload(world);
            Until(world,()=>world.Construction.Workforce.TryReadWorker(Actor,out var w) && w.Cell==new CellCoord(1,0) && world.CharacterOrderQuery.TryRead(Actor,out var row) && row.Label=="징집");
            Assert.That(world.CharacterOrderQuery.IsDrafted(Actor),Is.True);
            Assert.That(world.Construction.Workforce.TryReadWorker(Actor,out carrying) && carrying.Bag.Count("wood")==4,Is.True);
            Assert.That(world.CharacterOrderCommands.TrySetDrafted(Actor,false,out reason),Is.True,reason);
            Until(world,()=>world.Facilities.TryGetSnapshot(EquipmentWorldTests.Storage,out var stock) && stock.Inventory.Count("wood")==4);
            Assert.That(world.CharacterOrderQuery.IsDrafted(Actor),Is.False);
            Assert.That(world.Residents.GetRecentActivity(Actor).Count(e=>e.Description.Contains("지시 완료") && e.Description.Contains("여기로 이동")),Is.EqualTo(1));
        }
        [Test] public void AttackUsesTheActualBodyAndInvaderRetaliation()
        {
            var world=ArmedCarrier(out _);
            Assert.That(world.Equipment.TryReloadWeapon(Actor,out var reason),Is.True,reason);
            Until(world,()=>world.EquipmentQuery.TryReadWeapon(Actor,out var w) && w.Loaded>0);
            var target=EnterOpponent(world);double before=BodyHealth(world,target);
            Assert.That(world.CharacterOrderCommands.TryIssue(Actor,new OrderTarget("tactics",target,"attack"),out reason),Is.True,reason);
            var outcomes=new List<WeaponOutcome>();
            Until(world,()=>BodyHealth(world,target)<before);
            world.EquipmentQuery.CollectWeaponOutcomes(0,outcomes);
            Assert.That(outcomes.Any(o=>o.Engagement.Site=="home" && o.Engagement.Defender==target && o.Kind==WeaponOutcomeKind.Hit),Is.True);
            var save=DungeonStory.World.Persistence.GridWorldPersistence.CaptureForSceneReload(world);
            Assert.That(save.defense.invaders.Single(i=>i.characterId==target).aggressor,Is.EqualTo(Actor),"A real shot must create retaliation intent.");
            world=CharacterOrdersTests.Reload(world);
            Assert.That(world.CharacterOrderQuery.IsDrafted(Actor),Is.True);
            Assert.That(world.CharacterOrderCommands.TryIssue(Actor,new OrderTarget("tactics","1:0","retreat"),out reason),Is.True,reason);
            Until(world,()=>world.Construction.Workforce.TryReadWorker(Actor,out var w) && w.Cell==new CellCoord(1,0));
        }
        [Test] public void ReloadReservationRestoresAndUndraftingReturnsItOnce()
        {
            var world=ArmedCarrier(out string ammo);
            Assert.That(world.Construction.Workforce.TryReadWorker(Actor,out var before),Is.True);int total=before.Bag.Count(ammo);
            Assert.That(world.Equipment.TryReloadWeapon(Actor,out var reason),Is.True,reason);Tick(world);
            Assert.That(world.EquipmentQuery.TryReadWeapon(Actor,out var w) && w.Reserved>0,Is.True);
            int reserved=w.Reserved;world=CharacterOrdersTests.Reload(world);
            Assert.That(world.EquipmentQuery.TryReadWeapon(Actor,out w) && w.Reserved==reserved,Is.True);
            Tick(world);
            Assert.That(world.CharacterOrderCommands.TrySetDrafted(Actor,false,out reason),Is.True,reason);
            Assert.That(world.EquipmentQuery.TryReadWeapon(Actor,out w) && w.Reserved==0,Is.True);
            Assert.That(world.Construction.Workforce.TryReadWorker(Actor,out var after),Is.True);
            Assert.That(after.Bag.Count(ammo)+w.Loaded,Is.EqualTo(total));
            Assert.That(world.Residents.GetRecentActivity(Actor).Count(e=>e.Description.Contains("징집 해제")),Is.EqualTo(1));
        }
        [Test] public void CompletingMovementDoesNotCancelAnIndependentReload()
        {
            var world=ArmedCarrier(out string ammo);
            Assert.That(world.Construction.Workforce.TryReadWorker(Actor,out var worker),Is.True);
            var here=worker.Cell;
            Assert.That(world.Equipment.TryReloadWeapon(Actor,out var why),Is.True,why);
            Assert.That(world.CharacterOrderCommands.TryIssue(Actor,new OrderTarget("tactics",$"{here.X}:{here.Y}","move"),out why),Is.True,why);
            Until(world,()=>world.CharacterOrderQuery.TryRead(Actor,out var row) && row.Label=="징집");
            Until(world,()=>world.EquipmentQuery.TryReadWeapon(Actor,out var weapon) && weapon.Loaded>0);
            Assert.That(world.EquipmentQuery.TryReadWeapon(Actor,out var loaded),Is.True);
            Assert.That(world.Construction.Workforce.TryReadWorker(Actor,out worker),Is.True);
            Assert.That(worker.Bag.Count(ammo)+loaded.Loaded,Is.EqualTo(32));
        }
        [Test] public void TargetBecomingDownedCompletesOnlyTheAttackAndKeepsTheDraft()
        {
            var world=ArmedCarrier(out _);var target=EnterOpponent(world);
            Assert.That(world.CharacterOrderCommands.TryIssue(Actor,new OrderTarget("tactics",target,"attack"),out var why),Is.True,why);Tick(world);Tick(world);
            for(int i=0;world.Bodies.TryReadPart(target,i,out var part);i++)
                if(world.Defense.ReadInvader(0).IsDowned)break;
                else Assert.That(world.Bodies.TryInjure(target,part.Id,part.MaxHealth),Is.True);
            Assert.That(world.Defense.ReadInvader(0).IsDowned,Is.True,"Public health commands set up the target-incapacitation boundary.");
            Until(world,()=>world.CharacterOrderQuery.TryRead(Actor,out var row) && row.Label=="징집");
            Assert.That(world.CharacterOrderQuery.IsDrafted(Actor),Is.True);
            Assert.That(world.Residents.GetRecentActivity(Actor).Count(e=>e.Description.Contains("지시 완료") && e.Description.Contains("공격")),Is.EqualTo(1));
            world=CharacterOrdersTests.Reload(world);Tick(world);
            Assert.That(world.Residents.GetRecentActivity(Actor).Count(e=>e.Description.Contains("지시 완료") && e.Description.Contains("공격")),Is.EqualTo(1));
        }
        [Test] public void CriticalDrinkingKeepsDraftedCargoAndResumesAfterReload()
        {
            var world=ArmedCarrier(out string ammo);const string table="draft-water";
            Assert.That(world.Facilities.TryPlaceForSetup(table,"table",new CellCoord(8,0),0,out var why),Is.True,why);
            Assert.That(world.Facilities.TryDepositItem(table,"drinking-water",1),Is.True);
            var save=DungeonStory.World.Persistence.GridWorldPersistence.CaptureForSceneReload(world);
            save.residents.actors.Single(a=>a.id==Actor).needs.Single(n=>n.id==ResidentNeedTests.Thirst).value=.05;
            Assert.That(DungeonStory.World.Persistence.GridWorldPersistence.TryRestoreForSceneReload(save,world,out world,out why),Is.True,why);
            Until(world,()=>world.Residents.TryRead(Actor,out var row) && row.TargetId==table);
            world=CharacterOrdersTests.Reload(world);
            Until(world,()=>ResidentNeedTests.Read(world,Actor,ResidentNeedTests.Thirst)>.2);
            Until(world,()=>world.CharacterOrderQuery.TryRead(Actor,out var row) && row.Label=="징집" && row.State==DirectedOrderState.Active);
            Assert.That(world.CharacterOrderQuery.IsDrafted(Actor),Is.True);
            Assert.That(world.Construction.Workforce.TryReadWorker(Actor,out var worker) && worker.Bag.Count(ammo)==32,Is.True);
            Assert.That(world.Facilities.TryGetSnapshot(table,out var stock) && stock.Inventory.Count("drinking-water")==0,Is.True);
        }
        [Test] public void FiringPositionContinuesPastAnIntermediateUsableCell()
        {
            var world=ArmedCarrier(out _);world.EquipmentQuery.TryReadWeapon(Actor,out var weapon);
            var plan=new DungeonStory.World.Tactics.EngagementPosition();int searches=0;
            bool Search(Predicate<CellCoord> matches,out CellCoord result){searches++;result=new CellCoord(8,0);return matches(result);}
            bool Sight(CellCoord a,CellCoord b)=>true;
            var first=plan.Resolve(new CellCoord(0,0),new CellCoord(1,0),weapon.Definition.EffectiveRange,weapon.Definition,0,Search,Sight,out var goal);
            Assert.That(first,Is.EqualTo(DungeonStory.World.Tactics.EngagementPositionState.Travelling));
            int initial=searches;
            Assert.That(plan.Resolve(new CellCoord(4,0),new CellCoord(1,0),weapon.Definition.EffectiveRange,weapon.Definition,0,Search,Sight,out goal),Is.EqualTo(DungeonStory.World.Tactics.EngagementPositionState.Travelling));
            Assert.That(goal,Is.EqualTo(new CellCoord(8,0)));Assert.That(searches,Is.EqualTo(initial),"An unchanged plan must reuse its chosen cell.");
        }
        [Test] public void ATargetDownedByThisWeaponCallCompletesWithoutLookingForItsNextPosition()
        {
            var world=ArmedCarrier(out _);Assert.That(world.EquipmentQuery.TryReadWeapon(Actor,out var weapon),Is.True);
            var contact=new DownOnShot(weapon);
            var actions=new TacticalActions(contact,contact,new TacticalPolicy(1,1,.05));
            Assert.That(actions.TryStart(Actor,new TacticalGoal(TacticalActionKind.Attack,default,"target"),out var why),Is.True,why);
            actions.Advance(Actor,.1);
            Assert.That(contact.Finishes,Is.EqualTo(1));Assert.That(contact.Failures,Is.Zero);Assert.That(actions.IsActive(Actor),Is.False);
        }
        private sealed class DownOnShot : ITacticalWorld,ICharacterWeaponUse
        {
            private readonly WeaponUseView weapon;
            private bool standing=true;
            internal int Finishes,Failures;
            internal DownOnShot(WeaponUseView weapon)=>this.weapon=weapon;
            public bool TryReadPosition(string actor,out CellCoord cell){cell=default;return actor==Actor || standing;}
            public bool CanReach(string actor,CellCoord cell)=>true;
            public bool TryReadEngagement(string actor,string target,out WeaponEngagement value)
            {value=new WeaponEngagement(actor,target,"home",0,0,3,0,true);return standing;}
            public EngagementPositionState ResolveApproach(string actor,string target,double range,WeaponSpec spec,EngagementPosition plan,out CellCoord cell)
            {Assert.Fail("A downed target must complete before an approach lookup.");cell=default;return EngagementPositionState.Blocked;}
            public TacticalMoveResult Move(string actor,CellCoord cell,double seconds)=>TacticalMoveResult.Arrived;
            public bool TryHitUnarmed(string actor,string target,uint seed,double injury)=>false;
            public void Stop(string actor){}
            public void Finished(string actor,string reason)=>Finishes++;
            public void Failed(string actor,string reason)=>Failures++;
            public bool TryReadWeapon(string actor,out WeaponUseView value){value=weapon;return true;}
            public void AdvanceWeapon(WeaponEngagement value,double seconds)=>standing=false;
            public void InterruptWeapon(string actor){}
        }
        [Test] public void AWeaponRequiresItsSupportedDistanceBand()
        {
            var world=ArmedCarrier(out _);
            Assert.That(world.EquipmentQuery.TryReadWeapon(Actor,out var weapon),Is.True);
            Assert.That(weapon.Definition.TryReadRange(1,out _),Is.False,"This fixture uses a ranged-only weapon.");
            Assert.That(DungeonStory.World.Tactics.EngagementExecutor.Reaches(new CellCoord(0,0),new CellCoord(1,0),weapon.Definition.EffectiveRange,true,weapon.Definition),Is.False);
            Assert.That(DungeonStory.World.Tactics.EngagementExecutor.Reaches(new CellCoord(0,0),new CellCoord(3,0),weapon.Definition.EffectiveRange,true,weapon.Definition),Is.True);
        }
        [Test] public void FriendlyTargetsAndUnreachableDestinationsAreRejected()
        {
            var world=EquipmentWorldTests.Create();
            Assert.That(world.CharacterOrderCommands.TryIssue(Actor,new OrderTarget("tactics",EquipmentWorldTests.Other,"attack"),out _),Is.False);
            Assert.That(world.CharacterOrderCommands.TrySetDrafted(Actor,true,out var reason),Is.True,reason);
            Assert.That(world.CharacterOrderCommands.TryIssue(Actor,new OrderTarget("tactics",EquipmentWorldTests.Other,"attack"),out _),Is.False);
            Assert.That(world.CharacterOrderCommands.TryIssue(Actor,new OrderTarget("tactics","10000:0","move"),out _),Is.False);
            var save=DungeonStory.World.Persistence.GridWorldPersistence.CaptureForSceneReload(world);save.directedOrders.drafted=new[]{Actor,Actor};
            Assert.That(DungeonStory.World.Persistence.GridWorldPersistence.TryRestoreForSceneReload(save,world,out _,out _),Is.False);
            Assert.That(world.CharacterOrderQuery.IsDrafted(Actor),Is.True);
        }
    }
}
