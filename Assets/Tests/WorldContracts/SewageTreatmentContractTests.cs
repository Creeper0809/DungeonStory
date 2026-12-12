using System;
using System.Linq;
using DungeonStory.World.Content;
using DungeonStory.World.Environment;
using DungeonStory.World.Inventory;
using DungeonStory.World.Industry;
using DungeonStory.World.Persistence;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEditor;

namespace DungeonStory.Tests.WorldContracts
{
    public sealed class SewageTreatmentContractTests
    {
        private static readonly StockLoad Wood = StockLoad.FromRequirements(new[] { ("wood", 1) }, row => row);
        private static readonly StockLoad Sludge = StockLoad.FromRequirements(new[] { ("sewage-sludge", 1) }, row => row);
        private static readonly FluidTreatment Capture = new(8, "sewage-treated");
        private static double Mass(FluidStock tank)
        {
            var lots = tank.Snapshot(); double mass = 0;
            for (int i = 0; i < lots.Count; i++) mass += lots[i].PollutionMass;
            return mass;
        }
        [TestCase(false)]
        [TestCase(true)]
        public void BufferedPurification_HandlesDilutionAndPreservesUnpackagedPollution(bool cancel)
        {
            var profile = new FluidTreatment(8,"sewage-treated",1.25,32);
            var tank = new FluidStock(5,pollutionCapacity:32);
            var clean = new FluidStock(10, intake:new FluidIntake(Array.Empty<string>(),Array.Empty<string>(),Array.Empty<string>(),0));
            Assert.That(tank.TryFill("water",new FluidLot(null,"raw",5,3.25)), Is.True);
            Assert.That(tank.TryCapturePollution(5,profile.OutputQuality), Is.True);
            Assert.That(tank.CapturedPollutionMass, Is.EqualTo(3.25));
            Assert.That(tank.TransferTo(clean,5,0), Is.True, "Dilute sewage must leave as clean water before there is enough mass for sludge.");
            Assert.That(tank.TryFill("water",new FluidLot(null,"raw",5,6.9)), Is.True);
            Assert.That(tank.TryCapturePollution(5,profile.OutputQuality), Is.True);
            Assert.That(tank.TransferTo(clean,5,0), Is.True);
            var exchange = new StockExchange(2,null,null,tank:tank);
            Assert.That(exchange.Inventory.TryAdd("wood",1), Is.True);
            Assert.That(exchange.TryReserve("sludge",Wood,Sludge,out var claim,"water",0,profile), Is.True, "Sludge packaging uses captured mass even after all clean water has left.");
            Assert.That(cancel ? claim.Release() : claim.Consume(), Is.True);
            Assert.That(tank.CapturedPollutionMass, Is.EqualTo(cancel ? 10.15 : 2.15).Within(1e-10));
            Assert.That(tank.CapturedPollutionMass+Mass(tank)+exchange.Inventory.Count("sewage-sludge")*8, Is.EqualTo(10.15).Within(1e-10));
            Assert.That(clean.Units, Is.EqualTo(10)); Assert.That(Mass(clean), Is.Zero);
            var restored = new FluidStock(5,pollutionCapacity:32);
            Assert.That(restored.TryRestoreCapturedPollution(tank.CapturedPollutionMass), Is.True);
            Assert.That(restored.CapturedPollutionMass, Is.EqualTo(tank.CapturedPollutionMass));
        }
        [Test]
        public void BufferedPurification_CapacityPreservesUncapturedMassAndRejectsInvalidRestore()
        {
            var tank = new FluidStock(5,pollutionCapacity:8);
            Assert.That(tank.TryFill("water",new FluidLot(null,null,5,11)), Is.True);
            Assert.That(tank.TryCapturePollution(5,"treated"), Is.True);
            Assert.That(tank.CapturedPollutionMass, Is.EqualTo(8)); Assert.That(Mass(tank), Is.EqualTo(3));
            Assert.That(tank.TryCapturePollution(5,"treated"), Is.False);
            Assert.That(tank.TransferTo(new FluidStock(5),5,0), Is.False);
            Assert.That(tank.Units, Is.EqualTo(5));
            Assert.That(tank.TryRestoreCapturedPollution(0), Is.False);
            var empty = new FluidStock(5,pollutionCapacity:8);
            Assert.That(empty.TryRestoreCapturedPollution(9), Is.False);
            Assert.That(empty.TryRestoreCapturedPollution(double.NaN), Is.False);
            Assert.That(empty.CapturedPollutionMass, Is.Zero);
        }
        [TestCase(false)]
        [TestCase(true)]
        public void DryPollutionCleanup_CommitsActualSludgeOrPreservesTheSource(bool full)
        {
            var space = new WorldGridSimulation(1,1,new[] { new CellData(TerrainKind.Ground,CellArea.Interior) },
                Array.Empty<BoundaryEdit>(),Array.Empty<PlacementRequest>(),ContractFacilityContent.CompileGases());
            var liquid = new DungeonStory.World.Liquids.LiquidSimulation(space.Grid, new DungeonStory.World.Liquids.LiquidDefinition("water"),
                Array.Empty<DungeonStory.World.Liquids.LiquidCellVolume>());
            var cell = new CellCoord(0,0);
            Assert.That(liquid.TryAddPollution(cell,11), Is.True);
            var receiver = new StockExchange(1,null,null).Inventory;
            if (full) Assert.That(receiver.TryAdd("stone",1), Is.True);
            Assert.That(liquid.TryRemovePollution(cell,8,() => receiver.TryAdd("sewage-sludge",1)), Is.EqualTo(!full));
            Assert.That(liquid.PollutionMassAt(cell), Is.EqualTo(full ? 11 : 3));
            Assert.That(receiver.Count("sewage-sludge"), Is.EqualTo(full ? 0 : 1));
            Assert.That(liquid.PollutionMassAt(cell)+receiver.Count("sewage-sludge")*8, Is.EqualTo(11));
            Assert.That(liquid.TotalUnits, Is.Zero, "Dry cleanup never creates or consumes water.");
            Assert.Throws<InvalidOperationException>(() => liquid.TryRemovePollution(cell,1,
                () => throw new InvalidOperationException("receiver failed")));
            Assert.That(liquid.PollutionMassAt(cell), Is.EqualTo(full ? 11 : 3));
        }
        [TestCase(false)]
        [TestCase(true)]
        public void TreatmentReservation_PreservesWaterAndCapturesExactlyEightMassPerSludge(bool cancel)
        {
            var tank = new FluidStock(5);
            Assert.That(tank.TryFill("water", new FluidLot("river", "raw", 5, 11)), Is.True);
            var exchange = new StockExchange(2, null, null, tank: tank);
            Assert.That(exchange.Inventory.TryAdd("wood", 1), Is.True);
            Assert.That(exchange.TryReserve("treatment", Wood, Sludge, out var claim, "water", 5, Capture), Is.True);
            Assert.That(tank.TryDrain("water", 1), Is.False);
            Assert.That(tank.TryFill("water", new FluidLot(null, null, 1)), Is.False);
            Assert.That(tank.TransferTo(new FluidStock(5), 1), Is.False);
            Assert.That(exchange.Inventory.Available("wood"), Is.Zero);
            Assert.That(cancel ? claim.Release() : claim.Consume(), Is.True);
            Assert.That(cancel ? claim.Release() : claim.Consume(), Is.False);
            Assert.That(tank.Units, Is.EqualTo(5));
            Assert.That(Mass(tank), Is.EqualTo(cancel ? 11 : 3).Within(1e-10));
            Assert.That(exchange.Inventory.Count("wood"), Is.EqualTo(cancel ? 1 : 0));
            Assert.That(exchange.Inventory.Count("sewage-sludge"), Is.EqualTo(cancel ? 0 : 1));
            Assert.That(Mass(tank) + exchange.Inventory.Count("sewage-sludge") * 8, Is.EqualTo(11).Within(1e-10));
            Assert.That(tank.TryDrain("water", 5), Is.True, "Cancellation and completion both release the tank lock.");
        }
        [Test]
        public void MissingPollutionOrFullSolidOutput_RejectsWithoutChangingWaterOrInputs()
        {
            var tank = new FluidStock(5);
            Assert.That(tank.TryFill("water", new FluidLot(null, null, 5, 7)), Is.True);
            var exchange = new StockExchange(1, null, null, tank: tank);
            Assert.That(exchange.Inventory.TryAdd("wood", 1), Is.True);
            Assert.That(exchange.TryReserve("too-clean", Wood, Sludge, out _, "water", 5, Capture), Is.False);
            Assert.That(tank.Units, Is.EqualTo(5)); Assert.That(Mass(tank), Is.EqualTo(7));
            Assert.That(tank.TryDrain("water", 5), Is.True);
            Assert.That(tank.TryFill("water", new FluidLot(null, null, 5, 8)), Is.True);
            var twoSludge = StockLoad.FromRequirements(new[] { ("sewage-sludge", 2) }, row => row);
            Assert.That(exchange.TryReserve("no-space", Wood, twoSludge, out _, "water", 5, Capture), Is.False);
            Assert.That(exchange.Inventory.Available("wood"), Is.EqualTo(1));
            Assert.That(Mass(tank), Is.EqualTo(8)); Assert.That(tank.TryDrain("water", 5), Is.True);
        }
        [Test]
        public void CleanOutletChecksActualPollutionAndTransfersCleanFifoBeforeDirtyInput()
        {
            var outlet = new FluidStock(10, intake: new FluidIntake(Array.Empty<string>(), Array.Empty<string>(), Array.Empty<string>(), 0));
            Assert.That(outlet.TryFill("water", new FluidLot(null, "sewage-treated", 1, .01)), Is.False);
            var tank = new FluidStock(5);
            Assert.That(tank.TryFill("water", new FluidLot(null, null, 5, 8)), Is.True);
            var exchange = new StockExchange(2, null, null, tank: tank);
            Assert.That(exchange.Inventory.TryAdd("wood", 1), Is.True);
            Assert.That(tank.TransferTo(new FluidStock(5), 5, 0), Is.False, "Output filter retains untreated input even in front of an ordinary pipe.");
            Assert.That(exchange.TryApply(Wood, Sludge, 1, "water", 5, Capture), Is.True);
            Assert.That(tank.TransferTo(outlet, 3, 0), Is.True);
            Assert.That(tank.TryFill("water", new FluidLot(null, null, 3, 4.8)), Is.True);
            Assert.That(tank.TransferTo(outlet, 5, 0), Is.True);
            Assert.That(outlet.Units, Is.EqualTo(5)); Assert.That(Mass(outlet), Is.Zero);
            Assert.That(tank.Units, Is.EqualTo(3)); Assert.That(Mass(tank), Is.EqualTo(4.8));
            Assert.That(tank.TransferTo(outlet, 3), Is.False);
        }
        [TestCase(3.25)]
        [TestCase(11d)]
        public void AuthoredPurification_ArbitraryConcentrationAndPartialCaptureSurviveRestore(double pollution)
        {
            var world = AuthoredWorld();
            ProductionOrderTests.Deposit(world,"generator","wood",2);
            ProductionOrderTests.Deposit(world,"treatment","wood",2);
            Assert.That(world.Facilities.TryFillFluid("treatment","water",5), Is.True);
            var input = GridWorldPersistence.CaptureForSceneReload(world);
            var pollutedTank = input.industry.facilities.Single(row => row.id == "treatment");
            pollutedTank.units = 0; // Lots replace the compact volume representation; they do not add a second volume.
            pollutedTank.fluidLots = new[] { new SavedFluidLot { units=5,pollutionMass=pollution } };
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(input,world,out var loaded,out var error), Is.True,error);
            world = loaded;
            var ambient = new EnvironmentStepInputs(20,70);
            for(int i=0;i<20;i++) world.Tick(.1,ambient);
            var partial = ProductionOrderTests.Facility(world,"treatment");
            Assert.That(partial.CapturedPollutionMass, Is.GreaterThan(0).And.LessThan(pollution));
            var save = GridWorldPersistence.CaptureForSceneReload(world);
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(save,world,out loaded,out error), Is.True,error);
            world = loaded;
            Assert.That(ProductionOrderTests.Facility(world,"treatment").CapturedPollutionMass, Is.EqualTo(partial.CapturedPollutionMass));
            for(int i=0;i<100;i++) world.Tick(.1,ambient);
            var result = ProductionOrderTests.Facility(world,"treatment");
            double waterMass=0; for(int i=0;i<result.FluidLots.Count;i++) waterMass += result.FluidLots[i].PollutionMass;
            Assert.That(waterMass, Is.Zero);
            Assert.That(result.FluidUnits, Is.EqualTo(5));
            Assert.That(result.Inventory.Count("sewage-sludge"), Is.EqualTo((int)(pollution/8)));
            Assert.That(result.CapturedPollutionMass + result.Inventory.Count("sewage-sludge")*8, Is.EqualTo(pollution).Within(1e-8));
            Assert.That(world.Facilities.TryDrainFluid("treatment","water",5), Is.True, "The purified water is usable even when captured residual mass is below one sludge unit.");
        }

        [Test]
        public void AuthoredProduction_PowerLossCancellationAndRestoreKeepWaterPollutionAndInputs()
        {
            var world = AuthoredWorld();
            ProductionOrderTests.Deposit(world, "generator", "wood", 2);
            ProductionOrderTests.Deposit(world, "treatment", "wood", 2);
            Assert.That(world.Facilities.TryFillFluid("treatment", "water", 5), Is.True);
            // A saved polluted tank is a public external input; restoration validates the same lot contract.
            var input = GridWorldPersistence.CaptureForSceneReload(world);
            var pollutedTank = input.industry.facilities.Single(row => row.id == "treatment");
            pollutedTank.units = 0;
            pollutedTank.fluidLots = new[] { new SavedFluidLot { units = 5, pollutionMass = 8 } };
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(input, world, out var dirty, out var error), Is.True, error);
            world = dirty;
            var ambient = new EnvironmentStepInputs(20, 70);
            for (int i = 0; i < 100 && ProductionOrderTests.Facility(world,"treatment").Progress <= 0; i++) world.Tick(.1, ambient);
            var before = ProductionOrderTests.Facility(world, "treatment");
            Assert.That(before.Progress, Is.GreaterThan(0).And.LessThan(1));
            var save = GridWorldPersistence.CaptureForSceneReload(world);
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(save, world, out var restored, out error), Is.True, error);
            Assert.That(restored.Facilities.TryPauseProductionPlan("treatment", "capture-sewage-pollutant"), Is.True);
            Assert.That(ProductionOrderTests.Facility(restored, "treatment").CapturedPollutionMass, Is.EqualTo(8));
            Assert.That(ProductionOrderTests.Facility(restored, "treatment").Inventory.Available("wood"), Is.EqualTo(2));
            // A fuel-empty saved source represents a genuine interruption, not a QA power override.
            var powerLoss = GridWorldPersistence.CaptureForSceneReload(world);
            var generator = powerLoss.industry.facilities.Single(row => row.id == "generator");
            generator.stock = Array.Empty<SavedFacilityStack>(); generator.fuelRemaining = 0;
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(powerLoss, world, out var unpowered, out error), Is.True, error);
            for (int i = 0; i < 10; i++) unpowered.Tick(.1, ambient);
            Assert.That(ProductionOrderTests.Facility(unpowered, "treatment").Progress, Is.EqualTo(before.Progress).Within(1e-8));
            Assert.That(ProductionOrderTests.Facility(unpowered, "treatment").CapturedPollutionMass, Is.EqualTo(8));
            ProductionOrderTests.Deposit(unpowered, "generator", "wood", 1);
            world = unpowered;
            for (int i = 0; i < 60; i++) world.Tick(.1, ambient);
            var complete = ProductionOrderTests.Facility(world, "treatment");
            Assert.That(complete.FluidUnits, Is.EqualTo(5));
            Assert.That(complete.FluidLots[0].PollutionMass, Is.Zero);
            Assert.That(complete.CapturedPollutionMass, Is.Zero);
            Assert.That(complete.Inventory.Count("sewage-sludge"), Is.EqualTo(1));
            Assert.That(complete.Inventory.Count("wood"), Is.EqualTo(1));
        }

        [Test]
        public void PrimaryTankRestoresTreatedLotsWithoutRelaxingExternalIntake()
        {
            const string folder = "Assets/Settings/World/SandboxContent/";
            var catalog = UnityEngine.Object.Instantiate(AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>(folder + "WorldCatalog.asset"));
            var treatment = UnityEngine.Object.Instantiate(AssetDatabase.LoadAssetAtPath<FacilityBlueprintSO>("Assets/Settings/World/Sewage/Sewage treatment.asset"));
            var features = FacilityCompositionTests.Features(treatment).ToArray();
            var intake = UnityEngine.Object.Instantiate(features.OfType<FacilityFluidIntakeSO>().Single());
            try
            {
                using (var edit = new SerializedObject(intake))
                {
                    var allowed = edit.FindProperty("qualities");
                    allowed.arraySize = 1;
                    allowed.GetArrayElementAtIndex(0).objectReferenceValue = AssetDatabase.LoadAssetAtPath<FluidQualitySO>(folder + "ContaminatedWater.asset");
                    edit.ApplyModifiedPropertiesWithoutUndo();
                }
                Replace(treatment, "features", features.OfType<FacilityFluidIntakeSO>().Single(), intake);
                Replace(catalog, "facilities", AssetDatabase.LoadAssetAtPath<FacilityBlueprintSO>("Assets/Settings/World/Sewage/Sewage treatment.asset"), treatment);
                var world = AuthoredWorld(catalog);
                ProductionOrderTests.Deposit(world, "generator", "wood", 2);
                ProductionOrderTests.Deposit(world, "treatment", "wood", 2);
                Assert.That(world.Facilities.TryFillReservoir("treatment", FluidExchange.PrimaryReservoir, "water", 4, null, "contaminated", 3.25), Is.True);
                for (int i = 0; i < 20; i++) world.Tick(.1, new EnvironmentStepInputs(20, 70));
                var before = ProductionOrderTests.Facility(world, "treatment");
                Assert.That(before.CapturedPollutionMass, Is.GreaterThan(0).And.LessThan(3.25));
                var saved = UnityEngine.JsonUtility.FromJson<GridWorldSaveData>(UnityEngine.JsonUtility.ToJson(GridWorldPersistence.CaptureForSceneReload(world)));
                Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved, world, out var loaded, out var reason), Is.True, reason);
                var after = ProductionOrderTests.Facility(loaded, "treatment");
                Assert.That(after.FluidUnits, Is.EqualTo(4));
                Assert.That(after.CapturedPollutionMass, Is.EqualTo(before.CapturedPollutionMass).Within(1e-8));
                Assert.That(after.FluidLots.Count, Is.EqualTo(2));
                for (int i = 0; i < after.FluidLots.Count; i++)
                {
                    Assert.That(after.FluidLots[i].Quality, Is.EqualTo(before.FluidLots[i].Quality));
                    Assert.That(after.FluidLots[i].Units, Is.EqualTo(before.FluidLots[i].Units));
                    Assert.That(after.FluidLots[i].PollutionMass, Is.EqualTo(before.FluidLots[i].PollutionMass).Within(1e-8));
                }
                Assert.That(loaded.Facilities.TryFillFluid("treatment", "water", 1, null, "sewage-treated"), Is.False);
                Assert.That(loaded.Facilities.TryFillFluid("treatment", "water", 1, null, "contaminated"), Is.True);
                var tank = saved.industry.facilities.Single(row => row.id == "treatment");
                tank.fluidLots[0].units = int.MaxValue;
                Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved, loaded, out _, out _), Is.False);
                Assert.That(ProductionOrderTests.Facility(loaded, "treatment").FluidUnits, Is.EqualTo(5));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(intake);
                UnityEngine.Object.DestroyImmediate(treatment);
                UnityEngine.Object.DestroyImmediate(catalog);
            }

            static void Replace(UnityEngine.Object target, string field, UnityEngine.Object old, UnityEngine.Object replacement)
            {
                using var edit = new SerializedObject(target);
                var entries = edit.FindProperty(field);
                var entry = Enumerable.Range(0, entries.arraySize).Select(i => entries.GetArrayElementAtIndex(i))
                    .Single(p => p.objectReferenceValue == old);
                entry.objectReferenceValue = replacement;
                edit.ApplyModifiedPropertiesWithoutUndo();
            }
        }

        private static GridWorld AuthoredWorld(WorldContentCatalogSO catalog = null)
        {
            if (!catalog) catalog = AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>("Assets/Settings/World/SandboxContent/WorldCatalog.asset");
            var generator = AssetDatabase.LoadAssetAtPath<FacilityBlueprintSO>("Assets/Settings/World/SandboxContent/WoodGenerator.asset");
            var treatment = AssetDatabase.LoadAssetAtPath<FacilityBlueprintSO>("Assets/Settings/World/Sewage/Sewage treatment.asset");
            Assert.That(catalog, Is.Not.Null); Assert.That(generator, Is.Not.Null); Assert.That(treatment, Is.Not.Null);
            int height = Math.Max(3, Math.Max(generator.LocalBounds.height, treatment.LocalBounds.height));
            var world = catalog.CreateWorld(16, height, new CellData(TerrainKind.Ground, CellArea.Interior));
            var floors = Enumerable.Range(0, world.Grid.Width).Select(x => new BoundaryEdit(
                new BoundaryCoord(x, 0, BoundaryAxis.Horizontal), new CellBoundary(BoundaryKind.Floor))).ToArray();
            Assert.That(world.TryChangeBoundaries(floors, out _, out var failure), Is.True, failure.ToString());
            var sourceCell = new CellCoord(6 - generator.LocalBounds.xMin, -generator.LocalBounds.yMin);
            Assert.That(world.Facilities.TryPlaceForSetup("generator", generator.Id, sourceCell, 0, out var error), Is.True, error);
            var source = ProductionOrderTests.Facility(world, "generator");
            Assert.That(source.TryGetPortCell(PortMedium.Power, 0, out var outlet), Is.True);
            var targetCell = new CellCoord(outlet.X + 1 - treatment.LocalBounds.xMin, outlet.Y - treatment.LocalBounds.yMin);
            Assert.That(world.Facilities.TryPlaceForSetup("treatment", treatment.Id, targetCell, 0, out error), Is.True, error);
            var target = ProductionOrderTests.Facility(world, "treatment");
            Assert.That(target.TryGetPortCell(PortMedium.Power, 2, out var inlet), Is.True);
            Assert.That(inlet, Is.EqualTo(new CellCoord(outlet.X + 1, outlet.Y)), "The two actual power ports must face each other without overlapping facility footprints.");
            return world;
        }
    }
}
