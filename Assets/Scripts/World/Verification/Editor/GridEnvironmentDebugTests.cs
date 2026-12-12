using System;
using DungeonStory.World.Environment;
using DungeonStory.World.Runtime;
using DungeonStory.World.Persistence;
using DungeonStory.World.Spatial;
using NUnit.Framework;

namespace DungeonStory.World.Editor
{
    //////////////////////////////
    // 디버그 명령·전파 회귀 영역
    //////////////////////////////
    public static class GridEnvironmentDebugTests
    {
        private static GridWorld Pair()
        {
            var w = new GridWorld(2, 1, new CellData(TerrainKind.Ground, CellArea.Interior), new[] { new GasDefinition("gas.mist", 1, 0, halfLifeSeconds: 0) });
            Edge(w, 0, 0, BoundaryAxis.Vertical, BoundaryKind.Wall); Edge(w, 2, 0, BoundaryAxis.Vertical, BoundaryKind.Wall);
            Edge(w, 0, 1, BoundaryAxis.Horizontal, BoundaryKind.Roof); Edge(w, 1, 1, BoundaryAxis.Horizontal, BoundaryKind.Roof);
            // Start inside an already enclosed layout; newly built walls retain existing outdoor light.
            Assert.That(GridWorldPersistence.TryCreateWorld(GridWorldPersistence.Capture(w), out var enclosed, out var failure), Is.True, failure);
            return enclosed;
        }
        private static void Edge(GridWorld w, int x, int y, BoundaryAxis axis, BoundaryKind kind)
        { Assert.That(w.TryChangeBoundary(new BoundaryCoord(x, y, axis), new CellBoundary(kind), out _, out _), Is.True); }
        private static float Read(GridWorld w, string channel, int x)
        { Assert.That(w.Environment.Query.TryGetValue(channel, new CellCoord(x, 0), out float value), Is.True); return value; }
        private static float Add(GridWorld w, string channel, int x, float value)
        { Assert.That(w.Environment.TryAddDebugValue(channel, new CellCoord(x, 0), value, out float applied, out string failure), Is.True, failure); return applied; }
        [Test] public static void IncrementsAreImmediateBoundedAndDoNotCreateSources()
        {
            var w = Pair();
            Assert.That(Add(w, EnvironmentChannels.Temperature, 0, 1), Is.EqualTo(1));
            Assert.That(Add(w, EnvironmentChannels.Temperature, 0, 10), Is.EqualTo(10));
            Assert.That(Add(w, EnvironmentChannels.Temperature, 0, 100), Is.EqualTo(49));
            Assert.That(Read(w, EnvironmentChannels.Temperature, 1), Is.EqualTo(80), "Temperature belongs to the room.");
            Assert.That(Add(w, EnvironmentChannels.Smoke, 0, 1), Is.EqualTo(1));
            Assert.That(Add(w, EnvironmentChannels.Smoke, 0, 10), Is.EqualTo(10));
            Assert.That(Read(w, EnvironmentChannels.Smoke, 1), Is.Zero);
            Assert.That(Add(w, EnvironmentChannels.Smoke, 0, 100), Is.EqualTo(89));
            w.Tick(.25, new EnvironmentStepInputs(20, 70));
            Assert.That(Read(w, EnvironmentChannels.Smoke, 0), Is.LessThan(100)); Assert.That(Read(w, EnvironmentChannels.Smoke, 1), Is.GreaterThan(0));
            long revision = w.Environment.Revision;
            Assert.That(w.Environment.TryAddDebugValue("missing", new CellCoord(0, 0), 1, out _, out _), Is.False);
            Assert.That(w.Environment.TryAddDebugValue(EnvironmentChannels.Smoke, new CellCoord(99, 0), 1, out _, out _), Is.False);
            Assert.That(w.Environment.TryAddDebugValue(EnvironmentChannels.Smoke, new CellCoord(0, 0), float.NaN, out _, out _), Is.False);
            Assert.That(w.Environment.Revision, Is.EqualTo(revision));
            var outside = new GridWorld(2, 1, new CellData(TerrainKind.Ground, CellArea.Exterior));
            Assert.That(outside.Environment.TryAddDebugValue(EnvironmentChannels.Temperature, new CellCoord(0, 0), 1, out _, out var reason), Is.False);
            Assert.That(reason, Does.Contain("Enclose"));
        }
        [Test] public static void CachedGasEdgesTrackDoorAndExteriorChanges()
        {
            var w = Pair(); Add(w, "gas.mist", 0, 100); var input = new EnvironmentStepInputs(20, 70);
            w.Tick(.25, input); Assert.That(Read(w, "gas.mist", 0), Is.EqualTo(75)); Assert.That(Read(w, "gas.mist", 1), Is.EqualTo(25));
            Edge(w, 1, 0, BoundaryAxis.Vertical, BoundaryKind.ClosedDoor); w.Tick(.25, input);
            Assert.That(Read(w, "gas.mist", 0), Is.EqualTo(75)); Assert.That(Read(w, "gas.mist", 1), Is.EqualTo(25));
            Edge(w, 1, 0, BoundaryAxis.Vertical, BoundaryKind.OpenDoor); w.Tick(.25, input);
            Assert.That(Read(w, "gas.mist", 0), Is.EqualTo(62.5)); Assert.That(Read(w, "gas.mist", 1), Is.EqualTo(37.5));
            Edge(w, 0, 0, BoundaryAxis.Vertical, BoundaryKind.Open); w.Tick(.25, input);
            Assert.That(Read(w, "gas.mist", 0), Is.EqualTo(40.625)); Assert.That(Read(w, "gas.mist", 1), Is.EqualTo(43.75));
            var query = w.Environment.Query;
            Assert.That(query.TryGetCellValues("gas.mist", out var cells), Is.True);
            Assert.That(cells.Length, Is.EqualTo(w.Grid.CellCount));
            Assert.That(cells[0], Is.EqualTo(40.625)); Assert.That(cells[1], Is.EqualTo(43.75));
            Assert.That(query.TryGetCellValues(EnvironmentChannels.AirQuality, out _), Is.False);
            Assert.That(query.TryGetValue(EnvironmentChannels.AirQuality, new CellCoord(1, 0), out _), Is.True);
        }
        [Test] public static void DenseGasPublishesLateChangesTogether()
        {
            const string mist = "gas.mist";
            var off = new EnvironmentStepInputs(20, 70);
            GridWorld Seed()
            {
                var w = new GridWorld(64, 4, new CellData(TerrainKind.Ground, CellArea.Interior), new[] { new GasDefinition(mist, .75f, 0) });
                for (int y = 0; y < 4; y++)
                    for (int x = 0; x < 64; x++)
                        Assert.That(w.Environment.TryAddDebugValue(mist, new CellCoord(x, y), 4 + (x + y) % 9, out _, out _), Is.True);
                w.Tick(.25, off);
                return w;
            }
            EnvironmentStepInputs Exposure(float scale) => new EnvironmentStepInputs(20, 70, new[] {
                new EnvironmentSource(new CellCoord(12, 1), mist, 16 * scale),
                new EnvironmentSource(new CellCoord(13, 1), EnvironmentChannels.Ventilation, 4 * scale)
            }, new[] { new OutdoorGas(mist, 8 * scale) });
            var sliced = Seed();
            var reference = Seed();
            Assert.That(sliced.Environment.Query.TryGetCellValues(mist, out var live), Is.True);
            var previous = live.ToArray();
            sliced.Tick(.1875, off);
            Assert.That(live.ToArray(), Is.EqualTo(previous));
            foreach (var w in new[] { sliced, reference })
            {
                Add(w, mist, 15, 23);
                Edge(w, 16, 0, BoundaryAxis.Vertical, BoundaryKind.ClosedDoor);
            }
            sliced.Tick(.0625, Exposure(1));
            reference.Tick(.25, Exposure(.25f));
            Assert.That(reference.Environment.Query.TryGetCellValues(mist, out var expected), Is.True);
            Assert.That(live.ToArray(), Is.EqualTo(expected.ToArray()));
        }
        [Test] public static void LightingPublishesWithCurrentWallsAndWeightedInputs()
        {
            const int width = 64, height = 5;
            const string channel = EnvironmentChannels.Light;
            var off = new EnvironmentStepInputs(20, 40);
            GridWorld Seed()
            {
                var world = new GridWorld(width, height, new CellData(TerrainKind.Ground, CellArea.Interior));
                world.Tick(1, off);
                Add(world, channel, 30, 25);
                world.Tick(1, off);
                return world;
            }
            var sliced = Seed();
            var reference = Seed();
            float oldLight = Read(sliced, channel, 29);
            sliced.Tick(.75, off);
            Assert.That(Read(sliced, channel, 29), Is.EqualTo(oldLight));
            foreach (var world in new[] { sliced, reference })
            {
                Add(world, channel, 15, 20);
                Edge(world, 16, 0, BoundaryAxis.Vertical, BoundaryKind.Wall);
            }
            var cell = new CellCoord(32, 2);
            sliced.Tick(.25, new EnvironmentStepInputs(20, 80, new[] { new EnvironmentSource(cell, channel, 100, 3) }));
            reference.Tick(1, new EnvironmentStepInputs(20, 50, new[] { new EnvironmentSource(cell, channel, 25, 3) }));
            for (int y = 0; y < height; y++)
                for (int x = 0; x < width; x++)
                {
                    var point = new CellCoord(x, y);
                    Assert.That(sliced.Environment.Query.TryGetValue(channel, point, out float value), Is.True);
                    Assert.That(reference.Environment.Query.TryGetValue(channel, point, out float expected), Is.True);
                    Assert.That(value, Is.EqualTo(expected));
                }
        }
        [Test] public static void CachedLightingPreservesTransmissionAndChangedInputs()
        {
            var w = Pair(); Add(w, EnvironmentChannels.Light, 0, 80); var off = new EnvironmentStepInputs(20, 70);
            w.Tick(1, off); Assert.That(Read(w, EnvironmentChannels.Light, 0), Is.EqualTo(87.84).Within(.0001)); Assert.That(Read(w, EnvironmentChannels.Light, 1), Is.EqualTo(25.76).Within(.0001));
            var doors = Pair(); Edge(doors, 1, 0, BoundaryAxis.Vertical, BoundaryKind.ClosedDoor); Add(doors, EnvironmentChannels.Light, 0, 80);
            doors.Tick(1, off); Assert.That(Read(doors, EnvironmentChannels.Light, 0), Is.EqualTo(67.2).Within(.0001)); Assert.That(Read(doors, EnvironmentChannels.Light, 1), Is.EqualTo(46.4).Within(.0001));
            var sources = Pair(); Edge(sources, 1, 0, BoundaryAxis.Vertical, BoundaryKind.Wall);
            var lamp = new EnvironmentStepInputs(20, 70, new[] { new EnvironmentSource(new CellCoord(0, 0), EnvironmentChannels.Light, 100, 2) });
            sources.Tick(1, lamp); Assert.That(Read(sources, EnvironmentChannels.Light, 1), Is.EqualTo(20));
            Edge(sources, 1, 0, BoundaryAxis.Vertical, BoundaryKind.Open); sources.Tick(1, lamp);
            Assert.That(Read(sources, EnvironmentChannels.Light, 1), Is.EqualTo(100 * 2.0 / 3).Within(.0001));
            Edge(sources, 1, 0, BoundaryAxis.Vertical, BoundaryKind.Wall); sources.Tick(1, lamp);
            Assert.That(Read(sources, EnvironmentChannels.Light, 1), Is.EqualTo(62.933333).Within(.0001));
            var partial = Pair();
            var point = new EnvironmentStepInputs(20, 70, new[] { new EnvironmentSource(new CellCoord(0, 0), EnvironmentChannels.Light, 100) });
            partial.Tick(.25, point); partial.Tick(.75, off); Assert.That(Read(partial, EnvironmentChannels.Light, 0), Is.EqualTo(25));
            partial.Tick(1, off); Assert.That(Read(partial, EnvironmentChannels.Light, 0), Is.LessThan(25));
        }
    }
}
