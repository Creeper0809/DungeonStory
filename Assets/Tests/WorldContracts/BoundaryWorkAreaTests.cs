using System;
using System.Collections.Generic;
using System.Linq;
using DungeonStory.World.Construction;
using DungeonStory.World.Environment;
using DungeonStory.World.Navigation;
using DungeonStory.World.Spatial;
using NUnit.Framework;

namespace DungeonStory.Tests.WorldContracts
{
    public static class BoundaryWorkAreaTests
    {
        private static WorldGridSimulation Create(params BoundaryEdit[] extra)
        {
            var cells = Enumerable.Repeat(new CellData(TerrainKind.Ground, CellArea.Interior), 42).ToArray();
            var boundaries = new List<BoundaryEdit>();
            for (int x = 0; x < 6; x++)
                boundaries.Add(Edit(x, 0, BoundaryAxis.Horizontal, BoundaryKind.Floor));
            boundaries.AddRange(extra);
            return new WorldGridSimulation(6, 7, cells, boundaries, Array.Empty<PlacementRequest>(),
                new[] { new GasDefinition(EnvironmentChannels.Smoke, .1f, 1) });
        }

        private static BoundaryEdit Edit(int x, int y, BoundaryAxis axis, BoundaryKind kind) =>
            new BoundaryEdit(new BoundaryCoord(x, y, axis), new CellBoundary(kind));

        [Test]
        public static void VerticalFaceAcceptsBothSidesWithinBodyHeightAndRejectsDistantStands()
        {
            var world = Create(Edit(2, 2, BoundaryAxis.Vertical, BoundaryKind.Wall));
            var area = WorkArea.ForBoundary(new BoundaryCoord(2, 2, BoundaryAxis.Vertical));
            var tall = new TraversalPolicy(standingHeightCells: 3);
            foreach (var stand in new[] { new CellCoord(1, 0), new CellCoord(2, 0) })
                Assert.That(area.CanInteract(world.Navigation, tall, stand), Is.True);
            Assert.That(area.CanInteract(world.Navigation, new TraversalPolicy(standingHeightCells: 2), new CellCoord(1, 0)), Is.False);
            Assert.That(area.CanInteract(world.Navigation, tall, new CellCoord(0, 0)), Is.False);
            Assert.That(area.CanInteract(world.Navigation, tall, new CellCoord(1, 3)), Is.False);
        }

        [Test]
        public static void HorizontalFaceAcceptsReachToRoofAndStandingAboveIt()
        {
            var world = Create(Edit(2, 3, BoundaryAxis.Horizontal, BoundaryKind.Roof));
            var area = WorkArea.ForBoundary(new BoundaryCoord(2, 3, BoundaryAxis.Horizontal));
            var tall = new TraversalPolicy(standingHeightCells: 3);
            Assert.That(area.CanInteract(world.Navigation, tall, new CellCoord(2, 0)), Is.True);
            Assert.That(area.CanInteract(world.Navigation, tall, new CellCoord(2, 3)), Is.True);
            Assert.That(area.CanInteract(world.Navigation, new TraversalPolicy(standingHeightCells: 2), new CellCoord(2, 0)), Is.False);
            Assert.That(area.CanInteract(world.Navigation, tall, new CellCoord(1, 0)), Is.False);
        }

        public static void VerifyHorizontalConstructionClearance()
        {
            foreach (int height in new[] { 2, 3 })
            {
                HorizontalFaceAcceptsOnlyFeetOrHeadAtTheBoundary(height);
                HorizontalFaceRejectsBoundaryThroughStandingBody(height);
                HorizontalSideApproachesRespectTheNearWall(height);
                HorizontalCandidatesMatchArrivalForEachBodyHeight(height);
            }
        }

        [TestCase(2)]
        [TestCase(3)]
        public static void HorizontalFaceAcceptsOnlyFeetOrHeadAtTheBoundary(int height)
        {
            var world = Create(Edit(2, 4, BoundaryAxis.Horizontal, BoundaryKind.Floor),
                Edit(2, 4 - height, BoundaryAxis.Horizontal, BoundaryKind.Floor));
            var area = WorkArea.ForBoundary(new BoundaryCoord(2, 4, BoundaryAxis.Horizontal));
            var policy = new TraversalPolicy(standingHeightCells: height);
            Assert.That(area.CanInteract(world.Navigation, policy, new CellCoord(2, 4)), Is.True, "Feet may touch the top face.");
            Assert.That(area.CanInteract(world.Navigation, policy, new CellCoord(2, 4 - height)), Is.True, "The head may touch the bottom face.");
            Assert.That(area.CanInteract(world.Navigation, policy, new CellCoord(2, 5)), Is.False);
        }

        [TestCase(2)]
        [TestCase(3)]
        public static void HorizontalFaceRejectsBoundaryThroughStandingBody(int height)
        {
            // Leave the proposed edge open: an existing floor would already reject
            // this body via occupancy, hiding the new-construction regression.
            var world = Create(Edit(2, 3, BoundaryAxis.Horizontal, BoundaryKind.Floor));
            var policy = new TraversalPolicy(standingHeightCells: height);
            var stand = new CellCoord(2, 3);
            Assert.That(world.Navigation.CanOccupy(stand, policy), Is.True);
            var area = WorkArea.ForBoundary(new BoundaryCoord(2, 4, BoundaryAxis.Horizontal));
            Assert.That(area.CanInteract(world.Navigation, policy, stand), Is.False,
                "A new floor cannot pass through the worker's standing body.");
            Assert.That(area.AtStandingCell(stand).AccessibleFrom(world.Navigation, policy, 0, stand), Is.False);
        }

        [TestCase(2)]
        [TestCase(3)]
        public static void HorizontalSideApproachesRespectTheNearWall(int height)
        {
            var edge = new BoundaryCoord(2, 4, BoundaryAxis.Horizontal);
            var area = WorkArea.ForBoundary(edge);
            var policy = new TraversalPolicy(standingHeightCells: height);
            var left = new CellCoord(1, 4);
            var right = new CellCoord(3, 4);
            var open = Create(Edit(1, 4, BoundaryAxis.Horizontal, BoundaryKind.Floor),
                Edit(3, 4, BoundaryAxis.Horizontal, BoundaryKind.Floor));
            Assert.That(area.CanInteract(open.Navigation, policy, left), Is.True);
            Assert.That(area.CanInteract(open.Navigation, policy, right), Is.True);
            var blocked = Create(Edit(1, 4, BoundaryAxis.Horizontal, BoundaryKind.Floor),
                Edit(3, 4, BoundaryAxis.Horizontal, BoundaryKind.Floor),
                Edit(2, 4, BoundaryAxis.Vertical, BoundaryKind.Wall));
            Assert.That(blocked.Navigation.CanOccupy(left, policy), Is.True,
                "The obstruction is beside the worker, not inside their body.");
            Assert.That(area.CanInteract(blocked.Navigation, policy, left), Is.False);
            Assert.That(area.AccessibleFrom(blocked.Navigation, policy, 2, left), Is.False);
            Assert.That(area.CanInteract(blocked.Navigation, policy, right), Is.True,
                "A wall on the other side of the target does not block the near face.");
        }

        [TestCase(2)]
        [TestCase(3)]
        public static void HorizontalCandidatesMatchArrivalForEachBodyHeight(int height)
        {
            var world = Create(Edit(2, 4, BoundaryAxis.Horizontal, BoundaryKind.Floor),
                Edit(2, 4 - height, BoundaryAxis.Horizontal, BoundaryKind.Floor),
                Edit(1, 4, BoundaryAxis.Horizontal, BoundaryKind.Floor),
                Edit(3, 4, BoundaryAxis.Horizontal, BoundaryKind.Floor));
            var policy = new TraversalPolicy(standingHeightCells: height);
            var area = WorkArea.ForBoundary(new BoundaryCoord(2, 4, BoundaryAxis.Horizontal));
            var expected = new[] { new CellCoord(2, 4), new CellCoord(2, 4 - height), new CellCoord(1, 4), new CellCoord(3, 4) };
            Assert.That(area.GetStandCount(policy), Is.EqualTo(expected.Length));
            for (int i = 0; i < expected.Length; i++)
            {
                var stand = area.Stand(i, policy);
                Assert.That(stand, Is.EqualTo(expected[i]));
                Assert.That(area.CanInteract(world.Navigation, policy, stand), Is.True);
                Assert.That(area.AccessibleFrom(world.Navigation, policy, i, stand), Is.True);
            }
            var middle = new CellCoord(2, 3);
            Assert.That(expected, Has.None.EqualTo(middle));
            Assert.That(area.CanInteract(world.Navigation, policy, middle), Is.False);
        }

        [TestCase(BoundaryKind.Floor)]
        [TestCase(BoundaryKind.Roof)]
        public static void InterveningBoundaryRejectsWorkDespiteFaceBeingWithinReach(BoundaryKind obstruction)
        {
            var world = Create(Edit(1, 1, BoundaryAxis.Horizontal, obstruction));
            var tall = new TraversalPolicy(standingHeightCells: 3);
            var stand = new CellCoord(1, 0);
            Assert.That(WorkArea.ForBoundary(new BoundaryCoord(2, 2, BoundaryAxis.Vertical)).CanInteract(world.Navigation, tall, stand), Is.False);
            Assert.That(WorkArea.ForBoundary(new BoundaryCoord(1, 3, BoundaryAxis.Horizontal)).CanInteract(world.Navigation, tall, stand), Is.False);
        }

        [Test]
        public static void WallBetweenDistantStandAndFaceDoesNotGrantReachAndAirNeedsSupport()
        {
            var world = Create(Edit(1, 0, BoundaryAxis.Vertical, BoundaryKind.Wall));
            var area = WorkArea.ForBoundary(new BoundaryCoord(2, 2, BoundaryAxis.Vertical));
            var policy = new TraversalPolicy(standingHeightCells: 3);
            Assert.That(area.CanInteract(world.Navigation, policy, new CellCoord(0, 0)), Is.False);
            Assert.That(area.CanInteract(world.Navigation, policy, new CellCoord(1, 1)), Is.False);
        }

        [TestCase(BoundaryAxis.Vertical, 6)]
        [TestCase(BoundaryAxis.Horizontal, 4)]
        public static void CandidateEnumerationAndArrivalUseSameRule(BoundaryAxis axis, int count)
        {
            var world = Create();
            var policy = new TraversalPolicy(standingHeightCells: 3);
            var area = WorkArea.ForBoundary(new BoundaryCoord(2, 3, axis));
            Assert.That(area.GetStandCount(policy), Is.EqualTo(count));
            var candidates = new HashSet<CellCoord>();
            for (int i = 0; i < count; i++)
            {
                var stand = area.Stand(i, policy);
                Assert.That(candidates.Add(stand), Is.True);
                Assert.That(area.AccessibleFrom(world.Navigation, policy, i, stand), Is.EqualTo(area.CanInteract(world.Navigation, policy, stand)));
            }
            Assert.Throws<ArgumentOutOfRangeException>(() => area.Stand(count, policy));
            Assert.Throws<ArgumentOutOfRangeException>(() => area.Stand(-1, policy));
        }

        [Test]
        public static void RestrictedAndExcludedStandsPreserveBoundaryReachChecks()
        {
            var world = Create();
            var policy = new TraversalPolicy(standingHeightCells: 3);
            var stand = new CellCoord(1, 0);
            var area = WorkArea.ForBoundary(new BoundaryCoord(2, 2, BoundaryAxis.Vertical));
            var restricted = area.AtStandingCell(stand);
            Assert.That(restricted.GetStandCount(policy), Is.EqualTo(1));
            Assert.That(restricted.Stand(0, policy), Is.EqualTo(stand));
            Assert.That(restricted.AccessibleFrom(world.Navigation, policy, 0, stand), Is.True);
            Assert.That(restricted.CanInteract(world.Navigation, policy, new CellCoord(2, 0)), Is.False);
            Assert.That(restricted.ExcludingStand(stand).CanInteract(world.Navigation, policy, stand), Is.False);
            Assert.That(area.ExcludingStand(stand).AccessibleFrom(world.Navigation, policy, 4, stand), Is.False);
            var distant = new CellCoord(0, 0);
            Assert.That(area.AtStandingCell(distant).CanInteract(world.Navigation, policy, distant), Is.False);
        }

        [Test]
        public static void DefaultAndCellWorkAreasKeepExistingCandidates()
        {
            var policy = new TraversalPolicy(standingHeightCells: 3);
            WorkArea empty = default;
            WorkArea cell = new CellCoord(2, 2);
            Assert.That(empty.GetStandCount(policy), Is.EqualTo(4));
            Assert.That(cell.GetStandCount(policy), Is.EqualTo(4));
            Assert.That(cell.Stand(0, policy), Is.EqualTo(new CellCoord(1, 2)));
            Assert.That(cell.WithBodyHeightSideApproaches().GetStandCount(policy), Is.EqualTo(8));
            var vertical = WorkArea.ForBoundary(new BoundaryCoord(2, 2, BoundaryAxis.Vertical));
            Assert.That(vertical.StandCount, Is.EqualTo(2));
            Assert.That(vertical.Stand(0), Is.EqualTo(new CellCoord(1, 2)));
            Assert.That(vertical.Stand(1), Is.EqualTo(new CellCoord(2, 2)));
        }
    }
}
