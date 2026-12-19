using System;
using System.Collections.Generic;
using DungeonStory.World.Exploration;
using DungeonStory.World.Spatial;
using NUnit.Framework;

namespace DungeonStory.Tests.ExplorationContracts
{
    public sealed class LocalExplorationContractTests
    {
        private static Grid Geometry(int width, int height, CellData[] cells, params BoundaryEdit[] edges) =>
            WorldGridSimulation.CreateGeometryQueries(width, height, cells, edges, Array.Empty<DungeonStory.World.Navigation.TraversalLink>()).Grid;
        private static CellData[] OpenCells(int count)
        {
            var cells = new CellData[count];
            for (int i = 0; i < count; i++) cells[i] = new CellData(TerrainKind.Ground, CellArea.Interior);
            return cells;
        }

        [Test]
        public void InitialBuiltAreaIsRememberedForWorkButStaysDarkAndRejectsNaturalTerrainAtomically()
        {
            var cells = new[] { new CellData(TerrainKind.Ground, CellArea.Interior),
                new CellData(TerrainKind.Ground, CellArea.Interior),
                new CellData(TerrainKind.Ground, CellArea.Interior, isNaturalTerrain: true) };
            var map = new LocalExploration(Geometry(3, 1, cells)); map.UseLightingVisibility();
            Assert.Throws<ArgumentException>(() => map.RememberInitialBuiltArea(new[] { new CellCoord(0,0), new CellCoord(2,0) }));
            Assert.That(map.Read(new CellCoord(0,0)), Is.EqualTo(CellKnowledge.Unknown));
            map.RememberInitialBuiltArea(new[] { new CellCoord(0,0), new CellCoord(1,0) });
            map.AllowInitialArea(new[] { new CellCoord(0,0), new CellCoord(1,0) });
            map.UpdateIllumination(new float[3], 1);
            Assert.That(map.Read(new CellCoord(0,0)), Is.EqualTo(CellKnowledge.Remembered));
            Assert.That(map.IsWorkAllowed(new CellCoord(1,0)), Is.True);
            Assert.That(map.Read(new CellCoord(2,0)), Is.EqualTo(CellKnowledge.Unknown));
            Assert.Throws<InvalidOperationException>(() => map.RememberInitialBuiltArea(new[] { new CellCoord(0,0) }));
            var restored = new LocalExploration(Geometry(3, 1, cells)); restored.UseLightingVisibility();
            Assert.That(restored.TryRestore(map.Capture(), out var failure), Is.True, failure);
            Assert.That(restored.Read(new CellCoord(1,0)), Is.EqualTo(CellKnowledge.Remembered));
            Assert.That(restored.IsWorkAllowed(new CellCoord(1,0)), Is.True);
        }

        [Test]
        public void ObservationDiscoversFirstSolidFaceWithoutChangingCombatSight()
        {
            var cells = OpenCells(5);
            cells[2] = new CellData(TerrainKind.Ground, CellArea.Blocked, isNaturalTerrain: true);
            var grid = Geometry(5, 1, cells);
            var source = new CellCoord(1, 0); var wall = new CellCoord(2, 0);
            Assert.That(grid.HasLineOfSight(source, wall), Is.False);
            Assert.That(grid.CanObserveCell(source, wall), Is.True);
            var map = new LocalExploration(grid);
            map.UpdateObserver("a", source, 4);
            Assert.That(map.Read(wall), Is.EqualTo(CellKnowledge.Visible));
            Assert.That(map.Read(new CellCoord(3, 0)), Is.EqualTo(CellKnowledge.Unknown));
        }

        [Test]
        public void ClosedDoorRemembersNearBoundaryWithoutShowingCellBehindIt()
        {
            var edge = new BoundaryCoord(2, 0, BoundaryAxis.Vertical);
            var grid = Geometry(4, 1, OpenCells(4), new BoundaryEdit(edge, new CellBoundary(BoundaryKind.ClosedDoor)));
            var map = new LocalExploration(grid);
            map.UpdateObserver("a", new CellCoord(1, 0), 4);
            Assert.That(map.Read(new CellCoord(2, 0)), Is.EqualTo(CellKnowledge.Unknown));
            Assert.That(map.TryReadRememberedBoundary(edge, out var memory), Is.True);
            Assert.That(memory.Boundary.Kind, Is.EqualTo(BoundaryKind.ClosedDoor));
        }

        [Test]
        public void LitCellsRefreshChangedEdgesAfterGapsAndAfterReturningFromDarkness()
        {
            var simulation = new WorldGridSimulation(5, 3, OpenCells(15), Array.Empty<BoundaryEdit>(),
                Array.Empty<PlacementRequest>(), Array.Empty<DungeonStory.World.Environment.GasDefinition>());
            var map = new LocalExploration(simulation.Grid);
            var levels = new float[15];
            var left = new BoundaryCoord(1, 0, BoundaryAxis.Vertical);
            var right = new BoundaryCoord(2, 0, BoundaryAxis.Vertical);
            levels[1] = 10;
            map.UpdateIllumination(levels, 1);
            long terrain = simulation.Grid.TerrainRevision;
            long visibility = map.ReadVisibilityChunkRevision(0, 0);
            long knowledge = map.ReadChunkRevision(0, 0);
            Change(left, BoundaryKind.Wall, true);
            map.UpdateIllumination(levels, 1);
            Check(left, BoundaryKind.Wall);
            Assert.That(map.ReadChunkRevision(0, 0), Is.GreaterThan(knowledge));
            Assert.That(map.ReadVisibilityChunkRevision(0, 0), Is.EqualTo(visibility));
            Change(left, BoundaryKind.Open, false);
            Change(right, BoundaryKind.ClosedDoor, true);
            map.UpdateIllumination(levels, 1);
            Check(left, BoundaryKind.Open);
            Check(right, BoundaryKind.ClosedDoor);
            levels[1] = 0;
            map.UpdateIllumination(levels, 1);
            Change(right, BoundaryKind.OpenDoor, true);
            map.UpdateIllumination(levels, 1);
            Check(right, BoundaryKind.ClosedDoor);
            levels[1] = 10;
            map.UpdateIllumination(levels, 1);
            Check(right, BoundaryKind.OpenDoor);
            Assert.That(map.ReadVisibilityChunkRevision(0, 0), Is.GreaterThan(visibility));
            Assert.That(simulation.Grid.TerrainRevision, Is.EqualTo(terrain));
            // The bottom row is already floored. A no-op must not invalidate the surface.
            Change(new BoundaryCoord(1, 0, BoundaryAxis.Horizontal), BoundaryKind.Floor, true);
            Assert.That(simulation.Grid.TerrainRevision, Is.EqualTo(terrain));
            Change(new BoundaryCoord(1, 1, BoundaryAxis.Horizontal), BoundaryKind.Floor, true);
            Assert.That(simulation.Grid.TerrainRevision, Is.GreaterThan(terrain));

            void Change(BoundaryCoord edge, BoundaryKind kind, bool deliver)
            {
                var edits = new[] { new BoundaryEdit(edge, new CellBoundary(kind)) };
                Assert.That(simulation.TryChangeBoundaries(edits, out var change, out var failure), Is.True, failure.ToString());
                if (deliver) map.ApplyTopologyChange(change);
            }
            void Check(BoundaryCoord edge, BoundaryKind kind)
            {
                Assert.That(map.TryReadRememberedBoundary(edge, out var memory), Is.True);
                Assert.That(memory.Boundary.Kind, Is.EqualTo(kind));
            }
        }

        [Test]
        public void RemovingTheApertureOfAnOpenPassageClearsItsRememberedHeightAcrossRestore()
        {
            var edge = new BoundaryCoord(2, 0, BoundaryAxis.Vertical);
            var profile = new CellBoundary(BoundaryKind.ClosedDoor).Profile.AsOpening();
            var simulation = new WorldGridSimulation(4, 3, OpenCells(12),
                new[] { new BoundaryEdit(edge, new CellBoundary(BoundaryKind.Open, profile: profile)) },
                Array.Empty<PlacementRequest>(), Array.Empty<DungeonStory.World.Environment.GasDefinition>());
            var map = new LocalExploration(simulation.Grid);
            map.UpdateObserver("scout", new CellCoord(1, 0), 4);
            Assert.That(map.TryReadRememberedBoundary(edge, out var before), Is.True);
            Assert.That(before.OpeningHeight, Is.GreaterThan(0));
            Assert.That(simulation.TryChangeBoundaries(new[] { new BoundaryEdit(edge, new CellBoundary(BoundaryKind.Open)) },
                out var change, out var failure), Is.True, failure.ToString());
            map.ApplyTopologyChange(change);
            Assert.That(map.TryReadRememberedBoundary(edge, out var after), Is.True);
            Assert.That(after.OpeningHeight, Is.Zero);
            var restored = new LocalExploration(simulation.Grid);
            Assert.That(restored.TryRestore(map.Capture(), out var reason), Is.True, reason);
            Assert.That(restored.TryReadRememberedBoundary(edge, out var saved), Is.True);
            Assert.That(saved.OpeningHeight, Is.Zero);
        }

        [Test]
        public void SurveyApproachesKnownDoorOnlyWhenResidentMayOpenIt()
        {
            var edge = new BoundaryCoord(3, 0, BoundaryAxis.Vertical);
            var grid = Geometry(6, 1, OpenCells(6), new BoundaryEdit(edge, new CellBoundary(BoundaryKind.ClosedDoor)));
            var map = new LocalExploration(grid); var origin = new CellCoord(0, 0);
            map.UpdateObserver("a", origin, 5);
            Assert.That(map.TryRequestSurvey(new[] { new CellCoord(3, 0) }, out _, out _), Is.True);
            Assert.That(map.TryClaimSurvey("denied", origin, _ => true, out _, observationRadius: 5, canOpenDoor: _ => false), Is.False);
            Assert.That(map.TryClaimSurvey("a", origin, _ => true, out var assignment, canOpenDoor: e => e.Equals(edge)), Is.True);
            Assert.That(assignment.Destination, Is.EqualTo(new CellCoord(2, 0)));
            Assert.That(map.Read(new CellCoord(3, 0)), Is.EqualTo(CellKnowledge.Unknown), "Selecting a door must not reveal through it.");
            Assert.That(grid.GetBoundary(edge).Kind, Is.EqualTo(BoundaryKind.ClosedDoor), "Planning must not open the door remotely.");
        }

        [Test]
        public void SurveyDoorInspectionRequiresCurrentArrivalAndRequestedSideAndStopsAfterCancellation()
        {
            var left = new BoundaryCoord(2, 0, BoundaryAxis.Vertical); var right = new BoundaryCoord(3, 0, BoundaryAxis.Vertical);
            var grid = Geometry(5, 1, OpenCells(5), new BoundaryEdit(left, new CellBoundary(BoundaryKind.ClosedDoor)),
                new BoundaryEdit(right, new CellBoundary(BoundaryKind.ClosedDoor)));
            var map = new LocalExploration(grid); var doorstep = new CellCoord(2, 0);
            map.UpdateObserver("a", doorstep, 3);
            Assert.That(map.TryRequestSurvey(new[] { new CellCoord(3, 0) }, out var order, out _), Is.True);
            Assert.That(map.TryClaimSurvey("a", doorstep, _ => true, out var assignment, canOpenDoor: _ => true), Is.True);
            Assert.That(assignment.Destination, Is.EqualTo(doorstep));
            Assert.That(map.CanInspectSurveyDoor("a", doorstep, right), Is.True);
            Assert.That(map.CanInspectSurveyDoor("a", doorstep, left), Is.False, "The opposite unknown door is outside this request.");
            Assert.That(map.CanInspectSurveyDoor("a", new CellCoord(1, 0), right), Is.False);
            Assert.That(map.CanInspectSurveyDoor("other", doorstep, right), Is.False);
            Assert.That(map.CanInspectSurveyDoor("a", doorstep, new BoundaryCoord(2, 0, BoundaryAxis.Horizontal)), Is.False);
            Assert.That(map.TryCancelSurvey(order, out _), Is.True);
            Assert.That(map.CanInspectSurveyDoor("a", doorstep, right), Is.False);
            Assert.That(grid.GetBoundary(right).Kind, Is.EqualTo(BoundaryKind.ClosedDoor), "Inspection is read only.");
        }

        [Test]
        public void SurveyDoorInspectionAllowsBothRequestedSidesButRejectsReleasedOrAlreadyObservedSide()
        {
            var left = new BoundaryCoord(2, 0, BoundaryAxis.Vertical); var right = new BoundaryCoord(3, 0, BoundaryAxis.Vertical);
            var grid = Geometry(5, 1, OpenCells(5), new BoundaryEdit(left, new CellBoundary(BoundaryKind.ClosedDoor)),
                new BoundaryEdit(right, new CellBoundary(BoundaryKind.ClosedDoor)));
            var map = new LocalExploration(grid); var doorstep = new CellCoord(2, 0);
            map.UpdateObserver("a", doorstep, 3);
            Assert.That(map.TryRequestSurvey(new[] { new CellCoord(1, 0), new CellCoord(3, 0) }, out _, out _), Is.True);
            Assert.That(map.TryClaimSurvey("a", doorstep, _ => true, out _, canOpenDoor: _ => true), Is.True);
            Assert.That(map.CanInspectSurveyDoor("a", doorstep, left), Is.True);
            Assert.That(map.CanInspectSurveyDoor("a", doorstep, right), Is.True);
            map.UpdateObserver("b", new CellCoord(3, 0), 1);
            Assert.That(map.CanInspectSurveyDoor("a", doorstep, right), Is.False, "A known opposite cell does not need an inspection interaction.");
            Assert.That(map.CanInspectSurveyDoor("a", doorstep, left), Is.True);
            map.ReleaseSurvey("a");
            Assert.That(map.CanInspectSurveyDoor("a", doorstep, left), Is.False);
        }

        [Test]
        public void SurveyDoorInspectionRejectsAnotherValidDoorstepUntilAssignedDestinationIsReached()
        {
            var first = new BoundaryCoord(2, 0, BoundaryAxis.Vertical); var second = new BoundaryCoord(6, 0, BoundaryAxis.Vertical);
            var grid = Geometry(8, 1, OpenCells(8), new BoundaryEdit(first, new CellBoundary(BoundaryKind.ClosedDoor)),
                new BoundaryEdit(new BoundaryCoord(4, 0, BoundaryAxis.Vertical), new CellBoundary(BoundaryKind.Wall)),
                new BoundaryEdit(second, new CellBoundary(BoundaryKind.ClosedDoor)));
            var map = new LocalExploration(grid); var origin = new CellCoord(1, 0); var otherDoorstep = new CellCoord(5, 0);
            map.UpdateObserver("a", origin, 3); map.UpdateObserver("b", otherDoorstep, 3);
            Assert.That(map.TryRequestSurvey(new[] { new CellCoord(2, 0), new CellCoord(6, 0) }, out _, out _), Is.True);
            Assert.That(map.TryClaimSurvey("a", origin, _ => true, out var assignment, canOpenDoor: _ => true), Is.True);
            Assert.That(assignment.Destination, Is.EqualTo(origin));
            Assert.That(map.CanInspectSurveyDoor("a", origin, first), Is.True);
            Assert.That(map.CanInspectSurveyDoor("a", otherDoorstep, second), Is.False, "The other remembered door belongs to this request but is not the assigned destination.");
        }

        [Test]
        public void ExactCornerCannotObserveThroughTouchingSolidCell()
        {
            var cells = OpenCells(4); cells[1] = new CellData(TerrainKind.Ground, CellArea.Blocked);
            var grid = Geometry(2, 2, cells);
            Assert.That(grid.CanObserveCell(new CellCoord(0, 0), new CellCoord(1, 1)), Is.False);
        }

        [Test]
        public void EyeHeightRevealsLowerLedgeAndSurveyPlansFromCandidateEyes()
        {
            var cells = OpenCells(20);
            cells[0] = cells[1] = new CellData(TerrainKind.Ground, CellArea.Blocked, isNaturalTerrain: true);
            var grid = Geometry(5, 4, cells); var map = new LocalExploration(grid);
            var foot = new CellCoord(1, 1); var target = new CellCoord(2, 0);
            map.UpdateObserver("a", foot, 3);
            Assert.That(map.Read(target), Is.EqualTo(CellKnowledge.Unknown));
            map.UpdateObserver("a", foot, 3, eyeHeight: 1);
            Assert.That(map.Read(target), Is.EqualTo(CellKnowledge.Visible));

            var survey = new LocalExploration(grid); var start = new CellCoord(0, 1);
            survey.UpdateObserver("a", start, 3, eyeHeight: 1);
            Assert.That(survey.Read(target), Is.EqualTo(CellKnowledge.Unknown), "The original elevated ray still touches the solid corner.");
            Assert.That(survey.TryRequestSurvey(new[] { target }, out _, out _), Is.True);
            Assert.That(survey.TryClaimSurvey("a", start, candidate => candidate == foot, out var assignment), Is.True);
            Assert.That(assignment.Destination, Is.EqualTo(foot));
            survey.UpdateObserver("a", assignment.Destination, 3, eyeHeight: 1);
            Assert.That(survey.Read(target), Is.EqualTo(CellKnowledge.Visible));
        }

        [Test]
        public void BodyObservationKeepsAdjacentMiningFaceVisibleWithoutRevealingBehindSolidWall()
        {
            var cells = OpenCells(24);
            for (int y = 0; y < 3; y++) cells[y * 6 + 1] = new CellData(TerrainKind.Ground, CellArea.Blocked, isNaturalTerrain: true);
            var grid = Geometry(6, 4, cells); var map = new LocalExploration(grid);
            var start = new CellCoord(4, 1); var adjacentFoot = new CellCoord(2, 1); var miningFace = new CellCoord(1, 1);
            map.UpdateObserver("a", start, 2, eyeHeight: 1);
            Assert.That(map.Read(miningFace), Is.EqualTo(CellKnowledge.Unknown));
            Assert.That(map.Read(adjacentFoot), Is.EqualTo(CellKnowledge.Visible));
            Assert.That(map.TryRequestSurvey(new[] { miningFace }, out _, out _), Is.True);
            Assert.That(map.TryClaimSurvey("a", start, candidate => candidate == adjacentFoot, out var assignment), Is.True,
                "The adjacent foot ray can expose the mining face even though the eye ray touches its upper solid corner.");
            Assert.That(assignment.Destination, Is.EqualTo(adjacentFoot));
            map.UpdateObserver("a", assignment.Destination, 2, eyeHeight: 1);
            Assert.That(map.Read(miningFace), Is.EqualTo(CellKnowledge.Visible));
            Assert.That(map.Read(new CellCoord(1, 2)), Is.EqualTo(CellKnowledge.Visible));
            Assert.That(map.Read(new CellCoord(0, 1)), Is.EqualTo(CellKnowledge.Unknown));
        }

        [Test]
        public void ElevatedObserverStillStopsAtOpaqueWallsAndFloorsAndRejectsObstructedBodyColumn()
        {
            var edges = new List<BoundaryEdit>();
            for (int y = 0; y < 5; y++) edges.Add(new BoundaryEdit(new BoundaryCoord(2, y, BoundaryAxis.Vertical), new CellBoundary(BoundaryKind.Wall)));
            for (int x = 0; x < 6; x++) edges.Add(new BoundaryEdit(new BoundaryCoord(x, 3, BoundaryAxis.Horizontal), new CellBoundary(BoundaryKind.Floor)));
            var map = new LocalExploration(Geometry(6, 5, OpenCells(30), edges.ToArray()));
            map.UpdateObserver("a", new CellCoord(1, 1), 4, eyeHeight: 1);
            Assert.That(map.Read(new CellCoord(3, 2)), Is.EqualTo(CellKnowledge.Unknown));
            Assert.That(map.Read(new CellCoord(1, 3)), Is.EqualTo(CellKnowledge.Unknown));
            Assert.Throws<ArgumentException>(() => map.UpdateObserver("bad-floor", new CellCoord(1, 2), 3, eyeHeight: 1));
            Assert.Throws<ArgumentException>(() => map.UpdateObserver("bad-bounds", new CellCoord(1, 4), 3, eyeHeight: 1));
            var solid = OpenCells(12); solid[5] = new CellData(TerrainKind.Ground, CellArea.Blocked);
            var blocked = new LocalExploration(Geometry(4, 3, solid));
            Assert.Throws<ArgumentException>(() => blocked.UpdateObserver("bad-solid", new CellCoord(1, 0), 2, eyeHeight: 1));
        }

        [Test]
        public void ElevatedObservationAndSurveyUseOpenDoorHeightButKeepClosedDoorsAndCombatWallsOpaque()
        {
            var foot = new CellCoord(1, 0); var target = new CellCoord(5, 1); var candidate = new CellCoord(2, 0);
            Grid DoorGrid(BoundaryKind door) => Geometry(8, 3, OpenCells(24),
                new BoundaryEdit(new BoundaryCoord(4, 0, BoundaryAxis.Vertical), new CellBoundary(door)),
                new BoundaryEdit(new BoundaryCoord(4, 1, BoundaryAxis.Vertical), new CellBoundary(BoundaryKind.Wall)),
                new BoundaryEdit(new BoundaryCoord(4, 2, BoundaryAxis.Vertical), new CellBoundary(BoundaryKind.Wall)));
            var closed = new LocalExploration(DoorGrid(BoundaryKind.ClosedDoor));
            closed.UpdateObserver("a", foot, 3, eyeHeight: 1);
            Assert.That(closed.Read(new CellCoord(4, 1)), Is.EqualTo(CellKnowledge.Unknown));
            Assert.That(closed.TryRequestSurvey(new[] { target }, out _, out _), Is.True);
            Assert.That(closed.TryClaimSurvey("a", foot, cell => cell == candidate, out _), Is.False);

            var grid = DoorGrid(BoundaryKind.OpenDoor); var open = new LocalExploration(grid);
            open.UpdateObserver("a", foot, 3, eyeHeight: 1);
            Assert.That(open.Read(new CellCoord(4, 1)), Is.EqualTo(CellKnowledge.Visible));
            Assert.That(open.Read(target), Is.EqualTo(CellKnowledge.Unknown));
            Assert.That(grid.HasLineOfSight(new CellCoord(3, 1), new CellCoord(4, 1)), Is.False, "Combat sight keeps its previous upper-wall meaning.");
            Assert.That(open.TryRequestSurvey(new[] { target }, out _, out _), Is.True);
            Assert.That(open.TryClaimSurvey("a", foot, cell => cell == candidate, out var assignment), Is.True);
            Assert.That(assignment.Destination, Is.EqualTo(candidate));
            open.UpdateObserver("a", candidate, 3, eyeHeight: 1);
            Assert.That(open.Read(target), Is.EqualTo(CellKnowledge.Visible));
            Assert.That(open.Read(new CellCoord(4, 2)), Is.EqualTo(CellKnowledge.Unknown), "A wall above the two-cell door opening remains opaque.");
        }

        [Test]
        public void EyeHeightChangeInvalidatesSurveyFailuresAndVisitedDoorstepsWithoutNewKnowledge()
        {
            var edges = new BoundaryEdit[3];
            for (int y = 0; y < 3; y++) edges[y] = new BoundaryEdit(new BoundaryCoord(3, y, BoundaryAxis.Vertical), new CellBoundary(BoundaryKind.ClosedDoor));
            var map = new LocalExploration(Geometry(5, 3, OpenCells(15), edges)); var start = new CellCoord(1, 0); var doorstep = new CellCoord(2, 0);
            map.UpdateObserver("seed", start, 4);
            map.UpdateObserver("a", start, 4);
            Assert.That(map.TryRequestSurvey(new[] { new CellCoord(3, 0) }, out _, out _), Is.True);
            int queries = 0;
            bool Reject(CellCoord _) { queries++; return false; }
            Assert.That(map.TryClaimSurvey("a", start, Reject, out _, 1, canOpenDoor: _ => true), Is.False);
            int failedQueries = queries; long knowledge = map.KnowledgeRevision;
            map.UpdateObserver("a", start, 4, eyeHeight: 1);
            Assert.That(map.KnowledgeRevision, Is.EqualTo(knowledge));
            Assert.That(map.TryClaimSurvey("a", start, Reject, out _, 1, canOpenDoor: _ => true), Is.False);
            Assert.That(queries, Is.GreaterThan(failedQueries));

            Assert.That(map.TryClaimSurvey("a", start, candidate => candidate == doorstep, out _, 2, canOpenDoor: _ => true), Is.True);
            map.UpdateObserver("a", doorstep, 4, eyeHeight: 1);
            Assert.That(map.TryAdvanceSurvey("a", doorstep, candidate => candidate == doorstep, out _, canOpenDoor: _ => true), Is.False);
            knowledge = map.KnowledgeRevision;
            map.UpdateObserver("a", doorstep, 4, eyeHeight: 0);
            Assert.That(map.KnowledgeRevision, Is.EqualTo(knowledge));
            Assert.That(map.TryClaimSurvey("a", doorstep, candidate => candidate == doorstep, out _, 3, canOpenDoor: _ => true), Is.True,
                "A doorstep visited at another eye height must be reconsidered.");
        }

        [Test]
        public void RemovingOneObserverPreservesOtherObserversSightAndLeavesMemory()
        {
            var map = new LocalExploration(Geometry(6, 1, OpenCells(6)));
            var target = new CellCoord(2, 0);
            map.UpdateObserver("a", new CellCoord(1, 0), 2);
            map.UpdateObserver("b", new CellCoord(3, 0), 2);
            map.RemoveObserver("a");
            Assert.That(map.Read(target), Is.EqualTo(CellKnowledge.Visible));
            map.RemoveObserver("b");
            Assert.That(map.Read(target), Is.EqualTo(CellKnowledge.Remembered));
            Assert.That(map.TryReadRemembered(target, out _), Is.True);
        }

        [Test]
        public void WorkPermissionRequiresKnownCellsAndRejectsWholeInvalidCommand()
        {
            var map = new LocalExploration(Geometry(8, 1, OpenCells(8)));
            var known = new CellCoord(1, 0); var unknown = new CellCoord(7, 0);
            map.UpdateObserver("a", known, 1);
            Assert.That(map.TrySetWorkAccess(new[] { known, unknown }, true, out _), Is.False);
            Assert.That(map.IsWorkAllowed(known), Is.False);
            map.AllowInitialArea(new[] { known });
            Assert.That(map.Initialized, Is.True);
            Assert.That(map.IsWorkAllowed(known), Is.True);
            Assert.That(map.Read(unknown), Is.EqualTo(CellKnowledge.Unknown));
            long access = map.AccessRevision;
            map.RemoveObserver("a");
            Assert.That(map.AccessRevision, Is.EqualTo(access));
        }

        [Test]
        public void RestoreRejectsDuplicateCellsWithoutPartiallyChangingLiveMap()
        {
            var grid = Geometry(8, 1, OpenCells(8));
            var map = new LocalExploration(grid);
            var origin = new CellCoord(1, 0);
            map.UpdateObserver("a", origin, 1); map.AllowInitialArea(new[] { origin });
            var saved = map.Capture();
            var rows = new List<SavedExploredCell>(saved.cells); rows.Add(saved.cells[0]); saved.cells = rows.ToArray();
            long before = map.Revision;
            Assert.That(map.TryRestore(saved, out _), Is.False);
            Assert.That(map.Revision, Is.EqualTo(before));
            Assert.That(map.Read(origin), Is.EqualTo(CellKnowledge.Visible));
            Assert.That(map.IsWorkAllowed(origin), Is.True);
        }

        [Test]
        public void RestoreKeepsMemoryAndPermissionsButReconstructsVisibilityAndSurveyClaims()
        {
            var grid = Geometry(8, 1, OpenCells(8));
            var map = new LocalExploration(grid);
            var origin = new CellCoord(1, 0);
            map.UpdateObserver("a", origin, 1); map.AllowInitialArea(new[] { origin });
            Assert.That(map.TryRequestSurvey(new[] { new CellCoord(3, 0), new CellCoord(4, 0) }, out _, out _), Is.True);
            Assert.That(map.TryClaimSurvey("a", origin, _ => true, out _), Is.True);
            var restored = new LocalExploration(grid);
            Assert.That(restored.TryRestore(map.Capture(), id => id == "a", out var failure), Is.True, failure);
            Assert.That(restored.Read(origin), Is.EqualTo(CellKnowledge.Remembered));
            Assert.That(restored.IsWorkAllowed(origin), Is.True);
            Assert.That(restored.TryGetSurveyAssignment("a", out _), Is.False);
            Assert.That(restored.TryClaimSurvey("b", origin, _ => true, out _), Is.True);
        }

        [Test]
        public void SurveyTargetsKeepEveryOrderOnOverlappingCellsUntilCancellation()
        {
            var map = new LocalExploration(Geometry(5, 1, OpenCells(5)));
            var start = new CellCoord(1, 0);
            var shared = new CellCoord(3, 0);
            map.UpdateObserver("a", start, 1);
            Assert.That(map.TryRequestSurvey(new[] { start, shared, shared }, out var first, out _), Is.True);
            Assert.That(map.TryRequestSurvey(new[] { shared }, out var second, out _), Is.True);
            long before = map.Revision;
            var targets = new List<(string OrderId, CellCoord Cell)>();
            map.CopySurveyTargets(targets);
            Assert.That(targets, Is.EquivalentTo(new[] { (first, start), (first, shared), (second, shared) }));
            Assert.That(map.Revision, Is.EqualTo(before));
            targets.Clear();
            Assert.That(map.TryCancelSurvey(first, out _), Is.True);
            map.CopySurveyTargets(targets);
            Assert.That(targets, Is.EqualTo(new[] { (second, shared) }));
            Assert.Throws<ArgumentNullException>(() => map.CopySurveyTargets(null));
        }

        [Test]
        public void SurveyDoesNotChooseTheSameUnproductiveFrontierRepeatedly()
        {
            var cells = OpenCells(5);
            var grid = Geometry(5, 1, cells, new BoundaryEdit(new BoundaryCoord(2, 0, BoundaryAxis.Vertical), new CellBoundary(BoundaryKind.ClosedDoor)));
            var map = new LocalExploration(grid); var origin = new CellCoord(1, 0);
            map.UpdateObserver("a", origin, 3);
            Assert.That(map.TryRequestSurvey(new[] { new CellCoord(2, 0), new CellCoord(3, 0) }, out _, out _), Is.True);
            Assert.That(map.TryClaimSurvey("a", origin, _ => true, out _), Is.False);
            Assert.That(map.TryClaimSurvey("a", origin, _ => true, out _), Is.False);
        }

        [Test]
        public void SurveyUsesKnownInsetObservationPointWhenBodyClearanceRejectsUnknownEdge()
        {
            var grid = Geometry(9, 3, OpenCells(27)); var map = new LocalExploration(grid);
            var origin = new CellCoord(1, 0); var target = new CellCoord(5, 0);
            map.UpdateObserver("a", origin, 3);
            Assert.That(map.Read(new CellCoord(4, 0)), Is.EqualTo(CellKnowledge.Visible));
            Assert.That(map.Read(new CellCoord(4, 2)), Is.EqualTo(CellKnowledge.Unknown));
            Assert.That(map.TryRequestSurvey(new[] { target }, out _, out _), Is.True);
            bool CanReachWithBodyClearance(CellCoord foot)
            {
                if (foot.Y != 0) return false;
                for (int y = 0; y < 3; y++) if (map.Read(new CellCoord(foot.X, y)) == CellKnowledge.Unknown) return false;
                return true;
            }
            Assert.That(map.TryClaimSurvey("a", origin, CanReachWithBodyClearance, out var claim), Is.True);
            Assert.That(claim.Destination, Is.EqualTo(new CellCoord(2, 0)));
            Assert.That(map.Read(claim.Destination), Is.Not.EqualTo(CellKnowledge.Unknown));
            map.UpdateObserver("a", claim.Destination, 3);
            Assert.That(map.Read(target), Is.EqualTo(CellKnowledge.Visible));
            Assert.That(map.TryAdvanceSurvey("a", claim.Destination, CanReachWithBodyClearance, out _), Is.False);
        }

        [Test]
        public void SurveyRejectsUnknownTargetsBehindRememberedOpaqueFloor()
        {
            var edges = new BoundaryEdit[5];
            for (int x = 0; x < edges.Length; x++) edges[x] = new BoundaryEdit(new BoundaryCoord(x, 1, BoundaryAxis.Horizontal), new CellBoundary(BoundaryKind.Floor));
            var grid = Geometry(5, 3, OpenCells(15), edges); var map = new LocalExploration(grid); var origin = new CellCoord(2, 0);
            map.UpdateObserver("a", origin, 3);
            Assert.That(map.TryRequestSurvey(new[] { new CellCoord(2, 1) }, out _, out _), Is.True);
            int pathQueries = 0;
            Assert.That(map.TryClaimSurvey("a", origin, _ => { pathQueries++; return true; }, out _), Is.False);
            Assert.That(pathQueries, Is.Zero);
        }

        [Test]
        public void BlockedSurveyCachesEachResidentsFailureUntilTheirNavigationInputChanges()
        {
            var map = new LocalExploration(Geometry(7, 1, OpenCells(7))); var origin = new CellCoord(1, 0);
            map.UpdateObserver("observer", origin, 2);
            Assert.That(map.TryRequestSurvey(new[] { new CellCoord(4, 0) }, out _, out _), Is.True);
            int queries = 0;
            bool Reject(CellCoord _) { queries++; return false; }
            Assert.That(map.TryClaimSurvey("a", origin, Reject, out _, 1, 2), Is.False);
            Assert.That(map.TryClaimSurvey("b", origin, Reject, out _, 1, 2), Is.False);
            int firstRound = queries; Assert.That(firstRound, Is.GreaterThan(0));
            Assert.That(map.TryClaimSurvey("a", origin, Reject, out _, 1, 2), Is.False);
            Assert.That(map.TryClaimSurvey("b", origin, Reject, out _, 1, 2), Is.False);
            Assert.That(queries, Is.EqualTo(firstRound));
            Assert.That(map.TryClaimSurvey("a", origin, Reject, out _, 2, 2), Is.False);
            Assert.That(queries, Is.GreaterThan(firstRound));
        }

        [Test]
        public void LegacyMigrationPreservesPreviouslyPublicWorldAndAllowsWork()
        {
            var map = new LocalExploration(Geometry(4, 1, OpenCells(4)));
            map.RevealLegacyWorld();
            Assert.That(map.Initialized, Is.True);
            Assert.That(map.Read(new CellCoord(3, 0)), Is.EqualTo(CellKnowledge.Remembered));
            Assert.That(map.IsWorkAllowed(new CellCoord(3, 0)), Is.True);
        }

        private sealed class RevisionedDetails : IRevisionedObservedCellDetails
        {
            public long LiquidRevision { get; set; }
            public long FacilityRevision { get; set; }
            internal float Depth;
            internal RememberedFacility Facility;
            internal bool RejectFacilities;
            public ObservedLiquid ReadLiquid(CellCoord cell) => new("water", Depth);
            public void CollectFacilities(CellCoord cell, List<RememberedFacility> destination)
            {
                if (RejectFacilities) throw new InvalidOperationException("Unchanged geometry was requested.");
                if (Facility != null && Facility.Anchor == cell) destination.Add(Facility);
            }
        }

        [Test]
        public void RevisionedDetailsTrackDrainageAndRemovalOnlyWhileVisible()
        {
            var grid = Geometry(2, 1, OpenCells(2));
            var map = new LocalExploration(grid);
            var target = new CellCoord(0, 0);
            var source = new RevisionedDetails { Depth = .5f,
                Facility = new RememberedFacility("intake-1", "intake", target, 0, new[] { target }) };
            map.BindObservedCellDetails(source);
            var light = new[] { 2f, 0f };
            map.UpdateIllumination(light, 1);
            long visibility = map.ReadVisibilityChunkRevision(0, 0);
            source.RejectFacilities = true;
            source.Depth = 0; source.LiquidRevision++;
            map.RefreshVisibleDetails();
            Check(0, 1);
            source.Depth = .75f; source.LiquidRevision++;
            map.UpdateIllumination(light, 1);
            Check(.75f, 1);
            Assert.That(map.ReadVisibilityChunkRevision(0, 0), Is.EqualTo(visibility));
            source.RejectFacilities = false;
            source.Facility = null; source.FacilityRevision++;
            map.UpdateIllumination(light, 1);
            Check(.75f, 0);
            light[0] = 0;
            map.UpdateIllumination(light, 1);
            source.Depth = 0; source.LiquidRevision++;
            source.Facility = new RememberedFacility("intake-2", "intake", target, 0, new[] { target });
            source.FacilityRevision++;
            map.RefreshVisibleDetails();
            Check(.75f, 0);
            light[0] = 2;
            map.UpdateIllumination(light, 1);
            Check(0, 1);
            void Check(float depth, int count)
            {
                Assert.That(map.TryReadRemembered(target, out var memory), Is.True);
                Assert.That(memory.LiquidDepth, Is.EqualTo(depth));
                var facilities = new List<RememberedFacility>();
                map.CopyRememberedFacilities(target, facilities);
                Assert.That(facilities.Count, Is.EqualTo(count));
            }
        }

        private sealed class Details : IObservedCellDetails
        {
            internal float Depth;
            internal RememberedFacility Facility;
            internal int Calls;
            internal readonly HashSet<CellCoord> Sampled = new();
            public ObservedLiquid ReadLiquid(CellCoord cell)
            { Calls++; Sampled.Add(cell); return new ObservedLiquid("water", Depth); }
            public void CollectFacilities(CellCoord cell, List<RememberedFacility> destination)
            {
                if (Facility == null) return;
                foreach (var occupied in Facility.OccupiedCells) if (occupied == cell) { destination.Add(Facility); return; }
            }
        }

        [Test]
        public void HiddenLiquidAndFacilityChangesDoNotChangeRememberedAppearance()
        {
            var grid = Geometry(8, 1, OpenCells(8)); var map = new LocalExploration(grid);
            var target = new CellCoord(1, 0);
            var source = new Details { Depth = .3333f, Facility = new RememberedFacility("pump-1", "pump", target, 0, new[] { target }) };
            map.BindObservedCellDetails(source); map.UpdateObserver("a", target, 1);
            Assert.That(source.Sampled.Contains(new CellCoord(7, 0)), Is.False);
            map.RemoveObserver("a"); int calls = source.Calls;
            source.Depth = .9f; source.Facility = null; map.RefreshVisibleDetails();
            Assert.That(source.Calls, Is.EqualTo(calls));
            Assert.That(map.TryReadRemembered(target, out var memory), Is.True);
            Assert.That(memory.LiquidDepth, Is.EqualTo(85f / 256f));
            var facilities = new List<RememberedFacility>(); map.CopyRememberedFacilities(target, facilities);
            Assert.That(facilities.Count, Is.EqualTo(1)); Assert.That(facilities[0].DefinitionId, Is.EqualTo("pump"));
            long access = map.AccessRevision;
            map.UpdateObserver("a", target, 1);
            map.TryReadRemembered(target, out memory);
            Assert.That(memory.LiquidDepth, Is.EqualTo(230f / 256f));
            facilities.Clear(); map.CopyRememberedFacilities(target, facilities); Assert.That(facilities, Is.Empty);
            Assert.That(map.AccessRevision, Is.EqualTo(access));
        }

        [Test]
        public void ObservationMemoryRestoreChecksDefinitionsAndDoesNotCallHiddenProvider()
        {
            var grid = Geometry(5, 1, OpenCells(5)); var target = new CellCoord(1, 0);
            var source = new Details { Depth = .5f, Facility = new RememberedFacility("tank-1", "tank", target, 1, new[] { target }) };
            var map = new LocalExploration(grid); map.BindObservedCellDetails(source); map.UpdateObserver("a", target, 1);
            var saved = map.Capture(); var restored = new LocalExploration(grid); restored.BindObservedCellDetails(source);
            int before = source.Calls;
            Assert.That(restored.TryRestore(saved, null, out _, _ => false), Is.False);
            Assert.That(restored.Read(target), Is.EqualTo(CellKnowledge.Unknown));
            Assert.That(restored.TryRestore(saved, null, out var failure, id => id == "tank"), Is.True, failure);
            Assert.That(source.Calls, Is.EqualTo(before));
            restored.TryReadRemembered(target, out var memory); Assert.That(memory.LiquidDepth, Is.EqualTo(.5f));
            var facilities = new List<RememberedFacility>(); restored.CopyRememberedFacilities(target, facilities);
            Assert.That(facilities[0].Rotation, Is.EqualTo(1));
        }

        [Test]
        public void DiscoveryExpansionAndGroupMergePreserveOneRecordAndDoNotRepeatNotifications()
        {
            var cells = OpenCells(7);
            for (int i = 0; i < cells.Length; i++) cells[i] = new CellData(TerrainKind.Ground, CellArea.Interior, isNaturalTerrain: true);
            var grid = Geometry(7, 1, cells); var map = new LocalExploration(grid);
            var notifications = new List<DiscoverySnapshot>(); map.DiscoveryRecorded += notifications.Add;
            map.UpdateObserver("a", new CellCoord(1, 0), 1);
            map.UpdateObserver("b", new CellCoord(5, 0), 1);
            Assert.That(notifications.Count, Is.EqualTo(2));
            long secondId = notifications[1].Id;
            map.UpdateObserver("c", new CellCoord(3, 0), 1);
            var records = new List<DiscoverySnapshot>(); map.CopyDiscoveries(records);
            Assert.That(records.Count, Is.EqualTo(1)); Assert.That(records[0].ObservedCellCount, Is.EqualTo(7));
            Assert.That(notifications.Count, Is.EqualTo(2));
            Assert.That(map.TryDismissDiscovery(secondId), Is.True);
            var saved = map.Capture(); var restored = new LocalExploration(grid); int restoredEvents = 0;
            restored.DiscoveryRecorded += _ => restoredEvents++;
            Assert.That(restored.TryRestore(saved, out var failure), Is.True, failure);
            restored.UpdateObserver("a", new CellCoord(3, 0), 3);
            records.Clear(); restored.CopyDiscoveries(records);
            Assert.That(restoredEvents, Is.Zero); Assert.That(records[0].IsDismissed, Is.True); Assert.That(records[0].IsRead, Is.True);
        }

        [Test]
        public void VisibleWaterDiscoveryCountsOnlyObservedCellsAndNotHiddenLakeSize()
        {
            var cells = OpenCells(12);
            for (int i = 0; i < cells.Length; i++) cells[i] = new CellData(TerrainKind.ShallowWater, CellArea.Interior);
            var grid = Geometry(12, 1, cells); var map = new LocalExploration(grid); var source = new Details { Depth = .75f };
            map.BindObservedCellDetails(source); map.UpdateObserver("a", new CellCoord(1, 0), 1);
            var records = new List<DiscoverySnapshot>(); map.CopyDiscoveries(records);
            Assert.That(records.Count, Is.EqualTo(1)); Assert.That(records[0].Kind, Is.EqualTo(DiscoveryKind.Liquid));
            Assert.That(records[0].ObservedCellCount, Is.EqualTo(3)); Assert.That(source.Sampled.Count, Is.EqualTo(3));
        }

        [Test]
        public void SurfaceAutoPermissionAppliesOnlyToFirstObservedSurfaceAndPreservesRevocation()
        {
            var cells = OpenCells(5);
            cells[0] = new CellData(TerrainKind.Ground, CellArea.Exterior);
            cells[2] = new CellData(TerrainKind.Ground, CellArea.Interior, isNaturalTerrain: true);
            cells[3] = new CellData(TerrainKind.Ground, CellArea.Interior, isExcavated: true, isNaturalTerrain: true);
            var definition = new ExplorationDefinition(1, 3, 20, "light", autoAllowSurface: true);
            var map = new LocalExploration(Geometry(5, 1, cells), definition);
            map.UpdateObserver("a", new CellCoord(1, 0), 1);
            Assert.That(map.IsWorkAllowed(new CellCoord(0, 0)), Is.True);
            Assert.That(map.IsWorkAllowed(new CellCoord(1, 0)), Is.True);
            Assert.That(map.IsWorkAllowed(new CellCoord(2, 0)), Is.False);
            Assert.That(map.TrySetWorkAccess(new[] { new CellCoord(1, 0) }, false, out _), Is.True);
            map.RemoveObserver("a"); map.UpdateObserver("a", new CellCoord(1, 0), 3);
            Assert.That(map.IsWorkAllowed(new CellCoord(1, 0)), Is.False);
            Assert.That(map.IsWorkAllowed(new CellCoord(3, 0)), Is.False);
            Assert.That(map.IsWorkAllowed(new CellCoord(4, 0)), Is.True);
        }

        [Test]
        public void DiscoveryAttributionNamesTheObserverWhoReachesNotificationThresholdWithoutSavingIt()
        {
            var cells = OpenCells(4);
            for (int i = 0; i < cells.Length; i++) cells[i] = new CellData(TerrainKind.Ground, CellArea.Interior, isNaturalTerrain: true);
            var grid = Geometry(4, 1, cells); var map = new LocalExploration(grid);
            var events = new List<DiscoverySnapshot>(); map.DiscoveryRecorded += events.Add;
            map.UpdateObserver("first", new CellCoord(0, 0), 1);
            Assert.That(events, Is.Empty);
            map.UpdateObserver("discoverer", new CellCoord(2, 0), 1);
            Assert.That(events.Count, Is.EqualTo(1));
            Assert.That(events[0].ObserverId, Is.EqualTo("discoverer"));
            Assert.That(events[0].FirstCell, Is.EqualTo(new CellCoord(0, 0)));
            Assert.That(events[0].ObservationCell, Is.EqualTo((CellCoord?)new CellCoord(2, 0)));
            var records = new List<DiscoverySnapshot>(); map.CopyDiscoveries(records);
            Assert.That(records[0].ObserverId, Is.Null); Assert.That(records[0].ObservationCell, Is.Null);

            var restored = new LocalExploration(grid); int restoredEvents = 0;
            restored.DiscoveryRecorded += _ => restoredEvents++;
            Assert.That(restored.TryRestore(map.Capture(), out var failure), Is.True, failure);
            restored.UpdateObserver("after-load", new CellCoord(2, 0), 1);
            records.Clear(); restored.CopyDiscoveries(records);
            Assert.That(restoredEvents, Is.Zero); Assert.That(records[0].ObserverId, Is.Null); Assert.That(records[0].ObservationCell, Is.Null);
        }

        [Test]
        public void TopologyRecalculationAttributesDiscoveryToAnObserverRevealingTheOpenedSpace()
        {
            var cells = OpenCells(4);
            cells[2] = cells[3] = new CellData(TerrainKind.Ground, CellArea.Interior, isNaturalTerrain: true);
            var door = new BoundaryCoord(2, 0, BoundaryAxis.Vertical);
            var simulation = new WorldGridSimulation(4, 1, cells, new[] { new BoundaryEdit(door, new CellBoundary(BoundaryKind.ClosedDoor)) },
                Array.Empty<PlacementRequest>(), System.Array.Empty<DungeonStory.World.Environment.GasDefinition>());
            var definition = new ExplorationDefinition(4, 4, 20, "light", discoveryMinimumCells: 1);
            var map = new LocalExploration(simulation.Grid, definition); var events = new List<DiscoverySnapshot>(); map.DiscoveryRecorded += events.Add;
            map.UpdateObserver("opener", new CellCoord(0, 0), 4);
            map.UpdateObserver("other", new CellCoord(1, 0), 4);
            Assert.That(events, Is.Empty);
            Assert.That(simulation.TryChangeBoundaries(new[] { new BoundaryEdit(door, new CellBoundary(BoundaryKind.OpenDoor)) }, out var change, out _), Is.True);
            map.ApplyTopologyChange(change);
            Assert.That(events.Count, Is.EqualTo(1));
            Assert.That(events[0].ObserverId, Is.EqualTo("opener"));
            Assert.That(events[0].ObservationCell, Is.EqualTo((CellCoord?)new CellCoord(2, 0)));
            Assert.That(map.Read(events[0].ObservationCell.Value), Is.EqualTo(CellKnowledge.Visible));
        }

        [Test]
        public void LaterLiquidInKnownBuiltCellsUpdatesMemoryWithoutDiscoveryNotifications()
        {
            var definition = new ExplorationDefinition(1, 1, 20, "light", discoveryMinimumCells: 1);
            var map = new LocalExploration(Geometry(7, 1, OpenCells(7)), definition);
            var source = new Details(); map.BindObservedCellDetails(source);
            map.UpdateObserver("z-left", new CellCoord(0, 0), 1);
            map.UpdateObserver("b-right", new CellCoord(4, 0), 1);
            map.UpdateObserver("a-right", new CellCoord(4, 0), 1);
            var events = new List<DiscoverySnapshot>(); map.DiscoveryRecorded += events.Add;
            source.Depth = .5f; map.RefreshVisibleDetails();
            Assert.That(events, Is.Empty);
            Assert.That(map.TryReadRemembered(new CellCoord(4, 0), out var memory), Is.True);
            Assert.That(memory.LiquidDepth, Is.EqualTo(.5f));
            map.RefreshVisibleDetails(); Assert.That(events, Is.Empty);
        }

        public static void RunLiquidDiscoveryContracts()
        {
            var tests = new LocalExplorationContractTests();
            tests.OpeningSurveyRemembersBothEntrancesAndLaterDiscoveryStillNotifies();
            tests.LightingVisibilityRestoresMemoryBeforeRebuildingLightWithoutRepeatingDiscovery();
            tests.VisibleWaterDiscoveryCountsOnlyObservedCellsAndNotHiddenLakeSize();
            tests.LaterLiquidInKnownBuiltCellsUpdatesMemoryWithoutDiscoveryNotifications();
            tests.NonExplorationWaterStaysRememberedWithoutNotifications(CellArea.Exterior, false, false, .5f);
            tests.NonExplorationWaterStaysRememberedWithoutNotifications(CellArea.Interior, false, false, .5f);
            tests.NonExplorationWaterStaysRememberedWithoutNotifications(CellArea.Interior, true, true, .5f);
            tests.NonExplorationWaterStaysRememberedWithoutNotifications(CellArea.Interior, true, false, .125f);
            tests.NonExplorationWaterStaysRememberedWithoutNotifications(CellArea.Interior, true, false, .249f);
            tests.AuthoredSurfaceTerrainWaterDoesNotAnnounceAnUndergroundDiscovery();
            tests.FirstNaturalCaveWaterExcludesAdjacentSurfaceAndNotifiesOnceAcrossRestore();
            tests.LaterWaterInKnownNaturalCaveAndRisingFilmStayQuiet();
            tests.LegacySurfaceNotificationsAreSilencedWithoutLosingMemoryOrMembership();
            tests.LegacyUndergroundNotificationAndDismissalArePreserved();
            tests.DiscoveryExpansionAndGroupMergePreserveOneRecordAndDoNotRepeatNotifications();
            tests.ObservationMemoryRestoreChecksDefinitionsAndDoesNotCallHiddenProvider();
            tests.RevisionedDetailsTrackDrainageAndRemovalOnlyWhileVisible();
        }

        [TestCase(CellArea.Exterior, false, false, .5f)]
        [TestCase(CellArea.Interior, false, false, .5f)]
        [TestCase(CellArea.Interior, true, true, .5f)]
        [TestCase(CellArea.Interior, true, false, .125f)]
        [TestCase(CellArea.Interior, true, false, .249f)]
        public void NonExplorationWaterStaysRememberedWithoutNotifications(CellArea area, bool natural, bool excavated, float depth)
        {
            var cells = OpenCells(3);
            for (int i = 0; i < cells.Length; i++) cells[i] = new CellData(TerrainKind.Ground, area, excavated, natural);
            var grid = Geometry(3, 1, cells); var map = new LocalExploration(grid);
            map.BindObservedCellDetails(new Details { Depth = depth });
            var events = new List<DiscoverySnapshot>(); map.DiscoveryRecorded += events.Add;
            map.UpdateObserver("observer", new CellCoord(1, 0), 1);
            Assert.That(events.FindAll(e => e.Kind == DiscoveryKind.Liquid), Is.Empty);
            var records = new List<DiscoverySnapshot>(); map.CopyDiscoveries(records);
            Assert.That(records.FindAll(e => e.Kind == DiscoveryKind.Liquid && !e.IsDismissed), Is.Empty);
            var restored = new LocalExploration(grid);
            Assert.That(restored.TryRestore(map.Capture(), out var failure), Is.True, failure);
            Assert.That(restored.TryReadRemembered(new CellCoord(1, 0), out var memory), Is.True);
            Assert.That(memory.LiquidDepth, Is.EqualTo((float)Math.Round(depth * 256f, MidpointRounding.AwayFromZero) / 256f));
            Assert.That(memory.LiquidId, Is.EqualTo("water"));
        }

        [Test]
        public void AuthoredSurfaceTerrainWaterDoesNotAnnounceAnUndergroundDiscovery()
        {
            var cells = OpenCells(3);
            for (int i = 0; i < cells.Length; i++) cells[i] = new CellData(TerrainKind.ShallowWater, CellArea.Exterior);
            var grid = Geometry(3, 1, cells); var map = new LocalExploration(grid);
            var events = new List<DiscoverySnapshot>(); map.DiscoveryRecorded += events.Add;
            map.UpdateObserver("observer", new CellCoord(1, 0), 1);
            Assert.That(events, Is.Empty);
            var restored = new LocalExploration(grid);
            Assert.That(restored.TryRestore(map.Capture(), out var failure), Is.True, failure);
            Assert.That(restored.TryReadRemembered(new CellCoord(1, 0), out var memory), Is.True);
            Assert.That(memory.Data.Terrain, Is.EqualTo(TerrainKind.ShallowWater));
        }

        [Test]
        public void FirstNaturalCaveWaterExcludesAdjacentSurfaceAndNotifiesOnceAcrossRestore()
        {
            var cells = OpenCells(4); cells[0] = new CellData(TerrainKind.Ground, CellArea.Exterior);
            for (int i = 1; i < cells.Length; i++) cells[i] = new CellData(TerrainKind.Ground, CellArea.Interior, isNaturalTerrain: true);
            var grid = Geometry(4, 1, cells); var map = new LocalExploration(grid); var source = new Details { Depth = .25f };
            map.BindObservedCellDetails(source);
            var events = new List<DiscoverySnapshot>(); map.DiscoveryRecorded += events.Add;
            map.UpdateObserver("observer", new CellCoord(0, 0), 2);
            Assert.That(events.FindAll(e => e.Kind == DiscoveryKind.Liquid), Is.Empty, "Surface water must not fill the three-cell threshold.");
            var restored = new LocalExploration(grid); restored.BindObservedCellDetails(source);
            Assert.That(restored.TryRestore(map.Capture(), out var failure), Is.True, failure);
            events.Clear(); restored.DiscoveryRecorded += events.Add;
            restored.UpdateObserver("observer", new CellCoord(1, 0), 2);
            var liquidEvents = events.FindAll(e => e.Kind == DiscoveryKind.Liquid);
            Assert.That(liquidEvents.Count, Is.EqualTo(1));
            Assert.That(liquidEvents[0].ObservedCellCount, Is.EqualTo(3));
            Assert.That(liquidEvents[0].ObserverId, Is.EqualTo("observer"));
            Assert.That(liquidEvents[0].ObservationCell, Is.EqualTo((CellCoord?)new CellCoord(3, 0)));
            Assert.That(restored.TryDismissDiscovery(liquidEvents[0].Id), Is.True);
            var again = new LocalExploration(grid); again.BindObservedCellDetails(source);
            Assert.That(again.TryRestore(restored.Capture(), out failure), Is.True, failure);
            events.Clear(); again.DiscoveryRecorded += events.Add;
            again.UpdateObserver("observer", new CellCoord(1, 0), 2); again.RefreshVisibleDetails();
            Assert.That(events.FindAll(e => e.Kind == DiscoveryKind.Liquid), Is.Empty);
            var records = new List<DiscoverySnapshot>(); again.CopyDiscoveries(records);
            Assert.That(records.Find(e => e.Id == liquidEvents[0].Id).IsDismissed, Is.True);
        }

        [Test]
        public void LaterWaterInKnownNaturalCaveAndRisingFilmStayQuiet()
        {
            foreach (float initialDepth in new[] { 0f, .125f })
            {
                var cells = OpenCells(3);
                for (int i = 0; i < cells.Length; i++) cells[i] = new CellData(TerrainKind.Ground, CellArea.Interior, isNaturalTerrain: true);
                var grid = Geometry(3, 1, cells); var map = new LocalExploration(grid); var source = new Details { Depth = initialDepth };
                map.BindObservedCellDetails(source); map.UpdateObserver("observer", new CellCoord(1, 0), 1);
                var events = new List<DiscoverySnapshot>(); map.DiscoveryRecorded += events.Add;
                source.Depth = .5f; map.RefreshVisibleDetails();
                Assert.That(events, Is.Empty, "Water arriving after cave exploration is not another discovery.");
                var restored = new LocalExploration(grid); restored.BindObservedCellDetails(source);
                Assert.That(restored.TryRestore(map.Capture(), out var failure), Is.True, failure);
                restored.DiscoveryRecorded += events.Add;
                restored.UpdateObserver("observer", new CellCoord(1, 0), 1); restored.RefreshVisibleDetails();
                Assert.That(events, Is.Empty);
                Assert.That(restored.TryReadRemembered(new CellCoord(1, 0), out var memory), Is.True);
                Assert.That(memory.LiquidDepth, Is.EqualTo(.5f));
            }
        }

        [Test]
        public void LegacySurfaceNotificationsAreSilencedWithoutLosingMemoryOrMembership()
        {
            var cells = OpenCells(3);
            for (int i = 0; i < cells.Length; i++) cells[i] = new CellData(TerrainKind.Ground, CellArea.Exterior);
            var grid = Geometry(3, 1, cells); var map = new LocalExploration(grid);
            map.BindObservedCellDetails(new Details { Depth = .5f }); map.UpdateObserver("observer", new CellCoord(1, 0), 1);
            var saved = map.Capture(); saved.liquidDiscoveryVersion = 0;
            foreach (var row in saved.discoveries) { row.notificationSent = true; row.read = false; row.dismissed = false; }
            var restored = new LocalExploration(grid); var events = new List<DiscoverySnapshot>(); restored.DiscoveryRecorded += events.Add;
            Assert.That(restored.TryRestore(saved, out var failure), Is.True, failure);
            var records = new List<DiscoverySnapshot>(); restored.CopyDiscoveries(records);
            Assert.That(records.Count, Is.EqualTo(1)); Assert.That(records[0].IsDismissed && records[0].IsRead, Is.True);
            Assert.That(records[0].ObservedCellCount, Is.EqualTo(3)); Assert.That(events, Is.Empty);
            Assert.That(restored.TryReadRemembered(new CellCoord(1, 0), out var memory), Is.True);
            Assert.That(memory.LiquidDepth, Is.EqualTo(.5f)); Assert.That(memory.LiquidId, Is.EqualTo("water"));
            var migrated = restored.Capture(); Assert.That(migrated.liquidDiscoveryVersion, Is.EqualTo(1));
            migrated.discoveries = Array.Empty<SavedDiscovery>();
            Assert.That(restored.TryRestore(migrated, out _), Is.False, "Wet observation membership remains mandatory.");
            records.Clear(); restored.CopyDiscoveries(records); Assert.That(records.Count, Is.EqualTo(1));
            migrated = restored.Capture(); migrated.liquidDiscoveryVersion = 2;
            Assert.That(restored.TryRestore(migrated, out _), Is.False);
            Assert.That(restored.TryReadRemembered(new CellCoord(1, 0), out memory), Is.True);
            Assert.That(memory.LiquidDepth, Is.EqualTo(.5f));
        }

        [Test]
        public void LegacyUndergroundNotificationAndDismissalArePreserved()
        {
            var cells = OpenCells(3);
            for (int i = 0; i < cells.Length; i++) cells[i] = new CellData(TerrainKind.Ground, CellArea.Interior, isNaturalTerrain: true);
            var grid = Geometry(3, 1, cells); var map = new LocalExploration(grid);
            map.BindObservedCellDetails(new Details { Depth = .5f }); map.UpdateObserver("observer", new CellCoord(1, 0), 1);
            var saved = map.Capture(); saved.liquidDiscoveryVersion = 0;
            foreach (var row in saved.discoveries) row.liquidNotificationEligible = false;
            var restored = new LocalExploration(grid); var events = new List<DiscoverySnapshot>(); restored.DiscoveryRecorded += events.Add;
            Assert.That(restored.TryRestore(saved, out var failure), Is.True, failure);
            var records = new List<DiscoverySnapshot>(); restored.CopyDiscoveries(records);
            var liquid = records.Find(e => e.Kind == DiscoveryKind.Liquid);
            Assert.That(liquid.NotificationSent, Is.True); Assert.That(liquid.IsDismissed, Is.False); Assert.That(events, Is.Empty);
            Assert.That(restored.TryDismissDiscovery(liquid.Id), Is.True);
            var again = new LocalExploration(grid);
            Assert.That(again.TryRestore(restored.Capture(), out failure), Is.True, failure);
            records.Clear(); again.CopyDiscoveries(records);
            Assert.That(records.Find(e => e.Id == liquid.Id).IsDismissed, Is.True);
        }

        [Test]
        public void LightingVisibilityRevealsLitSpaceAndDiscoveryWithoutAnyResidentObserver()
        {
            var cells = OpenCells(3);
            for (int i = 0; i < cells.Length; i++) cells[i] = new CellData(TerrainKind.Ground, CellArea.Interior, isNaturalTerrain: true);
            var map = new LocalExploration(Geometry(3, 1, cells)); var events = new List<DiscoverySnapshot>();
            map.DiscoveryRecorded += events.Add; map.UseLightingVisibility();
            Assert.DoesNotThrow(() => map.UpdateIllumination(new[] { 10f, 10f, 10f }, 1));
            for (int x = 0; x < 3; x++) Assert.That(map.Read(new CellCoord(x, 0)), Is.EqualTo(CellKnowledge.Visible));
            Assert.That(events.Count, Is.EqualTo(1)); Assert.That(events[0].ObserverId, Is.Null);
            Assert.That(events[0].ObservedCellCount, Is.EqualTo(3));
        }

        [Test]
        public void LightingVisibilityKeepsDarkCellsUnknownEvenWhenAResidentObservesThem()
        {
            var map = new LocalExploration(Geometry(7, 1, OpenCells(7))); var source = new Details();
            map.BindObservedCellDetails(source); map.UseLightingVisibility();
            map.UpdateObserver("a", new CellCoord(3, 0), 3);
            map.UpdateIllumination(new float[7], 1);
            Assert.That(map.Read(new CellCoord(3, 0)), Is.EqualTo(CellKnowledge.Unknown));
            Assert.That(map.Read(new CellCoord(1, 0)), Is.EqualTo(CellKnowledge.Unknown));
            var visible = new List<CellCoord>(); map.CopyVisibleCells(visible); Assert.That(visible, Is.Empty);
            Assert.That(source.Calls, Is.Zero);
        }

        [Test]
        public void SwitchingLightOffPreservesExplorationMemoryAndWorkPermission()
        {
            var map = new LocalExploration(Geometry(5, 1, OpenCells(5))); var target = new CellCoord(2, 0);
            map.UseLightingVisibility(); map.UpdateIllumination(new[] { 0f, 0f, 2f, 0f, 0f }, 1);
            map.AllowInitialArea(new[] { target }); long knowledge = map.KnowledgeRevision, access = map.AllowedRevision;
            map.UpdateIllumination(new float[5], 1);
            Assert.That(map.Read(target), Is.EqualTo(CellKnowledge.Remembered));
            Assert.That(map.TryReadRemembered(target, out var memory), Is.True);
            Assert.That(memory.Data.Area, Is.EqualTo(CellArea.Interior)); Assert.That(map.IsWorkAllowed(target), Is.True);
            Assert.That(map.KnowledgeRevision, Is.EqualTo(knowledge)); Assert.That(map.AllowedRevision, Is.EqualTo(access));
            map.UpdateIllumination(new[] { 0f, 0f, 2f, 0f, 0f }, 1);
            Assert.That(map.Read(target), Is.EqualTo(CellKnowledge.Visible));
        }

        [Test]
        public void OpeningSurveyRemembersBothEntrancesAndLaterDiscoveryStillNotifies()
        {
            var cells = OpenCells(11);
            for (int i = 0; i < cells.Length; i++)
                if (i != 3 && i != 7) cells[i] = new CellData(TerrainKind.Ground, CellArea.Interior, isNaturalTerrain: true);
            var map = new LocalExploration(Geometry(11, 1, cells));
            var events = new List<DiscoverySnapshot>();
            map.DiscoveryRecorded += events.Add;
            var levels = new[] { 4f, 4f, 4f, 0f, 4f, 4f, 4f, 0f, 0f, 0f, 0f };
            map.UpdateIllumination(levels, 1, initialSurvey: true);
            var records = new List<DiscoverySnapshot>();
            map.CopyDiscoveries(records);
            Assert.That(records.Count, Is.EqualTo(2));
            Assert.That(records.TrueForAll(d => d.IsDismissed && d.IsRead), Is.True);
            Assert.That(events, Is.Empty);
            map.AllowInitialArea(new[] { new CellCoord(0, 0) });
            Assert.Throws<InvalidOperationException>(() => map.UpdateIllumination(levels, 1, initialSurvey: true));
            levels[8] = levels[9] = levels[10] = 4;
            map.UpdateIllumination(levels, 1);
            Assert.That(events.Count, Is.EqualTo(1));
            Assert.That(events[0].Kind, Is.EqualTo(DiscoveryKind.Cavity));
        }

        [Test]
        public void LightingVisibilityRestoresMemoryBeforeRebuildingLightWithoutRepeatingDiscovery()
        {
            var cells = OpenCells(3);
            for (int i = 0; i < cells.Length; i++) cells[i] = new CellData(TerrainKind.Ground, CellArea.Interior, isNaturalTerrain: true);
            var grid = Geometry(3, 1, cells); var map = new LocalExploration(grid); var events = new List<DiscoverySnapshot>();
            map.DiscoveryRecorded += events.Add; map.UseLightingVisibility(); map.UpdateIllumination(new[] { 4f, 4f, 4f }, 1);
            map.AllowInitialArea(new[] { new CellCoord(0, 0) }); Assert.That(events.Count, Is.EqualTo(1));
            Assert.That(map.TryMarkDiscoveryRead(events[0].Id), Is.True);
            var restored = new LocalExploration(grid); restored.UseLightingVisibility(); int repeated = 0;
            restored.DiscoveryRecorded += _ => repeated++;
            Assert.That(restored.TryRestore(map.Capture(), out var failure), Is.True, failure);
            Assert.That(restored.Read(new CellCoord(0, 0)), Is.EqualTo(CellKnowledge.Remembered));
            Assert.That(restored.IsWorkAllowed(new CellCoord(0, 0)), Is.True); Assert.That(repeated, Is.Zero);
            var visible = new List<CellCoord>(); restored.CopyVisibleCells(visible); Assert.That(visible, Is.Empty);
            restored.UpdateIllumination(new[] { 4f, 4f, 4f }, 1);
            Assert.That(restored.Read(new CellCoord(0, 0)), Is.EqualTo(CellKnowledge.Visible)); Assert.That(repeated, Is.Zero);
            var records = new List<DiscoverySnapshot>(); restored.CopyDiscoveries(records); Assert.That(records[0].IsRead, Is.True);
        }

        [Test]
        public void LightingVisibilityShowsOnlyExposedSolidFaceAndKeepsRockAndDarkSpaceBehindUnknown()
        {
            var cells = OpenCells(5);
            cells[1] = cells[2] = new CellData(TerrainKind.Ground, CellArea.Blocked, isNaturalTerrain: true);
            var map = new LocalExploration(Geometry(5, 1, cells)); map.UseLightingVisibility();
            map.UpdateIllumination(new[] { 10f, 0f, 0f, 0f, 0f }, 1);
            Assert.That(map.Read(new CellCoord(0, 0)), Is.EqualTo(CellKnowledge.Visible));
            Assert.That(map.Read(new CellCoord(1, 0)), Is.EqualTo(CellKnowledge.Visible));
            Assert.That(map.Read(new CellCoord(2, 0)), Is.EqualTo(CellKnowledge.Unknown));
            Assert.That(map.Read(new CellCoord(3, 0)), Is.EqualTo(CellKnowledge.Unknown));
            var wall = new BoundaryCoord(1, 0, BoundaryAxis.Vertical);
            var sealedMap = new LocalExploration(Geometry(2, 1, new[] { cells[0], cells[1] }, new BoundaryEdit(wall, new CellBoundary(BoundaryKind.Wall))));
            sealedMap.UseLightingVisibility(); sealedMap.UpdateIllumination(new[] { 10f, 0f }, 1);
            Assert.That(sealedMap.Read(new CellCoord(1, 0)), Is.EqualTo(CellKnowledge.Unknown));
        }

        [Test]
        public void MalformedIlluminationRejectsWholeUpdateWithoutChangingVisibilityMemoryOrPermission()
        {
            var map = new LocalExploration(Geometry(4, 1, OpenCells(4))); var target = new CellCoord(1, 0);
            map.UseLightingVisibility(); map.UpdateIllumination(new[] { 0f, 5f, 0f, 0f }, 1); map.AllowInitialArea(new[] { target });
            long revision = map.Revision, knowledge = map.KnowledgeRevision, access = map.AllowedRevision;
            Assert.Throws<ArgumentException>(() => map.UpdateIllumination(new float[3], 1));
            Assert.Throws<ArgumentException>(() => map.UpdateIllumination(new[] { 10f, 0f, 0f, float.NaN }, 1));
            Assert.Throws<ArgumentException>(() => map.UpdateIllumination(new[] { 10f, 0f, 0f, -1f }, 1));
            Assert.Throws<ArgumentException>(() => map.UpdateIllumination(new[] { 10f, 0f, 0f, 101f }, 1));
            Assert.Throws<ArgumentException>(() => map.UpdateIllumination(new float[4], 0));
            Assert.Throws<ArgumentException>(() => map.UpdateIllumination(new float[4], float.PositiveInfinity));
            Assert.That(map.Revision, Is.EqualTo(revision)); Assert.That(map.KnowledgeRevision, Is.EqualTo(knowledge)); Assert.That(map.AllowedRevision, Is.EqualTo(access));
            Assert.That(map.Read(target), Is.EqualTo(CellKnowledge.Visible)); Assert.That(map.IsWorkAllowed(target), Is.True);
            Assert.That(map.Read(new CellCoord(0, 0)), Is.EqualTo(CellKnowledge.Unknown));
        }
    }
}

