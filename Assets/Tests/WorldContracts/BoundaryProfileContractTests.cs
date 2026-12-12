using System;
using System.Collections.Generic;
using System.Linq;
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
    public sealed class BoundaryProfileContractTests
    {
        private const string DefinitionId="boundary:contract-tall-door", Supply="profile-materials";
        private static readonly BoundaryCoord Door=new(10,0,BoundaryAxis.Vertical);
        private static readonly CellCoord Left=new(9,0), Right=new(10,0);
        private static readonly EnvironmentStepInputs Air=new(20,70);
        private static readonly BoundaryTransmission Closed=new(true,false,false,.04,.025f);
        private static readonly BoundaryTransmission Open=new(true,true,true,.2,.55f);

        [Test]
        public void AuthoredOpeningHeightControlsRoutesAndStepsWithoutBypassingUpperDoorsOrCeilings()
        {
            var edge=new BoundaryCoord(2,0,BoundaryAxis.Vertical);
            var from=new CellCoord(1,0);var to=new CellCoord(2,0);
            foreach(int opening in new[]{1,3})
            {
                var world=DividedSpace(4,4,2);
                var profile=new BoundaryProfile("test:opening-"+opening,BoundaryKind.ClosedDoor,opening,Closed,Open);
                Change(world,edge,new CellBoundary(BoundaryKind.OpenDoor,1,profile:profile));
                foreach(int height in new[]{1,2,3})
                {
                    var policy=new TraversalPolicy(access:1,standingHeightCells:height);
                    var path=world.Navigation.FindPath(from,to,policy);
                    bool allowed=height<=opening;
                    Assert.That(path.Status,Is.EqualTo(allowed?PathStatus.Success:PathStatus.Unreachable),$"opening={opening}, body={height}");
                    if(!allowed)continue;
                    Assert.That(path.Steps.Count,Is.EqualTo(1));
                    var step=path.Steps[0];
                    Assert.That(step.From,Is.EqualTo(from));Assert.That(step.To,Is.EqualTo(to));
                    Assert.That(world.Navigation.IsStepCurrent(step,policy),Is.True);
                    Assert.That(world.Navigation.TryGetStepDuration(step,policy,out double duration),Is.True);
                    double elapsed=0,remaining=duration;
                    Assert.That(TraversalProgress.Advance(duration,1,ref elapsed,ref remaining),Is.True);
                    Assert.That(remaining,Is.Zero.Within(1e-9));
                }
                Assert.That(world.Navigation.FindPath(from,to,new TraversalPolicy(standingHeightCells:1)).Status,Is.EqualTo(PathStatus.Unreachable));
            }
            var tall=DividedSpace(4,4,2);
            var tallProfile=new BoundaryProfile("test:tall-opening",BoundaryKind.ClosedDoor,3,Closed,Open);
            Change(tall,edge,new CellBoundary(BoundaryKind.OpenDoor,1,profile:tallProfile));
            var normal=new TraversalPolicy(access:1,standingHeightCells:2);
            var valid=tall.Navigation.FindPath(from,to,normal);
            Assert.That(valid.Status,Is.EqualTo(PathStatus.Success));
            Change(tall,new BoundaryCoord(2,1,BoundaryAxis.Vertical),new CellBoundary(BoundaryKind.ClosedDoor));
            Assert.That(tall.Navigation.FindPath(from,to,normal).Status,Is.EqualTo(PathStatus.Unreachable));
            Assert.That(tall.Navigation.IsStepCurrent(valid.Steps[0],normal),Is.False);
            Change(tall,new BoundaryCoord(2,1,BoundaryAxis.Vertical),new CellBoundary(BoundaryKind.Wall));
            Change(tall,new BoundaryCoord(2,1,BoundaryAxis.Horizontal),new CellBoundary(BoundaryKind.Floor));
            Assert.That(tall.Navigation.FindPath(from,to,normal).Status,Is.EqualTo(PathStatus.Blocked));
            Assert.That(tall.Navigation.FindPath(from,to,new TraversalPolicy(access:1,standingHeightCells:1)).Status,Is.EqualTo(PathStatus.Success));
        }

        [Test]
        public void ChangingPhysicsPublishesItsActualImpactAndRebuildsRoomConnectivity()
        {
            var world=DividedSpace(2,3,1);
            var from=new CellCoord(0,0);var to=new CellCoord(1,0);
            var edge=new BoundaryCoord(1,0,BoundaryAxis.Vertical);
            var sealedProfile=new BoundaryProfile("test:sealed",BoundaryKind.Wall,0,new(true,false,false,.01,0),new(true,false,false,.01,0));
            var permeableProfile=new BoundaryProfile("test:permeable",BoundaryKind.Wall,0,new(false,true,true,.5,.8f),new(false,true,true,.5,.8f));
            Change(world,edge,new CellBoundary(BoundaryKind.Wall,profile:sealedProfile));
            Assert.That(world.Rooms.AreInSameRoom(from,to),Is.False);
            Assert.That(world.TryChangeBoundaries(new[]{new BoundaryEdit(edge,new CellBoundary(BoundaryKind.Wall,profile:permeableProfile))},out var change,out var failure),Is.True,failure.ToString());
            Assert.That(change.Impact,Is.EqualTo(BoundaryImpact.All));
            Assert.That(world.Rooms.AreInSameRoom(from,to),Is.True);
            Assert.That(world.Grid.GetBoundary(edge).TransmitsLiquid,Is.True);

            var doorProfile=new BoundaryProfile("test:transport-door",BoundaryKind.ClosedDoor,3,Closed,Open);
            Change(world,edge,new CellBoundary(BoundaryKind.ClosedDoor,profile:doorProfile));
            Assert.That(world.Rooms.AreInSameRoom(from,to),Is.False);
            Assert.That(world.TryChangeBoundaries(new[]{new BoundaryEdit(edge,world.Grid.GetBoundary(edge).WithDoorOpen(true))},out change,out failure),Is.True,failure.ToString());
            Assert.That(change.Impact,Is.EqualTo(BoundaryImpact.Heat|BoundaryImpact.Air|BoundaryImpact.Light|BoundaryImpact.Liquid));
            Assert.That(world.Rooms.AreInSameRoom(from,to),Is.False,"Opening transports air, heat, light and liquid while this profile retains room separation.");
            Assert.That(world.Grid.GetBoundary(edge).Profile,Is.SameAs(doorProfile));
        }

        [Test]
        public void ResidentBuildsTheTypedTallDoorAcrossJsonAndOpeningAndAdmissionPreserveItsProfile()
        {
            using var authored=new AuthoredDoor();
            var world=authored.CreateWorld();
            var definition=Blueprint(world);
            Assert.That(definition.Profile.OpeningHeight,Is.EqualTo(3));
            Assert.That(definition.Profile.Closed.LightTransmission,Is.EqualTo(.6f));
            var required=definition.Construction.Items.ToDictionary(item=>item,item=>definition.Construction.Quantity(item));
            Assert.That(world.Construction.TryPlanBoundaries(definition.Id,new[]{new BoundaryEdit(Door,new CellBoundary(BoundaryKind.ClosedDoor))},out var reason),Is.True,reason);
            Until(world,()=>world.Construction.SiteSnapshots.Any(site=>required.Keys.Any(item=>site.Delivered.Count(item)>0)));
            var save=ResidentNeedTests.Save(world);
            Assert.That(save.construction.sites.Single().boundary.after.profileId,Is.EqualTo(DefinitionId));
            Assert.That(save.construction.sites.Single().boundary.before.profileId,Is.Null.Or.Empty);
            Assert.That(world.Grid.GetBoundary(Door).Kind,Is.EqualTo(BoundaryKind.Open));
            world=Restore(save,world);
            Until(world,()=>world.Grid.GetBoundary(Door).Kind==BoundaryKind.ClosedDoor);
            Assert.That(world.Construction.SiteSnapshots,Is.Empty);
            foreach(var item in required)Assert.That(Owned(world,item.Key),Is.Zero,"Only the authored construction materials are consumed.");
            AssertProfile(world,definition.Profile);
            Assert.That(world.Residents.GetRecentActivity(ResidentNeedTests.Person)
                .Where(row=>row.Description.Contains(definition.DisplayName)).Sum(row=>row.Count),Is.EqualTo(1));
            var admission=new DoorAdmission(DoorAdmissionMode.SelectedResidents,new[]{ResidentNeedTests.Person});
            Assert.That(world.TryChangeBoundary(Door,world.Grid.GetBoundary(Door).WithDoorOpen(true).WithAdmission(admission),out _,out var failure),Is.True,failure.ToString());
            AssertProfile(world,definition.Profile);
            var allowed=new TraversalPolicy().ForResident(ResidentNeedTests.Person);
            Assert.That(world.Navigation.FindPath(Left,Right,allowed).Status,Is.EqualTo(PathStatus.Success));
            Assert.That(world.Navigation.FindPath(Left,Right,new TraversalPolicy()).Status,Is.EqualTo(PathStatus.Unreachable));
            save=ResidentNeedTests.Save(world);
            Assert.That(save.boundaryProfiles.Single(row=>row.x==Door.X && row.y==Door.Y && row.axis==(int)Door.Axis).definition,Is.EqualTo(DefinitionId));
            world=Restore(save,world);
            AssertProfile(world,definition.Profile);
            Assert.That(world.Grid.GetBoundary(Door).Kind,Is.EqualTo(BoundaryKind.OpenDoor));
            Assert.That(world.Grid.GetBoundary(Door).Admission.Equals(admission),Is.True);
            Assert.That(world.TryChangeBoundary(Door,world.Grid.GetBoundary(Door).WithDoorOpen(false),out _,out failure),Is.True,failure.ToString());
            world=Restore(ResidentNeedTests.Save(world),world);
            AssertProfile(world,definition.Profile);
            Assert.That(world.Grid.GetBoundary(Door).Kind,Is.EqualTo(BoundaryKind.ClosedDoor));
            Assert.That(world.Grid.GetBoundary(Door).Admission.Equals(admission),Is.True);
            authored.AssertSourceUnchanged();
        }

        [Test]
        public void UnknownAndMismatchedSavedProfilesRejectWithoutChangingTheLiveBoundaryOrMaterials()
        {
            using var authored=new AuthoredDoor();
            var world=authored.CreateWorld();
            var definition=Blueprint(world);
            Assert.That(world.TryChangeBoundary(Door,new CellBoundary(BoundaryKind.ClosedDoor,profile:definition.Profile),out _,out var failure),Is.True,failure.ToString());
            var boundary=world.Grid.GetBoundary(Door);
            var owned=definition.Construction.Items.ToDictionary(item=>item,item=>Owned(world,item));
            var save=ResidentNeedTests.Save(world);
            save.boundaryProfiles.Single(row=>row.x==Door.X && row.y==Door.Y && row.axis==(int)Door.Axis).definition="boundary:missing-profile";
            Reject(save,world);
            save=ResidentNeedTests.Save(world);
            save.boundaryProfiles.Single(row=>row.x==Door.X && row.y==Door.Y && row.axis==(int)Door.Axis).definition=
                world.Construction.BoundaryDefinitions.First(row=>row.Kind==BoundaryKind.Wall).Id;
            Reject(save,world);
            Assert.That(world.Grid.GetBoundary(Door).Equals(boundary),Is.True);

            var second=new BoundaryCoord(12,0,BoundaryAxis.Vertical);
            Assert.That(world.Construction.TryPlanBoundaries(definition.Id,new[]{new BoundaryEdit(second,new CellBoundary(BoundaryKind.ClosedDoor))},out var reason),Is.True,reason);
            save=ResidentNeedTests.Save(world);
            save.construction.sites.Single().boundary.after.profileId=world.Construction.BoundaryDefinitions
                .First(row=>row.Kind==BoundaryKind.ClosedDoor && !row.ConnectsServices && row.Id!=definition.Id).Id;
            Reject(save,world);
            Assert.That(world.Construction.SiteSnapshots.Count,Is.EqualTo(1));
            Assert.That(world.Grid.GetBoundary(second).Kind,Is.EqualTo(BoundaryKind.Open));
            Assert.That(world.Grid.GetBoundary(Door).Equals(boundary),Is.True);
            foreach(var item in owned)Assert.That(Owned(world,item.Key),Is.EqualTo(item.Value));
            authored.AssertSourceUnchanged();
        }

        private static WorldGridSimulation DividedSpace(int width,int height,int divider)
        {
            var edits=new List<BoundaryEdit>();
            for(int y=0;y<height;y++)foreach(int x in new[]{0,divider,width})
                edits.Add(new BoundaryEdit(new BoundaryCoord(x,y,BoundaryAxis.Vertical),new CellBoundary(BoundaryKind.Wall)));
            for(int x=0;x<width;x++)
            {
                edits.Add(new BoundaryEdit(new BoundaryCoord(x,0,BoundaryAxis.Horizontal),new CellBoundary(BoundaryKind.Floor)));
                edits.Add(new BoundaryEdit(new BoundaryCoord(x,height,BoundaryAxis.Horizontal),new CellBoundary(BoundaryKind.Roof)));
            }
            return new WorldGridSimulation(width,height,Enumerable.Repeat(new CellData(TerrainKind.Ground,CellArea.Interior),width*height).ToArray(),
                edits,Array.Empty<PlacementRequest>(),ContractFacilityContent.CompileGases());
        }
        private static void Change(WorldGridSimulation world,BoundaryCoord edge,CellBoundary value)
        {Assert.That(world.TryChangeBoundaries(new[]{new BoundaryEdit(edge,value)},out _,out var failure),Is.True,failure.ToString());}
        private static BoundaryConstructionDefinition Blueprint(GridWorld world)=>world.Construction.BoundaryDefinitions.Single(row=>row.Id==DefinitionId);
        private static void AssertProfile(GridWorld world,BoundaryProfile expected)
        {
            var boundary=world.Grid.GetBoundary(Door);
            Assert.That(boundary.Profile.Equals(expected),Is.True);
            Assert.That(boundary.Profile.Id,Is.EqualTo(DefinitionId));
            Assert.That(boundary.OpeningHeight,Is.EqualTo(3));
            Assert.That(boundary.Profile.Closed.LightTransmission,Is.EqualTo(.6f));
            Assert.That(boundary.Profile.Open.LightTransmission,Is.EqualTo(.85f));
        }
        private static GridWorld Restore(GridWorldSaveData save,GridWorld original)
        {Assert.That(GridWorldPersistence.TryRestoreForSceneReload(save,original,out var world,out var reason),Is.True,reason);return world;}
        private static void Reject(GridWorldSaveData save,GridWorld original)
        {
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(save,original,out var rejected,out var reason),Is.False);
            Assert.That(rejected,Is.Null);Assert.That(reason,Is.Not.Null.And.Not.Empty);
        }
        private static int Owned(GridWorld world,string item)=>world.Construction.SupplySnapshots.Sum(row=>row.Inventory.Count(item))+
            world.Construction.Workforce.WorkerSnapshots.Sum(row=>row.Bag.Count(item))+world.Construction.Ground.PileSnapshots.Sum(row=>row.Inventory.Count(item))+
            world.Construction.SiteSnapshots.Sum(row=>row.Delivered.Count(item));
        private static void Until(GridWorld world,Func<bool> finished)
        {
            for(int tick=0;tick<1200 && !finished();tick++)world.Tick(.1,Air);
            Assert.That(finished(),Is.True,"The resident must actually carry the materials and complete the authored boundary construction.");
        }

        private sealed class AuthoredDoor : IDisposable
        {
            private BoundaryConstructionSO source,door;
            private BoundaryPhysicsSO originalPhysics,physics;
            private string sourceJson,physicsJson;
            internal GridWorld CreateWorld()
            {
                var world=ResidentNeedTests.World(settings=>ResidentNeedTests.HoldNeedsAtFraction(settings),content=>{
                    var definitions=content.FindProperty("boundaryConstruction");
                    for(int i=0;i<definitions.arraySize;i++)
                    {
                        var candidate=(BoundaryConstructionSO)definitions.GetArrayElementAtIndex(i).objectReferenceValue;
                        using var entry=new SerializedObject(candidate);
                        if(entry.FindProperty("kind").intValue!=(int)BoundaryKind.ClosedDoor || entry.FindProperty("connectsServices").boolValue)continue;
                        source=candidate;sourceJson=JsonUtility.ToJson(source);
                        originalPhysics=(BoundaryPhysicsSO)entry.FindProperty("physics").objectReferenceValue;
                        Assert.That(originalPhysics,Is.Not.Null,"Migrate the authored boundary physics before these contracts run.");
                        physicsJson=JsonUtility.ToJson(originalPhysics);
                        break;
                    }
                    Assert.That(source,Is.Not.Null);
                    door=Object.Instantiate(source);physics=Object.Instantiate(originalPhysics);
                    using(var edit=new SerializedObject(physics))
                    {
                        edit.FindProperty("doorOpeningHeight").intValue=3;
                        edit.FindProperty("closed").FindPropertyRelative("lightTransmission").floatValue=.6f;
                        edit.FindProperty("open").FindPropertyRelative("lightTransmission").floatValue=.85f;
                        edit.ApplyModifiedPropertiesWithoutUndo();
                    }
                    using(var edit=new SerializedObject(door))
                    {
                        edit.FindProperty("id").stringValue=DefinitionId;
                        edit.FindProperty("displayName").stringValue="검사 높은 문";
                        edit.FindProperty("physics").objectReferenceValue=physics;
                        edit.ApplyModifiedPropertiesWithoutUndo();
                    }
                    int next=definitions.arraySize;definitions.arraySize=next+1;
                    definitions.GetArrayElementAtIndex(next).objectReferenceValue=door;
                },height:4);
                foreach(string kind in ResidentWorkKinds.Supported)
                    Assert.That(world.Residents.TrySetWorkPriority(ResidentNeedTests.Person,kind,
                        kind==ResidentWorkKinds.Construction || kind==ResidentWorkKinds.Hauling?1:0),Is.True);
                Assert.That(world.Construction.TryAddSupply(Supply,new CellCoord(2,0),10000,out var reason),Is.True,reason);
                foreach(string item in Blueprint(world).Construction.Items)
                    Assert.That(world.Construction.TryDepositSupply(Supply,item,Blueprint(world).Construction.Quantity(item)),Is.True);
                // Upper wall segments remain structural seals owned by the foot-level opening.
                for(int y=1;y<world.Grid.Height;y++)
                    Assert.That(world.TryChangeBoundary(new BoundaryCoord(Door.X,y,BoundaryAxis.Vertical),new CellBoundary(BoundaryKind.Wall),out _,out var failure),Is.True,failure.ToString());
                return world;
            }
            internal void AssertSourceUnchanged()
            {
                Assert.That(JsonUtility.ToJson(source),Is.EqualTo(sourceJson));
                Assert.That(JsonUtility.ToJson(originalPhysics),Is.EqualTo(physicsJson));
            }
            public void Dispose(){Object.DestroyImmediate(door);Object.DestroyImmediate(physics);}
        }
    }
}
