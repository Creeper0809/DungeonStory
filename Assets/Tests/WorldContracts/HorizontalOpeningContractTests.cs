using System;
using DungeonStory.World.Environment;
using DungeonStory.World.Navigation;
using DungeonStory.World.Spatial;
using NUnit.Framework;
namespace DungeonStory.Tests.WorldContracts
{
    public static class HorizontalOpeningContractTests
    {
        private static readonly BoundaryCoord Hatch=new(3,3,BoundaryAxis.Horizontal);
        private static readonly BoundaryTransmission Closed=new(true,false,false,.01,0);
        private static readonly BoundaryTransmission Open=new(false,true,true,.2,.5f);
        private static BoundaryProfile Profile()=>new("test:hatch",BoundaryKind.ClosedDoor,2,Closed,Open,axis:BoundaryAxis.Horizontal);
        private static WorldGridSimulation World()=>new(8,8,new CellData(TerrainKind.Ground,CellArea.Interior),Array.Empty<GasDefinition>());
        [Test]
        public static void OpenRemovesSupportAndOccupiedClosingKeepsTheOpening()
        {
            var world=World();var foot=new CellCoord(3,3);var policy=new TraversalPolicy();
            Assert.That(world.TryChangeBoundaries(new[]{new BoundaryEdit(Hatch,new CellBoundary(BoundaryKind.ClosedDoor,profile:Profile()))},out _,out var failure),Is.True,failure.ToString());
            Assert.That(world.Navigation.CanOccupy(foot,policy),Is.True);
            long revision=world.Navigation.GetTraversalRevision(policy);
            Assert.That(world.TrySetBoundaryOpen(Hatch,true,_=>false,out _,out failure),Is.True,failure.ToString());
            Assert.That(world.Navigation.GetTraversalRevision(policy),Is.Not.EqualTo(revision));
            Assert.That(world.Navigation.CanOccupy(foot,policy),Is.False);
            Assert.That(world.TrySetBoundaryOpen(Hatch,false,_=>true,out _,out failure),Is.False);
            Assert.That(failure,Is.EqualTo(GridFailure.Occupied));
            Assert.That(world.Grid.GetBoundary(Hatch).Kind,Is.EqualTo(BoundaryKind.OpenDoor));
            Assert.That(world.TrySetBoundaryOpen(Hatch,false,_=>false,out _,out failure),Is.True,failure.ToString());
            Assert.That(world.Navigation.CanOccupy(foot,policy),Is.True);
        }
        [Test]
        public static void HorizontalProfileRecreationPreservesOpenStateAndVerticalDoorsRemainVertical()
        {
            var cells=new CellData[64];Array.Fill(cells,new CellData(TerrainKind.Ground,CellArea.Interior));
            var restored=new WorldGridSimulation(8,8,cells,new[]{new BoundaryEdit(Hatch,new CellBoundary(BoundaryKind.OpenDoor,profile:Profile()))},
                Array.Empty<PlacementRequest>(),Array.Empty<GasDefinition>());
            Assert.That(restored.Grid.GetBoundary(Hatch).Profile.Axis,Is.EqualTo(BoundaryAxis.Horizontal));
            Assert.That(restored.Grid.GetBoundary(Hatch).SupportsAttachment,Is.False);
            var vertical=new BoundaryCoord(4,0,BoundaryAxis.Vertical);
            Assert.That(restored.TryChangeBoundaries(new[]{new BoundaryEdit(vertical,new CellBoundary(BoundaryKind.ClosedDoor))},out _,out _),Is.True);
            Assert.That(restored.TrySetBoundaryOpen(vertical,true,_=>false,out _,out _),Is.True);
            Assert.That(restored.Grid.GetBoundary(vertical).SupportsAttachment,Is.False);
            Assert.That(restored.Grid.GetBoundary(vertical).Profile.Axis,Is.EqualTo(BoundaryAxis.Vertical));
        }
        [Test]
        public static void NaturalTerrainCannotBeHiddenByAnOpening()
        {
            var cells=new CellData[64];Array.Fill(cells,new CellData(TerrainKind.Ground,CellArea.Interior));
            cells[2*8+3]=new CellData(TerrainKind.Ground,CellArea.Blocked);
            var world=new WorldGridSimulation(8,8,cells,Array.Empty<BoundaryEdit>(),Array.Empty<PlacementRequest>(),Array.Empty<GasDefinition>());
            Assert.That(world.TryChangeBoundaries(new[]{new BoundaryEdit(Hatch,new CellBoundary(BoundaryKind.ClosedDoor,profile:Profile()))},out _,out var failure),Is.False);
            Assert.That(failure,Is.EqualTo(GridFailure.NotBuildable));
        }
    }
}
