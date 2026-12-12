using System;
using System.Collections.Generic;
using System.Linq;
using DungeonStory.World.Construction;
using DungeonStory.World.Industry;
using DungeonStory.World.Inventory;
using DungeonStory.World.Navigation;
using DungeonStory.World.Residents;
using DungeonStory.World.Spatial;
using NUnit.Framework;

namespace DungeonStory.Tests.WorldContracts
{
    public sealed class ReviewNewbornRollbackTests
    {
        [Test]
        public void DeclinedEnrollmentRetiresOnlyTheNewBagAndAllowsTheSameChildToRetry()
        {
            var fixture = new Fixture();
            var workers = fixture.Crew.Construction.Workforce;
            Assert.That(workers.TryAdd("parent", new CellCoord(1, 0), 4), Is.True);
            Assert.That(fixture.Actors.TrySpawn("child", new CellCoord(1, 0), null, out _), Is.True);
            string parentBag = IndividualContainerKey.Character("parent");
            string childBag = IndividualContainerKey.Character("child");
            Assert.That(fixture.Items.HasContainer(parentBag), Is.True);
            int welcomed = 0;
            Assert.That(fixture.Crew.TryRegisterNewborn("child", "parent", () => { welcomed++; return false; }), Is.False);
            Assert.That(welcomed, Is.EqualTo(1));
            Assert.That(workers.TryReadWorker("child", out _), Is.False);
            Assert.That(fixture.Items.HasContainer(childBag), Is.False);
            Assert.That(fixture.Items.HasContainer(parentBag), Is.True);
            Assert.That(workers.WorkerSnapshots.Select(worker => worker.Id), Is.EquivalentTo(new[] { "parent" }));
            Assert.That(fixture.Crew.TryRegisterNewborn("child", "parent", () => { welcomed++; return true; }), Is.True);
            Assert.That(welcomed, Is.EqualTo(2));
            Assert.That(fixture.Items.HasContainer(childBag), Is.True);
            Assert.That(fixture.Items.HasContainer(parentBag), Is.True);
            Assert.That(workers.WorkerSnapshots.Select(worker => worker.Id), Is.EquivalentTo(new[] { "parent", "child" }));
        }

        [Test]
        public void MissingParentRejectsBeforeWelcomeAndCreatesNoChildContainer()
        {
            var fixture = new Fixture();
            Assert.That(fixture.Actors.TrySpawn("child", new CellCoord(1, 0), null, out _), Is.True);
            bool called = false;
            Assert.That(fixture.Crew.TryRegisterNewborn("child", "missing", () => { called = true; return true; }), Is.False);
            Assert.That(called, Is.False);
            Assert.That(fixture.Crew.Construction.Workforce.TryReadWorker("child", out _), Is.False);
            Assert.That(fixture.Items.HasContainer(IndividualContainerKey.Character("child")), Is.False);
        }

        private sealed class Fixture : IConstructionSpace, IFacilityWorld, IActorTravelWorld
        {
            private readonly WorldGridSimulation space = new(12, 1, new CellData(TerrainKind.Ground, CellArea.Interior),
                ContractFacilityContent.CompileGases());
            private readonly FacilitySimulation facilities;
            internal readonly ItemInstances Items = new(_ => false);
            internal readonly ActorPopulation Actors = new();
            internal readonly WorkforceSimulation Crew;

            internal Fixture()
            {
                facilities = new FacilitySimulation(this, _ => false, (_, _, _) => false);
                Crew = new WorkforceSimulation(this, facilities, this, Actors, Items);
            }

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
