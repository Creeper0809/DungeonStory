using System;
using System.Collections.Generic;
using DungeonStory.World.Environment;
using DungeonStory.World.Navigation;
using DungeonStory.World.Spatial;
using NUnit.Framework;
namespace DungeonStory.Tests.WorldContracts
{
    public static class SiegeTerrainPassageContractTests
    {
        private sealed class Excavation : ITerrainPassagePlan
        {
            internal readonly HashSet<CellCoord> Allowed=new();
            public bool TryRead(CellCoord cell,out CellData opened,out long cost)
            {opened=new CellData(TerrainKind.Ground,CellArea.Interior);cost=100;return Allowed.Contains(cell);}
        }
        [Test]
        public static void AFullHeightTunnelIsOnlyAPreviewAndItsFirstActualWorkAdvancesWithoutWalkingIntoRock()
        {
            var cells=new CellData[8*5];Array.Fill(cells,new CellData(TerrainKind.Ground,CellArea.Interior));var excavation=new Excavation();
            for(int x=2;x<=4;x++)for(int y=0;y<2;y++){cells[y*8+x]=new CellData(TerrainKind.Ground,CellArea.Blocked);excavation.Allowed.Add(new CellCoord(x,y));}
            var world=new WorldGridSimulation(8,5,cells,Array.Empty<BoundaryEdit>(),Array.Empty<PlacementRequest>(),Array.Empty<GasDefinition>());var policy=new TraversalPolicy();
            Assert.That(world.Navigation.FindPath(new CellCoord(0,0),new CellCoord(6,0),policy).Status,Is.Not.EqualTo(PathStatus.Success));
            Assert.That(world.Navigation.TryPlanTerrainPassage(new CellCoord(0,0),new CellCoord(6,0),policy,excavation,out var route),Is.True);
            Assert.That(route.Obstacle,Is.EqualTo(new CellCoord(2,0)));Assert.That(route.WorkCells.Count,Is.EqualTo(6));Assert.That(route.TotalCost,Is.EqualTo(1200));
            Assert.That(world.Grid.TryGetCell(route.Obstacle,out var rock)&&rock.Area==CellArea.Blocked,Is.True);
            foreach(var step in route.Approach.Steps)Assert.That(world.Navigation.IsStepCurrent(step,policy),Is.True);
            Assert.That(world.TryExcavate(route.Obstacle,out _,out _),Is.True);
            Assert.That(world.Navigation.TryPlanTerrainPassage(new CellCoord(0,0),new CellCoord(6,0),policy,excavation,out route),Is.True);
            Assert.That(route.Obstacle,Is.EqualTo(new CellCoord(2,1)),"A two-cell body must excavate the torso cell before entering.");
            Assert.That(world.Navigation.FindPath(new CellCoord(0,0),new CellCoord(2,0),policy).Status,Is.Not.EqualTo(PathStatus.Success));
            Assert.That(world.TryExcavate(route.Obstacle,out _,out _),Is.True);
            Assert.That(world.Navigation.FindPath(new CellCoord(0,0),new CellCoord(2,0),policy).Status,Is.EqualTo(PathStatus.Success));
        }
        [Test]
        public static void ALegalEscapeMayFirstDigAwayFromTheDestinationToReachAnExistingClimb()
        {
            var cells=new CellData[8*6];Array.Fill(cells,new CellData(TerrainKind.Ground,CellArea.Interior));var excavation=new Excavation();
            for(int x=1;x<=2;x++)for(int y=0;y<2;y++){cells[y*8+x]=new CellData(TerrainKind.Ground,CellArea.Blocked);excavation.Allowed.Add(new CellCoord(x,y));}
            var edges=new List<BoundaryEdit>();for(int x=0;x<8;x++)edges.Add(new BoundaryEdit(new BoundaryCoord(x,2,BoundaryAxis.Horizontal),new CellBoundary(BoundaryKind.Floor)));
            var world=new WorldGridSimulation(8,6,cells,edges,Array.Empty<PlacementRequest>(),Array.Empty<GasDefinition>());
            Assert.That(world.TryAddTraversalLink(new TraversalLink("existing-exit",new CellCoord(0,0),new CellCoord(0,2),TraversalKind.Stairs,300,openingWidth:1),out _),Is.True);
            var start=new CellCoord(3,0);var destination=new CellCoord(6,2);var policy=new TraversalPolicy();
            Assert.That(world.Navigation.FindPath(start,destination,policy).Status,Is.Not.EqualTo(PathStatus.Success));
            Assert.That(world.Navigation.TryPlanTerrainPassage(start,destination,policy,excavation,out var route),Is.True);
            Assert.That(route.Obstacle,Is.EqualTo(new CellCoord(2,0)));Assert.That(route.Approach.Steps,Is.Empty);
            excavation.Allowed.Remove(new CellCoord(2,1));
            Assert.That(world.Navigation.TryPlanTerrainPassage(start,destination,policy,excavation,out _),Is.False,"A missing required torso excavation must keep the real body blocked.");
        }
    }
}
