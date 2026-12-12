using System;
using System.Collections.Generic;
using DungeonStory.World.Environment;
using DungeonStory.World.Persistence;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;

namespace DungeonStory.World.Editor
{
    public static class GridLocalEnvironmentTests
    {
        private static GridWorld World(int width, int height = 1)
        {
            // These tests isolate transport/ventilation. Half-life behavior has its own tests.
            var saved = GridWorldPersistence.Capture(new GridWorld(width, height, new CellData(TerrainKind.Ground, CellArea.Interior)));
            foreach (var gas in saved.gases) gas.halfLifeSeconds = 0;
            Assert.That(GridWorldPersistence.TryCreateWorld(saved, out var w, out var error), Is.True, error);
            GridEnvironmentTests.Enclose(w); return w;
        }
        private static void Edge(GridWorld w, int x, BoundaryKind kind)
            => GridEnvironmentTests.Edge(w, x, 0, BoundaryAxis.Vertical, kind);
        private static float Read(GridWorld w, string channel, int x, int y = 0)
        { Assert.That(w.Environment.Query.TryGetValue(channel, new CellCoord(x, y), out float value), Is.True); return value; }
        private static double Sum(GridWorld w, string channel)
        { double sum = 0; for (int y = 0; y < w.Grid.Height; y++) for (int x = 0; x < w.Grid.Width; x++) sum += Read(w, channel, x, y); return sum; }
        private static void Add(GridWorld w, string channel, int x, float value, int y = 0)
            => Assert.That(w.Environment.TryAddDebugValue(channel, new CellCoord(x, y), value, out _, out var error), Is.True, error);
        private static readonly EnvironmentStepInputs Empty = new EnvironmentStepInputs(20, 70);

        [Test] public static void MixedEditsMatchCellConnectivity()
        {
            const int width = 11, height = 7;
            var scene = new GridWorld(width, height, new CellData(TerrainKind.Ground, CellArea.Interior));
            var saved = GridWorldPersistence.Capture(scene);
            saved.cells[3 * width + 4] = (int)TerrainKind.Ground | (int)CellArea.Blocked << 8;
            saved.cells[4 * width + 8] = (int)TerrainKind.Ground | (int)CellArea.Exterior << 8;
            Assert.That(GridWorldPersistence.TryCreateWorld(saved, out var w, out string failure), Is.True, failure);
            GridEnvironmentExpansionTests.Enclose(w);
            var random = new System.Random(843);
            // Combine horizontal seams, vertical dividers, holes and exposed regions.
            for (int batch = 0; batch < 24; batch++)
            {
                var edits = new List<BoundaryEdit>();
                var seen = new HashSet<BoundaryCoord>();
                while (edits.Count < 14)
                {
                    bool vertical = random.Next(2) == 0;
                    var edge = new BoundaryCoord(random.Next(vertical ? width + 1 : width), random.Next(vertical ? height : height + 1),
                        vertical ? BoundaryAxis.Vertical : BoundaryAxis.Horizontal);
                    if (!seen.Add(edge)) continue;
                    var kind = random.Next(3) == 0 ? BoundaryKind.Open : vertical ? BoundaryKind.Wall : BoundaryKind.Floor;
                    edits.Add(new BoundaryEdit(edge, new CellBoundary(kind)));
                }
                Assert.That(w.TryChangeBoundaries(edits, out _, out _), Is.True);
                var visited = new HashSet<CellCoord>();
                var ids = new HashSet<int>();
                for (int y = 0; y < height; y++) for (int x = 0; x < width; x++)
                {
                    var seed = new CellCoord(x, y);
                    w.Grid.TryGetCell(seed, out var tile);
                    if (tile.Area == CellArea.Blocked || !visited.Add(seed)) continue;
                    var cells = new List<CellCoord> { seed }; bool exposed = false;
                    for (int i = 0; i < cells.Count; i++)
                    {
                        var c = cells[i]; w.Grid.TryGetCell(c, out var here); exposed |= here.Area == CellArea.Exterior;
                        Visit(c.X - 1,c.Y, c.X,c.Y, BoundaryAxis.Vertical);
                        Visit(c.X + 1,c.Y, c.X+1,c.Y, BoundaryAxis.Vertical);
                        Visit(c.X,c.Y - 1, c.X,c.Y, BoundaryAxis.Horizontal);
                        Visit(c.X,c.Y + 1, c.X,c.Y+1, BoundaryAxis.Horizontal);
                    }
                    Assert.That(w.Rooms.TryGetRoom(seed, out var origin), Is.True);
                    Assert.That(ids.Add(origin.Id), Is.True);
                    Assert.That(origin.CellCount, Is.EqualTo(cells.Count)); Assert.That(origin.IsExterior, Is.EqualTo(exposed));
                    foreach (var c in cells) { Assert.That(w.Rooms.TryGetRoom(c, out var member), Is.True); Assert.That(member.Id, Is.EqualTo(origin.Id)); }
                    void Visit(int nx,int ny,int ex,int ey,BoundaryAxis axis)
                    {
                        if (w.Grid.GetBoundary(new BoundaryCoord(ex,ey,axis)).SeparatesRooms) return;
                        var n = new CellCoord(nx,ny);
                        if (!w.Grid.TryGetCell(n,out var neighbor)) { exposed = true; return; }
                        if (neighbor.Area != CellArea.Blocked && visited.Add(n)) cells.Add(n);
                    }
                }
                Assert.That(w.Rooms.Count, Is.EqualTo(ids.Count));
            }
        }

        [Test] public static void LocalRoomsPreserveUnrelatedStateAndSurviveRepeatedSplitMerge()
        {
            var w = World(12); Edge(w, 2, BoundaryKind.Wall); Edge(w, 4, BoundaryKind.Wall);
            Add(w, EnvironmentChannels.Temperature, 0, 10); Add(w, EnvironmentChannels.Temperature, 2, 20);
            Add(w, EnvironmentChannels.Temperature, 5, 30);
            w.Rooms.TryGetRoom(new CellCoord(5, 0), out var unaffected);
            for (int repeat = 0; repeat < 12; repeat++)
            {
                Edge(w, 2, BoundaryKind.Open);
                Assert.That(w.Rooms.LastRebuiltCellCount, Is.EqualTo(4));
                Assert.That(Read(w, EnvironmentChannels.Temperature, 0), Is.EqualTo(35));
                Edge(w, 2, BoundaryKind.Wall);
                Assert.That(w.Rooms.LastRebuiltCellCount, Is.EqualTo(4));
                w.Rooms.TryGetRoom(new CellCoord(5, 0), out var after);
                Assert.That(after.Id, Is.EqualTo(unaffected.Id)); Assert.That(after.CellCount, Is.EqualTo(8));
                Assert.That(Read(w, EnvironmentChannels.Temperature, 5), Is.EqualTo(50));
                // Full reconstruction gives an independent topology check; slot IDs are deliberately ignored.
                Assert.That(GridWorldPersistence.TryCreateWorld(GridWorldPersistence.Capture(w), out var rebuilt, out var error), Is.True, error);
                Assert.That(rebuilt.Rooms.Count, Is.EqualTo(w.Rooms.Count));
                for (int x = 0; x < 12; x++)
                {
                    w.Rooms.TryGetRoom(new CellCoord(x, 0), out var live); rebuilt.Rooms.TryGetRoom(new CellCoord(x, 0), out var fresh);
                    Assert.That(live.CellCount, Is.EqualTo(fresh.CellCount)); Assert.That(live.IsExterior, Is.EqualTo(fresh.IsExterior));
                    Assert.That(Read(rebuilt, EnvironmentChannels.Temperature, x), Is.EqualTo(Read(w, EnvironmentChannels.Temperature, x)).Within(.051));
                }
            }
            // Merging both sides in one batch must include all three original regions.
            Assert.That(w.TryChangeBoundaries(new[] {
                new BoundaryEdit(new BoundaryCoord(2, 0, BoundaryAxis.Vertical), new CellBoundary(BoundaryKind.Open)),
                new BoundaryEdit(new BoundaryCoord(4, 0, BoundaryAxis.Vertical), new CellBoundary(BoundaryKind.Open)) }, out _, out _), Is.True);
            Assert.That(w.Rooms.Count, Is.EqualTo(1)); Assert.That(Read(w, EnvironmentChannels.Temperature, 0), Is.EqualTo(45).Within(.001));
        }

        [Test] public static void SealedGasConservesMassAcrossSparseDenseAndLegacyRestore()
        {
            foreach (int width in new[] { 3, 24 })
            {
                var w = World(width, 3);
                Add(w, EnvironmentChannels.Smoke, 0, 60, 1); Add(w, EnvironmentChannels.ToxicGas, width - 1, 40, 1);
                for (int step = 0; step < 240; step++) w.Tick(.25, Empty);
                Assert.That(Sum(w, EnvironmentChannels.Smoke), Is.EqualTo(60).Within(.001));
                Assert.That(Sum(w, EnvironmentChannels.ToxicGas), Is.EqualTo(40).Within(.001));
                Assert.That(Read(w, EnvironmentChannels.Smoke, 1, 1), Is.GreaterThan(0));
            }
            var uniform = World(6);
            for (int x = 0; x < 6; x++) Add(uniform, EnvironmentChannels.Smoke, x, 10);
            var saved = GridWorldPersistence.Capture(uniform);
            foreach (var gas in saved.gases) gas.decay = .5f; // Old saves may still contain this retired field.
            Assert.That(GridWorldPersistence.TryCreateWorld(saved, out var restored, out var error), Is.True, error);
            restored.Tick(60, Empty);
            for (int x = 0; x < 6; x++) Assert.That(Read(restored, EnvironmentChannels.Smoke, x), Is.EqualTo(10));
        }

        [Test] public static void VentilationAndOutdoorExchangeStopWhenClosedOrRemoved()
        {
            var w = World(1); Add(w, EnvironmentChannels.Smoke, 0, 20); Add(w, EnvironmentChannels.ToxicGas, 0, 15);
            var vent = new EnvironmentStepInputs(20, 70, new[] { new EnvironmentSource(new CellCoord(0, 0), EnvironmentChannels.Ventilation, 2) });
            w.Tick(2, vent); Assert.That(Sum(w, EnvironmentChannels.Smoke), Is.EqualTo(16)); Assert.That(Sum(w, EnvironmentChannels.ToxicGas), Is.EqualTo(11));
            w.Tick(10, Empty); Assert.That(Sum(w, EnvironmentChannels.Smoke), Is.EqualTo(16));
            Edge(w, 0, BoundaryKind.OpenDoor); w.Tick(1, Empty);
            double afterOpen = Sum(w, EnvironmentChannels.Smoke); Assert.That(afterOpen, Is.LessThan(16));
            Edge(w, 0, BoundaryKind.ClosedDoor); w.Tick(10, Empty); Assert.That(Sum(w, EnvironmentChannels.Smoke), Is.EqualTo(afterOpen));
            w.Tick(10, vent); Assert.That(Sum(w, EnvironmentChannels.Smoke), Is.Zero);
            w.Tick(10, Empty); Assert.That(Sum(w, EnvironmentChannels.Smoke), Is.Zero);
            w.Tick(.25, new EnvironmentStepInputs(20, 70, new[] { new EnvironmentSource(new CellCoord(0, 0), EnvironmentChannels.Smoke, 8) }));
            Assert.That(Sum(w, EnvironmentChannels.Smoke), Is.EqualTo(2), "An empty field wakes when a source is added.");
        }

        [Test] public static void SparseFrontierTracksDoorChangesAndLightRemaps()
        {
            var w = World(24); Edge(w, 2, BoundaryKind.ClosedDoor); Edge(w, 4, BoundaryKind.Wall);
            Add(w, EnvironmentChannels.Smoke, 1, 40);
            w.Tick(1, Empty); Assert.That(Read(w, EnvironmentChannels.Smoke, 2), Is.Zero);
            Edge(w, 2, BoundaryKind.OpenDoor); w.Tick(.25, Empty);
            Assert.That(Read(w, EnvironmentChannels.Smoke, 2), Is.GreaterThan(0));
            Assert.That(Sum(w, EnvironmentChannels.Smoke), Is.EqualTo(40).Within(.001));
            // Finish the partial lighting interval and let initial outdoor brightness settle.
            w.Tick(10.75, Empty);
            var lights = new EnvironmentStepInputs(20, 70, new[] { new EnvironmentSource(new CellCoord(0, 0), EnvironmentChannels.Light, 100, 5) });
            w.Tick(1, lights); float before = Read(w, EnvironmentChannels.Light, 2);
            Edge(w, 2, BoundaryKind.Open); w.Tick(1, lights);
            Assert.That(Read(w, EnvironmentChannels.Light, 2), Is.GreaterThan(before));
            Assert.That(Read(w, EnvironmentChannels.Light, 2), Is.GreaterThanOrEqualTo(66.66f));
            Assert.That(Read(w, EnvironmentChannels.Light, 5), Is.LessThan(40), "The wall at x=4 still excludes this cell from the source.");
        }
    }
}
