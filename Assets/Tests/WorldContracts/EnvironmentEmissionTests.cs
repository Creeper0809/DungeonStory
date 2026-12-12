using System;
using System.Collections.Generic;
using DungeonStory.World.Environment;
using DungeonStory.World.Spatial;
using NUnit.Framework;

namespace DungeonStory.Tests.WorldContracts
{
    public sealed class EnvironmentEmissionTests
    {
        private static readonly EnvironmentStepInputs Weather = new(20, 0);

        private static WorldGridSimulation World(int width = 2, bool exterior = false)
        {
            var cells = new CellData[width];
            for (int i = 0; i < width; i++) cells[i] = new CellData(TerrainKind.Ground, exterior ? CellArea.Exterior : CellArea.Interior);
            var edges = new List<BoundaryEdit>();
            edges.Add(new BoundaryEdit(new BoundaryCoord(0, 0, BoundaryAxis.Vertical), new CellBoundary(BoundaryKind.Wall)));
            edges.Add(new BoundaryEdit(new BoundaryCoord(width, 0, BoundaryAxis.Vertical), new CellBoundary(BoundaryKind.Wall)));
            for (int i = 0; i < width; i++)
            {
                edges.Add(new BoundaryEdit(new BoundaryCoord(i, 0, BoundaryAxis.Horizontal), new CellBoundary(BoundaryKind.Floor)));
                edges.Add(new BoundaryEdit(new BoundaryCoord(i, 1, BoundaryAxis.Horizontal), new CellBoundary(BoundaryKind.Roof)));
            }
            return new WorldGridSimulation(width, 1, cells, edges, Array.Empty<PlacementRequest>(),
                new[] { new GasDefinition(EnvironmentChannels.Smoke, 0, 1, halfLifeSeconds: 0) });
        }

        private static float Read(WorldGridSimulation world, string channel, int x = 0)
        {
            Assert.That(world.Environment.Query.TryGetValue(channel, new CellCoord(x, 0), out var value), Is.True);
            return value;
        }

        private static EnvironmentEmission[] Amounts(float heat, float smoke) => new[]
        {
            new EnvironmentEmission(EnvironmentChannels.Temperature, default, heat),
            new EnvironmentEmission(EnvironmentChannels.Smoke, default, smoke)
        };

        [Test]
        public void Deposit_PublishesHeatPerRoomVolumeAndGasAmountOnce_WithoutScalingByStepDuration()
        {
            var world = World();
            var sink = world.Environment.Emissions;
            Assert.That((object)sink, Is.Not.InstanceOf<EnvironmentSimulation>());
            sink.Deposit(Amounts(8, 7));
            Assert.That(Read(world, EnvironmentChannels.Temperature), Is.EqualTo(20));
            Assert.That(Read(world, EnvironmentChannels.Smoke), Is.Zero);
            world.AdvanceEnvironment(1, Weather);
            Assert.That(Read(world, EnvironmentChannels.Temperature), Is.EqualTo(24));
            Assert.That(Read(world, EnvironmentChannels.Temperature, 1), Is.EqualTo(24));
            Assert.That(Read(world, EnvironmentChannels.Smoke), Is.EqualTo(7));
            Assert.That(Read(world, EnvironmentChannels.Smoke, 1), Is.Zero);
            world.AdvanceEnvironment(.25, Weather);
            Assert.That(Read(world, EnvironmentChannels.Smoke), Is.EqualTo(7));
        }

        [TestCase("unknown")]
        [TestCase(EnvironmentChannels.Light)]
        [TestCase(EnvironmentChannels.AirQuality)]
        [TestCase(EnvironmentChannels.Ventilation)]
        [TestCase("cell")]
        [TestCase("default")]
        public void Deposit_InvalidLaterEntryRejectsWholeBatch_AndPreservesEarlierPendingAmounts(string invalid)
        {
            var world = World();
            world.Environment.Emissions.Deposit(Amounts(2, 3));
            EnvironmentEmission rejected;
            if (invalid == "cell") rejected = new EnvironmentEmission(EnvironmentChannels.Smoke, new CellCoord(2, 0), 1);
            else if (invalid == "default") rejected = default;
            else rejected = new EnvironmentEmission(invalid, default, 1);
            var batch = new[]
            {
                new EnvironmentEmission(EnvironmentChannels.Temperature, default, 20),
                new EnvironmentEmission(EnvironmentChannels.Smoke, default, 20), rejected
            };
            long revision = world.Environment.Revision;
            Assert.Throws<ArgumentException>(() => world.Environment.Emissions.Deposit(batch));
            Assert.That(world.Environment.Revision, Is.EqualTo(revision));
            Assert.That(world.Environment.IsFaulted, Is.False);
            world.AdvanceEnvironment(1, Weather);
            Assert.That(Read(world, EnvironmentChannels.Temperature), Is.EqualTo(21));
            Assert.That(Read(world, EnvironmentChannels.Smoke), Is.EqualTo(3));
        }

        [Test]
        public void Deposit_UsesSameAmountsWithOneOrSeveralFrameSlices_AndZeroInputDoesNotChangeRevision()
        {
            var whole = World(); var sliced = World();
            whole.Environment.Emissions.Deposit(Amounts(8, 12));
            sliced.Environment.Emissions.Deposit(Amounts(8, 12));
            whole.AdvanceEnvironment(1, Weather);
            for (int i = 0; i < 8; i++) sliced.AdvanceEnvironment(.125, Weather);
            Assert.That(Read(sliced, EnvironmentChannels.Temperature), Is.EqualTo(Read(whole, EnvironmentChannels.Temperature)));
            Assert.That(Read(sliced, EnvironmentChannels.Smoke), Is.EqualTo(Read(whole, EnvironmentChannels.Smoke)));
            long revision = sliced.Environment.Revision;
            sliced.Environment.Emissions.Deposit(Array.Empty<EnvironmentEmission>());
            sliced.Environment.Emissions.Deposit(Amounts(0, 0));
            Assert.That(sliced.Environment.Revision, Is.EqualTo(revision));
            Assert.Throws<ArgumentException>(() => new EnvironmentEmission(EnvironmentChannels.Smoke, default, -1));
            Assert.Throws<ArgumentException>(() => new EnvironmentEmission(EnvironmentChannels.Smoke, default, float.NaN));
        }

        [Test]
        public void Deposit_AfterDensePreparationStillAppliesOnce_AndOutdoorHeatDoesNotWarmSharedWeather()
        {
            var dense = World(64);
            var initial = new EnvironmentEmission[64];
            for (int x = 0; x < initial.Length; x++) initial[x] = new EnvironmentEmission(EnvironmentChannels.Smoke, new CellCoord(x, 0), 1);
            dense.Environment.Emissions.Deposit(initial); dense.AdvanceEnvironment(.25, Weather);
            dense.AdvanceEnvironment(.125, Weather); // Half of the dense bands have already been prepared.
            dense.Environment.Emissions.Deposit(new[] { new EnvironmentEmission(EnvironmentChannels.Smoke, default, 5) });
            dense.AdvanceEnvironment(.125, Weather);
            Assert.That(Read(dense, EnvironmentChannels.Smoke), Is.EqualTo(6));
            Assert.That(Read(dense, EnvironmentChannels.Smoke, 1), Is.EqualTo(1));

            var outside = World(exterior: true);
            outside.Environment.Emissions.Deposit(Amounts(50, 2)); outside.AdvanceEnvironment(1, Weather);
            Assert.That(Read(outside, EnvironmentChannels.Temperature), Is.EqualTo(20));
            Assert.That(Read(outside, EnvironmentChannels.Smoke), Is.EqualTo(2));
        }
        private static float LightAt(WorldGridSimulation world, CellCoord cell)
        {
            Assert.That(world.Environment.Query.TryGetValue(EnvironmentChannels.Light, cell, out var value), Is.True);
            return value;
        }
        [Test]
        public void CaveOpeningAndClosingPublishSettledLightWithoutAdvancingTime()
        {
            var cells = new CellData[9];
            for (int i = 0; i < cells.Length; i++) cells[i] = new CellData(TerrainKind.Ground,
                i == 0 ? CellArea.Exterior : i == 1 ? CellArea.Blocked : CellArea.Interior);
            var world = new WorldGridSimulation(9, 1, cells, Array.Empty<BoundaryEdit>(), Array.Empty<PlacementRequest>(),
                ContractFacilityContent.CompileGases());
            var day = new EnvironmentStepInputs(20, 100);
            world.AdvanceEnvironment(.01, day);
            Assert.That(Read(world, EnvironmentChannels.Light, 2), Is.Zero);
            Assert.That(world.TryExcavate(new CellCoord(1, 0), out _, out _), Is.True);
            float immediate = Read(world, EnvironmentChannels.Light, 2);
            Assert.That(immediate, Is.GreaterThan(1));
            world.AdvanceEnvironment(40, day);
            Assert.That(Read(world, EnvironmentChannels.Light, 2), Is.EqualTo(immediate).Within(.001));
            Assert.That(Read(world, EnvironmentChannels.Light, 8), Is.LessThan(immediate));
            Assert.That(world.TryChangeBoundaries(new[] { new BoundaryEdit(new BoundaryCoord(1, 0, BoundaryAxis.Vertical),
                new CellBoundary(BoundaryKind.Wall)) }, out _, out _), Is.True);
            Assert.That(Read(world, EnvironmentChannels.Light, 2), Is.LessThan(.001));
        }

        [Test]
        public void LampSwitchAndRemovalSettleWithinFirstSubstep()
        {
            var world = World(12);
            var lamp = new EnvironmentStepInputs(20, 0, new[] { new EnvironmentSource(new CellCoord(1, 0), EnvironmentChannels.Light, 90) });
            world.AdvanceEnvironment(.01, lamp);
            float immediate = Read(world, EnvironmentChannels.Light, 3);
            Assert.That(immediate, Is.GreaterThan(1));
            world.AdvanceEnvironment(20, lamp);
            Assert.That(Read(world, EnvironmentChannels.Light, 3), Is.EqualTo(immediate).Within(.001));
            world.AdvanceEnvironment(.01, Weather);
            Assert.That(Read(world, EnvironmentChannels.Light, 1), Is.LessThan(.001));
            Assert.That(Read(world, EnvironmentChannels.Light, 3), Is.LessThan(.001));
        }

        [Test]
        public void UnlitInteriorStartsDarkAndLampRemovalDecaysToDarkness()
        {
            var world = World(3);
            Assert.That(Read(world, EnvironmentChannels.Light, 1), Is.Zero);
            for (int i = 0; i < 10; i++) world.AdvanceEnvironment(1, Weather);
            Assert.That(Read(world, EnvironmentChannels.Light, 1), Is.Zero);
            var lamp = new EnvironmentStepInputs(20, 0, new[] { new EnvironmentSource(new CellCoord(1, 0), EnvironmentChannels.Light, 90) });
            world.AdvanceEnvironment(1, lamp);
            float lit = Read(world, EnvironmentChannels.Light, 1);
            Assert.That(lit, Is.EqualTo(90));
            world.AdvanceEnvironment(1, Weather);
            Assert.That(Read(world, EnvironmentChannels.Light, 1), Is.LessThan(lit));
            for (int i = 0; i < 60; i++) world.AdvanceEnvironment(1, Weather);
            Assert.That(Read(world, EnvironmentChannels.Light, 1), Is.LessThan(1));
        }
        [Test]
        public void OpeningCaveReceivesAttenuatedEntranceLightWithoutWholeRoomDaylight()
        {
            var cells = new[] {
                new CellData(TerrainKind.Ground, CellArea.Exterior),
                new CellData(TerrainKind.Ground, CellArea.Blocked),
                new CellData(TerrainKind.Ground, CellArea.Interior),
                new CellData(TerrainKind.Ground, CellArea.Interior),
                new CellData(TerrainKind.Ground, CellArea.Interior) };
            var world = new WorldGridSimulation(5, 1, cells, Array.Empty<BoundaryEdit>(), Array.Empty<PlacementRequest>(),
                ContractFacilityContent.CompileGases());
            var daylight = new EnvironmentStepInputs(20, 100);
            Assert.That(Read(world, EnvironmentChannels.Light, 4), Is.Zero);
            Assert.That(world.TryExcavate(new CellCoord(1, 0), out _, out _), Is.True);
            Assert.That(world.Rooms.AreInSameRoom(new CellCoord(0, 0), new CellCoord(4, 0)), Is.True);
            for (int i = 0; i < 40; i++) world.AdvanceEnvironment(1, daylight);
            Assert.That(Read(world, EnvironmentChannels.Light, 1), Is.GreaterThan(Read(world, EnvironmentChannels.Light, 4)));
            Assert.That(Read(world, EnvironmentChannels.Light, 4), Is.LessThan(Read(world, EnvironmentChannels.Light, 0) * .5f));
            for (int i = 0; i < 60; i++) world.AdvanceEnvironment(1, Weather);
            Assert.That(Read(world, EnvironmentChannels.Light, 0), Is.LessThan(1));
            Assert.That(Read(world, EnvironmentChannels.Light, 4), Is.LessThan(1));
        }
        [Test]
        public void DoorWithEqualTransmissionChangesDirectLightAndRetainsOverlappingAndDistantLamps()
        {
            var world = World(40);
            var edge = new BoundaryCoord(3, 0, BoundaryAxis.Vertical);
            var transmission = new BoundaryTransmission(false, true, true, .2, .12f);
            var profile = new BoundaryProfile("test:door", BoundaryKind.ClosedDoor, 2, transmission, transmission);
            var door = new CellBoundary(BoundaryKind.ClosedDoor, profile: profile);
            Assert.That(world.TryChangeBoundaries(new[] { new BoundaryEdit(edge, door) }, out _, out _), Is.True);
            var lamps = new EnvironmentStepInputs(20, 0, new[]
            {
                new EnvironmentSource(new CellCoord(1, 0), EnvironmentChannels.Light, 100, 4),
                new EnvironmentSource(new CellCoord(3, 0), EnvironmentChannels.Light, 50),
                new EnvironmentSource(new CellCoord(35, 0), EnvironmentChannels.Light, 80, 3)
            });
            world.AdvanceEnvironment(.01, lamps);
            Assert.That(Read(world, EnvironmentChannels.Light, 3), Is.EqualTo(50));
            Assert.That(world.TrySetBoundaryOpen(edge, true, _ => false, out var change, out _), Is.True);
            Assert.That(change.Impact, Is.EqualTo(BoundaryImpact.Light));
            Assert.That(Read(world, EnvironmentChannels.Light, 3), Is.EqualTo(60));
            Assert.That(world.TrySetBoundaryOpen(edge, false, _ => false, out _, out _), Is.True);
            Assert.That(Read(world, EnvironmentChannels.Light, 3), Is.EqualTo(50));
            Assert.That(Read(world, EnvironmentChannels.Light, 36), Is.EqualTo(60));
        }

        [Test]
        public void DirectLightAcrossOpenDoorTracksRoomChangesBeyondLampRadius()
        {
            var world = new WorldGridSimulation(9, 9, new CellData(TerrainKind.Ground, CellArea.Interior),
                ContractFacilityContent.CompileGases());
            var divider = new List<BoundaryEdit>();
            for (int y = 0; y < 8; y++)
                divider.Add(new BoundaryEdit(new BoundaryCoord(4, y, BoundaryAxis.Vertical),
                    new CellBoundary(y == 1 ? BoundaryKind.OpenDoor : BoundaryKind.Wall)));
            Assert.That(world.TryChangeBoundaries(divider, out _, out _), Is.True);
            var origin = new CellCoord(3, 1);
            var target = new CellCoord(4, 1);
            var lamp = new EnvironmentSource(origin, EnvironmentChannels.Light, 90, 2);
            world.AdvanceEnvironment(.01, new EnvironmentStepInputs(20, 0, new[] { lamp }));
            Assert.That(LightAt(world, target), Is.EqualTo(60));
            var gap = new BoundaryCoord(4, 8, BoundaryAxis.Vertical);
            var seal = new BoundaryEdit(gap, new CellBoundary(BoundaryKind.Wall));
            Assert.That(world.TryChangeBoundaries(new[] { seal }, out _, out _), Is.True);
            Assert.That(world.Grid.HasLineOfSight(origin, target), Is.True);
            Assert.That(world.Rooms.AreInSameRoom(origin, target), Is.False);
            Assert.That(LightAt(world, target), Is.LessThan(60));
            var reopen = new BoundaryEdit(gap, new CellBoundary(BoundaryKind.Open));
            Assert.That(world.TryChangeBoundaries(new[] { reopen }, out _, out _), Is.True);
            Assert.That(LightAt(world, target), Is.EqualTo(60));
        }

        [Test]
        public void ReenabledLampUsesCurrentGeometryAndFollowsStrengthRadiusAndPositionChanges()
        {
            var world = World(32);
            void Illuminate(int x, float strength, int radius)
            {
                var source = new EnvironmentSource(new CellCoord(x, 0), EnvironmentChannels.Light, strength, radius);
                world.AdvanceEnvironment(.01, new EnvironmentStepInputs(20, 0, new[] { source }));
            }
            Illuminate(1, 90, 2);
            Assert.That(Read(world, EnvironmentChannels.Light, 2), Is.EqualTo(60));
            Illuminate(1, 0, 2);
            var wall = new BoundaryEdit(new BoundaryCoord(2, 0, BoundaryAxis.Vertical), new CellBoundary(BoundaryKind.Wall));
            Assert.That(world.TryChangeBoundaries(new[] { wall }, out _, out _), Is.True);
            Illuminate(1, 90, 2);
            Assert.That(Read(world, EnvironmentChannels.Light, 2), Is.LessThan(.001));
            Illuminate(20, 90, 2);
            Assert.That(Read(world, EnvironmentChannels.Light, 1), Is.LessThan(.001));
            Assert.That(Read(world, EnvironmentChannels.Light, 21), Is.EqualTo(60));
            Illuminate(20, 60, 2);
            Assert.That(Read(world, EnvironmentChannels.Light, 21), Is.EqualTo(40));
            Illuminate(20, 60, 4);
            Assert.That(Read(world, EnvironmentChannels.Light, 21), Is.EqualTo(48));
            Assert.That(Read(world, EnvironmentChannels.Light, 23), Is.EqualTo(24));
        }

        [Test]
        public void LightSourceRadiusRespectsWallLineOfSightAndRefreshesWhenWallOpens()
        {
            var world = new WorldGridSimulation(5, 3, new CellData(TerrainKind.Ground, CellArea.Interior),
                ContractFacilityContent.CompileGases());
            var edge = new BoundaryCoord(2, 1, BoundaryAxis.Vertical);
            Assert.That(world.TryChangeBoundaries(new[] { new BoundaryEdit(edge, new CellBoundary(BoundaryKind.Wall)) }, out _, out _), Is.True);
            var origin = new CellCoord(0, 1); var hidden = new CellCoord(2, 1);
            Assert.That(world.Rooms.AreInSameRoom(origin, hidden), Is.True);
            Assert.That(world.Grid.HasLineOfSight(origin, hidden), Is.False);
            var lamp = new EnvironmentStepInputs(20, 0, new[] { new EnvironmentSource(origin, EnvironmentChannels.Light, 90, 4) });
            world.AdvanceEnvironment(1, lamp);
            float shadowed = LightAt(world, hidden);
            // Indirect light is already settled; the wall still removes the direct 54-unit ray.
            Assert.That(shadowed, Is.LessThan(54));
            Assert.That(LightAt(world, new CellCoord(0, 2)), Is.GreaterThan(shadowed));
            Assert.That(world.TryChangeBoundaries(new[] { new BoundaryEdit(edge, new CellBoundary(BoundaryKind.Open)) }, out _, out _), Is.True);
            world.AdvanceEnvironment(1, lamp);
            Assert.That(LightAt(world, hidden), Is.GreaterThan(shadowed));
        }
    }
}
