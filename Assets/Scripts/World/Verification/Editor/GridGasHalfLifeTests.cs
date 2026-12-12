using System;
using DungeonStory.World.Environment;
using DungeonStory.World.Persistence;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEngine;

namespace DungeonStory.World.Editor
{
    public static class GridGasHalfLifeTests
    {
        public const string Channel = "gas.half-life";
        private static readonly EnvironmentStepInputs Empty = new EnvironmentStepInputs(20, 70);
        internal static GridWorld CreateWorld(float halfLife, int width = 1, float diffusion = 0)
        {
            var world = new GridWorld(width, 1, new CellData(TerrainKind.Ground, CellArea.Interior),
                new[] { new GasDefinition(Channel, diffusion, 1, halfLifeSeconds: halfLife) });
            GridEnvironmentExpansionTests.Enclose(world); return world;
        }
        private static void Add(GridWorld w, string channel, float value)
            => Assert.That(w.Environment.TryAddDebugValue(channel, new CellCoord(0, 0), value, out _, out _), Is.True);
        private static double Sum(GridWorld w, string channel)
        {
            double sum = 0;
            for (int x = 0; x < w.Grid.Width; x++)
            { Assert.That(w.Environment.Query.TryGetValue(channel, new CellCoord(x, 0), out float value), Is.True); sum += value; }
            return sum;
        }
        [Test] public static void DefaultAndCustomHalfLivesWorkInSparseAndDenseFields()
        {
            var defaults = CreateWorld(0); Add(defaults, EnvironmentChannels.Smoke, 80); Add(defaults, EnvironmentChannels.ToxicGas, 40);
            defaults.Tick(60, Empty);
            Assert.That(Sum(defaults, EnvironmentChannels.Smoke), Is.EqualTo(40).Within(.001));
            Assert.That(Sum(defaults, EnvironmentChannels.ToxicGas), Is.EqualTo(20).Within(.001));
            foreach (int width in new[] { 3, 128 })
            {
                var w = CreateWorld(2, width, .5f); Add(w, Channel, 80);
                w.Tick(2, Empty); Assert.That(Sum(w, Channel), Is.EqualTo(40).Within(.001));
                w.Tick(2, Empty); Assert.That(Sum(w, Channel), Is.EqualTo(20).Within(.001));
            }
        }
        [Test] public static void TimePartitionSourcesAndVentilationCompose()
        {
            var whole = CreateWorld(4); var split = CreateWorld(4); var vented = CreateWorld(4);
            foreach (var w in new[] { whole, split, vented }) Add(w, Channel, 64);
            whole.Tick(4, Empty);
            for (int i = 0; i < 128; i++) split.Tick(1.0 / 32, Empty);
            Assert.That(Sum(split, Channel), Is.EqualTo(Sum(whole, Channel)).Within(.0001));
            var vent = new EnvironmentStepInputs(20, 70, new[] { new EnvironmentSource(new CellCoord(0, 0), EnvironmentChannels.Ventilation, 1) });
            vented.Tick(4, vent); double remaining = Sum(vented, Channel);
            Assert.That(remaining, Is.LessThan(32)); Assert.That(remaining, Is.GreaterThan(0));
            vented.Tick(4, Empty); Assert.That(Sum(vented, Channel), Is.EqualTo(remaining / 2).Within(.001));
            var combined = CreateWorld(4); Add(combined, Channel, 64);
            combined.Tick(.25, new EnvironmentStepInputs(20, 70, new[] {
                new EnvironmentSource(new CellCoord(0, 0), Channel, 8),
                new EnvironmentSource(new CellCoord(0, 0), EnvironmentChannels.Ventilation, 2) }));
            Assert.That(Sum(combined, Channel), Is.EqualTo(64 * Math.Pow(.5, .25 / 4) + 1.5).Within(.0001));
        }
        [Test] public static void SaveRestoresHalfLifeAndMigratesOldDefinitions()
        {
            foreach (float halfLife in new[] { 0f, 7.5f })
            {
                var w = CreateWorld(halfLife); Add(w, Channel, 80);
                var data = JsonUtility.FromJson<GridWorldSaveData>(JsonUtility.ToJson(GridWorldPersistence.Capture(w)));
                Assert.That(data.version, Is.EqualTo(GridWorldPersistence.CurrentVersion));
                Assert.That(GridWorldPersistence.TryCreateWorld(data, out var restored, out var error), Is.True, error);
                restored.Tick(7.5, Empty);
                Assert.That(Sum(restored, Channel), Is.EqualTo(halfLife == 0 ? 80 : 40).Within(.001));
                data.version = 2; data.industry = null;
                Assert.That(GridWorldPersistence.TryCreateWorld(data, out var previous, out error), Is.True, error);
                previous.Tick(7.5, Empty);
                Assert.That(Sum(previous, Channel), Is.EqualTo(halfLife == 0 ? 80 : 40).Within(.001));
                data.version = 1;
                foreach (var gas in data.gases) { gas.halfLifeSeconds = 0; gas.decay = .5f; }
                Assert.That(GridWorldPersistence.TryCreateWorld(data, out var migrated, out error), Is.True, error);
                migrated.Tick(60, Empty); Assert.That(Sum(migrated, Channel), Is.EqualTo(40).Within(.001));
            }
        }
        [Test] public static void InvalidHalfLifeIsRejectedBeforePublishing()
        {
            foreach (float invalid in new[] { -1f, float.NaN, float.PositiveInfinity })
            {
                Assert.Throws<ArgumentException>(() => new GasDefinition(Channel, .5f, 1, halfLifeSeconds: invalid));
                var live = CreateWorld(4); Add(live, Channel, 80);
                var data = GridWorldPersistence.Capture(live); data.gases[0].halfLifeSeconds = invalid;
                Assert.That(GridWorldPersistence.TryCreateWorld(data, out var candidate, out _), Is.False);
                Assert.That(candidate, Is.Null); Assert.That(Sum(live, Channel), Is.EqualTo(80));
            }
        }
    }
}
