using System;
using DungeonStory.World.Environment;
using DungeonStory.World.Spatial;
using NUnit.Framework;

namespace DungeonStory.Tests.WorldContracts
{
    public sealed class CombatGasConsumptionContractTests
    {
        [Test]
        public void RealGasConsumptionRejectsShortageAndDerivedChannels_AndDoesNotReturnOnNextTick()
        {
            var cell = new CellCoord(0, 0);
            var world = new WorldGridSimulation(1, 1, new[]{new CellData(TerrainKind.Ground, CellArea.Interior)},
                new[]{
                    new BoundaryEdit(new BoundaryCoord(0,0,BoundaryAxis.Vertical),new CellBoundary(BoundaryKind.Wall)),
                    new BoundaryEdit(new BoundaryCoord(1,0,BoundaryAxis.Vertical),new CellBoundary(BoundaryKind.Wall)),
                    new BoundaryEdit(new BoundaryCoord(0,0,BoundaryAxis.Horizontal),new CellBoundary(BoundaryKind.Floor)),
                    new BoundaryEdit(new BoundaryCoord(0,1,BoundaryAxis.Horizontal),new CellBoundary(BoundaryKind.Roof))}, Array.Empty<PlacementRequest>(),
                new[]{new GasDefinition("fuel", 0, 1, halfLifeSeconds: 0)});
            world.Environment.Emissions.Deposit(new[]{new EnvironmentEmission("fuel", cell, 25)});
            for(int i=0;i<30;i++)world.AdvanceEnvironment(.1, new EnvironmentStepInputs(20,70));
            Assert.That(world.Environment.Query.TryGetValue("fuel",cell,out float before),Is.True);
            Assert.That(before,Is.GreaterThanOrEqualTo(20));
            Assert.That(world.Environment.TryConsumeGas("fuel",cell,before+1),Is.False);
            Assert.That(world.Environment.TryConsumeGas(EnvironmentChannels.AirQuality,cell,1),Is.False);
            Assert.That(world.Environment.TryConsumeGas("fuel",cell,10),Is.True);
            Assert.That(world.Environment.Query.TryGetValue("fuel",cell,out float after),Is.True);
            Assert.That(after,Is.EqualTo(before-10).Within(.001));
            for(int i=0;i<30;i++)world.AdvanceEnvironment(.1, new EnvironmentStepInputs(20,70));
            Assert.That(world.Environment.Query.TryGetValue("fuel",cell,out float next),Is.True);
            Assert.That(next,Is.EqualTo(after).Within(.001));
        }
    }
}
