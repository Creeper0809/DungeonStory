using DungeonStory.World.Navigation;
using DungeonStory.World.Spatial;
using NUnit.Framework;

namespace DungeonStory.Tests.WorldContracts
{
    public sealed class TraversalCellAccessContractTests
    {
        private sealed class Access : ITraversalCellAccess
        {
            public long Revision { get; private set; }
            private bool open;
            public void Open() { open = true; Revision++; }
            public bool Allows(string residentId, CellCoord cell, TraversalAccessScope scope) =>
                scope != TraversalAccessScope.GeneralWork || open || cell.X != 2;
        }
        [Test]
        public void IntermediateCellRestrictionRevisionAndSurveyRemainSeparate()
        {
            var world = new WorldGridSimulation(5, 1, new CellData(TerrainKind.Ground, CellArea.Interior),
                ContractFacilityContent.CompileGases());
            var access = new Access(); world.Navigation.BindCellAccess(access);
            var visitor = new TraversalPolicy(); var resident = visitor.ForResident("resident");
            var from = new CellCoord(0, 0); var to = new CellCoord(4, 0);
            Assert.That(world.Navigation.FindPath(from, to, resident).Status, Is.EqualTo(PathStatus.Unreachable));
            Assert.That(world.Navigation.FindPath(from, to, visitor).Status, Is.EqualTo(PathStatus.Success));
            var survey = resident.WithCellAccess(TraversalAccessScope.Survey);
            var route = world.Navigation.FindPathAvoiding(from, to, survey, _ => true);
            Assert.That(route.Status, Is.EqualTo(PathStatus.Success));
            Assert.That(world.Navigation.FindPathAvoiding(from, to, survey, c => c.X != 2).Status, Is.EqualTo(PathStatus.Unreachable));
            var egressMap = world.Navigation.MapRoutes(new CellCoord(2, 0), resident, towardAnchor: false);
            Assert.That(egressMap.TryGetCost(new CellCoord(2, 0), out _), Is.False);
            Assert.That(egressMap.PathToOrFrom(from).Status, Is.EqualTo(PathStatus.Success));
            Assert.That(resident.CellAccessScope, Is.EqualTo(TraversalAccessScope.GeneralWork));
            Assert.That(survey.ForMobility(0).CellAccessScope, Is.EqualTo(TraversalAccessScope.Survey));
            Assert.That(world.Navigation.FindPath(new CellCoord(2, 0), from, resident).Status, Is.EqualTo(PathStatus.Success));
            access.Open();
            Assert.That(world.Navigation.IsPathCurrent(route, survey), Is.False);
            Assert.That(world.Navigation.FindPath(from, to, resident).Status, Is.EqualTo(PathStatus.Success));
        }
        private sealed class IslandAccess : ITraversalCellAccess
        {
            public long Revision { get; private set; }
            private int unknown = -1;
            public void Hide(int x) { unknown = x; Revision++; }
            public bool Allows(string residentId, CellCoord cell, TraversalAccessScope scope) =>
                scope == TraversalAccessScope.GeneralWork ? cell.X == 2 || cell.X == 6 : cell.X != unknown;
        }
        private static WorldGridSimulation IslandWorld(IslandAccess access)
        {
            var world = new WorldGridSimulation(7, 1, new CellData(TerrainKind.Ground, CellArea.Interior),
                ContractFacilityContent.CompileGases());
            world.Navigation.BindCellAccess(access);
            return world;
        }
        [Test]
        public void CareReturnCrossesAllowedIslandAndRetainsGeneralWorkRestrictions()
        {
            var world = IslandWorld(new IslandAccess());
            var work = new TraversalPolicy().ForResident("resident");
            var care = work.WithCellAccess(TraversalAccessScope.CareReturn);
            var origin = new CellCoord(0, 0); var home = new CellCoord(6, 0);
            Assert.That(world.Navigation.FindPath(origin, home, work).Status, Is.EqualTo(PathStatus.Unreachable));
            var route = world.Navigation.FindPath(origin, home, care);
            Assert.That(route.Status, Is.EqualTo(PathStatus.Success));
            foreach (var step in route.Steps) Assert.That(world.Navigation.IsStepCurrent(step, care), Is.True);
            Assert.That(world.Navigation.IsStepCurrent(route.Steps[2], work), Is.False);
            Assert.That(world.Navigation.MapRoutes(origin, care, towardAnchor: false).PathToOrFrom(home).Status,
                Is.EqualTo(PathStatus.Success));
            Assert.That(work.CellAccessScope, Is.EqualTo(TraversalAccessScope.GeneralWork));
            Assert.That(care.ForMobility(0).CellAccessScope, Is.EqualTo(TraversalAccessScope.CareReturn));
        }
        [Test]
        public void CareReturnRejectsUnknownIntermediateCellAndInvalidatesExistingRoute()
        {
            var access = new IslandAccess(); var world = IslandWorld(access);
            var care = new TraversalPolicy().ForResident("resident").WithCellAccess(TraversalAccessScope.CareReturn);
            var origin = new CellCoord(0, 0); var home = new CellCoord(6, 0);
            var route = world.Navigation.FindPath(origin, home, care);
            access.Hide(4);
            Assert.That(world.Navigation.IsPathCurrent(route, care), Is.False);
            Assert.That(world.Navigation.IsStepCurrent(route.Steps[3], care), Is.False);
            Assert.That(world.Navigation.FindPath(origin, home, care).Status, Is.EqualTo(PathStatus.Unreachable));
        }
        [Test]
        public void CareReturnCannotSelectOrInteractWithWorkDisallowedDestination()
        {
            var world = IslandWorld(new IslandAccess());
            var care = new TraversalPolicy().ForResident("resident").WithCellAccess(TraversalAccessScope.CareReturn);
            var origin = new CellCoord(0, 0); var forbidden = new CellCoord(3, 0);
            Assert.That(world.Navigation.FindPath(origin, forbidden, care).Status, Is.EqualTo(PathStatus.Blocked));
            Assert.That(world.Navigation.CanInteractAcross(new CellCoord(2, 0), forbidden, care), Is.False);
            Assert.That(world.Navigation.TryFindNearestPosition(origin, care, cell => cell == forbidden, out _), Is.False);
            var map = world.Navigation.MapRoutes(origin, care, towardAnchor: false);
            Assert.That(map.TryGetCost(forbidden, out _), Is.False);
            Assert.That(world.Navigation.FindReachableCosts(origin, care).Costs.ContainsKey(forbidden), Is.False);
        }
    }
}
