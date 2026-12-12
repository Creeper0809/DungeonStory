using System;
using DungeonStory.World.Environment;
using DungeonStory.World.Liquids;
using DungeonStory.World.Navigation;
using DungeonStory.World.Spatial;
using NUnit.Framework;
namespace DungeonStory.Tests.WorldContracts
{
    public static class SurfaceIceContractTests
    {
        private static readonly CellCoord Cell=new(3,0);
        private static WorldGridSimulation Space()=>new(10,4,new CellData(TerrainKind.Ground,CellArea.Exterior),Array.Empty<GasDefinition>());
        private static SurfacePrecipitationDefinition Definition()=>new("water",freezingEnabled:true,freezeUnitsPerSecond:1,maximumSurfaceIceUnits:10,meltUnitsPerSecond:2);
        [Test]
        public static void FreezingAndWarmThawPreserveExistingWaterAndPollutionAcrossJson()
        {
            var space=Space();var water=new LiquidSimulation(space.Grid,new LiquidDefinition("water"));
            Assert.That(water.TryDeposit(Cell,"water",10,20),Is.True);
            var surface=new SurfacePrecipitationSimulation(space.Grid,water,Definition());
            Assert.That(surface.TryFreezeSurface(new CellCoord(2,0),8),Is.False,"Dry ground cannot create ice.");
            Assert.That(surface.CanFreezeSurface(Cell,.5),Is.False,"A fractional request cannot debit an integer liquid parcel.");
            Assert.That(surface.TryFreezeSurface(Cell,.5),Is.False);
            Assert.That(water.TotalUnits,Is.EqualTo(10));
            Assert.That(surface.TryFreezeSurface(Cell,8),Is.True);
            Assert.That(water.UnitsAt(Cell),Is.EqualTo(2));Assert.That(surface.Query.IceWaterEquivalentAt(Cell),Is.EqualTo(8));
            Assert.That(surface.Query.IceCells,Does.Contain(Cell));
            Assert.That(water.TotalPollutionMass+surface.Query.RetainedPollutionMass,Is.EqualTo(20).Within(1e-8));
            var restoredWater=new LiquidSimulation(space.Grid,new LiquidDefinition("water"));restoredWater.RestoreCheckpoint(water.CaptureCheckpoint());
            var restored=new SurfacePrecipitationSimulation(space.Grid,restoredWater,Definition());restored.RestoreCheckpoint(surface.CaptureCheckpoint());
            Assert.That(restored.Query.IceCoverageAt(Cell),Is.EqualTo(.8).Within(1e-8));
            restored.Advance(.25,WeatherReading.Clear,_=>10);
            Assert.That(restored.Query.IceWaterEquivalentAt(Cell),Is.EqualTo(7.5).Within(1e-8));
            Assert.That(restoredWater.TotalUnits+restored.Query.IceWaterEquivalentAt(Cell)+restored.Query.RetainedRainUnits,Is.EqualTo(10).Within(1e-8));
            Assert.That(restoredWater.TotalPollutionMass+restored.Query.RetainedPollutionMass,Is.EqualTo(20).Within(1e-8));
            restored.Advance(5,WeatherReading.Clear,_=>10);
            Assert.That(restored.Query.IceWaterEquivalentAt(Cell),Is.Zero);Assert.That(restoredWater.TotalUnits,Is.EqualTo(10));
            Assert.That(restored.Query.IceCells,Is.Empty,"The same phase index that drives the surface mesh disappears after thaw.");
            Assert.That(restoredWater.TotalPollutionMass,Is.EqualTo(20).Within(1e-8));
        }
        [Test]
        public static void ColdAccumulatesFractionalFreezeWorkButAnUnsupportedMaterialDoesNotFreeze()
        {
            var space=Space();var water=new LiquidSimulation(space.Grid,new LiquidDefinition("water"));
            Assert.That(water.TryDeposit(Cell,"water",10),Is.True);
            var surface=new SurfacePrecipitationSimulation(space.Grid,water,Definition());
            for(int i=0;i<11;i++)surface.Advance(.1,WeatherReading.Clear,_=>-5);
            Assert.That(surface.Query.IceWaterEquivalentAt(Cell),Is.EqualTo(1));Assert.That(water.TotalUnits,Is.EqualTo(9));
            var disabled=new SurfacePrecipitationSimulation(space.Grid,water,new SurfacePrecipitationDefinition("water"));
            Assert.That(disabled.TryFreezeSurface(Cell,5),Is.False);
            Assert.Throws<ArgumentException>(()=>disabled.RestoreCheckpoint(surface.CaptureCheckpoint()));
            Assert.That(disabled.Query.IceWaterEquivalentAt(Cell),Is.Zero);
        }
        [Test]
        public static void TheSameImpulseSlidesFartherOnActualSurfaceIceAndThawRestoresDryFriction()
        {
            var space=Space();var water=new LiquidSimulation(space.Grid,new LiquidDefinition("water"));
            Assert.That(water.TryDeposit(Cell,"water",10),Is.True);
            var surface=new SurfacePrecipitationSimulation(space.Grid,water,Definition());Assert.That(surface.TryFreezeSurface(Cell,10),Is.True);
            var profile=new ForcedMotionProfile(24,20,8,2,.06,.6,iceFrictionMultiplier:.1);
            double Slide(Func<CellCoord,double> coverage)
            {
                var motion=new ForcedMotionState();var logical=Cell;
                Assert.That(motion.TryApplyImpulse(1,0,120,60,0,Cell.X,Cell.Y,profile),Is.True);
                motion.Advance(space.Navigation,new TraversalPolicy(),profile,logical,.2,next=>logical=next,_=>{},iceCoverage:coverage);
                return motion.View.X;
            }
            double dry=Slide(_=>0),ice=Slide(surface.Query.IceCoverageAt);
            Assert.That(ice,Is.GreaterThan(dry));
            Assert.That(dry,Is.GreaterThan(Cell.X));
            surface.Advance(5,WeatherReading.Clear,_=>10);
            Assert.That(Slide(surface.Query.IceCoverageAt),Is.EqualTo(dry).Within(1e-8));
        }
    }
}
