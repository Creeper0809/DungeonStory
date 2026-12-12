using System;
using System.Collections.Generic;
using System.Linq;
using DungeonStory.World.CharacterOrders;
using DungeonStory.World.Construction;
using DungeonStory.World.Environment;
using DungeonStory.World.Industry;
using DungeonStory.World.Inventory;
using DungeonStory.World.Navigation;
using DungeonStory.World.Persistence;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEngine;
namespace DungeonStory.Tests.WorldContracts
{
    public sealed class SiegeRecoveryContractTests
    {
        [Serializable] private sealed class Save {public SavedSiegeWork[] sites;}
        private sealed class Space : ISiegeConstructionSpace
        {
            internal readonly WorldGridSimulation World;internal bool RefuseRemoval;internal Action<IReadOnlyList<BoundaryDelta>> Observe;
            internal Space(WorldGridSimulation world)=>World=world;
            public bool CanBuildDeck(IReadOnlyList<BoundaryEdit> edits)=>World.Grid.CanChangeBoundaries(edits,out _);
            public bool TryBuildDeck(IReadOnlyList<BoundaryEdit> edits)
            {
                if(RefuseRemoval&&edits.Any(edit=>edit.Value.Kind==BoundaryKind.Open))return false;
                if(!World.TryChangeBoundaries(edits,out var change,out _))return false;Observe?.Invoke(change.Boundaries);return true;
            }
            public bool TryInstallLink(TraversalLink link)=>World.TryAddTraversalLink(link,out _);
            public bool TryRemoveLink(string id)=>World.TryRemoveTraversalLink(id,out _);
            public bool CanExcavate(CellCoord cell,string source,CellCoord from,TraversalPolicy policy)=>false;
            public bool TryReadExcavationWork(CellCoord cell,string source,out double seconds){seconds=0;return false;}
            public bool TryClaimExcavation(CellCoord cell,string source,string site,string actor)=>false;
            public bool TryWorkExcavation(CellCoord cell,string source,string site,string actor,double seconds,out bool complete){complete=false;return false;}
            public void ReleaseExcavation(CellCoord cell,string source,string site,string actor){}
        }
        private static (WorldGridSimulation world,SiegeWorks works,Space space,GroundStock ground,SiegeDeckDefinition action,SiegeWorkPlan plan) Built()
        {
            var (world,_,_,_)=SiegeWorksContractTests.Setup(0);var space=new Space(world);var materials=new SiegeWorksContractTests.Materials();
            Assert.That(materials.Pack.TryAdd("plank",4),Is.True);
            var action=new SiegeDeckDefinition("recoverable:deck",null,2,1,100,new[]{new SiegeMaterial("plank",2)},
                BoundaryProfile.Standard("recoverable:floor",BoundaryKind.Floor),new SiegeRecoveryDefinition(1,new[]{new SiegeMaterial("plank",1)}));
            var works=new SiegeWorks(world.Grid,world.Navigation,space,materials,new SiegeActionDefinition[]{action});
            var ground=new GroundStock(_=>{},canProduce:(cell,item)=>world.Grid.Contains(cell)&&item=="plank");
            works.ConfigureRecovery(ground.Production,(actor,site)=>actor=="resident"&&site.Faction=="raid");space.Observe=works.ObserveBoundaryChanges;
            Assert.That(works.TryPlan("engineer","raid",new CellCoord(1,2),new CellCoord(6,2),new TraversalPolicy(),new SiegePlanPolicyDefinition(new SiegeActionDefinition[]{action}),out var plan,out var reason),Is.True,reason);
            Assert.That(works.TryClaim("engineer",plan,out reason),Is.True,reason);
            Assert.That(works.Advance("engineer",plan.From,BuilderQualifications.None,2,out bool complete,out reason),Is.True,reason);Assert.That(complete,Is.True);
            Assert.That(materials.Pack.Count("plank"),Is.Zero);Assert.That(works.Capture().Single().completed,Is.True);
            return(world,works,space,ground,action,plan);
        }
        [Test]
        public void RecoveryCannotReturnMoreOfAnItemThanTheActualConstructionConsumes()
        {
            Assert.Throws<ArgumentException>(()=>new SiegeDeckDefinition("invalid",null,2,1,100,new[]{new SiegeMaterial("plank",1)},
                BoundaryProfile.Standard("invalid-floor",BoundaryKind.Floor),new SiegeRecoveryDefinition(1,new[]{new SiegeMaterial("plank",2)})));
        }
        [Test]
        public void RealDeckRecoveryRetainsProgressThroughJsonAndCannotPayTwice()
        {
            var (world,works,space,ground,action,plan)=Built();
            Assert.That(works.TryPlanRecovery("outsider",plan.Id,plan.From,new TraversalPolicy(),out _,out _),Is.False);
            Assert.That(works.TryClaimRecovery("resident",plan.Id,new CellCoord(1,2),new TraversalPolicy(),out var order,out var reason),Is.True,reason);
            Assert.That(works.AdvanceRecovery("resident",new CellCoord(1,2),1,out _,out _),Is.False);
            Assert.That(works.AdvanceRecovery("resident",order.WorkFace,.5,out bool done,out reason),Is.True,reason);Assert.That(done,Is.False);
            var saved=JsonUtility.FromJson<Save>(JsonUtility.ToJson(new Save{sites=works.Capture()}));
            var restored=new SiegeWorks(world.Grid,world.Navigation,space,new SiegeWorksContractTests.Materials(),new SiegeActionDefinition[]{action});
            restored.ConfigureRecovery(ground.Production,(actor,site)=>actor=="resident"&&site.Faction=="raid");space.Observe=restored.ObserveBoundaryChanges;
            Assert.DoesNotThrow(()=>restored.Restore(saved.sites,actor=>actor=="resident"?new TraversalPolicy():null));
            Assert.That(restored.TryReadRecovery("resident",out var resumed),Is.True);Assert.That(resumed.WorkDone,Is.EqualTo(.5));
            Assert.That(restored.AdvanceRecovery("resident",resumed.WorkFace,1.5,out done,out reason),Is.True,reason);Assert.That(done,Is.True);
            Assert.That(ground.Piles.Sum(pile=>pile.Inventory.Count("plank")),Is.EqualTo(2));
            Assert.That(world.Navigation.FindPath(new CellCoord(1,2),new CellCoord(6,2),new TraversalPolicy()).Status,Is.Not.EqualTo(PathStatus.Success));
            Assert.That(restored.TryClaimRecovery("resident",plan.Id,plan.From,new TraversalPolicy(),out _,out _),Is.False);
            Assert.That(restored.AdvanceRecovery("resident",resumed.WorkFace,10,out _,out _),Is.False);
            Assert.That(restored.Capture(),Is.Empty);Assert.That(ground.Piles.Sum(pile=>pile.Inventory.Count("plank")),Is.EqualTo(2));
        }
        [Test]
        public void RefusedPhysicalRemovalReleasesOutputPromiseAndPreservesStructureAndProgress()
        {
            var (world,works,space,ground,_,plan)=Built();
            Assert.That(works.TryClaimRecovery("resident",plan.Id,plan.From,new TraversalPolicy(),out var order,out _),Is.True);
            Assert.That(works.AdvanceRecovery("resident",order.WorkFace,.5,out _,out _),Is.True);space.RefuseRemoval=true;
            Assert.That(works.AdvanceRecovery("resident",order.WorkFace,2,out bool done,out _),Is.False);Assert.That(done,Is.False);
            Assert.That(ground.Piles.Sum(pile=>pile.Inventory.Count("plank")),Is.Zero);
            Assert.That(works.TryReadRecovery("resident",out var retained),Is.True);Assert.That(retained.WorkDone,Is.EqualTo(.5));
            Assert.That(world.Navigation.FindPath(new CellCoord(1,2),new CellCoord(6,2),new TraversalPolicy()).Status,Is.EqualTo(PathStatus.Success));
            space.RefuseRemoval=false;
            Assert.That(works.AdvanceRecovery("resident",retained.WorkFace,1.5,out done,out _),Is.True);Assert.That(done,Is.True);
            Assert.That(ground.Piles.Sum(pile=>pile.Inventory.Count("plank")),Is.EqualTo(2));
        }
        [Test]
        public void ARemovedThenReplacedFloorDoesNotReviveItsOldRecoveryProvenance()
        {
            var (world,works,space,_,action,plan)=Built();var edge=new BoundaryCoord(3,2,BoundaryAxis.Horizontal);
            Assert.That(space.TryBuildDeck(new[]{new BoundaryEdit(edge,new CellBoundary(BoundaryKind.Open))}),Is.True);
            Assert.That(space.TryBuildDeck(new[]{new BoundaryEdit(edge,new CellBoundary(BoundaryKind.Floor,profile:action.Profile))}),Is.True);
            Assert.That(works.TryPlanRecovery("resident",plan.Id,plan.From,new TraversalPolicy(),out _,out _),Is.False);
            Assert.That(works.Capture(),Is.Empty);
        }
        [Test]
        public void AConstructedLadderUsesTheSameRecoveryWorkAndRemovesItsRealTraversalLink()
        {
            var world=new WorldGridSimulation(8,8,new CellData(TerrainKind.Ground,CellArea.Interior),Array.Empty<GasDefinition>());
            var floors=Enumerable.Range(0,8).Select(x=>new BoundaryEdit(new BoundaryCoord(x,4,BoundaryAxis.Horizontal),new CellBoundary(BoundaryKind.Floor))).ToArray();
            Assert.That(world.TryChangeBoundaries(floors,out _,out _),Is.True);
            var materials=new SiegeWorksContractTests.Materials();Assert.That(materials.Pack.TryAdd("plank",4),Is.True);
            var action=new SiegeClimbDefinition("recoverable:ladder",null,4,1,75,new[]{new SiegeMaterial("plank",1)},100,
                new SiegeRecoveryDefinition(1,new[]{new SiegeMaterial("plank",1)}));
            var space=new Space(world);var ground=new GroundStock(_=>{});
            var works=new SiegeWorks(world.Grid,world.Navigation,space,materials,new SiegeActionDefinition[]{action});
            works.ConfigureRecovery(ground.Production,(actor,site)=>actor=="resident"&&site.Faction=="raid");
            Assert.That(works.TryPlan("engineer","raid",new CellCoord(1,0),new CellCoord(6,4),new TraversalPolicy(),
                new SiegePlanPolicyDefinition(new SiegeActionDefinition[]{action}),out var plan,out var reason),Is.True,reason);
            Assert.That(works.TryClaim("engineer",plan,out reason),Is.True,reason);
            Assert.That(works.Advance("engineer",plan.From,BuilderQualifications.None,4,out bool complete,out reason),Is.True,reason);Assert.That(complete,Is.True);
            Assert.That(materials.Pack.Count("plank"),Is.Zero);Assert.That(world.Navigation.Links.Any(link=>link.Id==plan.Id),Is.True);
            Assert.That(works.TryClaimRecovery("resident",plan.Id,plan.From,new TraversalPolicy(),out var recovery,out reason),Is.True,reason);
            Assert.That(works.AdvanceRecovery("resident",recovery.WorkFace,4,out complete,out reason),Is.True,reason);Assert.That(complete,Is.True);
            Assert.That(world.Navigation.Links.Any(link=>link.Id==plan.Id),Is.False);
            Assert.That(ground.Piles.Sum(pile=>pile.Inventory.Count("plank")),Is.EqualTo(4));
            Assert.That(works.TryClaimRecovery("resident",plan.Id,plan.From,new TraversalPolicy(),out _,out _),Is.False);
        }

        [Test]
        public void DraftedResidentOrderRecoversAnActualEnemyBridgeAfterCancellationAndJsonResume()
        {
            const string actor="resident:bridge-recovery";
            var world=RaidSupplyWorldContractTests.Create(out _,floorY:4,sharedDelivery:true);var air=new EnvironmentStepInputs(20,70);
            SavedSiegeWork complete=null;
            for(int i=0;i<2400&&complete==null;i++)
            {
                world.Tick(.1,air);complete=world.CaptureCheckpoint(false).siegeWorks.FirstOrDefault(site=>site.completed&&site.health==0);
            }
            Assert.That(complete,Is.Not.Null,"Install Demo recovery SO authoring; the actual origin engineers must build a recoverable deck.");
            for(int i=0;i<1200&&world.Defense.ActiveCount>0;i++)world.Tick(.1,air);
            Assert.That(world.Defense.ActiveCount,Is.Zero,"The real raiders must finish their ordinary raid and leave before this isolated recovery order.");
            int direction=Math.Sign(complete.toX-complete.fromX);
            var face=new CellCoord(complete.fromX,complete.fromY);var start=new CellCoord(face.X-direction,face.Y);
            Assert.That(world.Construction.Workforce.TryAdd(actor,start,32),Is.True);Assert.That(world.Residents.TryEnroll(actor),Is.True);
            Assert.That(world.CharacterOrderCommands.TrySetDrafted(actor,true,out var reason),Is.True,reason);
            string target=FormattableString.Invariant($"siege-boundary/{(int)BoundaryAxis.Horizontal}/{face.X+direction}/{face.Y}");
            Assert.That(world.TryPlanSiegeRecovery(actor,target,out var planned,out reason),Is.True,reason);
            Assert.That(world.CharacterOrderCommands.TryIssue(actor,new OrderTarget("siege-recovery",target),out reason),Is.True,reason);
            for(int i=0;i<50&&world.CaptureCheckpoint(false).siegeWorks.All(site=>site.recoveryWork==0);i++)world.Tick(.1,air);
            double progress=world.CaptureCheckpoint(false).siegeWorks.Single(site=>site.completed&&site.health==0).recoveryWork;
            Assert.That(progress,Is.GreaterThan(0));
            Assert.That(world.Construction.Workforce.TryReadWorker(actor,out var arrived),Is.True);
            Assert.That(arrived.Cell,Is.EqualTo(planned.WorkFace));Assert.That(arrived.TravelFraction,Is.Zero);
            Assert.That(world.CharacterOrderCommands.TryCancel(actor,out reason),Is.True,reason);
            Assert.That(world.TryReadSiegeRecovery(actor,out _),Is.False);
            Assert.That(world.Residents.GetRecentActivity(actor).Count(entry=>entry.Description.Contains("지시 완료")&&entry.Description.Contains("공성 구조물 회수")),Is.Zero);
            Assert.That(world.CharacterOrderCommands.TryIssue(actor,new OrderTarget("siege-recovery",target),out reason),Is.True,reason);
            string json=JsonUtility.ToJson(GridWorldPersistence.CaptureForSceneReload(world));
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(JsonUtility.FromJson<GridWorldSaveData>(json),world,out var restored,out reason),Is.True,reason);world=restored;
            Assert.That(world.CaptureCheckpoint(false).siegeWorks.Single(site=>site.completed&&site.health==0).recoveryWork,Is.EqualTo(progress));
            for(int i=0;i<300&&world.Grid.GetBoundary(new BoundaryCoord(face.X+direction,face.Y,BoundaryAxis.Horizontal)).Kind==BoundaryKind.Floor;i++)world.Tick(.1,air);
            for(int i=1;i<=complete.length;i++)Assert.That(world.Grid.GetBoundary(new BoundaryCoord(face.X+direction*i,face.Y,BoundaryAxis.Horizontal)).Kind,Is.EqualTo(BoundaryKind.Open));
            Assert.That(world.Construction.Ground.ReadPilesAt(planned.WorkFace).Where(pile=>pile.Item=="wood").Sum(pile=>pile.Inventory.Count("wood")),Is.EqualTo(3));
            Assert.That(world.TryClaimSiegeRecovery(actor,target,out _),Is.False);
            Assert.That(world.Residents.GetRecentActivity(actor).Count(entry=>entry.Description.Contains("지시 완료")&&entry.Description.Contains("공성 구조물 회수")),Is.EqualTo(1));
            world=CharacterOrdersTests.Reload(world);world.Tick(.1,air);
            Assert.That(world.Residents.GetRecentActivity(actor).Count(entry=>entry.Description.Contains("지시 완료")&&entry.Description.Contains("공성 구조물 회수")),Is.EqualTo(1));
        }
    }
}
