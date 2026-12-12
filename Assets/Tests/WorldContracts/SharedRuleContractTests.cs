using System;
using DungeonStory.World.Content;
using DungeonStory.World.Environment;
using DungeonStory.World.Navigation;
using DungeonStory.World.Runtime;
using DungeonStory.World.Simulation;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEditor;

namespace DungeonStory.Tests.WorldContracts
{
    public static class SharedRuleContractTests
    {
        public static void Verify()
        {
            RescuerAccessDeterminesTheWard(true);
            RescuerAccessDeterminesTheWard(false);
            WeatherAndTravelUseTheTemperatureChannelLimits();
            ExistingRandomStreamsReplayIndependently();
        }

        [TestCase(true)]
        [TestCase(false)]
        public static void RescuerAccessDeterminesTheWard(bool rescuerHasKey)
        {
            var catalog = AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>("Assets/Settings/World/SandboxContent/WorldCatalog.asset");
            var world = catalog.CreateWorld(18, 1, new CellData(TerrainKind.Ground, CellArea.Interior));
            var door = new BoundaryCoord(9, 0, BoundaryAxis.Vertical);
            Assert.That(world.TryChangeBoundary(door, new CellBoundary(BoundaryKind.ClosedDoor, 4), out _, out _), Is.True);
            Assert.That(world.Facilities.TryPlaceForSetup("locked", "medical-bed", new CellCoord(9, 0), 0, out var why), Is.True, why);
            if (!rescuerHasKey)
                Assert.That(world.Facilities.TryPlaceForSetup("open", "medical-bed", new CellCoord(1, 0), 0, out why), Is.True, why);
            var crew = world.Construction.Workforce;
            Assert.That(crew.TryAdd("patient", new CellCoord(8, 0), 4, new TraversalPolicy(access: rescuerHasKey ? 0u : 4u)), Is.True);
            Assert.That(crew.TryAdd("rescuer", new CellCoord(7, 0), 4, new TraversalPolicy(access: rescuerHasKey ? 4u : 0u)), Is.True);
            Assert.That(world.Bodies.TryInjure("patient", "leg:left", 100), Is.True);
            Assert.That(world.Bodies.TryInjure("patient", "leg:right", 100), Is.True);

            var air = new EnvironmentStepInputs(20, 70);
            string expected = rescuerHasKey ? "locked" : "open";
            bool arrived = false;
            for (int i = 0; i < 450 && !arrived; i++)
            {
                world.Tick(.1, air);
                if (!world.Medicine.TryReadRescue("patient", out var rescue) || rescue.BedId == null) continue;
                Assert.That(rescue.BedId, Is.EqualTo(expected));
                arrived = rescue.Phase == RescuePhase.InBed;
            }
            Assert.That(arrived, Is.True, "Patient must actually arrive at the reachable bed.");
        }

        [Test]
        public static void WeatherAndTravelUseTheTemperatureChannelLimits()
        {
            var range = EnvironmentChannelDefinition.Temperature;
            foreach (float limit in new[] { range.Minimum, range.Maximum })
            {
                Assert.That(new EnvironmentStepInputs(limit, 0).OutdoorTemperature, Is.EqualTo(limit));
                Assert.That(new TraversalPolicy(safeTemperature: limit).SafeTemperature, Is.EqualTo(limit));
            }
            foreach (float invalid in new[] { range.Minimum - 1, range.Maximum + 1, float.NaN })
            {
                Assert.Throws<ArgumentOutOfRangeException>(() => new EnvironmentStepInputs(invalid, 0));
                Assert.Throws<ArgumentOutOfRangeException>(() => new TraversalPolicy(safeTemperature: invalid));
            }
        }

        [Test]
        public static void ExistingRandomStreamsReplayIndependently()
        {
            uint first = 1, second = 1;
            Assert.That(SimulationRandom.NextUnit(ref first), Is.EqualTo(270369u / 4294967296.0));
            uint saved = first;
            double next = SimulationRandom.NextUnit(ref first);
            Assert.That(first, Is.EqualTo(67634689u));
            Assert.That(SimulationRandom.NextUnit(ref saved), Is.EqualTo(next));
            Assert.That(SimulationRandom.NextUnit(ref second), Is.EqualTo(270369u / 4294967296.0));
        }
    }
}
