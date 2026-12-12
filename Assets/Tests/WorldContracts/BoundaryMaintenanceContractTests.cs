using System;
using System.Collections.Generic;
using System.Linq;
using DungeonStory.World.CharacterOrders;
using DungeonStory.World.Construction;
using DungeonStory.World.Content;
using DungeonStory.World.Environment;
using DungeonStory.World.Navigation;
using DungeonStory.World.Persistence;
using DungeonStory.World.Residents;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Object=UnityEngine.Object;

namespace DungeonStory.Tests.WorldContracts
{
    public sealed class BoundaryMaintenanceContractTests
    {
        public const string Actor=ResidentNeedTests.Person;
        private const string Supply="boundary-maintenance-materials";
        private static readonly BoundaryCoord Door=new(10,0,BoundaryAxis.Vertical);
        private static readonly EnvironmentStepInputs Air=new(20,70);

        [Test]
        public void ResidentRepairsAndRebuildsTheActualServiceDoorAcrossJsonWithoutDuplicateCostsOrRecords()
        {foreach(var frame in Frames())Assert.That(frame.world,Is.Not.Null);}

        // Controlled damage is supplied through the public boundary command. This scene
        // proves resident hauling, construction and restoration; enemy attack AI is separate.
        public static IEnumerable<(GridWorld world,string moment)> Frames()
        {
            var scene=new Scene();
            yield return (scene.World,"서비스문 계획 · 주민이 실제 자재를 운반");
            foreach(var frame in Build(scene))yield return frame;
            var original=scene.Boundary;
            double maximum=scene.Health.MaximumHealth;
            long revision=scene.World.Construction.BoundaryIntegrityRevision;
            Assert.That(scene.World.Construction.TryDamageBoundary(Door,maximum*.25,out bool destroyed,out var reason),Is.True,reason);
            Assert.That(destroyed,Is.False);
            Assert.That(scene.Health.Health,Is.EqualTo(maximum*.75).Within(1e-8));
            Assert.That(scene.World.Construction.BoundaryIntegrityRevision,Is.GreaterThan(revision));
            foreach(var frame in Until(scene,()=>scene.HasSite(ConstructionProjectKind.Repair) && scene.Site.WorkDone>0 && scene.Site.WorkDone<scene.Site.WorkRequired,
                "공개 피해 입력 25% · 주민 자동 수리"))yield return frame;
            var repair=scene.Site;
            var repairConsumed=scene.Items.ToDictionary(item=>item,item=>repair.Consumed(item));
            scene.Reload();
            Assert.That(scene.Site.WorkDone,Is.EqualTo(repair.WorkDone).Within(1e-8));
            foreach(var item in repairConsumed)Assert.That(scene.Site.Consumed(item.Key),Is.EqualTo(item.Value));
            yield return scene.Step("수리 중 JSON 복원 · 남은 시공을 이어감");
            foreach(var frame in Until(scene,()=>scene.FullAndIdle,"자동 수리 완료까지 실제 시공"))yield return frame;
            scene.AssertDoor(original);
            scene.AssertCosts(scene.Definition.Construction,scene.Definition.Construction.ForFraction(.25));
            Assert.That(scene.Records("수리 · "),Is.EqualTo(1));
            Assert.That(scene.BuildRecords,Is.EqualTo(1));

            Assert.That(scene.World.Construction.TryDamageBoundary(Door,maximum,out destroyed,out reason),Is.True,reason);
            Assert.That(destroyed,Is.True);
            Assert.That(scene.Health.Broken,Is.True);
            Assert.That(scene.Boundary.Kind,Is.EqualTo(BoundaryKind.Open));
            foreach(var frame in Until(scene,()=>scene.HasSite(ConstructionProjectKind.Rebuild) &&
                scene.World.Construction.Workforce.WorkerSnapshots.Any(worker=>worker.Id==Actor && worker.Stage==ConstructionWorkerStage.ToSite &&
                    scene.Items.Any(item=>worker.Bag.Count(item)>0)),"공개 피해 입력 100% · 재건 자재를 실제 운반"))yield return frame;
            var carried=scene.Items.ToDictionary(item=>item,item=>scene.Worker.Bag.Count(item));
            Assert.That(scene.World.Construction.TryRequestBoundaryRebuild(Door,out _),Is.False,"An automatic rebuild already owns this edge.");
            scene.Reload();
            Assert.That(scene.Health.Broken,Is.True);
            Assert.That(scene.Health.DefinitionId,Is.EqualTo(scene.Definition.Id));
            foreach(var item in carried)Assert.That(scene.Worker.Bag.Count(item.Key),Is.EqualTo(item.Value));
            Assert.That(scene.World.Construction.TryRequestBoundaryRebuild(Door,out _),Is.False);
            yield return scene.Step("재건 운반 중 JSON 복원 · 물품과 원래 문 정의 보존");
            foreach(var frame in Until(scene,()=>scene.FullAndIdle,"선택 주민 권한과 중문 연결을 복구하는 실제 재건"))yield return frame;
            scene.AssertDoor(original);
            Assert.That(scene.Boundary.Kind,Is.EqualTo(original.Kind),"Rebuilding restores the original door's open or closed state.");
            scene.AssertCosts(scene.Definition.Construction,scene.Definition.Construction.ForFraction(.25),scene.Definition.Construction);
            Assert.That(scene.Records("재건 · "),Is.EqualTo(1));
            Assert.That(scene.Records("수리 · "),Is.EqualTo(1));
            Assert.That(scene.BuildRecords,Is.EqualTo(1));
            scene.Reload();
            for(int tick=0;tick<20;tick++)yield return scene.Step("재건 후 JSON 복원 · 중복 공사와 자재 소비 없음");
            Assert.That(scene.FullAndIdle,Is.True);
            scene.AssertDoor(original);
            scene.AssertCosts(scene.Definition.Construction,scene.Definition.Construction.ForFraction(.25),scene.Definition.Construction);
            Assert.That(scene.Records("재건 · "),Is.EqualTo(1));
        }

        [Test]
        public void DisablingAutomaticRepairPreventsNewWorkAndExplicitCancellationReturnsUnconsumedMaterials()
        {
            var scene=Built();
            double maximum=scene.Health.MaximumHealth;
            Assert.That(scene.World.Construction.TryDamageBoundary(Door,maximum*.5,out _,out var reason),Is.True,reason);
            var original=scene.Boundary;
            foreach(var frame in Until(scene,()=>scene.HasSite(ConstructionProjectKind.Repair) && scene.Items.Any(item=>scene.Site.Delivered.Count(item)>0),"자동 수리 자재 납품")){ }
            var site=scene.Site;
            var consumed=scene.Items.ToDictionary(item=>item,item=>site.Consumed(item));
            Assert.That(scene.World.Construction.TrySetBoundaryAutomaticRepair(Door,false,out reason),Is.True,reason);
            Assert.That(scene.Site.Id,Is.EqualTo(site.Id),"Disabling automatic starts keeps an already accepted repair until explicitly cancelled.");
            Assert.That(scene.World.Construction.TryGetBoundarySite(Door,out var id),Is.True);
            Assert.That(scene.World.Construction.TryCancel(id,out reason),Is.True,reason);
            scene.Reload();
            foreach(var frame in Until(scene,()=>scene.World.Construction.SiteSnapshots.Count==0 && scene.Items.All(item=>scene.Worker.Bag.Count(item)==0),"취소된 수리의 남은 자재 반환")){ }
            Assert.That(scene.Health.AutomaticRepair,Is.False);
            Assert.That(scene.Health.Health,Is.EqualTo(maximum*.5).Within(1e-8));
            scene.AssertDoor(original);
            foreach(string item in scene.Items)
            {
                Assert.That(scene.Owned(item),Is.EqualTo(scene.Initial[item]-scene.Definition.Construction.Quantity(item)-consumed[item]));
                var inventory=scene.World.Construction.SupplySnapshots.Single(row=>row.Id==Supply).Inventory;
                Assert.That(inventory.Available(item),Is.EqualTo(inventory.Count(item)),"Cancellation releases the original material reservations.");
            }
            for(int tick=0;tick<20;tick++)scene.Step("자동 수리 끔 상태 유지");
            Assert.That(scene.World.Construction.SiteSnapshots,Is.Empty);
            Assert.That(scene.Records("수리 · "),Is.Zero);
            Assert.That(scene.BuildRecords,Is.EqualTo(1));
        }

        [Test]
        public void OpeningAndChangingAdmissionDuringRepairKeepsTheAcceptedRepairProgressAndNewDoorState()
        {
            var scene=Built();
            double maximum=scene.Health.MaximumHealth;
            Assert.That(scene.World.Construction.TryDamageBoundary(Door,maximum*.25,out _,out var reason),Is.True,reason);
            foreach(var frame in Until(scene,()=>scene.HasSite(ConstructionProjectKind.Repair) && scene.Site.WorkDone>0,"개폐 중 수리 준비")){ }
            var before=scene.Site;
            var admission=new DoorAdmission(DoorAdmissionMode.Residents);
            var changed=scene.Boundary.WithDoorOpen(true).WithAdmission(admission);
            Assert.That(scene.World.TryChangeBoundary(Door,changed,out _,out var failure),Is.True,failure.ToString());
            Assert.That(scene.Site.Id,Is.EqualTo(before.Id));
            Assert.That(scene.Site.WorkDone,Is.EqualTo(before.WorkDone));
            scene.Reload();
            Assert.That(scene.Site.WorkDone,Is.EqualTo(before.WorkDone).Within(1e-8));
            foreach(var frame in Until(scene,()=>scene.FullAndIdle,"문 개폐·권한 변경 뒤에도 실제 수리를 계속")){ }
            Assert.That(scene.Boundary.Profile.Equals(changed.Profile),Is.True);
            Assert.That(scene.Boundary.Admission.Equals(admission),Is.True);
            Assert.That(scene.Boundary.ConnectsServices,Is.True);
            Assert.That(scene.Records("수리 · "),Is.EqualTo(1));
            scene.AssertCosts(scene.Definition.Construction,scene.Definition.Construction.ForFraction(.25));
        }

        [Test]
        public void InvalidIntegrityHealthDefinitionAndBrokenPayloadRejectWithoutChangingTheLiveDoor()
        {
            var scene=Built();
            Assert.That(scene.World.Construction.TrySetBoundaryAutomaticRepair(Door,false,out var reason),Is.True,reason);
            Assert.That(scene.World.Construction.TryDamageBoundary(Door,scene.Health.MaximumHealth*.25,out _,out reason),Is.True,reason);
            var before=scene.Health;var boundary=scene.Boundary;
            var owned=scene.Items.ToDictionary(item=>item,item=>scene.Owned(item));
            foreach(int invalid in new[]{0,1,2})
            {
                var saved=scene.Save();
                var row=saved.construction.boundaryIntegrity.Single();
                if(invalid==0)row.health=before.MaximumHealth+1;
                else if(invalid==1)row.definition="boundary:unknown-integrity";
                else row.broken=true;
                Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved,scene.World,out var rejected,out reason),Is.False);
                Assert.That(rejected,Is.Null);Assert.That(reason,Is.Not.Null.And.Not.Empty);
                Assert.That(scene.Health.Health,Is.EqualTo(before.Health));
                Assert.That(scene.Health.DefinitionId,Is.EqualTo(before.DefinitionId));
                Assert.That(scene.Health.Broken,Is.False);
                Assert.That(scene.Health.AutomaticRepair,Is.False);
                Assert.That(scene.Boundary.Equals(boundary),Is.True);
                Assert.That(scene.World.Construction.SiteSnapshots,Is.Empty);
                foreach(var item in owned)Assert.That(scene.Owned(item.Key),Is.EqualTo(item.Value));
            }
            Assert.That(scene.World.Construction.TryDamageBoundary(Door,scene.Health.Health,out bool destroyed,out reason),Is.True,reason);
            Assert.That(destroyed,Is.True);
            var missingIntent=scene.Save();
            missingIntent.construction.boundaryIntegrity=Array.Empty<SavedBoundaryIntegrity>();
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(missingIntent,scene.World,out var missing,out reason),Is.False);
            Assert.That(missing,Is.Null);Assert.That(reason,Is.Not.Null.And.Not.Empty);
            Assert.That(scene.Health.Broken,Is.True);
            Assert.That(scene.Boundary.Kind,Is.EqualTo(BoundaryKind.Open));
            foreach(var item in owned)Assert.That(scene.Owned(item.Key),Is.EqualTo(item.Value));
        }

        [Test]
        public void DestructionRejectedByAnOccupiedFloorPreservesItsBoundaryAndFullHealth()
        {
            var world=ResidentNeedTests.World(settings=>ResidentNeedTests.HoldNeedsAtFraction(settings),height:3);
            var floor=world.Construction.BoundaryDefinitions.First(row=>row.Kind==BoundaryKind.Floor);
            var edge=new BoundaryCoord(6,0,BoundaryAxis.Horizontal);
            Assert.That(world.TryChangeBoundary(edge,new CellBoundary(BoundaryKind.Floor,profile:floor.Profile),out _,out var failure),Is.True,failure.ToString());
            Assert.That(world.Facilities.TryPlaceForSetup("boundary-supported-bed","bed",new CellCoord(6,0),0,out var reason),Is.True,reason);
            Assert.That(world.Construction.TryReadBoundaryIntegrity(edge,out var before),Is.True);
            var boundary=world.Grid.GetBoundary(edge);
            Assert.That(world.Construction.TryDamageBoundary(edge,before.MaximumHealth,out bool destroyed,out reason),Is.False);
            Assert.That(destroyed,Is.False);Assert.That(reason,Is.Not.Null.And.Not.Empty);
            Assert.That(world.Construction.TryReadBoundaryIntegrity(edge,out var after),Is.True);
            Assert.That(after.Health,Is.EqualTo(before.Health));
            Assert.That(world.Grid.GetBoundary(edge).Equals(boundary),Is.True);
            Assert.That(world.Facilities.TryGetSnapshot("boundary-supported-bed",out _),Is.True);
            Assert.That(world.Construction.SiteSnapshots,Is.Empty);
        }

        [TestCase(2)]
        [TestCase(3)]
        public void DestroyedDoorKeepsItsWalkableOpeningAcrossJsonAndExplicitRebuildRestoresItsRights(int openingHeight)
        {
            var scene=new Scene(openingHeight);
            foreach(var frame in Build(scene)){ }
            var original=scene.Boundary;
            var left=new CellCoord(Door.X-1,Door.Y);var right=new CellCoord(Door.X,Door.Y);
            Assert.That(original.OpeningHeight,Is.EqualTo(openingHeight));
            Assert.That(scene.World.Navigation.FindPath(left,right,new TraversalPolicy()).Status,Is.EqualTo(PathStatus.Unreachable),
                "The intact selected-resident door must enforce its actual admission rule.");
            Assert.That(scene.World.Construction.TrySetBoundaryAutomaticRepair(Door,false,out var reason),Is.True,reason);
            Assert.That(scene.World.Construction.TryDamageBoundary(Door,scene.Health.MaximumHealth,out bool destroyed,out reason),Is.True,reason);
            Assert.That(destroyed,Is.True);
            AssertDestroyedOpening(scene,openingHeight,left,right);

            Assert.That(scene.World.CharacterOrderCommands.TrySetDrafted(Actor,true,out reason),Is.True,reason);
            foreach(var frame in Until(scene,()=>scene.World.CharacterOrderQuery.TryRead(Actor,out var order) &&
                order.State==DirectedOrderState.Active && order.Label=="징집","통과 검사의 정상 징집 인계")){ }
            MoveResident(scene,left);
            MoveResident(scene,right);
            Assert.That(scene.World.Construction.SiteSnapshots,Is.Empty);
            Assert.That(scene.Health.Broken,Is.True);
            scene.Reload();
            AssertDestroyedOpening(scene,openingHeight,left,right);
            Assert.That(scene.Worker.Cell,Is.EqualTo(right));
            MoveResident(scene,left);
            Assert.That(scene.Health.AutomaticRepair,Is.False);
            Assert.That(scene.World.Construction.SiteSnapshots,Is.Empty);

            Assert.That(scene.World.CharacterOrderCommands.TrySetDrafted(Actor,false,out reason),Is.True,reason);
            Assert.That(scene.World.Construction.TryRequestBoundaryRebuild(Door,out reason),Is.True,reason);
            foreach(var frame in Until(scene,()=>scene.FullAndIdle,"통과 뒤 명시적으로 요청한 실제 문 재건")){ }
            scene.AssertDoor(original);
            Assert.That(scene.Boundary.Kind,Is.EqualTo(original.Kind));
            Assert.That(scene.Boundary.OpeningHeight,Is.EqualTo(openingHeight));
            Assert.That(scene.Health.AutomaticRepair,Is.False);
            Assert.That(scene.World.Navigation.FindPath(left,right,new TraversalPolicy()).Status,Is.EqualTo(PathStatus.Unreachable));
            Assert.That(scene.World.Navigation.FindPath(left,right,new TraversalPolicy().ForResident(Actor)).Status,Is.EqualTo(PathStatus.Success));
            scene.AssertCosts(scene.Definition.Construction,scene.Definition.Construction);
            Assert.That(scene.Records("재건 · "),Is.EqualTo(1));
            scene.Reload();
            scene.AssertDoor(original);
            Assert.That(scene.Boundary.OpeningHeight,Is.EqualTo(openingHeight));
            scene.AssertCosts(scene.Definition.Construction,scene.Definition.Construction);
        }

        private static void AssertDestroyedOpening(Scene scene,int openingHeight,CellCoord left,CellCoord right)
        {
            Assert.That(scene.Health.Broken,Is.True);
            Assert.That(scene.Health.DefinitionId,Is.EqualTo(scene.Definition.Id));
            Assert.That(scene.Boundary.Kind,Is.EqualTo(BoundaryKind.Open));
            Assert.That(scene.Boundary.Profile.Id,Is.EqualTo(scene.Definition.Id));
            Assert.That(scene.Boundary.OpeningHeight,Is.EqualTo(openingHeight));
            Assert.That(scene.Boundary.ConnectsServices,Is.False);
            Assert.That(scene.Boundary.Admission.Mode,Is.EqualTo(DoorAdmissionMode.Everyone));
            Assert.That(scene.Boundary.RequiredAccess,Is.Zero);
            Assert.That(scene.World.Grid.HasLineOfSight(left,right),Is.True);
            foreach(int height in new[]{2,openingHeight}.Distinct())
            {
                var policy=new TraversalPolicy(canOpenDoors:false,standingHeightCells:height);
                var path=scene.World.Navigation.FindPath(left,right,policy);
                Assert.That(path.Status,Is.EqualTo(PathStatus.Success),"A destroyed door leaves its original body-height opening traversable, including the structural upper wall.");
                Assert.That(path.Steps.Count,Is.EqualTo(1));
                Assert.That(path.Steps[0].From,Is.EqualTo(left));Assert.That(path.Steps[0].To,Is.EqualTo(right));
                Assert.That(scene.World.Navigation.IsStepCurrent(path.Steps[0],policy),Is.True);
                Assert.That(scene.World.Navigation.TryGetStepDuration(path.Steps[0],policy,out double duration),Is.True);
                Assert.That(duration,Is.GreaterThan(0));
            }
        }

        private static void MoveResident(Scene scene,CellCoord target)
        {
            if(scene.Worker.Cell==target && !scene.Worker.NextCell.HasValue)return;
            Assert.That(scene.World.CharacterOrderCommands.TryIssue(Actor,new OrderTarget("tactics",target.X+":"+target.Y,"move"),out var reason),Is.True,reason);
            bool Arrived()=>scene.Worker.Cell==target && !scene.Worker.NextCell.HasValue &&
                scene.World.CharacterOrderQuery.TryRead(Actor,out var order) && order.Label=="징집" && order.State==DirectedOrderState.Active;
            for(int tick=0;tick<1200 && !Arrived();tick++)
            {
                scene.Step("파괴된 문 개구부를 실제 전술 이동으로 통과");
                if(scene.World.CharacterOrderQuery.TryRead(Actor,out var order))
                    Assert.That(order.State,Is.Not.EqualTo(DirectedOrderState.Failed),order.Reason);
            }
            Assert.That(Arrived(),Is.True,"The drafted two-cell resident must actually finish its route through the destroyed door.");
        }

        private static Scene Built()
        {var scene=new Scene();foreach(var frame in Build(scene)){ }return scene;}
        private static IEnumerable<(GridWorld world,string moment)> Build(Scene scene)
        {
            foreach(var frame in Until(scene,()=>scene.World.Grid.GetBoundary(Door).Profile.Id==scene.Definition.Id && scene.World.Construction.SiteSnapshots.Count==0,
                "주민의 실제 자재 운반과 서비스문 시공"))yield return frame;
            var admission=new DoorAdmission(DoorAdmissionMode.SelectedResidents,new[]{Actor});
            Assert.That(scene.World.TryChangeBoundary(Door,scene.Boundary.WithAdmission(admission),out _,out var failure),Is.True,failure.ToString());
            Assert.That(scene.Health.AutomaticRepair,Is.True);
            Assert.That(scene.Health.Health,Is.EqualTo(scene.Definition.HitPoints));
            Assert.That(scene.Save().construction.boundaryIntegrity,Is.Empty,"Undamaged boundaries with the default repair setting are derived from their typed profile.");
            Assert.That(scene.BuildRecords,Is.EqualTo(1));
            scene.AssertCosts(scene.Definition.Construction);
        }
        private static IEnumerable<(GridWorld world,string moment)> Until(Scene scene,Func<bool> finished,string moment)
        {
            for(int tick=0;tick<1200 && !finished();tick++)yield return scene.Step(moment);
            Assert.That(finished(),Is.True,moment+"가 기존 120게임초 검증 창 안에 완료되지 않았습니다.");
        }

        private sealed class Scene
        {
            internal GridWorld World;
            internal readonly BoundaryConstructionDefinition Definition;
            internal readonly string[] Items;
            internal readonly Dictionary<string,int> Initial;
            internal CellBoundary Boundary=>World.Grid.GetBoundary(Door);
            internal BoundaryIntegrityView Health
            {get{Assert.That(World.Construction.TryReadBoundaryIntegrity(Door,out var value),Is.True);return value;}}
            internal ConstructionWorkerSnapshot Worker
            {get{Assert.That(World.Construction.Workforce.TryReadWorker(Actor,out var worker),Is.True);return worker;}}
            internal ConstructionSiteSnapshot Site=>World.Construction.SiteSnapshots.Single();
            internal bool FullAndIdle=>World.Construction.TryReadBoundaryIntegrity(Door,out var health) &&
                !health.Broken && health.Health==health.MaximumHealth && World.Construction.SiteSnapshots.Count==0;
            internal int BuildRecords=>World.Residents.GetRecentActivity(Actor)
                .Where(row=>row.Description.Contains(Definition.DisplayName+" 건설 완료")).Sum(row=>row.Count);

            internal Scene(int openingHeight=2)
            {
                const string tallId="boundary:maintenance-tall-service-door";
                BoundaryConstructionSO tallDoor=null;BoundaryPhysicsSO tallPhysics=null;
                try
                {
                    World=ResidentNeedTests.World(settings=>ResidentNeedTests.HoldNeedsAtFraction(settings),openingHeight==3?content=>{
                        var definitions=content.FindProperty("boundaryConstruction");
                        for(int i=0;i<definitions.arraySize;i++)
                        {
                            var source=(BoundaryConstructionSO)definitions.GetArrayElementAtIndex(i).objectReferenceValue;
                            using var original=new SerializedObject(source);
                            if(!original.FindProperty("connectsServices").boolValue)continue;
                            tallDoor=Object.Instantiate(source);
                            tallPhysics=Object.Instantiate((BoundaryPhysicsSO)original.FindProperty("physics").objectReferenceValue);
                            break;
                        }
                        Assert.That(tallDoor,Is.Not.Null);Assert.That(tallPhysics,Is.Not.Null);
                        using(var edit=new SerializedObject(tallPhysics))
                        {
                            edit.FindProperty("doorOpeningHeight").intValue=3;
                            edit.ApplyModifiedPropertiesWithoutUndo();
                        }
                        using(var edit=new SerializedObject(tallDoor))
                        {
                            edit.FindProperty("id").stringValue=tallId;
                            edit.FindProperty("displayName").stringValue="높은 서비스문 검사";
                            edit.FindProperty("physics").objectReferenceValue=tallPhysics;
                            edit.ApplyModifiedPropertiesWithoutUndo();
                        }
                        int next=definitions.arraySize;definitions.arraySize=next+1;
                        definitions.GetArrayElementAtIndex(next).objectReferenceValue=tallDoor;
                    }:null,height:Math.Max(3,openingHeight+1));
                }
                finally{Object.DestroyImmediate(tallDoor);Object.DestroyImmediate(tallPhysics);}
                Definition=World.Construction.BoundaryDefinitions.Single(row=>row.ConnectsServices && (openingHeight!=3 || row.Id==tallId));
                Items=Definition.Construction.Items.ToArray();
                Initial=Items.ToDictionary(item=>item,item=>Definition.Construction.Quantity(item)*3);
                foreach(string kind in ResidentWorkKinds.Supported)
                    Assert.That(World.Residents.TrySetWorkPriority(Actor,kind,
                        kind==ResidentWorkKinds.Construction || kind==ResidentWorkKinds.Hauling?1:0),Is.True);
                Assert.That(World.Construction.TryAddSupply(Supply,new CellCoord(2,0),10000,out var reason),Is.True,reason);
                foreach(var item in Initial)Assert.That(World.Construction.TryDepositSupply(Supply,item.Key,item.Value),Is.True);
                for(int y=1;y<World.Grid.Height;y++)
                    Assert.That(World.TryChangeBoundary(new BoundaryCoord(Door.X,y,BoundaryAxis.Vertical),new CellBoundary(BoundaryKind.Wall),out _,out var failure),Is.True,failure.ToString());
                Assert.That(World.Construction.TryPlanBoundaries(Definition.Id,
                    new[]{new BoundaryEdit(Door,new CellBoundary(BoundaryKind.ClosedDoor,connectsServices:true))},out reason),Is.True,reason);
            }
            internal bool HasSite(ConstructionProjectKind kind)=>World.Construction.SiteSnapshots.Count==1 && Site.Kind==kind;
            internal (GridWorld world,string moment) Step(string moment)
            {
                World.Tick(.1,Air);
                Assert.That(World.Construction.SiteSnapshots.Count,Is.LessThanOrEqualTo(1),"One boundary cannot start duplicate construction projects.");
                return (World,moment);
            }
            internal GridWorldSaveData Save()=>ResidentNeedTests.Save(World);
            internal void Reload()
            {
                var stock=Items.ToDictionary(item=>item,item=>Owned(item));
                var saved=Save();
                Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved,World,out var restored,out var reason),Is.True,reason);
                World=restored;
                foreach(var item in stock)Assert.That(Owned(item.Key),Is.EqualTo(item.Value));
            }
            internal int Owned(string item)=>World.Construction.SupplySnapshots.Sum(row=>row.Inventory.Count(item))+
                World.Construction.Workforce.WorkerSnapshots.Sum(row=>row.Bag.Count(item))+
                World.Construction.Ground.PileSnapshots.Sum(row=>row.Inventory.Count(item))+
                World.Construction.SiteSnapshots.Sum(row=>row.Delivered.Count(item));
            internal void AssertCosts(params BuildSpecification[] completed)
            {foreach(string item in Items)Assert.That(Owned(item),Is.EqualTo(Initial[item]-completed.Sum(spec=>spec.Quantity(item))),item);}
            internal void AssertDoor(CellBoundary expected)
            {
                Assert.That(Boundary.Profile.Equals(expected.Profile),Is.True);
                Assert.That(Boundary.RequiredAccess,Is.EqualTo(expected.RequiredAccess));
                Assert.That(Boundary.Admission.Equals(expected.Admission),Is.True);
                Assert.That(Boundary.ConnectsServices,Is.True);
                Assert.That(Health.DefinitionId,Is.EqualTo(Definition.Id));
                Assert.That(Health.Broken,Is.False);
            }
            internal int Records(string detail)=>World.Residents.GetRecentActivity(Actor)
                .Where(row=>row.Description.Contains(detail+Definition.DisplayName)).Sum(row=>row.Count);
        }
    }
}
