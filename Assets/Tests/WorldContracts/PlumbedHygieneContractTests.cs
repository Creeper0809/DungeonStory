using System;
using System.Linq;
using DungeonStory.World.Content;
using DungeonStory.World.Construction;
using DungeonStory.World.Environment;
using DungeonStory.World.Industry;
using DungeonStory.World.Liquids;
using DungeonStory.World.Persistence;
using DungeonStory.World.ResourceSites;
using DungeonStory.World.Residents;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace DungeonStory.Tests.WorldContracts
{
    public sealed class PlumbedHygieneContractTests
    {
        private const string Actor = ResidentNeedTests.Person, Service = "contract-hygiene", Supply = "supply";
        private const string Feces = "raw-feces", Odor = "gas:sewage-odor";
        private static readonly EnvironmentStepInputs Air = new(20, 70);

        private static GridWorld Create(bool toiletNeed = false, bool enroll = true)
        {
            const string folder = "Assets/Settings/World/SandboxContent/";
            var catalog = Object.Instantiate(AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>(folder + "WorldCatalog.asset"));
            var routine = Object.Instantiate(AssetDatabase.LoadAssetAtPath<ResidentRoutineSO>(folder + "Daily resident routine.asset"));
            var profile = Object.Instantiate(AssetDatabase.LoadAssetAtPath<ResidentHygieneProfileSO>("Assets/Settings/World/Hygiene/Character hygiene.asset"));
            try
            {
                using (var data = new SerializedObject(profile))
                { data.FindProperty("dailySoil").doubleValue = 0; data.ApplyModifiedPropertiesWithoutUndo(); }
                using (var data = new SerializedObject(routine))
                {
                    ResidentNeedTests.HoldNeedsAtFraction(data);
                    if (toiletNeed) ResidentNeedTests.ConfigureNeed(data, "need:excretion", .1f, 0);
                    data.FindProperty("hygiene").objectReferenceValue = profile;
                    data.FindProperty("workSeconds").floatValue = 120;
                    data.FindProperty("freeSeconds").floatValue = 0;
                    data.FindProperty("maxBreakdownChance").floatValue = 0;
                    data.FindProperty("startingTraitGroups").arraySize = 0;
                    data.ApplyModifiedPropertiesWithoutUndo();
                }
                using (var data = new SerializedObject(catalog))
                { data.FindProperty("residentRoutine").objectReferenceValue = routine; data.ApplyModifiedPropertiesWithoutUndo(); }
                var natural = new NaturalEnvironmentSetup(new LiquidDefinition("water"), Array.Empty<LiquidCellVolume>(),
                    Array.Empty<ResourceSiteDefinition>(), Array.Empty<ResourceSitePlacement>());
                var world = catalog.CreateWorld(24, 4, new CellData(TerrainKind.Ground, CellArea.Interior), naturalEnvironment: natural);
                if (enroll)
                {
                    Assert.That(world.Construction.Workforce.TryAdd(Actor, new CellCoord(1, 0), 4), Is.True);
                    Assert.That(world.Residents.TryEnroll(Actor), Is.True);
                }
                return world;
            }
            finally { Object.DestroyImmediate(profile); Object.DestroyImmediate(routine); Object.DestroyImmediate(catalog); }
        }

        private static void Place(GridWorld world, string id, string definition, int x) =>
            Assert.That(world.Facilities.TryPlaceForSetup(id, definition, new CellCoord(x, 0), 0, out var error), Is.True, error);
        private static FacilitySnapshot Facility(GridWorld world, string id = Service)
        { Assert.That(world.Facilities.TryGetSnapshot(id, out var result), Is.True, id); return result; }
        private static FluidReservoirView Clean(GridWorld world) => Facility(world).Reservoirs.Single(row => row.Key == Supply);
        private static double WasteMass(GridWorld world)
        { var lots = Facility(world).FluidLots; double sum = 0; for (int i = 0; i < lots.Count; i++) sum += lots[i].PollutionMass; return sum; }
        private static int Stock(GridWorld world, string id, string item) => Facility(world, id).Inventory.Count(item);
        private static void Deposit(GridWorld world, string id, string item, int units) =>
            Assert.That(world.Facilities.TryDepositItem(id, item, units), Is.True, id + " / " + item);
        private static void Fill(GridWorld world, int units = 10) =>
            Assert.That(world.Facilities.TryFillReservoir(Service, Supply, "water", units), Is.True);
        private static ResidentSnapshot Resident(GridWorld world)
        { Assert.That(world.Residents.TryRead(Actor, out var result), Is.True); return result; }
        private static HygieneReading Hygiene(GridWorld world)
        { Assert.That(world.Residents.TryReadHygiene(Actor, out var result), Is.True); return result; }
        private static int Uses(GridWorld world) => world.Residents.GetRecentActivity(Actor)
            .Where(row => row.KindId == "journal:facility-use" && row.Description.Contains(Service)).Sum(row => row.Count);
        private static void Tick(GridWorld world, int count)
        { for (int i = 0; i < count; i++) world.Tick(.1, Air); }
        private static void Until(GridWorld world, Func<bool> done, string expected)
        {
            for (int i = 0; i < 1600 && !done(); i++) world.Tick(.1, Air);
            var actor = Resident(world);
            Assert.That(done(), Is.True, expected + $" / {actor.ActivityId}; {actor.SelfCareStatus}; target={actor.TargetId}; use={actor.FacilityUseSeconds}/{actor.FacilityUseDuration}");
        }
        private static void Soil(GridWorld world)
        {
            Assert.That(world.TryApplyCombatHitForSetup(Actor, 421u, .001, out _), Is.True);
            Assert.That(Hygiene(world).Body, Is.EqualTo(BodyCleanliness.Foul));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void MissingSupplyOrFullWaste_LeavesRealShowerUncompletedWithoutRecovery(bool fullWaste)
        {
            var world = Create(); Place(world, Service, "shower", 5); Soil(world);
            Assert.That(world.Facilities.TryFillReservoir(Service, Supply, "water", 1, pollutionMass: 1), Is.False, "Clean-water inlet rejects polluted output.");
            if (fullWaste)
            {
                Fill(world);
                Assert.That(world.Facilities.TryFillFluid(Service, "water", Facility(world).Definition.FluidCapacity), Is.True);
            }
            double soil = Hygiene(world).Soil;
            Tick(world, 300);
            Assert.That(Uses(world), Is.Zero);
            Assert.That(Hygiene(world).Soil, Is.EqualTo(soil).Within(1e-8));
            Assert.That(Clean(world).Units, Is.EqualTo(fullWaste ? 10 : 0));
            Assert.That(Facility(world).FluidUnits, Is.EqualTo(fullWaste ? Facility(world).Definition.FluidCapacity : 0));
            if (fullWaste) Assert.That(world.Facilities.TryDrainFluid(Service, "water", Facility(world).FluidUnits), Is.True);
            else Fill(world);
            Until(world, () => Uses(world) == 1, "The real resident must complete once the missing resource boundary is repaired.");
            Assert.That(Hygiene(world).Body, Is.EqualTo(BodyCleanliness.Fresh));
            Assert.That(Clean(world).Units, Is.EqualTo(5));
            Assert.That(Facility(world).FluidUnits, Is.EqualTo(5));
        }

        [TestCase("washbasin", 1)]
        [TestCase("shower", 5)]
        [TestCase("flush-toilet", 5)]
        public void ActualService_ConservesCleanWaterAndAddsOnlyItsAuthoredWasteMass(string definition, int units)
        {
            var world = Create(toiletNeed: definition != "shower");
            Place(world, Service, definition, 6); Fill(world);
            Assert.That(Facility(world).Definition.Shape.Count,Is.EqualTo(1));
            if (definition == "washbasin") Place(world, "contract-latrine", "toilet", 3);
            if (definition == "shower") Soil(world);
            Until(world, () => Resident(world).UsingFacility && Resident(world).TargetId == Service,
                "The resident must actually start the registered service.");
            Assert.That(Clean(world).Units, Is.EqualTo(10), "Booking and arrival do not spend the completion water.");
            Assert.That(Facility(world).FluidUnits, Is.Zero);
            double pollution = Facility(world).Definition.ServiceResources.PollutionMass;
            Until(world, () => Uses(world) == 1, "The real service must commit its output before granting completion.");
            Assert.That(Clean(world).Units, Is.EqualTo(10 - units));
            Assert.That(Facility(world).FluidUnits, Is.EqualTo(units));
            Assert.That(WasteMass(world), Is.EqualTo(pollution).Within(1e-8));
            Assert.That(world.Liquids.TotalUnits, Is.Zero, "Piped fixtures retain wastewater in their physical output tank.");
            if (definition == "washbasin") Assert.That(Hygiene(world).DirtyHands, Is.False);
            if (definition == "shower") Assert.That(Hygiene(world).Body, Is.EqualTo(BodyCleanliness.Fresh));
            world = ProductionOrderTests.Reload(world); Tick(world, 10);
            Assert.That(Uses(world), Is.EqualTo(1));
            Assert.That(Clean(world).Units + Facility(world).FluidUnits, Is.EqualTo(10));
            Assert.That(WasteMass(world), Is.EqualTo(pollution).Within(1e-8));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void MidUseJsonRestore_WaitsForWaterAndCanCancelWithoutDuplicateConsumption(bool cancel)
        {
            var world = Create(); Place(world, Service, "shower", 5); Fill(world); Soil(world);
            Until(world, () => Resident(world).UsingFacility && Resident(world).FacilityUseSeconds >= 2,
                "The authored shower must have durable partial progress.");
            double progress = Resident(world).FacilityUseSeconds;
            Assert.That(world.Facilities.TryDrainReservoir(Service, Supply, "water", 10), Is.True);
            world = ProductionOrderTests.Reload(world);
            Assert.That(Resident(world).UsingFacility, Is.True);
            Assert.That(Resident(world).FacilityUseSeconds, Is.EqualTo(progress).Within(1e-8));
            Tick(world, 220);
            Assert.That(Uses(world), Is.Zero); Assert.That(Facility(world).FluidUnits, Is.Zero);
            Assert.That(Hygiene(world).Body, Is.EqualTo(BodyCleanliness.Foul));
            if (cancel)
            {
                Assert.That(world.Construction.Workforce.SetPaused(Actor, true), Is.True); Tick(world, 2);
                Assert.That(Resident(world).UsingFacility, Is.False);
                world = ProductionOrderTests.Reload(world);
                Assert.That(Uses(world), Is.Zero); Assert.That(Facility(world).FluidUnits, Is.Zero);
                Assert.That(world.Construction.Workforce.SetPaused(Actor, false), Is.True);
            }
            Fill(world);
            Until(world, () => Uses(world) == 1, "The restored or retried shower must complete exactly once after water returns.");
            world = ProductionOrderTests.Reload(world); Tick(world, 30);
            Assert.That(Clean(world).Units, Is.EqualTo(5)); Assert.That(Facility(world).FluidUnits, Is.EqualTo(5));
            Assert.That(Uses(world), Is.EqualTo(1)); Assert.That(Hygiene(world).Body, Is.EqualTo(BodyCleanliness.Fresh));
        }

        [Test]
        public void Latrine_ExportsAtEightyPercentAndRestoresPhysicalCargoUntilEmpty()
        {
            const string latrine = "contract-latrine", bin = "contract-bin";
            var world = Create(); Place(world, latrine, "toilet", 3); Place(world, bin, "sealed-waste-bin", 17);
            Assert.That(world.Residents.TrySetWorkPriority(Actor, ResidentWorkKinds.Hauling, 1), Is.True);
            Deposit(world, latrine, Feces, 15); Tick(world, 100);
            Assert.That(Stock(world, latrine, Feces), Is.EqualTo(15)); Assert.That(Stock(world, bin, Feces), Is.Zero);
            Deposit(world, latrine, Feces, 1);
            Until(world, () => world.Construction.Workforce.TryReadWorker(Actor, out var worker) &&
                worker.Stage == ConstructionWorkerStage.ToRestockDestination && worker.Bag.Count(Feces) > 0,
                "Reaching sixteen physical units must trigger actual hauling.");
            Assert.That(world.Construction.Workforce.TryReadWorker(Actor, out var carrying), Is.True);
            int cargo = carrying.Bag.Count(Feces);
            Assert.That(Stock(world, latrine, Feces) + Stock(world, bin, Feces) + cargo, Is.EqualTo(16));
            world = ProductionOrderTests.Reload(world);
            Assert.That(world.Construction.Workforce.TryReadWorker(Actor, out var restored), Is.True);
            Assert.That(restored.Bag.Count(Feces), Is.EqualTo(cargo));
            Until(world, () => Stock(world, latrine, Feces) == 0 && Stock(world, bin, Feces) == 16,
                "An export already started must continue below the trigger threshold until the latrine is physically empty.");
            Assert.That(world.Construction.Workforce.TryReadWorker(Actor, out var delivered), Is.True);
            Assert.That(delivered.Bag.Count(Feces), Is.Zero);
            world = ProductionOrderTests.Reload(world); Tick(world, 10);
            Assert.That(Stock(world, latrine, Feces), Is.Zero); Assert.That(Stock(world, bin, Feces), Is.EqualTo(16));
        }

        [TestCase(false)] [TestCase(true)]
        public void InvalidServiceAssembly_RejectsMixedOutputsAndForeignTankReferences(bool foreignTank)
        {
            var original=AssetDatabase.LoadAssetAtPath<FacilityBlueprintSO>("Assets/Settings/World/Hygiene/Shower.asset");
            var facility=Object.Instantiate(original);
            var catalog=Object.Instantiate(AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>("Assets/Settings/World/SandboxContent/WorldCatalog.asset"));
            FacilityServiceResourcesSO service=null;
            try {
                using(var edit=new SerializedObject(facility)) {
                    var features=edit.FindProperty("features");
                    for(int i=0;i<features.arraySize;i++) if(features.GetArrayElementAtIndex(i).objectReferenceValue is FacilityServiceResourcesSO source) {
                        service=Object.Instantiate(source);features.GetArrayElementAtIndex(i).objectReferenceValue=service;
                    }
                    edit.ApplyModifiedPropertiesWithoutUndo();
                }
                Assert.That(service,Is.Not.Null);
                using(var edit=new SerializedObject(service)) {
                    if(foreignTank) edit.FindProperty("inputTank").objectReferenceValue=AssetDatabase.LoadAssetAtPath<FacilityReservoirSO>("Assets/Settings/World/PlumbedHygiene/washbasin supply.asset");
                    else edit.FindProperty("product").objectReferenceValue=AssetDatabase.LoadAssetAtPath<WorldItemSO>("Assets/Settings/World/PlumbedHygiene/Raw feces.asset");
                    edit.ApplyModifiedPropertiesWithoutUndo();
                }
                using(var edit=new SerializedObject(catalog)) {
                    var facilities=edit.FindProperty("facilities");
                    for(int i=0;i<facilities.arraySize;i++)if(facilities.GetArrayElementAtIndex(i).objectReferenceValue==original) facilities.GetArrayElementAtIndex(i).objectReferenceValue=facility;
                    edit.ApplyModifiedPropertiesWithoutUndo();
                }
                var error=Assert.Throws<ArgumentException>(()=>catalog.CreateWorld(24,4,new CellData(TerrainKind.Ground,CellArea.Interior)));
                Assert.That(error.Message,Does.Contain(foreignTank?"Service reservoir does not belong":"Select either fluid exchange"));
            }
            finally {if(service)Object.DestroyImmediate(service);Object.DestroyImmediate(facility);Object.DestroyImmediate(catalog);}
        }

        [Test]
        public void InvalidExportLatchRestore_RejectsWithoutChangingOriginalStock()
        {
            var world=Create(enroll:false); Place(world,Service,"toilet",5); Deposit(world,Service,Feces,16);
            var save=GridWorldPersistence.CaptureForSceneReload(world);
            var row=save.industry.facilities.Single(f=>f.id==Service); Assert.That(row.exportingStock,Is.True);
            row.exportingStock=false;
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(save,world,out _,out var reason),Is.False);
            Assert.That(reason,Is.Not.Null.And.Not.Empty); Assert.That(Stock(world,Service,Feces),Is.EqualTo(16));
            Assert.That(GridWorldPersistence.CaptureForSceneReload(world).industry.facilities.Single(f=>f.id==Service).exportingStock,Is.True);
            world=ProductionOrderTests.Reload(world);Assert.That(Stock(world,Service,Feces),Is.EqualTo(16));
        }

        [Test]
        public void OpenStockpileEmitsAtWorkBoundaryAndPreservesQuantityAfterReload()
        {
            var world = Create(enroll: false);
            var cell = new CellCoord(8, 0);
            Assert.That(world.Construction.TryAddSupply("open-waste", cell, 20, out var error), Is.True, error);
            Assert.That(world.Construction.TryDepositSupply("open-waste", Feces, 10), Is.True);
            for (int i = 0; i < 9; i++) world.Tick(.01, Air);
            Assert.That(((ILiquidPollutionQuery)world.Liquids).PollutionMassAt(cell), Is.Zero);
            world.Tick(.01, Air);
            Assert.That(((ILiquidPollutionQuery)world.Liquids).PollutionMassAt(cell), Is.EqualTo(.005).Within(1e-9));
            world = ProductionOrderTests.Reload(world);
            world.Tick(.1, Air);
            Assert.That(((ILiquidPollutionQuery)world.Liquids).PollutionMassAt(cell), Is.EqualTo(.01).Within(.001));
            Assert.That(world.Construction.SupplySnapshots.Single(x => x.Id == "open-waste").Inventory.Count(Feces), Is.EqualTo(10));
            Assert.That(world.Construction.TryWithdrawSupply("open-waste", Feces, 10), Is.True);
            double before = ((ILiquidPollutionQuery)world.Liquids).PollutionMassAt(cell);
            world.Tick(.1, Air);
            Assert.That(((ILiquidPollutionQuery)world.Liquids).PollutionMassAt(cell), Is.EqualTo(before).Within(1e-9));
        }

        [Test]
        public void MovingWasteMidIntervalKeepsExposureAtBothActualLocations()
        {
            var world = Create(enroll: false);
            var from = new CellCoord(7, 0); var to = new CellCoord(11, 0);
            Assert.That(world.Construction.TryAddSupply("from-waste", from, 20, out var error), Is.True, error);
            Assert.That(world.Construction.TryAddSupply("to-waste", to, 20, out error), Is.True, error);
            Assert.That(world.Construction.TryDepositSupply("from-waste", Feces, 10), Is.True);
            world.Tick(.04, Air);
            Assert.That(world.Construction.TryWithdrawSupply("from-waste", Feces, 10), Is.True);
            Assert.That(world.Construction.TryDepositSupply("to-waste", Feces, 10), Is.True);
            world.Tick(.06, Air);
            var pollution = (ILiquidPollutionQuery)world.Liquids;
            Assert.That(pollution.PollutionMassAt(from), Is.EqualTo(.002).Within(1e-9));
            Assert.That(pollution.PollutionMassAt(to), Is.EqualTo(.003).Within(1e-9));
        }

        [Test]
        public void SealedStorage_ContainsActualFecesGasAndTerrainPollutionAcrossReload()
        {
            var open = Create(enroll: false); var sealedWorld = Create(enroll: false);
            Place(open, Service, "warehouse", 8); Place(sealedWorld, Service, "sealed-waste-bin", 8);
            Deposit(open, Service, Feces, 10); Deposit(sealedWorld, Service, Feces, 10);
            Assert.That(Facility(sealedWorld).Definition.StockExposureFactor, Is.Zero);
            Tick(open, 10); Tick(sealedWorld, 10);
            double TotalGas(GridWorld world)
            {
                double total = 0;
                for (int y = 0; y < world.Grid.Height; y++) for (int x = 0; x < world.Grid.Width; x++)
                { Assert.That(world.Environment.Query.TryGetValue(Odor, new CellCoord(x, y), out float value), Is.True); total += value; }
                return total;
            }
            Assert.That(TotalGas(open), Is.GreaterThan(0)); Assert.That(TotalGas(sealedWorld), Is.Zero);
            Assert.That(((ILiquidPollutionQuery)open.Liquids).PollutionMassAt(new CellCoord(8, 0)), Is.EqualTo(.05).Within(1e-8));
            Assert.That(((ILiquidPollutionQuery)sealedWorld.Liquids).PollutionMassAt(new CellCoord(8, 0)), Is.Zero);
            Assert.That(open.RejectedStockExposureSources, Is.Zero); Assert.That(sealedWorld.RejectedStockExposureSources, Is.Zero);
            sealedWorld = ProductionOrderTests.Reload(sealedWorld); Tick(sealedWorld, 10);
            Assert.That(TotalGas(sealedWorld), Is.Zero); Assert.That(Stock(sealedWorld, Service, Feces), Is.EqualTo(10));
            Assert.That(((ILiquidPollutionQuery)sealedWorld.Liquids).PollutionMassAt(new CellCoord(8, 0)), Is.Zero);
        }

        [Test]
        public void ExistingPipes_KeepSupplyAndSewageSeparateAndResumeAfterBlockedDrainRestore()
        {
            var world = Create(enroll: false);
            Place(world, Service, "shower", 5); Place(world, "clean-source", "source-tank", 3);
            Place(world, "inlet", "pipe", 4); Place(world, "outlet", "pipe", 6); Place(world, "waste-sink", "tank", 7);
            Assert.That(world.Facilities.TryFillFluid("clean-source", "water", 10), Is.True);
            Tick(world, 50); Assert.That(Clean(world).Units, Is.EqualTo(10)); Assert.That(Facility(world).FluidUnits, Is.Zero);
            Assert.That(world.Facilities.TryFillFluid(Service, "water", 20), Is.True);
            Assert.That(world.Facilities.TryFillFluid("outlet", "water", 8), Is.True);
            Assert.That(world.Facilities.TryFillFluid("waste-sink", "water", 1024), Is.True);
            Tick(world, 50); Assert.That(Facility(world).FluidUnits, Is.EqualTo(20));
            world = ProductionOrderTests.Reload(world);
            Assert.That(Clean(world).Units, Is.EqualTo(10)); Assert.That(Facility(world).FluidUnits, Is.EqualTo(20));
            Assert.That(world.Facilities.TryDrainFluid("waste-sink", "water", 1024), Is.True);
            Tick(world, 50);
            Assert.That(Facility(world).FluidUnits, Is.Zero); Assert.That(Clean(world).Units, Is.EqualTo(10));
            Assert.That(Facility(world,"waste-sink").FluidUnits + Facility(world,"outlet").FluidUnits, Is.EqualTo(28));
        }

        [TestCase("raw-feces", "compost-from-feces")]
        [TestCase("sewage-sludge", "compost-from-sludge")]
        public void CompostProduction_ReservesRealInputsAndRestoresCompletionOrCancellation(string input, string recipe)
        {
            const string bin = "contract-compost";
            var world = Create(); Place(world, bin, "compost-bin", 7);
            var option = Facility(world, bin).Definition.ProductionOptions.Single(row => row.Key == recipe);
            Assert.That(option.UnitsPerBatch, Is.EqualTo(2)); Assert.That(option.Product, Is.EqualTo("compost"));
            Assert.That(option.Seconds, Is.EqualTo(60));
            Place(world,"contract-compost-materials","sealed-waste-bin",17);
            Deposit(world,"contract-compost-materials",input,4); Deposit(world,bin,"wood",1);
            Assert.That(world.Residents.TrySetWorkPriority(Actor,ResidentWorkKinds.Hauling,1),Is.True);
            Assert.That(world.Residents.TrySetWorkPriority(Actor, ResidentWorkKinds.Production, 1), Is.True);
            Assert.That(world.Facilities.TryQueueProduction(bin, recipe, 2), Is.True);
            Until(world, () => Facility(world, bin).Progress > .1, "An actual resident must advance the authored compost recipe.");
            Assert.That(Stock(world, bin, input), Is.EqualTo(4)); Assert.That(Stock(world, bin, "wood"), Is.EqualTo(1));
            Assert.That(Facility(world, bin).Inventory.Available(input), Is.Zero);
            Assert.That(Facility(world, bin).Inventory.Available("wood"), Is.Zero);
            Assert.That(Stock(world, bin, "compost"), Is.Zero);
            world = ProductionOrderTests.Reload(world);
            var cancelled = ProductionOrderTests.Reload(world);
            Assert.That(cancelled.Facilities.TryCancelProduction(bin), Is.True);
            Assert.That(cancelled.Facilities.TryCancelProduction(bin), Is.False);
            Assert.That(Facility(cancelled, bin).Inventory.Available(input), Is.EqualTo(4));
            Assert.That(Facility(cancelled, bin).Inventory.Available("wood"), Is.EqualTo(1));
            Assert.That(Stock(cancelled, bin, "compost"), Is.Zero);
            Until(world, () => Stock(world, bin, "compost") == 2, "The restored physical workpiece must produce its single batch.");
            Assert.That(Stock(world, bin, input), Is.Zero); Assert.That(Stock(world, bin, "wood"), Is.Zero);
            world = ProductionOrderTests.Reload(world); Tick(world, 10);
            Assert.That(Stock(world, bin, "compost"), Is.EqualTo(2));
            Assert.That(world.Facilities.ReadProductionQueue(bin), Is.Empty);
        }
    }
}
