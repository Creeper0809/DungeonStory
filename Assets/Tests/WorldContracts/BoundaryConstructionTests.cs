using System;
using System.Collections.Generic;
using System.Linq;
using DungeonStory.World.Construction;
using DungeonStory.World.Industry;
using DungeonStory.World.Navigation;
using DungeonStory.World.Persistence;
using DungeonStory.World.Residents;
using DungeonStory.World.Spatial;
using NUnit.Framework;

namespace DungeonStory.Tests.WorldContracts
{
    public static class BoundaryConstructionTests
    {
        private static readonly BoundaryCoord Edge = new(6, 0, BoundaryAxis.Vertical);
        private static readonly BoundaryEdit Wall = new(Edge, new CellBoundary(BoundaryKind.Wall));

        public static void Verify()
        {
            PlanningReservesEdgeWithoutChangingSpaceOrSpendingStock();
            WorkerDeliversAndBuildsBeforeBoundaryCommits();
            CancellationReturnsDeliveredMaterialWithoutBuilding();
        }

        [Test]
        public static void PlanningReservesEdgeWithoutChangingSpaceOrSpendingStock()
        {
            var f = new Fixture();
            Assert.That(f.Build.TryPlanBoundaries(new[] { Wall, Wall }, out _), Is.False);
            Assert.That(f.Build.SiteSnapshots, Is.Empty);
            Assert.That(f.Build.TryPlanBoundaries(new[] { Wall }, out var error), Is.True, error);
            Assert.That(f.ReadBoundary(Edge).Kind, Is.EqualTo(BoundaryKind.Open));
            Assert.That(f.Owned(), Is.EqualTo(2));
            Assert.That(f.Build.SupplySnapshots.Single().Inventory.Available("stone"), Is.EqualTo(2));
            Assert.That(f.Build.TryGetBoundarySite(Edge, out var id), Is.True);
            Assert.That(f.Build.SiteSnapshots.Single().Boundary, Is.EqualTo(Edge));
            Assert.That(f.Build.TryPlanBoundaries(new[] { Wall }, out _), Is.False);
            Assert.That(f.Build.SiteSnapshots.Single().Id, Is.EqualTo(id));
        }

        [Test]
        public static void WorkerDeliversAndBuildsBeforeBoundaryCommits()
        {
            var f = new Fixture();
            Assert.That(f.Build.TryPlanBoundaries(new[] { Wall }, out var error), Is.True, error);
            f.Until(() => f.Build.SiteSnapshots.Any(s => s.Delivered.Count("stone") == 2));
            Assert.That(f.ReadBoundary(Edge).Kind, Is.EqualTo(BoundaryKind.Open));
            f.Until(() => f.ReadBoundary(Edge).Kind == BoundaryKind.Wall);
            Assert.That(f.Owned(), Is.Zero);
            Assert.That(f.Build.TryGetBoundarySite(Edge, out _), Is.False);
            Assert.That(f.Build.SiteSnapshots, Is.Empty);
        }

        [Test]
        public static void CancellationReturnsDeliveredMaterialWithoutBuilding()
        {
            var f = new Fixture();
            Assert.That(f.Build.TryPlanBoundaries(new[] { Wall }, out var error), Is.True, error);
            Assert.That(f.Build.TryGetBoundarySite(Edge, out var id), Is.True);
            f.Until(() => f.Build.SiteSnapshots.Any(s => s.Delivered.Count("stone") > 0));
            Assert.That(f.Build.SiteSnapshots.Single().Consumed("stone"), Is.Zero);
            Assert.That(f.Build.TryCancel(id, out error), Is.True, error);
            f.Until(() => f.Build.SiteSnapshots.Count == 0);
            Assert.That(f.ReadBoundary(Edge).Kind, Is.EqualTo(BoundaryKind.Open));
            Assert.That(f.Owned(), Is.EqualTo(2));
            Assert.That(f.Build.TryGetBoundarySite(Edge, out _), Is.False);
            Assert.That(f.Build.TryPlanBoundaries(new[] { Wall }, out error), Is.True, error);
        }

        private sealed class Fixture : IConstructionSpace, IBoundaryConstructionSpace, IFacilityWorld, IActorTravelWorld
        {
            private readonly WorldGridSimulation space = new(12, 1, new CellData(TerrainKind.Ground, CellArea.Interior),
                ContractFacilityContent.CompileGases());
            private readonly FacilitySimulation facilities;
            private readonly WorkforceSimulation crew;
            internal ConstructionSystem Build => crew.Construction;
            internal Fixture()
            {
                facilities = new FacilitySimulation(this, _ => false, (_, _, _) => false);
                Assert.That(facilities.TryRegisterItem("stone", Array.Empty<string>(), 1000, false), Is.True);
                crew = new WorkforceSimulation(this, facilities, this, new ActorPopulation());
                crew.RegisterBoundaryConstruction(new BoundaryConstructionDefinition("boundary:test-wall", "검사 벽", BoundaryKind.Wall,
                    new BuildSpecification(20, new[] { new ConstructionMaterial("stone", 2) })));
                Assert.That(Build.TryAddSupply("store", new CellCoord(1, 0), 20, out var error), Is.True, error);
                Assert.That(Build.TryDepositSupply("store", "stone", 2), Is.True);
                Assert.That(Build.Workforce.TryAdd("builder", new CellCoord(0, 0), 4), Is.True);
            }
            internal void Until(Func<bool> condition)
            {
                for (int i = 0; i < 1000 && !condition(); i++) crew.Advance(.1);
                Assert.That(condition(), Is.True, "Boundary construction must progress through delivery and work.");
            }
            internal int Owned() => Build.SupplySnapshots.Sum(s => s.Inventory.Count("stone")) +
                Build.Workforce.WorkerSnapshots.Sum(w => w.Bag.Count("stone")) +
                Build.Ground.PileSnapshots.Sum(p => p.Inventory.Count("stone")) +
                Build.SiteSnapshots.Sum(s => s.Delivered.Count("stone"));
            public bool ContainsBoundary(BoundaryCoord edge) => edge.Axis == BoundaryAxis.Vertical
                ? edge.X >= 0 && edge.X <= 12 && edge.Y == 0
                : edge.X >= 0 && edge.X < 12 && edge.Y >= 0 && edge.Y <= 1;
            public CellBoundary ReadBoundary(BoundaryCoord edge) => space.Grid.GetBoundary(edge);
            public CellCoord SiteCell(BoundaryCoord edge) => new(Math.Min(edge.X, 11), Math.Min(edge.Y, 0));
            public bool CanChangeBoundaries(IReadOnlyList<BoundaryEdit> edits, out GridFailure failure) => space.Grid.CanChangeBoundaries(edits, out failure);
            public bool TryChangeBoundary(BoundaryCoord edge, CellBoundary boundary, out GridFailure failure) =>
                space.TryChangeBoundaries(new[] { new BoundaryEdit(edge, boundary) }, out _, out failure);
            public int CellCount => space.Grid.CellCount;
            public long GridRevision => space.Grid.Revision;
            public long EnvironmentRevision => space.Environment.Revision;
            public NavigationService Navigation => space.Navigation;
            public double WorkStepRemainder => 0;
            public double SimulatedWorkSeconds => 0;
            public bool Contains(CellCoord cell) => space.Grid.Contains(cell);
            public CellBoundary GetBoundary(BoundaryCoord edge) => space.Grid.GetBoundary(edge);
            public IReadOnlyList<PlacementRecord> GetPlacements(CellCoord cell) => space.Grid.GetPlacements(cell);
            public bool SupportsTraversal(TraversalPolicy policy) => policy.CanBind(space.Environment, out _);
            public bool TryReadApproach(string id, out WorkplaceApproach target) => facilities.TryReadApproach(id, out target);
            public bool IsCurrent(WorkplaceApproach target) => facilities.IsCurrent(target);
            public bool IsInSameRoom(CellCoord station, CellCoord stand) => Contains(station) && Contains(stand);
            public bool TryOpenDoor(BoundaryCoord edge) => false;
            public bool IsInterior(CellCoord cell) => Contains(cell);
            public bool HasBuildConnection(FacilityNetworkLayout definition, CellCoord cell, int rotation, PortMedium medium) => false;
            public bool CanIntroduceItem(string item, bool individual) => true;
            public bool HasEnvironmentChannel(string channel) => space.Environment.TryGetChannel(channel, out _);
            public bool CanPlace(PlacementRequest request, out GridFailure failure, bool allowResourceClearance = false) => space.Grid.CanPlace(request, out failure);
            public bool TryPlaceFootprint(PlacementRequest request, out GridChange change, out GridFailure failure, bool allowResourceClearance = false) => space.TryPlace(request, out change, out failure);
            public bool TryPlaceStockpile(string id, CellCoord cell, out GridChange change, out GridFailure failure) =>
                space.TryPlace(new PlacementRequest(id, cell, ConstructionSystem.StockpileShape), out change, out failure);
            public bool RemoveRegisteredPlacement(string id, out GridChange change, out GridFailure failure) => space.TryRemove(id, out change, out failure);
            public void Publish(GridChange change) { }
        }
    }
}
