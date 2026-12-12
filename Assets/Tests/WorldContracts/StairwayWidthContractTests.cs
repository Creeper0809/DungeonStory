using System;
using System.Collections.Generic;
using System.Linq;
using DungeonStory.World.Construction;
using DungeonStory.World.Content;
using DungeonStory.World.Environment;
using DungeonStory.World.Navigation;
using DungeonStory.World.Persistence;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEngine;
using Object = UnityEngine.Object;

namespace DungeonStory.Tests.WorldContracts
{
    public sealed class StairwayWidthContractTests
    {
        private const int Width = 10, Height = 7, Landing = 3;
        private static readonly EnvironmentStepInputs Air = new(20, 70);
        private static readonly TraversalPolicy Policy = new(allowedKinds: TraversalKind.Walk | TraversalKind.Stairs,
            canStepLedges: false, standingHeightCells: 2);

        [TestCase(1, 125, false)]
        [TestCase(2, 275, true)]
        [TestCase(3, 800, true)]
        [TestCase(4, 1337, false)]
        public void AuthoredWidthCostAndDirectionProduceExactOpeningColumns(int width, int cost, bool bidirectional)
        {
            var definition = Definition(width, cost, bidirectional);
            try
            {
                string before = JsonUtility.ToJson(definition);
                var from = new CellCoord(5, 0); var to = new CellCoord(5, Landing);
                var link = definition.CreateLink("authored-stair", from, to);
                Assert.That(link.OpeningWidth, Is.EqualTo(width));
                Assert.That(link.Cost, Is.EqualTo(cost));
                Assert.That(link.Bidirectional, Is.EqualTo(bidirectional));
                Assert.That(link.Kind, Is.EqualTo(TraversalKind.Stairs));
                var world = World();
                Assert.That(world.TryAddTraversalLink(link, out var failure), Is.True, failure.ToString());
                int start = from.X - (width - 1) / 2;
                for (int y = 1; y <= Landing; y++)
                for (int x = 0; x < Width; x++)
                    Assert.That(world.Navigation.IsStairOpening(new BoundaryCoord(x, y, BoundaryAxis.Horizontal)),
                        Is.EqualTo(x >= start && x < start + width), $"width={width}, column={x}, floor={y}");
                Assert.That(world.Navigation.IsStairOpening(new BoundaryCoord(from.X, 0, BoundaryAxis.Horizontal)), Is.False);
                Assert.That(world.Navigation.IsStairOpening(new BoundaryCoord(from.X, Landing, BoundaryAxis.Vertical)), Is.False);
                Assert.That(world.Grid.GetBoundary(new BoundaryCoord(from.X, Landing, BoundaryAxis.Horizontal)).Kind,
                    Is.EqualTo(BoundaryKind.Floor), "The derived stair opening preserves the original floor boundary.");
                AssertRoute(world, from, to, "authored-stair", width);
                Assert.That(world.Navigation.FindPath(to, from, Policy).Status,
                    Is.EqualTo(bidirectional ? PathStatus.Success : PathStatus.Unreachable));
                var saved = JsonCopy(GridWorldPersistence.CaptureForSceneReload(world));
                Assert.That(saved.links.Single().openingWidth, Is.EqualTo(width));
                Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved, world, out var restored, out var reason), Is.True, reason);
                AssertRoute(restored, from, to, link.Id, width);
                Assert.That(restored.Navigation.Links.Single().Cost, Is.EqualTo(cost));
                Assert.That(restored.Navigation.Links.Single().Bidirectional, Is.EqualTo(bidirectional));
                for (int x = 0; x < Width; x++)
                    Assert.That(restored.Navigation.IsStairOpening(new BoundaryCoord(x, Landing, BoundaryAxis.Horizontal)),
                        Is.EqualTo(x >= start && x < start + width));
                Assert.That(world.TryRemoveTraversalLink(link.Id, out failure), Is.True, failure.ToString());
                for (int x = 0; x < Width; x++)
                    Assert.That(world.Navigation.IsStairOpening(new BoundaryCoord(x, Landing, BoundaryAxis.Horizontal)), Is.False);
                Assert.That(world.Navigation.FindPath(from, to, Policy).Status, Is.EqualTo(PathStatus.Unreachable));
                Assert.That(JsonUtility.ToJson(definition), Is.EqualTo(before));
            }
            finally { Object.DestroyImmediate(definition); }
        }

        [TestCase(0)]
        [TestCase(Width - 1)]
        public void DefaultThreeColumnConstructorKeepsEdgeLinksAllowed(int column)
        {
            var world = World();
            var from = new CellCoord(column, 0); var to = new CellCoord(column, Landing);
            var link = new TraversalLink("legacy-edge", from, to, TraversalKind.Stairs, 800);
            Assert.That(link.OpeningWidth, Is.EqualTo(3));
            Assert.That(world.TryAddTraversalLink(link, out var failure), Is.True, failure.ToString());
            for (int x = 0; x < Width; x++)
                Assert.That(world.Navigation.IsStairOpening(new BoundaryCoord(x, Landing, BoundaryAxis.Horizontal)),
                    Is.EqualTo(x >= column - 1 && x <= column + 1));
            AssertRoute(world, from, to, link.Id, 3);
        }

        [Test]
        public void NarrowAndWideStairsCarryRealWorkersAndContinueAcrossJsonRestore()
        {
            var narrow = Definition(1, 425, false);
            var wide = Definition(3, 940, true);
            try
            {
                string narrowBefore = JsonUtility.ToJson(narrow), wideBefore = JsonUtility.ToJson(wide);
                var original = World(divide: true);
                Add(original, narrow.CreateLink("narrow", new CellCoord(2, 0), new CellCoord(2, Landing)));
                Add(original, wide.CreateLink("wide", new CellCoord(7, 0), new CellCoord(7, Landing)));
                AssertRoute(original, new CellCoord(2, 0), new CellCoord(2, Landing), "narrow", 1);
                AssertRoute(original, new CellCoord(7, 0), new CellCoord(7, Landing), "wide", 3);
                var build = new BuildSpecification(new[] {
                    new ConstructionStage("assembly", 1, Array.Empty<ConstructionMaterial>())
                });
                Assert.That(original.Facilities.TryDefineTable("stair-contract-table", 1, 4, build), Is.True);
                StartWorker(original, "narrow-worker", 2, "narrow-table", 3);
                StartWorker(original, "wide-worker", 7, "wide-table", 8);
                Until(original, () => OnFlight(original, "narrow-worker", 2) && OnFlight(original, "wide-worker", 7));
                AssertActiveLink(original, "narrow-worker", "narrow", 1);
                AssertActiveLink(original, "wide-worker", "wide", 3);

                var saved = JsonCopy(GridWorldPersistence.CaptureForSceneReload(original));
                Assert.That(saved.version, Is.EqualTo(WorldCheckpoint.CurrentVersion));
                Assert.That(saved.links.Single(row => row.id == "narrow").openingWidth, Is.EqualTo(1));
                Assert.That(saved.links.Single(row => row.id == "wide").openingWidth, Is.EqualTo(3));
                Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved, original, out var restored, out var reason), Is.True, reason);
                var restoredNarrow = restored.Navigation.Links.Single(link => link.Id == "narrow");
                var restoredWide = restored.Navigation.Links.Single(link => link.Id == "wide");
                Assert.That(restoredNarrow.OpeningWidth, Is.EqualTo(1));
                Assert.That(restoredNarrow.Cost, Is.EqualTo(425));
                Assert.That(restoredNarrow.Bidirectional, Is.False);
                Assert.That(restoredWide.OpeningWidth, Is.EqualTo(3));
                Assert.That(restoredWide.Cost, Is.EqualTo(940));
                Assert.That(restoredWide.Bidirectional, Is.True);
                Assert.That(restored.Navigation.IsStairOpening(new BoundaryCoord(1, Landing, BoundaryAxis.Horizontal)), Is.False);
                Assert.That(restored.Navigation.IsStairOpening(new BoundaryCoord(2, Landing, BoundaryAxis.Horizontal)), Is.True);
                foreach (int x in new[] { 6, 7, 8 })
                    Assert.That(restored.Navigation.IsStairOpening(new BoundaryCoord(x, Landing, BoundaryAxis.Horizontal)), Is.True);
                AssertRoute(restored, new CellCoord(2, 0), new CellCoord(2, Landing), "narrow", 1);
                AssertRoute(restored, new CellCoord(7, 0), new CellCoord(7, Landing), "wide", 3);
                Until(restored, () => restored.Facilities.TryGetSnapshot("narrow-table", out _) &&
                    restored.Facilities.TryGetSnapshot("wide-table", out _));
                foreach (string id in new[] { "narrow-worker", "wide-worker" })
                {
                    Assert.That(restored.Construction.Workforce.TryReadWorker(id, out var worker), Is.True);
                    Assert.That(worker.Cell.Y, Is.EqualTo(Landing), "Actual workers must reach the upper floor and finish their work.");
                }
                Assert.That(restored.Construction.SiteSnapshots, Is.Empty);
                Assert.That(OnFlight(original, "narrow-worker", 2), Is.True, "Restoration does not advance the original world.");
                Assert.That(OnFlight(original, "wide-worker", 7), Is.True);
                Assert.That(JsonUtility.ToJson(narrow), Is.EqualTo(narrowBefore));
                Assert.That(JsonUtility.ToJson(wide), Is.EqualTo(wideBefore));
            }
            finally { Object.DestroyImmediate(narrow); Object.DestroyImmediate(wide); }
        }

        [TestCase(0)]
        [TestCase(-1)]
        public void InvalidAuthoredAndSavedWidthsRejectWithoutChangingTheLiveWorld(int width)
        {
            var definition = Definition(width, 800, true);
            try
            {
                string before = JsonUtility.ToJson(definition);
                var from = new CellCoord(2, 0); var to = new CellCoord(2, Landing);
                Assert.Throws<ArgumentException>(() => definition.CreateLink("invalid", from, to));
                Assert.Throws<ArgumentException>(() => new TraversalLink("invalid", from, to, TraversalKind.Stairs, 800, openingWidth: width));
                Assert.That(JsonUtility.ToJson(definition), Is.EqualTo(before));
                var original = World();
                Add(original, new TraversalLink("valid", from, to, TraversalKind.Stairs, 800, openingWidth: 1));
                long gridRevision = original.Grid.Revision, navigationRevision = original.Navigation.Revision;
                var saved = JsonCopy(GridWorldPersistence.CaptureForSceneReload(original));
                saved.links.Single().openingWidth = width;
                Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved, original, out var rejected, out var reason), Is.False);
                Assert.That(rejected, Is.Null); Assert.That(reason, Is.Not.Null.And.Not.Empty);
                Assert.That(original.Grid.Revision, Is.EqualTo(gridRevision));
                Assert.That(original.Navigation.Revision, Is.EqualTo(navigationRevision));
                Assert.That(original.Navigation.Links.Single().OpeningWidth, Is.EqualTo(1));
                AssertRoute(original, from, to, "valid", 1);
                Assert.That(original.Grid.GetBoundary(new BoundaryCoord(2, Landing, BoundaryAxis.Horizontal)).Kind, Is.EqualTo(BoundaryKind.Floor));
            }
            finally { Object.DestroyImmediate(definition); }
        }

        private static GridWorld World(bool divide = false)
        {
            var world = new GridWorld(Width, Height, new CellData(TerrainKind.Ground, CellArea.Interior));
            var edits = new List<BoundaryEdit>();
            for (int x = 0; x < Width; x++)
                foreach (int y in new[] { 0, Landing })
                    edits.Add(new BoundaryEdit(new BoundaryCoord(x, y, BoundaryAxis.Horizontal), new CellBoundary(BoundaryKind.Floor)));
            if (divide)
                for (int y = 0; y < Height; y++)
                    edits.Add(new BoundaryEdit(new BoundaryCoord(5, y, BoundaryAxis.Vertical), new CellBoundary(BoundaryKind.Wall)));
            Assert.That(world.TryChangeBoundaries(edits, out _, out var failure), Is.True, failure.ToString());
            return world;
        }

        private static void Add(GridWorld world, TraversalLink link) =>
            Assert.That(world.TryAddTraversalLink(link, out var failure), Is.True, failure.ToString());
        private static void AssertRoute(GridWorld world, CellCoord from, CellCoord to, string id, int width)
        {
            var route = world.Navigation.FindPath(from, to, Policy);
            Assert.That(route.Status, Is.EqualTo(PathStatus.Success));
            Assert.That(route.Steps.Count, Is.EqualTo(1));
            Assert.That(route.Steps[0].Link.Id, Is.EqualTo(id));
            Assert.That(route.Steps[0].Link.OpeningWidth, Is.EqualTo(width));
            Assert.That(world.Navigation.IsStepCurrent(route.Steps[0], Policy), Is.True);
        }
        private static void StartWorker(GridWorld world, string id, int column, string site, int siteColumn)
        {
            Assert.That(world.Construction.Workforce.TryAdd(id, new CellCoord(column, 0), 4, Policy), Is.True);
            Assert.That(world.Construction.TryStart(site, "stair-contract-table", new CellCoord(siteColumn, Landing), 0, out var reason), Is.True, reason);
        }
        private static bool OnFlight(GridWorld world, string id, int column) =>
            world.Construction.Workforce.TryReadWorker(id, out var worker) && worker.Cell == new CellCoord(column, 0) &&
            worker.NextCell == new CellCoord(column, Landing) && worker.TravelFraction > 0;
        private static void AssertActiveLink(GridWorld world, string actor, string id, int width)
        {
            var path = new List<TraversalStep>();
            Assert.That(world.TryCopyCharacterMovementPath(actor, path), Is.True);
            Assert.That(path.Any(step => step.Link?.Id == id && step.Link.OpeningWidth == width), Is.True);
        }
        private static void Until(GridWorld world, Func<bool> ready)
        {
            for (int tick = 0; tick < 300 && !ready(); tick++) world.Tick(.1, Air);
            Assert.That(ready(), Is.True, "Real worker movement and construction must reach the requested public state.");
        }
        private static GridWorldSaveData JsonCopy(GridWorldSaveData value) =>
            JsonUtility.FromJson<GridWorldSaveData>(JsonUtility.ToJson(value));
        private static StairwaySO Definition(int width, int cost, bool bidirectional)
        {
            var definition = ScriptableObject.CreateInstance<StairwaySO>();
            JsonUtility.FromJsonOverwrite(JsonUtility.ToJson(new StairwayInput {
                id = "stairway:contract-" + width, displayName = "계단 폭 검사", openingWidth = width,
                cost = cost, bidirectional = bidirectional
            }), definition);
            return definition;
        }
        [Serializable] private sealed class StairwayInput
        {
            public string id, displayName;
            public int openingWidth, cost;
            public bool bidirectional;
        }
    }
}
