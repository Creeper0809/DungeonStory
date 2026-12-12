using System;
using System.Collections.Generic;
using DungeonStory.World.Environment;
using DungeonStory.World.Spatial;
using NUnit.Framework;

namespace DungeonStory.Tests.WorldContracts
{
    public sealed class ThermalTransferContractTests
    {
        private static readonly CellCoord Intake = new(0, 0), Exhaust = new(2, 0), Donor = new(4, 0);

        private static WorldGridSimulation World(bool outdoorExhaust = false)
        {
            var cells = new CellData[6];
            for (int x = 0; x < cells.Length; x++) cells[x] = new CellData(TerrainKind.Ground,
                outdoorExhaust && x >= 2 && x < 4 ? CellArea.Exterior : CellArea.Interior);
            var edges = new List<BoundaryEdit>();
            foreach (int x in new[] { 0, 2, 4, 6 })
                edges.Add(new BoundaryEdit(new BoundaryCoord(x, 0, BoundaryAxis.Vertical), new CellBoundary(BoundaryKind.Wall)));
            for (int x = 0; x < 6; x++)
            {
                edges.Add(new BoundaryEdit(new BoundaryCoord(x, 0, BoundaryAxis.Horizontal), new CellBoundary(BoundaryKind.Floor)));
                edges.Add(new BoundaryEdit(new BoundaryCoord(x, 1, BoundaryAxis.Horizontal), new CellBoundary(BoundaryKind.Roof)));
            }
            return new WorldGridSimulation(6, 1, cells, edges, Array.Empty<PlacementRequest>(), ContractFacilityContent.CompileGases());
        }

        private static int Volume(WorldGridSimulation world, CellCoord cell)
        {
            Assert.That(world.Rooms.TryGetRoom(cell, out var room), Is.True);
            return room.CellCount;
        }

        private static double Temperature(WorldGridSimulation world, CellCoord cell)
        {
            Assert.That(world.Environment.Query.TryGetValue(EnvironmentChannels.Temperature, cell, out var value), Is.True);
            return value;
        }

        [TestCase(false)]
        [TestCase(true)]
        public void Transfer_RemovesTemperatureDifferenceTimesRoomVolume_AndExhaustsRemovalPlusOperatingHeat(bool outdoor)
        {
            var world = World(outdoor);
            var thermal = world.Environment.Thermal;
            Assert.That((object)thermal, Is.Not.InstanceOf<EnvironmentSimulation>());
            Assert.That(thermal.Inspect(Intake, Exhaust).Status, Is.EqualTo(ThermalTransferStatus.Ready));
            double intakeBefore = Temperature(world, Intake), exhaustBefore = Temperature(world, Exhaust);
            int intakeVolume = Volume(world, Intake), exhaustVolume = Volume(world, Exhaust);
            // Target permits only 10 heat units; at half the requested removal the operating heat is also halved.
            var result = thermal.Transfer(new ThermalTransferRequest(Intake, Exhaust, 15, 20, 10));
            Assert.That(result.Status, Is.EqualTo(ThermalTransferStatus.Applied));
            Assert.That(result.Removed, Is.EqualTo((intakeBefore - 15) * intakeVolume).Within(1e-9));
            Assert.That(result.Exhausted, Is.EqualTo(result.Removed + 5).Within(1e-9));
            Assert.That(Temperature(world, Intake), Is.EqualTo(15).Within(1e-6));
            Assert.That(Temperature(world, Exhaust), Is.EqualTo(outdoor ? exhaustBefore : exhaustBefore + result.Exhausted / exhaustVolume).Within(1e-6));
            Assert.That(thermal.Transfer(new ThermalTransferRequest(Intake, Exhaust, 15, 20, 10)).Status,
                Is.EqualTo(ThermalTransferStatus.AtTarget));
        }

        [Test]
        public void SequentialCoolers_ShareActualRoomTemperature_AndClampCombinedRemovalAtTarget()
        {
            var world = World();
            double before = Temperature(world, Intake);
            var first = world.Environment.Thermal.Transfer(new ThermalTransferRequest(Intake, Exhaust, 10, 12, 0));
            var second = world.Environment.Thermal.Transfer(new ThermalTransferRequest(new CellCoord(1, 0), Donor, 10, 12, 0));
            Assert.That(first.Removed, Is.EqualTo(12));
            Assert.That(second.Removed, Is.EqualTo(8));
            Assert.That(first.Removed + second.Removed, Is.EqualTo((before - 10) * Volume(world, Intake)));
            Assert.That(Temperature(world, Intake), Is.EqualTo(10));
            Assert.That(world.Environment.Thermal.Transfer(new ThermalTransferRequest(Intake, Exhaust, 10, 12, 0)).Removed, Is.Zero);
        }

        [Test]
        public void Transfer_AfterInspectedRoomsMerge_RechecksTopologyAndRejectsWithoutHeatChange()
        {
            var world = World();
            Assert.That(world.Environment.Thermal.Inspect(Intake, Exhaust).Status, Is.EqualTo(ThermalTransferStatus.Ready));
            Assert.That(world.TryChangeBoundaries(new[]
            {
                new BoundaryEdit(new BoundaryCoord(2, 0, BoundaryAxis.Vertical), new CellBoundary(BoundaryKind.Open))
            }, out _, out var failure), Is.True, failure.ToString());
            double before = Temperature(world, Intake);
            var result = world.Environment.Thermal.Transfer(new ThermalTransferRequest(Intake, Exhaust, 10, 20, 10));
            Assert.That(result.Status, Is.EqualTo(ThermalTransferStatus.SameRoom));
            Assert.That(result.Removed, Is.Zero);
            Assert.That(result.Exhausted, Is.Zero);
            Assert.That(Temperature(world, Intake), Is.EqualTo(before));
            Assert.That(Temperature(world, Exhaust), Is.EqualTo(before));
        }

        [Test]
        public void ExhaustNearUpperLimit_RestrictsRemovalAndOperatingHeatTogether_ThenRejectsWhenFull()
        {
            var world = World();
            var thermal = world.Environment.Thermal;
            // A third real room supplies the heat; no direct environment state mutation is used.
            var preheat = thermal.Transfer(new ThermalTransferRequest(Donor, Exhaust, -50, 59, 59));
            Assert.That(preheat.Status, Is.EqualTo(ThermalTransferStatus.Applied));
            Assert.That(Temperature(world, Exhaust), Is.EqualTo(79));
            double before = Temperature(world, Intake);
            var result = thermal.Transfer(new ThermalTransferRequest(Intake, Exhaust, 10, 20, 10));
            Assert.That(result.Status, Is.EqualTo(ThermalTransferStatus.Applied));
            Assert.That(result.Exhausted, Is.EqualTo((80 - 79) * Volume(world, Exhaust)).Within(1e-9));
            Assert.That(result.Removed, Is.EqualTo(result.Exhausted / 1.5).Within(1e-9));
            Assert.That(Temperature(world, Intake), Is.EqualTo(before - result.Removed / Volume(world, Intake)).Within(1e-5));
            Assert.That(Temperature(world, Exhaust), Is.EqualTo(80));
            double after = Temperature(world, Intake);
            var full = thermal.Transfer(new ThermalTransferRequest(Intake, Exhaust, 10, 20, 10));
            Assert.That(full.Status, Is.EqualTo(ThermalTransferStatus.ExhaustSaturated));
            Assert.That(full.Removed, Is.Zero);
            Assert.That(full.Exhausted, Is.Zero);
            Assert.That(Temperature(world, Intake), Is.EqualTo(after));
        }

        [Test]
        public void InvalidRequestOrContact_IsRejectedWithoutApplyingHeat()
        {
            Assert.Throws<ArgumentException>(() => new ThermalTransferRequest(Intake, Exhaust, 81, 1, 0));
            Assert.Throws<ArgumentException>(() => new ThermalTransferRequest(Intake, Exhaust, double.NaN, 1, 0));
            Assert.Throws<ArgumentException>(() => new ThermalTransferRequest(Intake, Exhaust, 10, -1, 0));
            Assert.Throws<ArgumentException>(() => new ThermalTransferRequest(Intake, Exhaust, 10, 1, double.PositiveInfinity));
            Assert.Throws<ArgumentException>(() => new ThermalTransferRequest(Intake, Exhaust, 10, 0, 1));
            var world = World(true);
            Assert.That(world.Environment.Thermal.Transfer(new ThermalTransferRequest(Exhaust, Intake, 10, 1, 0)).Status,
                Is.EqualTo(ThermalTransferStatus.OutdoorIntake));
            Assert.That(world.Environment.Thermal.Transfer(new ThermalTransferRequest(new CellCoord(-1, 0), Exhaust, 10, 1, 0)).Status,
                Is.EqualTo(ThermalTransferStatus.InvalidContact));
            Assert.That(Temperature(world, Intake), Is.EqualTo(20));
        }
    }
}
