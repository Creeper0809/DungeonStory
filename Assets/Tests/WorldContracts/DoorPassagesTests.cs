using System;
using DungeonStory.World.Spatial;
using NUnit.Framework;
namespace DungeonStory.World.Contracts.Tests
{
    public sealed class DoorPassagesTests
    {
        [Test] public void OpenPassageStaysOpenUntilLastTravellerClearsAndThenCloses()
        {
            var world=new WorldGridSimulation(5,3,new CellData(TerrainKind.Ground,CellArea.Interior),DungeonStory.Tests.WorldContracts.ContractFacilityContent.CompileGases());
            var edge=new BoundaryCoord(2,0,BoundaryAxis.Vertical);
            Assert.That(world.TryChangeBoundaries(new[]{new BoundaryEdit(edge,new CellBoundary(BoundaryKind.ClosedDoor))},out _,out _),Is.True);
            DoorPassages doors=null;
            bool Change(BoundaryCoord e,CellBoundary value)
            {
                if(!world.TryChangeBoundaries(new[]{new BoundaryEdit(e,value)},out var change,out _))return false;
                doors?.OnChanged(change);return true;
            }
            doors=new DoorPassages(world.Grid,Change);
            Assert.That(doors.TryOpen(edge),Is.True);
            for(int i=0;i<10;i++){doors.ObserveTraversal(new CellCoord(1,0),new CellCoord(2,0));doors.Advance(.5);}
            Assert.That(world.Grid.GetBoundary(edge).Kind,Is.EqualTo(BoundaryKind.OpenDoor));
            doors.Advance(.6);
            doors.ObserveTraversal(new CellCoord(2,0),new CellCoord(1,0));doors.Advance(.5);
            doors.Advance(.6);
            Assert.That(world.Grid.GetBoundary(edge).Kind,Is.EqualTo(BoundaryKind.OpenDoor));
            doors.Advance(.5);
            Assert.That(world.Grid.GetBoundary(edge).Kind,Is.EqualTo(BoundaryKind.ClosedDoor));
            Assert.That(doors.HasOpenDoors,Is.False);
            Assert.That(doors.TryOpen(new BoundaryCoord(4,0,BoundaryAxis.Vertical)),Is.False);
            Assert.That(doors.TryOpen(edge),Is.True);
            Change(edge,new CellBoundary(BoundaryKind.Wall));doors.Advance(2);
            Assert.That(world.Grid.GetBoundary(edge).Kind,Is.EqualTo(BoundaryKind.Wall));
        }
        [Test] public void CustomerOpensClosedDoorAndDoorClosesAfterArrival()
        {
            var world=DungeonStory.Tests.WorldContracts.CustomerRestContractTests.Create();
            var edge=new BoundaryCoord(4,0,BoundaryAxis.Vertical);
            Assert.That(world.Facilities.TryPlaceForSetup("door-test-bed","bed",new CellCoord(8,0),0,out var error),Is.True,error);
            Assert.That(world.TryChangeBoundary(edge,new CellBoundary(BoundaryKind.ClosedDoor),out _,out _),Is.True);
            Assert.That(world.Shops.TryAdmit(new CellCoord(0,0),10,1),Is.True);
            bool opened=false,arrived=false;
            for(int i=0;i<500;i++)
            {
                world.Tick(.1,new DungeonStory.World.Environment.EnvironmentStepInputs(20,70));
                opened|=world.Grid.GetBoundary(edge).Kind==BoundaryKind.OpenDoor;
                if(world.Shops.Customers[0].IsResting){arrived=true;break;}
            }
            Assert.That(opened,Is.True);Assert.That(arrived,Is.True);
            world.Tick(1.2,new DungeonStory.World.Environment.EnvironmentStepInputs(20,70));
            Assert.That(world.Grid.GetBoundary(edge).Kind,Is.EqualTo(BoundaryKind.ClosedDoor));
        }

        [Test] public void RestoredOpenDoorClosesWithoutSavingTransientTimer()
        {
            var edge=new BoundaryCoord(2,0,BoundaryAxis.Vertical);
            var cells=new CellData[15];Array.Fill(cells,new CellData(TerrainKind.Ground,CellArea.Interior));
            var world=new WorldGridSimulation(5,3,cells,new[]{new BoundaryEdit(edge,new CellBoundary(BoundaryKind.OpenDoor))},Array.Empty<PlacementRequest>(),DungeonStory.Tests.WorldContracts.ContractFacilityContent.CompileGases());
            var doors=new DoorPassages(world.Grid,(e,v)=>world.TryChangeBoundaries(new[]{new BoundaryEdit(e,v)},out _,out _));
            doors.Advance(1.1);
            Assert.That(world.Grid.GetBoundary(edge).Kind,Is.EqualTo(BoundaryKind.ClosedDoor));
        }
    }
}
