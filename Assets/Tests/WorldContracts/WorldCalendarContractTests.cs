using System;
using DungeonStory.World.Calendar;
using DungeonStory.World.Environment;
using DungeonStory.World.Persistence;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEngine;

namespace DungeonStory.Tests.WorldContracts
{
    public sealed class WorldCalendarContractTests
    {
        private static readonly EnvironmentStepInputs Ambient = new(20, 70);
        private static WorldCalendar Clock()
        {
            var result = new WorldCalendar(EnvironmentChannelDefinition.Temperature.Minimum, EnvironmentChannelDefinition.Temperature.Maximum);
            result.Configure(new CalendarDefinition(600, 8, 4, 5, 70, new[] {
                new SeasonDefinition("spring", "봄", 10, 16, 12), new SeasonDefinition("summer", "여름", 10, 28, 15),
                new SeasonDefinition("autumn", "가을", 10, 12, 12), new SeasonDefinition("winter", "겨울", 10, -5, 9) }));
            return result;
        }
        public static GridWorld At(double elapsed)
        {
            var world = new GridWorld(8, 3, new CellData(TerrainKind.Ground, CellArea.Exterior));
            var data = GridWorldPersistence.Capture(world);
            var clock = Clock(); clock.Advance(elapsed); data.calendar = clock.Capture();
            Assert.That(GridWorldPersistence.TryCreateWorld(data, out world, out var failure), Is.True, failure);
            return world;
        }
        [Test] public static void CalendarBoundariesAndAlternateSeasons()
        {
            var clock = Clock();
            Assert.That(clock.Read().Hour, Is.EqualTo(8));
            clock.Advance(5800);
            Assert.That(clock.Read().SeasonId, Is.EqualTo("summer")); Assert.That(clock.Read().Day, Is.EqualTo(1)); Assert.That(clock.Read().Hour, Is.Zero);
            clock.Advance(18000);
            Assert.That(clock.Read().Year, Is.EqualTo(2)); Assert.That(clock.Read().SeasonId, Is.EqualTo("spring"));
            var alternate = new WorldCalendar(-50, 80);
            alternate.Configure(new CalendarDefinition(60, 0, 0, 5, 70, new[] { new SeasonDefinition("wet", "우기", 2, 20, 13), new SeasonDefinition("dry", "건기", 3, 30, 11) }));
            alternate.Advance(120); Assert.That(alternate.Read().SeasonId, Is.EqualTo("dry"));
            alternate.Advance(180); Assert.That(alternate.Read().Year, Is.EqualTo(2));
        }
        [Test] public static void PauseRoundTripAndInvalidData()
        {
            var world = At(5799.875);
            world.Tick(0, Ambient); Assert.That(GridWorldPersistence.Capture(world).calendar.elapsedSeconds, Is.EqualTo(5799.875));
            var data = JsonUtility.FromJson<GridWorldSaveData>(JsonUtility.ToJson(GridWorldPersistence.Capture(world)));
            Assert.That(GridWorldPersistence.TryCreateWorld(data, out var restored, out var failure), Is.True, failure);
            restored.Tick(.125, Ambient); Assert.That(restored.Calendar.SeasonId, Is.EqualTo("summer"));
            data.calendar.elapsedSeconds = -1;
            Assert.That(GridWorldPersistence.TryCreateWorld(data, out _, out failure), Is.False);
            Assert.That(world.Calendar.SeasonId, Is.EqualTo("spring"));
            data.calendar.elapsedSeconds = 0; data.calendar.seasons[0].temperature = 80;
            Assert.That(GridWorldPersistence.TryCreateWorld(data, out _, out failure), Is.False, "Future climate values must be rejected before ticking.");
            data = GridWorldPersistence.Capture(world); data.calendar = null;
            Assert.That(GridWorldPersistence.TryCreateWorld(data, out _, out failure), Is.False);
            data.version = 89;
            Assert.That(GridWorldPersistence.TryCreateWorld(data, out restored, out failure), Is.True, failure);
            Assert.That(restored.Calendar.Enabled, Is.False, "Legacy saves keep their fixed environment.");
            var before = GridWorldPersistence.Capture(world).calendar.elapsedSeconds;
            Assert.Throws<ArgumentException>(() => world.Tick(1, new EnvironmentStepInputs(20, 70,
                new[] { new EnvironmentSource(new CellCoord(0, 0), "unknown-channel", 1) })));
            Assert.That(GridWorldPersistence.Capture(world).calendar.elapsedSeconds, Is.EqualTo(before));
        }
        [Test] public static void ClimateUsesExistingEnvironmentAndPreservesInputs()
        {
            var day = At(100); // First day noon.
            var night = At(400); // Second day midnight.
            var cell = new CellCoord(0, 0);
            var source = new EnvironmentSource(cell, EnvironmentChannels.Smoke, 1);
            var input = new EnvironmentStepInputs(20, 70, new[] { source }, new[] { new OutdoorGas(EnvironmentChannels.ToxicGas, 2) });
            var projected = day.ReadEnvironmentInputs(input);
            Assert.That(projected.SourceCount, Is.EqualTo(1)); Assert.That(projected.GetSource(0).Channel, Is.EqualTo(source.Channel));
            Assert.That(projected.OutdoorGases[0].Concentration, Is.EqualTo(2));
            Assert.That(day.ReadEnvironmentInputs(input), Is.SameAs(projected));
            day.Tick(2, input); night.Tick(2, Ambient);
            Assert.That(day.Environment.TrySample(cell, out var daylight), Is.True);
            Assert.That(night.Environment.TrySample(cell, out var darkness), Is.True);
            Assert.That(daylight.Light, Is.GreaterThan(darkness.Light + 40));
            var summer = At(600 * 15 + 100); var winter = At(600 * 35 + 100);
            summer.Tick(2, Ambient); winter.Tick(2, Ambient);
            Assert.That(summer.Environment.TrySample(cell, out var warm), Is.True);
            Assert.That(winter.Environment.TrySample(cell, out var cold), Is.True);
            Assert.That(warm.Temperature, Is.GreaterThan(cold.Temperature + 25));
            var single = At(0); var pieces = At(0);
            single.Tick(10, Ambient); for (int i = 0; i < 100; i++) pieces.Tick(.1, Ambient);
            Assert.That(single.Calendar.Minute, Is.EqualTo(pieces.Calendar.Minute));
            Assert.That(GridWorldPersistence.Capture(single).calendar.elapsedSeconds, Is.EqualTo(GridWorldPersistence.Capture(pieces).calendar.elapsedSeconds).Within(1e-8));
        }
        public static void Verify()
        { CalendarBoundariesAndAlternateSeasons(); PauseRoundTripAndInvalidData(); ClimateUsesExistingEnvironmentAndPreservesInputs(); }
    }
}
