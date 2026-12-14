using System;
using DungeonStory.World.Environment;
using DungeonStory.World.Liquids;
using DungeonStory.World.Spatial;
using NUnit.Framework;

namespace DungeonStory.Tests.WorldContracts
{
    public sealed class SurfacePrecipitationContractTests
    {
        private static CellCoord At(int y) => new CellCoord(0, y);
        private static WorldGridSimulation Space() => new WorldGridSimulation(1, 4,
            new CellData(TerrainKind.Ground, CellArea.Exterior), ContractFacilityContent.CompileGases());
        private static WeatherReading Weather(float degrees) => new WeatherPattern(new WeatherDefinition(1,
            cycleMinutes: 10, minimumPrecipitationMinutes: 10, maximumPrecipitationMinutes: 10,
            transitionMinutes: 1, precipitationProbability: 1, minimumIntensity: 1, maximumIntensity: 1)).Read(5, degrees);
        private static void Roof(WorldGridSimulation space, BoundaryKind kind, int y = 2) => Assert.That(space.TryChangeBoundaries(
            new[] { new BoundaryEdit(new BoundaryCoord(0, y, BoundaryAxis.Horizontal), new CellBoundary(kind)) }, out _, out _), Is.True);
        [Test] public void RainReachesRoofAndExposedLakeButNotInteriorBelowRoof()
        {
            var space = Space(); Roof(space, BoundaryKind.Roof);
            var water = new LiquidSimulation(space.Grid, new LiquidDefinition("water"));
            var rain = new SurfacePrecipitationSimulation(space.Grid, water, new SurfacePrecipitationDefinition("water"));
            rain.Advance(10, Weather(10), _ => 10);
            Assert.That(water.UnitsAt(At(2)), Is.EqualTo(10)); Assert.That(water.UnitsAt(At(0)), Is.Zero);
            Roof(space, BoundaryKind.Open);
            Assert.That(water.TryDeposit(At(0), "water", 1000), Is.True);
            rain.Advance(10, Weather(10), _ => 10);
            Assert.That(water.UnitsAt(At(1)), Is.EqualTo(10));
        }
        [Test] public void SnowPersistsFallsAfterDemolitionAndMeltsConservatively()
        {
            var space = Space(); Roof(space, BoundaryKind.Roof);
            var water = new LiquidSimulation(space.Grid, new LiquidDefinition("water"));
            var snow = new SurfacePrecipitationSimulation(space.Grid, water, new SurfacePrecipitationDefinition("water"));
            snow.Advance(10, Weather(-10), _ => -10);
            Assert.That(snow.Query.SnowWaterEquivalentAt(At(2)), Is.EqualTo(10));
            snow.Advance(10, WeatherReading.Clear, _ => 0);
            Assert.That(water.TotalUnits, Is.Zero);
            Roof(space, BoundaryKind.Open);
            snow.Advance(0, WeatherReading.Clear, _ => -10);
            Assert.That(snow.Query.SnowWaterEquivalentAt(At(0)), Is.EqualTo(10));
            snow.Advance(4, WeatherReading.Clear, _ => 5);
            Assert.That(water.TotalUnits, Is.EqualTo(4));
            Assert.That(snow.Query.SnowWaterEquivalentAt(At(0)), Is.EqualTo(6));
            Assert.That((object)snow.Query is SurfacePrecipitationSimulation, Is.False);
        }
        [Test] public void FullWorldRetainsRainAndSnowUntilWaterAcceptsMelt()
        {
            var space = Space(); var water = new LiquidSimulation(space.Grid, new LiquidDefinition("water"));
            for (int y = 0; y < 4; y++) Assert.That(water.TryDeposit(At(y), "water", 1000), Is.True);
            var state = new SurfacePrecipitationSimulation(space.Grid, water, new SurfacePrecipitationDefinition("water"));
            state.Advance(2, Weather(-10), _ => -10);
            state.Advance(2, Weather(10), _ => 10);
            Assert.That(state.Query.SnowWaterEquivalentAt(At(0)), Is.EqualTo(2));
            Assert.That(state.Query.RetainedRainUnits, Is.EqualTo(2));
            Assert.That(water.TryWithdraw(At(0), "water", 4, () => true), Is.True);
            state.Advance(2, WeatherReading.Clear, _ => 10);
            Assert.That(water.TotalUnits, Is.EqualTo(4000));
            Assert.That(state.Query.SnowCells.Count, Is.Zero); Assert.That(state.Query.RetainedRainUnits, Is.Zero);
            Roof(space, BoundaryKind.Roof, 4);
            state.Advance(3, Weather(10), _ => 10);
            Assert.That(state.Query.OverflowUnits, Is.EqualTo(3));
        }
        [Test] public void ClearEmptyAndColdStaticSnowKeepQueryRevisionUntilMeltChangesDepth()
        {
            var space = Space();
            var water = new LiquidSimulation(space.Grid, new LiquidDefinition("water"));
            var state = new SurfacePrecipitationSimulation(space.Grid, water, new SurfacePrecipitationDefinition("water"));
            state.Advance(0, WeatherReading.Clear, _ => -10);
            long emptyRevision = state.Query.Revision;
            for (int i = 0; i < 10; i++) state.Advance(1, WeatherReading.Clear, _ => -10);
            Assert.That(state.Query.Revision, Is.EqualTo(emptyRevision));
            state.Advance(10, Weather(-10), _ => -10);
            long snowRevision = state.Query.Revision;
            for (int i = 0; i < 10; i++) state.Advance(1, WeatherReading.Clear, _ => -10);
            Assert.That(state.Query.Revision, Is.EqualTo(snowRevision));
            Assert.That(state.Query.SnowWaterEquivalentAt(At(0)), Is.EqualTo(10));
            state.Advance(.5, WeatherReading.Clear, _ => 10);
            Assert.That(state.Query.Revision, Is.EqualTo(snowRevision), "Fractional melt allowance does not change visible snow.");
            state.Advance(.5, WeatherReading.Clear, _ => 10);
            Assert.That(state.Query.Revision, Is.GreaterThan(snowRevision));
            Assert.That(water.TotalUnits, Is.EqualTo(1));
            Assert.That(state.Query.SnowWaterEquivalentAt(At(0)), Is.EqualTo(9));
        }
        [Test] public void FinalFractionalSnowMeltBecomesSavedWaterCreditAndCombinesWithRain()
        {
            var space = Space();
            var water = new LiquidSimulation(space.Grid, new LiquidDefinition("water"));
            var definition = new SurfacePrecipitationDefinition("water", .75, .25);
            var state = new SurfacePrecipitationSimulation(space.Grid, water, definition);
            state.Advance(1, Weather(-10), _ => -10);
            Assert.That(state.Query.SnowWaterEquivalentAt(At(0)), Is.EqualTo(.25));
            state.Advance(1, WeatherReading.Clear, _ => 10);
            Assert.That(state.Query.SnowCells.Count, Is.Zero);
            Assert.That(state.Query.RetainedRainUnits, Is.EqualTo(.25));
            Assert.That(water.TotalUnits, Is.Zero);
            var restored = new SurfacePrecipitationSimulation(space.Grid, water, definition);
            restored.RestoreCheckpoint(state.CaptureCheckpoint());
            Assert.That(restored.Query.RetainedRainUnits, Is.EqualTo(.25));
            restored.Advance(1, Weather(10), _ => 10);
            Assert.That(water.TotalUnits, Is.EqualTo(1));
            Assert.That(restored.Query.RetainedRainUnits, Is.Zero);
            Assert.That(restored.Query.SnowCells.Count, Is.Zero);
        }
        [Test] public void FractionalSubdivisionAndCheckpointRejectionPreserveState()
        {
            var space = Space();
            var aWater = new LiquidSimulation(space.Grid, new LiquidDefinition("water"));
            var bWater = new LiquidSimulation(space.Grid, new LiquidDefinition("water"));
            var definition = new SurfacePrecipitationDefinition("water", .3, .3);
            var a = new SurfacePrecipitationSimulation(space.Grid, aWater, definition);
            var b = new SurfacePrecipitationSimulation(space.Grid, bWater, definition);
            a.Advance(10, Weather(-10), _ => -10);
            for (int i = 0; i < 100; i++) b.Advance(.1, Weather(-10), _ => -10);
            Assert.That(b.Query.SnowWaterEquivalentAt(At(0)), Is.EqualTo(a.Query.SnowWaterEquivalentAt(At(0))).Within(1e-10));
            string saved = a.CaptureCheckpoint();
            Assert.Throws<ArgumentException>(() => a.RestoreCheckpoint(saved.Replace("\"snow\":3", "\"snow\":-3")));
            Assert.That(a.CaptureCheckpoint(), Is.EqualTo(saved));
            b.RestoreCheckpoint(saved); Assert.That(b.Query.SnowWaterEquivalentAt(At(0)), Is.EqualTo(3));
        }
        [Test]
        public void OtherMaterialFullColumnRetainsRainAndSnowAcrossCheckpointWithoutSpillingSideways()
        {
            var space = new WorldGridSimulation(2, 2, new CellData(TerrainKind.Ground, CellArea.Exterior), ContractFacilityContent.CompileGases());
            Assert.That(space.TryChangeBoundaries(new[] {
                new BoundaryEdit(new BoundaryCoord(1, 2, BoundaryAxis.Horizontal), new CellBoundary(BoundaryKind.Roof)) }, out _, out _), Is.True);
            var liquids = new LiquidSimulation(space.Grid, new LiquidDefinition(new[] {
                new LiquidMaterialDefinition("water", 1), new LiquidMaterialDefinition("oil", .8) }, 10, 10));
            var landing = new CellCoord(0, 0); var above = new CellCoord(0, 1);
            Assert.That(liquids.TryDeposit(landing, "oil", 10, 5), Is.True);
            Assert.That(liquids.TryDeposit(above, "oil", 10, 7), Is.True);
            var definition = new SurfacePrecipitationDefinition("water");
            var precipitation = new SurfacePrecipitationSimulation(space.Grid, liquids, definition);
            precipitation.Advance(2, Weather(-10), _ => -10);
            precipitation.Advance(2, Weather(10), _ => 10);
            Assert.That(precipitation.Query.SnowWaterEquivalentAt(landing), Is.EqualTo(2));
            Assert.That(precipitation.Query.RetainedRainUnits, Is.EqualTo(2));
            Assert.That(liquids.TotalUnits, Is.EqualTo(20)); Assert.That(liquids.TotalPollutionMass, Is.EqualTo(12));
            Assert.That(liquids.UnitsAt(new CellCoord(1, 0)), Is.Zero); Assert.That(liquids.UnitsAt(new CellCoord(1, 1)), Is.Zero);
            var resumed = new SurfacePrecipitationSimulation(space.Grid, liquids, definition);
            resumed.RestoreCheckpoint(precipitation.CaptureCheckpoint());
            Assert.That(liquids.TryWithdraw(landing, "oil", 4, () => true), Is.True);
            resumed.Advance(0, WeatherReading.Clear, _ => 10);
            Assert.That(resumed.Query.SnowWaterEquivalentAt(landing), Is.EqualTo(2));
            Assert.That(resumed.Query.RetainedRainUnits, Is.EqualTo(2));
            Assert.That(liquids.FluidAt(landing), Is.EqualTo("oil")); Assert.That(liquids.UnitsAt(landing), Is.EqualTo(6));
            Assert.That(liquids.TryWithdraw(landing, "oil", 6, () => true), Is.True);
            resumed.Advance(2, WeatherReading.Clear, _ => 10);
            Assert.That(liquids.FluidAt(landing), Is.EqualTo("water")); Assert.That(liquids.UnitsAt(landing), Is.EqualTo(4));
            Assert.That(liquids.FluidAt(above), Is.EqualTo("oil")); Assert.That(liquids.UnitsAt(above), Is.EqualTo(10));
            Assert.That(liquids.TotalUnits, Is.EqualTo(14)); Assert.That(liquids.TotalPollutionMass, Is.EqualTo(7));
            Assert.That(resumed.Query.SnowCells, Is.Empty); Assert.That(resumed.Query.RetainedRainUnits, Is.Zero);
            Assert.That(liquids.UnitsAt(new CellCoord(1, 0)), Is.Zero);
        }
        [Test]
        public void AuthoredPrecipitationMaterialIsUsedForBothRainAndSnowMelt()
        {
            var space = Space();
            var liquids = new LiquidSimulation(space.Grid, new LiquidDefinition(new[] {
                new LiquidMaterialDefinition("water", 1), new LiquidMaterialDefinition("oil", .8) }));
            var precipitation = new SurfacePrecipitationSimulation(space.Grid, liquids, new SurfacePrecipitationDefinition("oil"));
            precipitation.Advance(2, Weather(-10), _ => -10);
            precipitation.Advance(2, WeatherReading.Clear, _ => 10);
            precipitation.Advance(2, Weather(10), _ => 10);
            Assert.That(liquids.FluidAt(At(0)), Is.EqualTo("oil")); Assert.That(liquids.UnitsAt(At(0)), Is.EqualTo(4));
            Assert.That(precipitation.Query.SnowCells, Is.Empty); Assert.That(precipitation.Query.RetainedRainUnits, Is.Zero);
        }
        [Test]
        public void OutdoorNaturalSoilAndOpenWorldEdgeDrainRainWhileInteriorBasinAndForeignFluidRemainIntact()
        {
            // Layout (5x4): row 0 is natural blocked terrain; row 1 has:
            //   x=0: open exterior edge over soil
            //   x=1: exterior unpaved natural soil (water puddle + rain)
            //   x=2: exterior unpaved natural soil with oil (foreign fluid must not drain)
            //   x=3: interior stone-floored basin (hot spring / indoor pool must never drain)
            //   x=4: exterior roofed/paved surface at y=2 (sealed roof does not absorb into soil)
            var cells = new CellData[5 * 4];
            for (int y = 0; y < 4; y++)
            for (int x = 0; x < 5; x++)
                cells[y * 5 + x] = y == 0
                    ? new CellData(TerrainKind.Ground, CellArea.Blocked, isNaturalTerrain: true)
                    : new CellData(TerrainKind.Ground, x == 3 && y == 1 ? CellArea.Interior : CellArea.Exterior);
            var edges = new[] {
                new BoundaryEdit(new BoundaryCoord(3, 1, BoundaryAxis.Horizontal), new CellBoundary(BoundaryKind.Floor)),
                new BoundaryEdit(new BoundaryCoord(3, 2, BoundaryAxis.Horizontal), new CellBoundary(BoundaryKind.Roof)),
                new BoundaryEdit(new BoundaryCoord(3, 1, BoundaryAxis.Vertical), new CellBoundary(BoundaryKind.Wall)),
                new BoundaryEdit(new BoundaryCoord(4, 1, BoundaryAxis.Vertical), new CellBoundary(BoundaryKind.Wall)),
                new BoundaryEdit(new BoundaryCoord(4, 2, BoundaryAxis.Horizontal), new CellBoundary(BoundaryKind.Roof)),
                new BoundaryEdit(new BoundaryCoord(5, 2, BoundaryAxis.Vertical), new CellBoundary(BoundaryKind.Wall)),
            };
            var space = new WorldGridSimulation(5, 4, cells, edges, Array.Empty<PlacementRequest>(),
                ContractFacilityContent.CompileGases());

            var liquids = new LiquidSimulation(space.Grid, new LiquidDefinition(new[] {
                new LiquidMaterialDefinition("water", 1), new LiquidMaterialDefinition("oil", .8) }, 100, 50));
            var edgeCell = new CellCoord(0, 1);
            var soilCell = new CellCoord(1, 1);
            var oilCell = new CellCoord(2, 1);
            var indoorBasin = new CellCoord(3, 1);
            var sealedRoof = new CellCoord(4, 2);

            Assert.That(liquids.TryDeposit(edgeCell, "water", 6), Is.True);
            Assert.That(liquids.TryDeposit(soilCell, "water", 5), Is.True);
            Assert.That(liquids.TryDeposit(oilCell, "oil", 5), Is.True);
            Assert.That(liquids.TryDeposit(indoorBasin, "water", 80), Is.True);

            var def = new SurfacePrecipitationDefinition("water", rainUnitsPerSecond: 0.05, snowUnitsPerSecond: 0.05,
                meltTemperature: 0, meltUnitsPerSecond: 0.1, snowThicknessRatio: 5, naturalDrainageUnitsPerSecond: 0.25);
            var precip = new SurfacePrecipitationSimulation(space.Grid, liquids, def);

            // 40 seconds of steady rain:
            //   - rain adds 2.0 units/col on x=0,1,2,3(roof@2),4(roof@2)
            //   - natural drainage budget = 10.0 units/col -> drains all rain + pre-existing puddles on x=0,1
            //   - foreign oil on x=2 and indoor basin on x=3 must remain 100% untouched!
            for (int i = 0; i < 40; i++) precip.Advance(1.0, Weather(15), _ => 15);

            Assert.That(liquids.UnitsAt(edgeCell), Is.Zero, "Open exterior edge should drain rainwater and puddles.");
            Assert.That(liquids.UnitsAt(soilCell), Is.Zero, "Unpaved natural soil should absorb rainwater and puddles.");
            Assert.That(liquids.UnitsAt(oilCell), Is.EqualTo(5), "Foreign fluid (oil) must never be drained by water precipitation.");
            Assert.That(liquids.UnitsAt(indoorBasin), Is.EqualTo(80), "Indoor basin must never lose water to outdoor drainage.");
            Assert.That(liquids.UnitsAt(sealedRoof), Is.EqualTo(2), "Sealed roof bounded on the outside should retain rain until it flows off.");
            Assert.That(liquids.ExportedUnits, Is.EqualTo(11), "Drained puddles must be accounted for conservatively in LiquidSimulation.ExportedUnits.");
            Assert.Throws<ArgumentException>(() => new SurfacePrecipitationDefinition("water", naturalDrainageUnitsPerSecond: -0.1));
        }
    }
}

