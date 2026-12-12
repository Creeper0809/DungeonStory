using System;
using System.Collections.Generic;
using DungeonStory.World.Environment;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;

namespace DungeonStory.World.Editor
{
    public static class GridEnvironmentTests
    {
        private static GridWorld World(int width, int height = 1) => new GridWorld(width, height, new CellData(TerrainKind.Ground, CellArea.Interior));
        internal static void Edge(GridWorld w, int x, int y, BoundaryAxis axis, BoundaryKind kind)
            => Assert.That(w.TryChangeBoundary(new BoundaryCoord(x, y, axis), new CellBoundary(kind), out _, out var failure), Is.True, failure.ToString());
        internal static void Enclose(GridWorld w)
        {
            for (int y = 0; y < w.Grid.Height; y++) { Edge(w, 0, y, BoundaryAxis.Vertical, BoundaryKind.Wall); Edge(w, w.Grid.Width, y, BoundaryAxis.Vertical, BoundaryKind.Wall); }
            for (int x = 0; x < w.Grid.Width; x++) Edge(w, x, w.Grid.Height, BoundaryAxis.Horizontal, BoundaryKind.Roof);
        }
        private static float Read(GridWorld w, string channel, int x, int y = 0)
        { Assert.That(w.Environment.Query.TryGetValue(channel, new CellCoord(x, y), out float value), Is.True); return value; }
        private static EnvironmentStepInputs Input(params EnvironmentSource[] sources) => new EnvironmentStepInputs(20, 70, sources);
        private static EnvironmentSource Source(int x, string channel, float value) => new EnvironmentSource(new CellCoord(x, 0), channel, value);

        [Test] public static void EnclosureAndDoorQueriesAreCurrent()
        {
            var w = World(3, 3); Enclose(w);
            Assert.That(w.Rooms.Count, Is.EqualTo(1));
            Assert.That(w.Rooms.IsExterior(new CellCoord(1, 1)), Is.False);
            for (int y = 0; y < 3; y++) Edge(w, 1, y, BoundaryAxis.Vertical, y == 0 ? BoundaryKind.ClosedDoor : BoundaryKind.Wall);
            Assert.That(w.Rooms.Count, Is.EqualTo(2));
            long revision = w.Rooms.Revision;
            Edge(w, 1, 0, BoundaryAxis.Vertical, BoundaryKind.OpenDoor);
            Assert.That(w.Rooms.Revision, Is.EqualTo(revision), "Opening a leaf does not rebuild room ownership.");
            Edge(w, 1, 0, BoundaryAxis.Vertical, BoundaryKind.Open);
            Assert.That(w.Rooms.Count, Is.EqualTo(1));
            Edge(w, 0, 0, BoundaryAxis.Vertical, BoundaryKind.Open);
            Assert.That(w.Rooms.IsExterior(new CellCoord(2, 2)), Is.True);
            Assert.That(w.Environment.TrySample(new CellCoord(-1, 0), out _), Is.False);
        }

        [Test] public static void RoomHeatVolumeMergeSplitAndPendingEnergy()
        {
            var small = World(1); var large = World(3); Enclose(small); Enclose(large);
            small.Tick(1, Input(Source(0, EnvironmentChannels.Temperature, 6)));
            large.Tick(1, Input(Source(0, EnvironmentChannels.Temperature, 6)));
            Assert.That(Read(small, EnvironmentChannels.Temperature, 0), Is.EqualTo(26));
            Assert.That(Read(large, EnvironmentChannels.Temperature, 2), Is.EqualTo(22));
            var a = World(3); var b = World(3);
            foreach (var w in new[] { a, b })
            {
                Enclose(w); Edge(w, 1, 0, BoundaryAxis.Vertical, BoundaryKind.Wall);
                w.Tick(1, Input(Source(0, EnvironmentChannels.Temperature, 6)));
                w.Tick(.5, w == a ? Input(Source(0, EnvironmentChannels.Temperature, 6)) : Input());
                Edge(w, 1, 0, BoundaryAxis.Vertical, BoundaryKind.Open);
                Assert.That(Read(w, EnvironmentChannels.Temperature, 2), Is.EqualTo(22));
                Edge(w, 2, 0, BoundaryAxis.Vertical, BoundaryKind.Wall);
                Assert.That(Read(w, EnvironmentChannels.Temperature, 0), Is.EqualTo(22));
                w.Tick(.5, Input());
            }
            float difference = 0;
            for (int x = 0; x < 3; x++) difference += Read(a, EnvironmentChannels.Temperature, x) - Read(b, EnvironmentChannels.Temperature, x);
            Assert.That(difference, Is.EqualTo(3).Within(.0001), "Pending heat survives merge/split by volume.");
            a.Tick(1, new EnvironmentStepInputs(-10, 70));
            Edge(a, 0, 0, BoundaryAxis.Vertical, BoundaryKind.Open);
            Assert.That(Read(a, EnvironmentChannels.Temperature, 0), Is.EqualTo(-10), "Exposed space uses outdoor temperature.");
        }

        [Test] public static void GasSpreadsLocallyAndObeysDoorsAndVentilation()
        {
            var w = World(3); Enclose(w);
            w.Tick(.25, Input(Source(0, EnvironmentChannels.Smoke, 40)));
            Assert.That(Read(w, EnvironmentChannels.Smoke, 0), Is.GreaterThan(9));
            Assert.That(Read(w, EnvironmentChannels.Smoke, 1), Is.Zero);
            w.Tick(.25, Input());
            Assert.That(Read(w, EnvironmentChannels.Smoke, 1), Is.GreaterThan(0));
            Assert.That(Read(w, EnvironmentChannels.Smoke, 2), Is.Zero, "No room-wide instant mixing.");
            w.Tick(.25, Input()); Assert.That(Read(w, EnvironmentChannels.Smoke, 2), Is.GreaterThan(0));
            var blocked = World(2); Enclose(blocked); Edge(blocked, 1, 0, BoundaryAxis.Vertical, BoundaryKind.ClosedDoor);
            blocked.Tick(2, Input(Source(0, EnvironmentChannels.ToxicGas, 20)));
            Assert.That(Read(blocked, EnvironmentChannels.ToxicGas, 1), Is.Zero);
            Assert.That(Read(blocked, EnvironmentChannels.Smoke, 0), Is.Zero);
            Edge(blocked, 1, 0, BoundaryAxis.Vertical, BoundaryKind.OpenDoor);
            blocked.Tick(.25, Input()); Assert.That(Read(blocked, EnvironmentChannels.ToxicGas, 1), Is.GreaterThan(0));
            blocked.Tick(.25, Input(Source(0, EnvironmentChannels.Ventilation, 1000)));
            Assert.That(Read(blocked, EnvironmentChannels.ToxicGas, 0), Is.Zero);
        }

        [Test] public static void ClosedDoorAttenuatesLightAndOpeningPublishesChange()
        {
            var w = World(2); Enclose(w);
            var source = Input(Source(0, EnvironmentChannels.Light, 90));
            Edge(w, 1, 0, BoundaryAxis.Vertical, BoundaryKind.Wall);
            w.Tick(20, source);
            float wall = Read(w, EnvironmentChannels.Light, 1);
            CheckBulk(w);
            Edge(w, 1, 0, BoundaryAxis.Vertical, BoundaryKind.ClosedDoor);
            w.Tick(20, source);
            float closed = Read(w, EnvironmentChannels.Light, 1);
            CheckBulk(w);
            long revision = w.Environment.GetChannelRevision(EnvironmentChannels.Light);
            Edge(w, 1, 0, BoundaryAxis.Vertical, BoundaryKind.OpenDoor);
            w.Tick(20, source);
            float open = Read(w, EnvironmentChannels.Light, 1);
            CheckBulk(w);
            Assert.That(closed, Is.GreaterThan(wall));
            Assert.That(open, Is.GreaterThan(closed + 10));
            Assert.That(w.Environment.GetChannelRevision(EnvironmentChannels.Light), Is.GreaterThan(revision));
            Edge(w, 1, 0, BoundaryAxis.Vertical, BoundaryKind.ClosedDoor);
            w.Tick(40, source);
            Assert.That(Read(w, EnvironmentChannels.Light, 1), Is.LessThan(open - 10));
            CheckBulk(w);
            var blocked = new GridWorld(2, 2, new CellData(TerrainKind.Ground, CellArea.Blocked));
            CheckBulk(blocked);
            blocked.Tick(1, Input());
            CheckBulk(blocked);

            static void CheckBulk(GridWorld world)
            {
                Assert.That(world.Environment.Query.TryGetCellValues(EnvironmentChannels.Light, out var values), Is.True);
                Assert.That(values.Length, Is.EqualTo(world.Grid.CellCount), "Padding rows must not be exposed.");
                for (int y = 0, i = 0; y < world.Grid.Height; y++)
                    for (int x = 0; x < world.Grid.Width; x++, i++)
                    {
                        bool sampled = world.Environment.Query.TryGetValue(EnvironmentChannels.Light, new CellCoord(x, y), out float value);
                        Assert.That(values[i], Is.EqualTo(sampled ? value : 0), "Bulk light must match row-major samples; blocked cells remain zero.");
                    }
            }
        }

        [Test] public static void TimePartitionLightAndInvalidInputs()
        {
            var one = World(4, 3); var three = World(4, 3); var four = World(4, 3);
            foreach (var w in new[] { one, three, four }) Enclose(w);
            var input = Input(Source(1, EnvironmentChannels.Temperature, 2), Source(1, EnvironmentChannels.Smoke, 3), Source(1, EnvironmentChannels.Light, 80));
            for (int i = 0; i < 24; i++) one.Tick(1, input);
            for (int i = 0; i < 8; i++) three.Tick(3, input);
            for (int i = 0; i < 6; i++) four.Tick(4, input);
            foreach (string channel in new[] { EnvironmentChannels.Temperature, EnvironmentChannels.Smoke, EnvironmentChannels.Light })
                for (int y = 0; y < 3; y++) for (int x = 0; x < 4; x++)
                { Assert.That(Read(three, channel, x, y), Is.EqualTo(Read(one, channel, x, y))); Assert.That(Read(four, channel, x, y), Is.EqualTo(Read(one, channel, x, y))); }
            var partial = World(1); Enclose(partial);
            partial.Tick(.25, Input(Source(0, EnvironmentChannels.Temperature, 8)));
            partial.Tick(.75, Input()); Assert.That(Read(partial, EnvironmentChannels.Temperature, 0), Is.EqualTo(22));
            partial.Tick(.5, Input()); long revision = partial.Environment.Revision;
            Assert.Throws<ArgumentException>(() => partial.Tick(4, Input(Source(0, "missing", 5))));
            Assert.Throws<ArgumentException>(() => partial.Tick(4, Input(Source(9, EnvironmentChannels.Smoke, 5))));
            Assert.That(partial.Environment.Revision, Is.EqualTo(revision));
            Assert.That(partial.Environment.GetPendingSeconds("room-temperature"), Is.EqualTo(.5));
            Assert.That(partial.Environment.IsFaulted, Is.False);
            var light = World(1); light.Tick(16, new EnvironmentStepInputs(20, 0));
            light.Tick(1, new EnvironmentStepInputs(20, 0, new[] { Source(0, EnvironmentChannels.Light, 60), Source(0, EnvironmentChannels.Light, 60) }));
            Assert.That(Read(light, EnvironmentChannels.Light, 0), Is.EqualTo(60));
        }

        [Test] public static void NewModuleAndGasDefinitionUseExistingRoutes()
        {
            var w = World(2); var extra = new TestNoise(); w.RegisterEnvironmentModule(extra);
            w.Tick(.5, Input(Source(0, "test.noise", 6)));
            Assert.That(Read(w, "test.noise", 0), Is.EqualTo(3));
            Assert.Throws<ArgumentException>(() => w.RegisterEnvironmentModule(new TestNoise()));
            var mist = new GridWorld(3, 1, new CellData(TerrainKind.Ground, CellArea.Interior), new[] { new GasDefinition("gas.mist", .5f, 0, halfLifeSeconds: 0) });
            Enclose(mist); mist.Tick(.25, Input(Source(0, "gas.mist", 40))); mist.Tick(.5, Input());
            float total = 0; for (int x = 0; x < 3; x++) total += Read(mist, "gas.mist", x);
            Assert.That(total, Is.EqualTo(10).Within(.0001), "Closed, non-decaying gas conserves concentration sum.");
            Assert.That(Read(mist, EnvironmentChannels.AirQuality, 0), Is.EqualTo(100));
        }
        private sealed class TestNoise : IEnvironmentModule
        {
            private double pending; private float value;
            public string Id => "test-noise";
            public IReadOnlyList<EnvironmentChannelDefinition> Channels { get; } = Array.AsReadOnly(new[] { new EnvironmentChannelDefinition("test.noise", "Noise", "", 0, 100) });
            public double StepSeconds => .5;
            public void ValidateSource(EnvironmentSource source) { }
            public void Accumulate(double seconds, EnvironmentStepInputs inputs)
            { for (int i = 0; i < inputs.SourceCount; i++) if (inputs.GetSource(i).Channel == "test.noise") pending += inputs.GetSource(i).Value * seconds; }
            public void Step(double seconds) { value += (float)pending; pending = 0; }
            public void TopologyChanged(GridChange change, RoomChange roomChange) { }
            public BoundaryImpact TopologyDependencies => BoundaryImpact.None;
            public long GetChannelRevision(string channel) => 0;
            public bool TrySample(string channel, CellCoord cell, out float result) { result = value; return channel == "test.noise"; }
        }
    }
}
