using System.Linq;
using DungeonStory.World.Construction;
using DungeonStory.World.Content;
using DungeonStory.World.Environment;
using DungeonStory.World.Inventory;
using DungeonStory.World.Persistence;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEditor;

namespace DungeonStory.Tests.WorldContracts
{
    public static class MedicalOperationTests
    {
        private const string Doctor = "medical-doctor", Patient = "medical-patient", Store = "medical-stock";
        private const string Hand = "hand:left", Repair = "surgery:wound-repair", Replace = "surgery:fit-work-hand",
            Augment = "surgery:fit-grip-assist", Implant = "item:work-hand", Assist = "item:grip-assist";
        private static readonly EnvironmentStepInputs Ambient = new(20, 70);
        private static CellCoord At(int x) => new(x, 0);

        public static void Verify()
        {
            ProcedureConsumesItsExactMaterialReservationOnce();
            DirectCareWaitsForCleanHandsAndHonorsTheOriginalRequest();
            RequestedPreparationAdvancesOnlyOnSuccess(false, false);
            RequestedPreparationAdvancesOnlyOnSuccess(true, false);
            RequestedPreparationAdvancesOnlyOnSuccess(false, true);
            BedsideImplantReservesOnePhysicalComponentAcrossReload();
            NewTraumaAndCancellationReleaseBothParticipantsAndStock();
            FailedCompletedAttemptConsumesOnlyItsOwnComponent();
            CaptiveReceivesCareAndKeepsTheOperationRecord();
            RescueRestoresInTransitAndAtBedThenReleasesSeatOnRecovery();
            FieldResponderFetchesDressingFromWarehouse(false);
            FieldResponderFetchesDressingFromWarehouse(true);
            foreach (WardScenario scenario in System.Enum.GetValues(typeof(WardScenario)))
                BedsideIntakeFollowsThePatientAndPhysicalStock(scenario);
            NearbyBedsShareARealPickupAndReduceWalking();
            DischargedStopKeepsItsWaterAndDoesNotCancelOtherCare();
            DistantBedsUseSeparateTrips();
            AnotherCaregiverCannotClaimAnAssignedBed();
            MixedBedsideSuppliesRespectCombinedWeight();
            AStockPortersReservedFoodStaysWithThePorter();
            NearbyHaulPriorityTests.Verify();
        }

        [Test]
        public static void ProcedureConsumesItsExactMaterialReservationOnce()
        {
            var stock = new StockInventory(4);
            Assert.That(stock.TryAdd(Implant, 2), Is.True);
            Assert.That(stock.TryReserve(Doctor, Implant, 1, out var claim), Is.True);
            int applied = 0;
            bool Apply() { applied++; return true; }
            Assert.That(claim.TryConsumeIf(Patient, Implant, 1, Apply), Is.False);
            Assert.That(claim.TryConsumeIf(Doctor, Assist, 1, Apply), Is.False);
            Assert.That(claim.TryConsumeIf(Doctor, Implant, 2, Apply), Is.False);
            Assert.That(applied, Is.Zero);
            Assert.That(stock.Available(Implant), Is.EqualTo(1));
            Assert.That(claim.TryConsumeIf(Doctor, Implant, 1, Apply), Is.True);
            Assert.That(claim.TryConsumeIf(Doctor, Implant, 1, Apply), Is.False);
            Assert.That(applied, Is.EqualTo(1));
            Assert.That(stock.Count(Implant), Is.EqualTo(1));
        }

        private enum WardRoute { Nearby, Discharge, Distant, CompetingCaregiver }

        private const string HeavyWater = "ward-test:water", LightFood = "ward-test:ration";
        private const int WaterGrams = 1650, FoodGrams = 750;

        [Test]
        public static void MixedBedsideSuppliesRespectCombinedWeight()
        {
            var separate = RunMixedDeliveries(2, false);
            var bundled = RunMixedDeliveries(3, false);
            Assert.That(separate.trips, Is.EqualTo(2));
            Assert.That(bundled.trips, Is.EqualTo(1));
            Assert.That(bundled.walked, Is.LessThan(separate.walked));
            UnityEngine.Debug.Log($"WARD_MIXED_HAUL waterGrams={WaterGrams} foodGrams={FoodGrams} singleLimitGrams=2000 bundledLimitGrams=3000 singleTrips={separate.trips} bundledTrips={bundled.trips} singleCells={separate.walked} bundledCells={bundled.walked} singlePeakGrams={separate.peak} bundledPeakGrams={bundled.peak}");
        }

        [Test]
        public static void AStockPortersReservedFoodStaysWithThePorter() => RunMixedDeliveries(3, true);

        private static (int trips, int walked, int peak) RunMixedDeliveries(int capacityKg, bool reservedFood)
        {
            const int sourceX = 3;
            const string diner = "ward-diner", porter = "ward-store-porter", shelf = "ward-restock";
            var world = WeightedWardWorld();
            Assert.That(world.Construction.Workforce.TryAdd(Doctor, At(13), capacityKg), Is.True);
            Assert.That(world.Residents.TryEnroll(Doctor), Is.True);
            AdmitLongStay(Patient, 14);
            AdmitLongStay(diner, 16);
            Until(() => InBed(Patient) && InBed(diner), "Both patients must be admitted before opening the stockpile.");
            Assert.That(world.Facilities.TryPlaceForSetup(Store, "warehouse", At(sourceX), 0, out var error), Is.True, error);
            Assert.That(world.Facilities.TryDepositItem(Store, LightFood, 1), Is.True);
            if (reservedFood)
            {
                Assert.That(world.Construction.Workforce.SetPaused(Doctor, true), Is.True);
                Assert.That(world.Facilities.TryPlaceForSetup(shelf, "shop-shelf", At(51), 0, out error), Is.True, error);
                Assert.That(world.Facilities.TryConfigureShelf(shelf, LightFood, 1, out error), Is.True, error);
                Assert.That(world.Construction.Workforce.TryAdd(porter, At(54), 2), Is.True);
                Until(() => Worker(porter).Stage == ConstructionWorkerStage.ToRestockSupply,
                    "The other worker must claim food at the same warehouse before nursing starts.");
                Assert.That(Stock(world, LightFood), Is.EqualTo(1));
                Assert.That(world.Construction.TryWithdrawSupply(Store, LightFood, 1), Is.False);
                Assert.That(world.Residents.TryEnroll(porter), Is.True);
                Assert.That(world.Construction.Workforce.SetPaused(Doctor, false), Is.True);
            }
            var save = GridWorldPersistence.CaptureForSceneReload(world);
            foreach (var actor in save.residents.actors)
            {
                actor.needs.Single(n => n.id == ResidentNeedTests.Hunger).value = actor.id == diner ? .12 : 1;
                actor.needs.Single(n => n.id == ResidentNeedTests.Thirst).value = actor.id == Patient ? .01 : 1;
            }
            world = Reload(world, save);
            Assert.That(world.Facilities.TryDepositItem(Store, HeavyWater, 1), Is.True);
            int trips = 0, walked = 0, peak = 0, previousUnits = 0, previousX = Worker(Doctor).Cell.X;
            bool resumed = false, porterCollected = false;
            for (int i = 0; i < 3000; i++)
            {
                world.Tick(.1, Ambient);
                var helper = Worker(Doctor);
                int water = helper.Bag.Count(HeavyWater), food = helper.Bag.Count(LightFood);
                int mass = water * WaterGrams + food * FoodGrams;
                peak = System.Math.Max(peak, mass);
                walked += System.Math.Abs(helper.Cell.X - previousX);
                previousX = helper.Cell.X;
                Assert.That(mass, Is.LessThanOrEqualTo(capacityKg * 1000));
                if (water + food > previousUnits)
                {
                    trips++;
                    Assert.That(helper.Cell.X, Is.InRange(sourceX - 1, sourceX + 1));
                    if (!resumed)
                    {
                        Assert.That(water, Is.EqualTo(1), "Water is the most urgent primary stop.");
                        Assert.That(food, Is.EqualTo(capacityKg == 3 && !reservedFood ? 1 : 0));
                        Assert.That(helper.Bag.CanAdd(HeavyWater, 1), Is.False);
                        world = Reload(world);
                        Assert.That(Worker(Doctor).Bag.Count(HeavyWater), Is.EqualTo(water));
                        Assert.That(Worker(Doctor).Bag.Count(LightFood), Is.EqualTo(food));
                        if (reservedFood)
                        {
                            Assert.That(Worker(Doctor).Bag.CanAdd(LightFood, 1), Is.True, "There is room for the porter's reserved food.");
                            Assert.That(Stock(world, LightFood), Is.EqualTo(1));
                            Assert.That(world.Construction.TryWithdrawSupply(Store, LightFood, 1), Is.False);
                        }
                        resumed = true;
                    }
                }
                previousUnits = water + food;
                if (reservedFood && Worker(porter).Bag.Count(LightFood) == 1) porterCollected = true;
                if (Count(Patient, "journal:drink") == 1 && (reservedFood ? porterCollected : Count(diner, "journal:meal") == 1)) break;
            }
            Assert.That(resumed, Is.True);
            Assert.That(Count(Patient, "journal:drink"), Is.EqualTo(1));
            Assert.That(Count(Patient, "journal:meal"), Is.Zero);
            Assert.That(Count(diner, "journal:drink"), Is.Zero);
            Assert.That(Count(diner, "journal:meal"), Is.EqualTo(reservedFood ? 0 : 1));
            Assert.That(world.Residents.TryRead(diner, out var recipient) && recipient.Meals == (reservedFood ? 0 : 1), Is.True);
            Assert.That(ResidentNeedTests.Read(world, Patient, ResidentNeedTests.Thirst), Is.GreaterThan(.2));
            if (reservedFood)
            {
                Assert.That(porterCollected, Is.True, "The worker who booked the food must physically receive it.");
                Assert.That(ResidentNeedTests.Read(world, diner, ResidentNeedTests.Hunger), Is.LessThanOrEqualTo(.12 + 1e-6));
            }
            else Assert.That(ResidentNeedTests.Read(world, diner, ResidentNeedTests.Hunger), Is.GreaterThan(.2));
            Assert.That(Stock(world, HeavyWater) + Stock(world, LightFood), Is.Zero);
            return (trips, walked, peak);

            int Count(string id, string kind) => world.Residents.GetRecentActivity(id).Where(e => e.KindId == kind).Sum(e => e.Count);
            bool InBed(string id) => world.Medicine.TryReadRescue(id, out var row) && row.Phase == RescuePhase.InBed;
            ConstructionWorkerSnapshot Worker(string id)
            {
                Assert.That(world.Construction.Workforce.TryReadWorker(id, out var result), Is.True, id);
                return result;
            }
            void Until(System.Func<bool> condition, string message)
            {
                for (int i = 0; i < 2000 && !condition(); i++) world.Tick(.1, Ambient);
                Assert.That(condition(), Is.True, message);
            }
            void AdmitLongStay(string id, int x)
            {
                PlaceDeliveryBed(world, id, x);
                Assert.That(world.Construction.Workforce.TryAdd(id, At(x), 2), Is.True);
                Assert.That(world.Residents.TryEnroll(id), Is.True);
                foreach (string leg in new[] { "leg:left", "leg:right" })
                {
                    Assert.That(world.Bodies.TryInjure(id, leg, 100), Is.True);
                    Assert.That(world.Bodies.TrySever(id, leg), Is.True);
                }
            }
        }

        private static void PlaceDeliveryBed(GridWorld world, string patient, int patientX)
        {
            // A quarter turn puts the 3x2 bed's patient cell at its lower right, two steps from the next bed.
            Assert.That(world.Facilities.TryPlaceForSetup("bed-" + patient, "medical-bed", At(patientX - 1), 1,
                out var reason), Is.True, reason);
        }

        private static GridWorld WeightedWardWorld()
        {
            const string folder = "Assets/Settings/World/SandboxContent/";
            var catalog = UnityEngine.Object.Instantiate(AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>(folder + "WorldCatalog.asset"));
            var water = UnityEngine.Object.Instantiate(AssetDatabase.LoadAssetAtPath<WorldItemSO>(folder + "Drinking water.asset"));
            var food = UnityEngine.Object.Instantiate(AssetDatabase.LoadAssetAtPath<WorldItemSO>(folder + "Ration plate.asset"));
            try
            {
                using var settings = new SerializedObject(catalog);
                var items = settings.FindProperty("items");
                Add(water, HeavyWater, WaterGrams);
                Add(food, LightFood, FoodGrams);
                settings.ApplyModifiedPropertiesWithoutUndo();
                return catalog.CreateWorld(60, 3, new CellData(TerrainKind.Ground, CellArea.Interior));

                void Add(WorldItemSO item, string id, int grams)
                {
                    using var data = new SerializedObject(item);
                    data.FindProperty("id").stringValue = id;
                    data.FindProperty("unitMassGrams").intValue = grams;
                    data.ApplyModifiedPropertiesWithoutUndo();
                    int index = items.arraySize++;
                    items.GetArrayElementAtIndex(index).objectReferenceValue = item;
                }
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(food);
                UnityEngine.Object.DestroyImmediate(water);
                UnityEngine.Object.DestroyImmediate(catalog);
            }
        }

        [Test]
        public static void NearbyBedsShareARealPickupAndReduceWalking()
        {
            var single = RunWardRoute(1, WardRoute.Nearby);
            var bundled = RunWardRoute(2, WardRoute.Nearby);
            Assert.That(single.trips, Is.EqualTo(2));
            Assert.That(bundled.trips, Is.EqualTo(1));
            Assert.That(bundled.walked, Is.LessThan(single.walked));
            UnityEngine.Debug.Log($"WARD_HAUL_RESULT patients=2 served=2 singleTrips={single.trips} bundledTrips={bundled.trips} singleCells={single.walked} bundledCells={bundled.walked}");
        }

        [Test]
        public static void DischargedStopKeepsItsWaterAndDoesNotCancelOtherCare() => RunWardRoute(2, WardRoute.Discharge);

        [Test]
        public static void DistantBedsUseSeparateTrips() => Assert.That(RunWardRoute(2, WardRoute.Distant).trips, Is.EqualTo(2));

        [Test]
        public static void AnotherCaregiverCannotClaimAnAssignedBed() => RunWardRoute(2, WardRoute.CompetingCaregiver);

        private static (int trips, int walked) RunWardRoute(int capacity, WardRoute route)
        {
            const string water = "drinking-water", second = "ward-patient-two", backup = "ward-backup";
            const int supplyX = 3, firstX = 14;
            int secondX = route == WardRoute.Distant ? 5 : 16;
            var catalog = AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>("Assets/Settings/World/SandboxContent/WorldCatalog.asset");
            var world = catalog.CreateWorld(20, 3, new CellData(TerrainKind.Ground, CellArea.Interior));
            Assert.That(world.Construction.Workforce.TryAdd(Doctor, At(firstX - 1), capacity), Is.True);
            Assert.That(world.Residents.TryEnroll(Doctor), Is.True);
            Admit(Patient, firstX);
            Admit(second, secondX);
            Assert.That(world.Construction.TryAddSupply(Store, At(supplyX), 8, out var reason), Is.True, reason);
            for (int i = 0; i < 2000 && (!InBed(Patient) || !InBed(second)); i++) world.Tick(.1, Ambient);
            Assert.That(InBed(Patient) && InBed(second), Is.True);
            var save = GridWorldPersistence.CaptureForSceneReload(world);
            foreach (var actor in save.residents.actors)
                actor.needs.Single(n => n.id == ResidentNeedTests.Thirst).value = actor.id == Doctor ? 1 : actor.id == Patient ? .01 : .12;
            world = Reload(world, save);
            Assert.That(Worker(Doctor).Bag.FreeUnitsFor(water), Is.EqualTo(capacity));
            bool twoHelpers = route == WardRoute.CompetingCaregiver;
            if (twoHelpers)
            {
                Assert.That(world.Construction.Workforce.TryAdd(backup, At(secondX + 1), capacity), Is.True);
                Assert.That(world.Residents.TryEnroll(backup), Is.True);
            }
            int supplied = twoHelpers ? 3 : 2;
            Assert.That(world.Construction.TryDepositSupply(Store, water, supplied), Is.True);
            int previousUnits = 0, previousX = Worker(Doctor).Cell.X, trips = 0, walked = 0;
            bool restored = false;
            bool separateClaimsObserved = false, discharged = false;
            for (int tick = 0; tick < 2500; tick++)
            {
                world.Tick(.1, Ambient);
                var worker = Worker(Doctor);
                int units = worker.Bag.Count(water);
                walked += System.Math.Abs(worker.Cell.X - previousX);
                previousX = worker.Cell.X;
                if (units > previousUnits)
                {
                    trips++;
                    Assert.That(worker.Cell.X, Is.InRange(supplyX - 1, supplyX + 1), "A pickup must take place at the stockpile.");
                }
                previousUnits = units;
                if (!restored && units > 0)
                {
                    Assert.That(units, Is.EqualTo(route == WardRoute.Distant || twoHelpers ? 1 : capacity));
                    var transit = GridWorldPersistence.CaptureForSceneReload(world);
                    if (route == WardRoute.Nearby && capacity == 2)
                    {
                        var legacy = GridWorldPersistence.CaptureForSceneReload(world);
                        var oldRoute = legacy.medical.wardDeliveries.Single();
                        Assert.That(oldRoute.stops.Length, Is.EqualTo(2));
                        Assert.That(oldRoute.stops.All(s => s.item == water), Is.True);
                        oldRoute.item = water;
                        oldRoute.patients = oldRoute.stops.Select(s => s.patient).ToArray();
                        oldRoute.stops = null;
                        legacy.version = 36;
                        Assert.That(GridWorldPersistence.TryRestoreForSceneReload(legacy, world, out var refused, out var failure), Is.False);
                        Assert.That(refused, Is.Null);
                        Assert.That(failure, Does.Contain("version"));
                        Assert.That(Worker(Doctor).Bag.Count(water), Is.EqualTo(units));

                        Assert.That(transit.version, Is.EqualTo(GridWorldPersistence.CurrentVersion));
                        transit = UnityEngine.JsonUtility.FromJson<GridWorldSaveData>(UnityEngine.JsonUtility.ToJson(transit));
                        var stops = transit.medical.wardDeliveries.Single().stops;
                        Assert.That(stops.Select(s => s.patient), Is.EquivalentTo(new[] { Patient, second }));
                        Assert.That(stops.All(s => s.item == water), Is.True);
                    }
                    world = Reload(world, transit);
                    Assert.That(Worker(Doctor).Bag.Count(water), Is.EqualTo(units));
                    restored = true;
                    if (route == WardRoute.Discharge)
                    {
                        Assert.That(world.Bodies.TryTreat(second, "leg:left", 100), Is.True);
                        Assert.That(world.Bodies.TryTreat(second, "leg:right", 100), Is.True);
                    }
                }
                if (twoHelpers)
                {
                    // Both already have an assignment and space for a spare glass at the same source.
                    Assert.That(Worker(backup).Bag.Count(water), Is.LessThanOrEqualTo(1));
                    Assert.That(units, Is.LessThanOrEqualTo(1));
                    if (world.Medicine.TryReadRescue(Patient, out var first) && world.Medicine.TryReadRescue(second, out var other) &&
                        first.RescuerId != null && other.RescuerId != null && first.RescuerId != other.RescuerId)
                        separateClaimsObserved = true;
                }
                if (route == WardRoute.Discharge && !world.Medicine.TryReadRescue(second, out _)) discharged = true;
                if (Drinks(Patient) == 1 && (discharged || Drinks(second) == 1)) break;
            }
            Assert.That(restored, Is.True, "A real stock pickup must precede the save.");
            Assert.That(Drinks(Patient), Is.EqualTo(1));
            Assert.That(Drinks(second), Is.EqualTo(route == WardRoute.Discharge ? 0 : 1));
            Assert.That(discharged, Is.EqualTo(route == WardRoute.Discharge));
            if (twoHelpers)
            {
                Assert.That(separateClaimsObserved, Is.True);
                Assert.That(world.Construction.TryWithdrawSupply(Store, water, 1), Is.True, "The spare was never reserved.");
                supplied--;
            }
            Assert.That(ResidentNeedTests.Read(world, Patient, ResidentNeedTests.Thirst), Is.GreaterThan(.2));
            int remaining = world.Construction.SupplySnapshots.Sum(s => s.Inventory.Count(water)) +
                world.Construction.Workforce.WorkerSnapshots.Sum(w => w.Bag.Count(water)) +
                world.Construction.Ground.PileSnapshots.Sum(p => p.Inventory.Count(water));
            Assert.That(remaining + Drinks(Patient) + Drinks(second), Is.EqualTo(supplied));
            if (discharged)
            {
                int available = world.Construction.SupplySnapshots.Sum(s => s.Inventory.Available(water)) +
                    world.Construction.Workforce.WorkerSnapshots.Sum(w => w.Bag.Available(water)) +
                    world.Construction.Ground.PileSnapshots.Sum(p => p.Inventory.Available(water));
                Assert.That(available, Is.EqualTo(1), "The discharged patient's unused serving must be free.");
            }
            return (trips, walked);

            void Admit(string id, int x)
            {
                PlaceDeliveryBed(world, id, x);
                Assert.That(world.Construction.Workforce.TryAdd(id, At(x), 2), Is.True);
                Assert.That(world.Residents.TryEnroll(id), Is.True);
                foreach (var leg in new[] { "leg:left", "leg:right" })
                {
                    Assert.That(world.Bodies.TryInjure(id, leg, 100), Is.True);
                    // Keep long-stay patients conscious and in bed during both measured routes.
                    if (route != WardRoute.Discharge || id != second) Assert.That(world.Bodies.TrySever(id, leg), Is.True);
                }
            }
            bool InBed(string id) => world.Medicine.TryReadRescue(id, out var row) && row.Phase == RescuePhase.InBed;
            int Drinks(string id) => world.Residents.GetRecentActivity(id).Where(e => e.KindId == "journal:drink").Sum(e => e.Count);
            ConstructionWorkerSnapshot Worker(string id)
            {
                Assert.That(world.Construction.Workforce.TryReadWorker(id, out var worker), Is.True, id);
                return worker;
            }
        }

        public enum WardScenario { Priority, Unconscious, DischargeBeforePickup, DischargeWithWater, Meal }

        [TestCase(WardScenario.Priority)]
        [TestCase(WardScenario.Unconscious)]
        [TestCase(WardScenario.DischargeBeforePickup)]
        [TestCase(WardScenario.DischargeWithWater)]
        [TestCase(WardScenario.Meal)]
        public static void BedsideIntakeFollowsThePatientAndPhysicalStock(WardScenario scenario)
        {
            // The patient under greater need pressure sorts last by ID.
            const string urgent = "ward-second-patient";
            bool meal = scenario == WardScenario.Meal;
            string item = meal ? "ration-plate" : "drinking-water";
            string need = meal ? ResidentNeedTests.Hunger : ResidentNeedTests.Thirst;
            string journalEvent = meal ? "journal:meal" : "journal:drink";
            bool cannotDrink = scenario == WardScenario.Unconscious;
            bool interrupted = scenario == WardScenario.DischargeBeforePickup || scenario == WardScenario.DischargeWithWater;
            string recipient = cannotDrink ? Patient : urgent;
            string waiting = cannotDrink ? urgent : Patient;
            var world = World(16, height: 3);
            Assert.That(world.Construction.Workforce.TryAdd(urgent, At(6), 4), Is.True);
            foreach (var id in new[] { Doctor, Patient, urgent }) Assert.That(world.Residents.TryEnroll(id), Is.True, id);
            Assert.That(world.Facilities.TryPlaceForSetup("ward-one", "medical-bed", At(9), 0, out string error), Is.True, error);
            Assert.That(world.Facilities.TryPlaceForSetup("ward-two", "medical-bed", At(12), 0, out error), Is.True, error);
            foreach (var id in new[] { Patient, urgent })
            {
                Assert.That(world.Bodies.TryInjure(id, "leg:left", 100), Is.True);
                Assert.That(world.Bodies.TryInjure(id, "leg:right", 100), Is.True);
            }
            Until(() => InBed(Patient) && InBed(urgent), "Both patients should occupy distinct beds before supplies arrive.");
            if (cannotDrink)
            {
                Assert.That(world.Bodies.TryInjure(urgent, "brain", 12), Is.True);
                Assert.That(world.Bodies.TryReadVitals(urgent, out var vitals) && !vitals.IsConscious, Is.True);
            }
            var save = GridWorldPersistence.CaptureForSceneReload(world);
            foreach (var actor in save.residents.actors)
            {
                float satisfaction = actor.id == urgent ? .01f : actor.id == Patient && !interrupted ? .13f : .9f;
                actor.needs.Single(n => n.id == need).value = satisfaction;
            }
            world = Reload(world, save);
            Assert.That(world.Construction.TryDepositSupply(Store, item, 1), Is.True);
            double previousWaiting = Satisfaction(waiting), previousRecipient = Satisfaction(recipient);
            Until(() =>
            {
                var stock = world.Construction.SupplySnapshots.Single(s => s.Id == Store).Inventory;
                return stock.Count(item) == 1 && stock.Available(item) == 0;
            }, "The caregiver must reserve the only serving before pickup.");
            Assert.That(world.Medicine.TryReadRescue(recipient, out var care) && care.RescuerId == Doctor, Is.True,
                scenario + ": first serving reservation must target " + recipient);
            Assert.That(InBed(waiting), Is.True);
            Assert.That(Stock(world, item), Is.EqualTo(1));
            Assert.That(world.Construction.TryWithdrawSupply(Store, item, 1), Is.False, "The assigned serving must be reserved.");
            world = Reload(world);
            Assert.That(world.Construction.TryWithdrawSupply(Store, item, 1), Is.False);
            if (scenario != WardScenario.DischargeBeforePickup)
            {
                Until(() => world.Construction.Workforce.TryReadWorker(Doctor, out var helper) && helper.Bag.Count(item) == 1,
                    "The caregiver should physically collect the reserved serving.");
                Assert.That(Stock(world, item), Is.Zero);
                Assert.That(Servings(recipient), Is.Zero);
                world = Reload(world);
                Assert.That(world.Construction.Workforce.TryReadWorker(Doctor, out var resumed) && resumed.Bag.Count(item) == 1, Is.True);
            }
            if (interrupted)
            {
                Assert.That(world.Medicine.TryReadRescue(recipient, out var admission), Is.True);
                Assert.That(world.Bodies.TryTreat(recipient, "leg:left", 100), Is.True);
                Assert.That(world.Bodies.TryTreat(recipient, "leg:right", 100), Is.True);
                Until(() => !world.Medicine.TryReadRescue(recipient, out _), "The recovered patient should be discharged.");
                Assert.That(world.Facilities.TryGetSnapshot(admission.BedId, out var bed) && bed.OccupiedSeats == 0, Is.True);
                world = Reload(world);
                world.Tick(.2, Ambient);
                Assert.That(PhysicalUnits(), Is.EqualTo(1), "Discharge must preserve the serving.");
                int availableUnits = world.Construction.SupplySnapshots.Sum(s => s.Inventory.Available(item)) +
                    world.Construction.Workforce.WorkerSnapshots.Sum(w => w.Bag.Available(item)) +
                    world.Construction.Ground.PileSnapshots.Sum(p => p.Inventory.Available(item));
                Assert.That(availableUnits, Is.EqualTo(1), "The surviving serving must be free of the cancelled bedside reservation.");
                Assert.That(Servings(recipient), Is.Zero);
                Assert.That(Satisfaction(recipient), Is.LessThanOrEqualTo(previousRecipient + 1e-6));
                Assert.That(Assists(), Is.Zero);
                if (scenario == WardScenario.DischargeBeforePickup)
                    Assert.That(world.Construction.TryWithdrawSupply(Store, item, 1), Is.True, "Discharge must release the store reservation.");
            }
            else
            {
                Until(() => Servings(recipient) == 1, "The patient should consume the serving at the bedside.");
                Assert.That(Satisfaction(recipient), Is.GreaterThan(previousRecipient + .3));
                Assert.That(PhysicalUnits(), Is.Zero);
                Assert.That(Assists(), Is.EqualTo(1));
                world = Reload(world);
                world.Tick(2, Ambient);
                Assert.That(PhysicalUnits(), Is.Zero);
                Assert.That(Servings(recipient), Is.EqualTo(1));
                Assert.That(Assists(), Is.EqualTo(1));
            }
            Assert.That(Satisfaction(waiting), Is.LessThanOrEqualTo(previousWaiting + 1e-6));
            Assert.That(Servings(waiting), Is.Zero);
            Assert.That(world.Residents.TryRead(recipient, out var resident), Is.True);
            Assert.That(resident.Meals, Is.EqualTo(meal ? 1 : 0));

            bool InBed(string id) => world.Medicine.TryReadRescue(id, out var rescue) && rescue.Phase == RescuePhase.InBed;
            double Satisfaction(string id) => ResidentNeedTests.Read(world, id, need);
            int Servings(string id) => world.Residents.GetRecentActivity(id).Where(e => e.KindId == journalEvent).Sum(e => e.Count);
            int Assists() => world.Residents.GetRecentActivity(Doctor)
                .Where(e => e.Description.Contains(recipient + " · 병상 섭취 보조 · " + item)).Sum(e => e.Count);
            int PhysicalUnits() => world.Construction.SupplySnapshots.Sum(s => s.Inventory.Count(item)) +
                world.Construction.Workforce.WorkerSnapshots.Sum(w => w.Bag.Count(item)) +
                world.Construction.Ground.PileSnapshots.Sum(p => p.Inventory.Count(item));
            void Until(System.Func<bool> condition, string message)
            {
                for (int i = 0; i < 400 && !condition(); i++) world.Tick(.1, Ambient);
                Assert.That(condition(), Is.True, message);
            }
        }

        [TestCase(false)]
        [TestCase(true)]
        public static void FieldResponderFetchesDressingFromWarehouse(bool responderCollapses)
        {
            const string warehouse = "remote-ward-stock", dressing = "item:wound-dressing";
            const int warehouseX = 11, patientX = 5;
            var world = World();
            var completion = world.Medicine.Procedures.Single(p => p.Id == "treatment:wound-dressing").Label + " 완료";
            Assert.That(world.Facilities.TryPlaceForSetup(warehouse, "warehouse", At(warehouseX), 0, out var error), Is.True, error);
            Assert.That(world.Facilities.TryDepositItem(warehouse, dressing, 1), Is.True);
            Assert.That(world.Residents.TryEnroll(Doctor), Is.True);
            Assert.That(world.Residents.TryEnroll(Patient), Is.True);
            Collapse(Patient);

            Until(() => world.Medicine.TryReadRescue(Patient, out var rescue) && rescue.RescuerId == Doctor &&
                rescue.BedId == null, "A responder should take the case without a bed.");
            Assert.That(Worker(Doctor).Bag.Count(dressing), Is.Zero);
            Assert.That(world.Construction.TryWithdrawSupply(warehouse, dressing, 1), Is.False);
            world = Reload(world);
            Assert.That(world.Construction.TryWithdrawSupply(warehouse, dressing, 1), Is.False);
            Assert.That(world.Construction.SupplySnapshots.Single(s => s.Id == warehouse).Inventory.Count(dressing), Is.EqualTo(1));

            Until(() => Worker(Doctor).Bag.Count(dressing) == 1, "The responder should pick up the reserved dressing.");
            Assert.That(Worker(Doctor).Cell.X, Is.InRange(warehouseX - 1, warehouseX + 1));
            Assert.That(world.Construction.SupplySnapshots.Single(s => s.Id == warehouse).Inventory.Count(dressing), Is.Zero);
            Assert.That(Completed(Patient), Is.Zero);
            world = Reload(world);
            Assert.That(Worker(Doctor).Bag.Count(dressing), Is.EqualTo(1));
            if (responderCollapses)
            {
                Collapse(Doctor);
                world.Tick(.1, Ambient);
                Assert.That(world.Bodies.TryReadVitals(Doctor, out var rescuer) && rescuer.IsDowned, Is.True);
                world = Reload(world);
                world.Tick(2, Ambient);
                Assert.That(world.Medicine.TryReadRescue(Patient, out var waiting), Is.True);
                Assert.That(waiting.RescuerId, Is.Null);
                int remaining = world.Construction.SupplySnapshots.Sum(s => s.Inventory.Count(dressing)) +
                    world.Construction.Workforce.WorkerSnapshots.Sum(w => w.Bag.Count(dressing)) +
                    world.Construction.Ground.PileSnapshots.Sum(p => p.Inventory.Count(dressing));
                Assert.That(remaining, Is.EqualTo(1), "Interrupting the trip must preserve the physical dressing.");
                Assert.That(Completed(Patient), Is.Zero);
                Assert.That(Completed(Doctor), Is.Zero);
                return;
            }

            Until(() => world.Medicine.TryRead(Patient, out var order) && order.ClinicianId == Doctor,
                "The responder should start care at the patient.");
            Assert.That(Worker(Doctor).Cell.X, Is.InRange(patientX - 1, patientX + 1));
            Assert.That(Worker(Patient).Cell, Is.EqualTo(At(patientX)));
            Assert.That(Worker(Doctor).Bag.Count(dressing), Is.EqualTo(1));
            world = Reload(world);
            Assert.That(world.Medicine.TryRead(Patient, out var resumed) && resumed.ClinicianId == Doctor, Is.True);
            Assert.That(world.Bodies.TryReadVitals(Patient, out var before), Is.True);
            Until(() => Completed(Patient) > 0, "The patient should receive the dressing.");
            Assert.That(world.Bodies.TryReadVitals(Patient, out var after), Is.True);
            Assert.That(before.BloodLoss - after.BloodLoss, Is.GreaterThanOrEqualTo(.08 - 1e-6));
            Assert.That(Worker(Doctor).Bag.Count(dressing), Is.Zero);
            Assert.That(Completed(Patient), Is.EqualTo(1));
            Assert.That(Completed(Doctor), Is.EqualTo(1));
            world = Reload(world);
            world.Tick(2, Ambient);
            Assert.That(Completed(Patient), Is.EqualTo(1));
            Assert.That(Completed(Doctor), Is.EqualTo(1));

            void Collapse(string id)
            {
                Assert.That(world.Bodies.TryInjure(id, "leg:left", 100), Is.True);
                Assert.That(world.Bodies.TryInjure(id, "leg:right", 100), Is.True);
            }
            ConstructionWorkerSnapshot Worker(string id)
            {
                Assert.That(world.Construction.Workforce.TryReadWorker(id, out var worker), Is.True, id);
                return worker;
            }
            int Completed(string id) => world.Residents.GetRecentActivity(id).Count(e => e.Description.Contains(completion));
            void Until(System.Func<bool> condition, string message)
            {
                for (int i = 0; i < 300 && !condition(); i++) world.Tick(.1, Ambient);
                Assert.That(condition(), Is.True, message);
            }
        }

        [Test]
        public static void RescueRestoresInTransitAndAtBedThenReleasesSeatOnRecovery()
        {
            var world = World(16, height: 3);
            const string bed = "ward";
            Assert.That(world.Facilities.TryPlaceForSetup(bed, "medical-bed", At(12), 0, out string why), Is.True, why);
            Assert.That(world.Bodies.TryInjure(Patient, "leg:left", 100), Is.True);
            Assert.That(world.Bodies.TryInjure(Patient, "leg:right", 100), Is.True);
            RescueView row = default;
            bool carried = false;
            for (int i = 0; i < 300 && !carried; i++)
            {
                world.Tick(.1, Ambient);
                carried = world.Medicine.TryReadRescue(Patient, out row) && row.Phase == RescuePhase.Carrying;
            }
            Assert.That(carried, Is.True);
            world = Reload(world);
            Assert.That(world.Medicine.TryReadRescue(Patient, out row) && row.RescuerId == Doctor && row.BedId == bed, Is.True);
            for (int i = 0; i < 300 && row.Phase != RescuePhase.InBed; i++)
            {
                world.Tick(.1, Ambient);
                Assert.That(world.Medicine.TryReadRescue(Patient, out row), Is.True);
            }
            Assert.That(row.Phase, Is.EqualTo(RescuePhase.InBed));
            world = Reload(world);
            Assert.That(world.Medicine.TryReadRescue(Patient,out row) && row.Phase == RescuePhase.InBed, Is.True);
            Assert.That(world.Bodies.TryTreat(Patient, "leg:left", 100), Is.True);
            Assert.That(world.Bodies.TryTreat(Patient, "leg:right", 100), Is.True);
            for (int i = 0; i < 200 && world.Medicine.TryReadRescue(Patient,out _); i++) world.Tick(.1, Ambient);
            Assert.That(world.Medicine.TryReadRescue(Patient, out _), Is.False);
            Assert.That(world.Facilities.TryGetSnapshot(bed, out var facility) && facility.OccupiedSeats == 0, Is.True);
        }

        [TestCase(false)]
        [TestCase(true)]
        public static void SpoiledBedsideServing_ReleasesItsJourneyAcrossReload_AndFreshCareCanResume(bool collected)
        {
            const string food = "ration-plate", next = "fresh-caregiver";
            var item = AssetDatabase.LoadAssetAtPath<WorldItemSO>("Assets/Settings/World/SandboxContent/Ration plate.asset");
            Assert.That(item, Is.Not.Null);
            var settings = new SerializedObject(item);
            var previous = settings.FindProperty("preservation").objectReferenceValue;
            var profile = UnityEngine.ScriptableObject.CreateInstance<PerishabilityProfileSO>();
            string path = "Assets/Tests/WorldContracts/qa-care-preservation-" + System.Guid.NewGuid().ToString("N") + ".asset";
            bool created = false;
            try
            {
                var lifetime = new SerializedObject(profile);
                lifetime.FindProperty("id").stringValue = "care:preservation-test";
                lifetime.FindProperty("lifetimeSeconds").doubleValue = 20;
                lifetime.ApplyModifiedPropertiesWithoutUndo();
                AssetDatabase.CreateAsset(profile, path); created = true;
                settings.FindProperty("preservation").objectReferenceValue = profile;
                settings.ApplyModifiedPropertiesWithoutUndo();
                var world = World(16, height: 3);
                foreach (var id in new[] { Doctor, Patient }) Assert.That(world.Residents.TryEnroll(id), Is.True);
                Assert.That(world.Facilities.TryPlaceForSetup("ward", "medical-bed", At(12), 0, out var reason), Is.True, reason);
                foreach (var leg in new[] { "leg:left", "leg:right" })
                {
                    Assert.That(world.Bodies.TryInjure(Patient, leg, 100), Is.True);
                    Assert.That(world.Bodies.TrySever(Patient, leg), Is.True);
                }
                Until(() => world.Medicine.TryReadRescue(Patient, out var row) && row.Phase == RescuePhase.InBed);
                var needs = GridWorldPersistence.CaptureForSceneReload(world);
                foreach (var actor in needs.residents.actors)
                    foreach (var need in actor.needs) need.value = actor.id == Patient && need.id == ResidentNeedTests.Hunger ? .01 : 1;
                world = Reload(world, needs);
                Assert.That(world.Construction.TryDepositSupply(Store, food, 1), Is.True);
                Until(() => collected ? world.Construction.Workforce.WorkerSnapshots.Any(w => w.Id == Doctor && w.Bag.Count(food) == 1) :
                    world.Construction.SupplySnapshots.Single(s => s.Id == Store).Inventory.Available(food) == 0);
                var almostExpired = GridWorldPersistence.CaptureForSceneReload(world);
                var lots = collected ? almostExpired.construction.workers.Single(w => w.id == Doctor).food :
                    almostExpired.construction.piles.Single(p => p.id == Store).food;
                Assert.That(lots.Single(l => l.item == food).spoiled, Is.False);
                lots.Single(l => l.item == food).remaining = 1;
                world = Reload(world, almostExpired);
                for (int n = 0; n < 5; n++) world.Tick(.1, Ambient);
                Assert.That(Servings(), Is.Zero);
                Assert.That(world.Medicine.TryReadRescue(Patient, out var admitted) && admitted.Phase == RescuePhase.InBed, Is.True);
                var expired = GridWorldPersistence.CaptureForSceneReload(world);
                Assert.That(expired.medical.wardDeliveries, Is.Empty);
                Assert.That(expired.medical.rescues.Single(r => r.patient == Patient).aid, Is.Null);
                Assert.That(Waste(), Is.EqualTo(1));
                world = Reload(world, expired);
                Assert.That(world.Construction.Workforce.TryAdd(next, At(3), 4), Is.True);
                Assert.That(world.Residents.TryEnroll(next), Is.True);
                Assert.That(world.Construction.TryDepositSupply(Store, food, 1), Is.True);
                Until(() => Servings() == 1);
                Assert.That(Waste(), Is.EqualTo(1));
                world = Reload(world);
                Assert.That(Servings(), Is.EqualTo(1));

                int Servings() => world.Residents.GetRecentActivity(Patient).Where(e => e.KindId == "journal:meal").Sum(e => e.Count);
                int Waste() => world.Construction.SupplySnapshots.Sum(s => s.Inventory.SpoiledCount(food)) +
                    world.Construction.Workforce.WorkerSnapshots.Sum(w => w.Bag.SpoiledCount(food)) +
                    world.Construction.Ground.PileSnapshots.Sum(p => p.Inventory.SpoiledCount(food));
                void Until(System.Func<bool> ready)
                {
                    for (int n = 0; n < 500 && !ready(); n++) world.Tick(.1, Ambient);
                    Assert.That(ready(), Is.True, "Bedside preservation case did not reach its public state: " + collected);
                }
            }
            finally
            {
                settings.FindProperty("preservation").objectReferenceValue = previous;
                settings.ApplyModifiedPropertiesWithoutUndo();
                if (created) Assert.That(AssetDatabase.DeleteAsset(path), Is.True);
                else UnityEngine.Object.DestroyImmediate(profile);
            }
        }

        private static GridWorld World(int width = 14, WorldContentCatalogSO catalog = null, int height = 1)
        {
            catalog ??= AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>("Assets/Settings/World/SandboxContent/WorldCatalog.asset");
            var world = catalog.CreateWorld(width, height, new CellData(TerrainKind.Ground,CellArea.Interior));
            Assert.That(world.Construction.Workforce.TryAdd(Doctor, At(4), 4), Is.True);
            Assert.That(world.Construction.Workforce.TryAdd(Patient, At(5), 4), Is.True);
            Assert.That(world.Construction.TryAddSupply(Store,At(3),8,out string reason), Is.True,reason);
            return world;
        }

        private static int Stock(GridWorld world,string item) => world.Construction.SupplySnapshots.Single(s=>s.Id==Store).Inventory.Count(item);
        private static GridWorld Reload(GridWorld world, GridWorldSaveData save = null)
        {
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(save ?? GridWorldPersistence.CaptureForSceneReload(world),
                world, out var restored, out string error), Is.True,error);
            return restored;
        }

        [Test]
        public static void DirectCareWaitsForCleanHandsAndHonorsTheOriginalRequest()
        {
            const string other = "hand:right", basin = "medical-wash";
            var world = World();
            Assert.That(world.Residents.TryEnroll(Doctor), Is.True);
            Assert.That(world.Facilities.TryPlaceForSetup(basin, "wash-tub", At(5), 0, out var reason), Is.True, reason);
            Assert.That(world.Facilities.TryDepositItem(basin, "drinking-water", 2), Is.True);
            Assert.That(world.Construction.TryDepositSupply(Store, Assist, 1), Is.True);
            var save = GridWorldPersistence.CaptureForSceneReload(world);
            save.residents.actors.Single(r => r.id == Doctor).hygiene.hands = true;
            save.medical.randomState = 1u;
            world = Reload(world, save);
            Assert.That(world.Bodies.TryInjure(Patient, Hand, 4), Is.True);
            Assert.That(world.Bodies.TryInjure(Patient, other, 4), Is.True);
            Assert.That(world.Medicine.CanStart(Repair, Doctor, Patient, other, null, out reason), Is.True, reason);
            Assert.That(world.Medicine.CanStart(Augment, Doctor, Patient, Hand, Store, out reason), Is.True, reason);
            Assert.That(world.Medicine.TryRequest(Repair, Patient, Hand, out reason), Is.True, reason);
            Reject(Repair, other, null);
            Reject(Augment, Hand, Store);
            Assert.That(world.Residents.TryRead(Doctor, out var idle), Is.True);
            Assert.That(idle.ActivityId, Is.Not.EqualTo("activity:handwash"));
            Assert.That(world.Medicine.TryStart(Repair, Doctor, Patient, Hand, null, out reason), Is.True, reason);
            Assert.That(world.Medicine.TryRead(Patient, out _), Is.False);
            for (int i = 0; i < 50 && !(world.Residents.TryRead(Doctor, out var state) && state.UsingFacility); i++)
                world.Tick(.1, Ambient);
            Assert.That(world.Residents.TryRead(Doctor, out var washing) && washing.ActivityId == "activity:handwash" && washing.UsingFacility, Is.True);
            world = Reload(world);
            for (int i = 0; i < 100 && !world.Medicine.CanStart(Repair, Doctor, Patient, Hand, null, out _); i++)
                world.Tick(.1, Ambient);
            Assert.That(world.Residents.TryReadHygiene(Doctor, out var clean) && !clean.DirtyHands, Is.True);
            Assert.That(world.Facilities.TryGetSnapshot(basin, out var tub) && tub.Inventory.Count("drinking-water") == 1, Is.True);
            Reject(Repair, other, null);
            Assert.That(world.Medicine.TryStart(Repair, Doctor, Patient, Hand, null, out reason), Is.True, reason);
            world = Reload(world);
            for (int i = 0; i < 200 && world.Medicine.HasRequest(Patient); i++) world.Tick(.1, Ambient);
            Assert.That(world.Medicine.HasRequest(Patient), Is.False);
            Assert.That(world.Bodies.TryReadPart(Patient, Hand, out var left) && left.Closed, Is.True);
            Assert.That(world.Bodies.TryReadPart(Patient, other, out var right) && !right.Closed, Is.True);
            Assert.That(world.Residents.GetRecentActivity(Doctor).Where(e => e.Description.Contains("상처 봉합 완료")).Sum(e => e.Count), Is.EqualTo(1));
            Assert.That(world.Construction.TryWithdrawSupply(Store, Assist, 1), Is.True);

            void Reject(string procedure, string slot, string supply)
            {
                Assert.That(world.Medicine.CanStart(procedure, Doctor, Patient, slot, supply, out var why), Is.False);
                Assert.That(world.Medicine.TryStart(procedure, Doctor, Patient, slot, supply, out var rejected), Is.False);
                Assert.That(rejected, Is.EqualTo(why).And.Not.Empty);
                Assert.That(world.Medicine.HasRequest(Patient), Is.True);
                Assert.That(world.Medicine.TryRead(Patient, out _), Is.False);
            }
        }

        private const string Staged = "contract:staged-wound-repair", Dressing = "item:wound-dressing";

        [TestCase(false, false)]
        [TestCase(true, false)]
        [TestCase(false, true)]
        public static void RequestedPreparationAdvancesOnlyOnSuccess(bool fail, bool interrupt)
        {
            var world = StagedSurgeryWorld();
            Assert.That(world.Bodies.TryInjure(Patient, Hand, 4), Is.True);
            Assert.That(world.Construction.TryDepositSupply(Store, Dressing, 2), Is.True);
            Assert.That(world.Medicine.TryRequest(Staged, Patient, Hand, out var reason), Is.True, reason);
            Assert.That(world.Medicine.TryStart(Staged, Doctor, Patient, Hand, Store, out reason), Is.True, reason);
            var save = GridWorldPersistence.CaptureForSceneReload(world);
            if (!fail && !interrupt)
            {
                var request = save.medical.rescues.Single(r => r.patient == Patient);
                request.requestedSlot = "hand:right";
                RejectRestore();
                request.requestedSlot = Hand;
                request.requestedProcedure = Repair;
                RejectRestore();
                request.requestedProcedure = Staged;
                request.stage = 1;
                RejectRestore();
                request.stage = 0;
            }
            save.medical.randomState = fail ? 15872u : 1u;
            world = Reload(world, save);
            if (interrupt) Assert.That(world.Bodies.TryInjure(Doctor, "arm:right", 1), Is.True);
            world.Tick(4, Ambient);
            Assert.That(world.Medicine.TryRead(Patient, out _), Is.False);
            Assert.That(Stock(world, Dressing), Is.EqualTo(interrupt ? 2 : 1));
            Assert.That(world.Bodies.TryReadPart(Patient, Hand, out var hand) && !hand.Closed, Is.True);
            Assert.That(world.Medicine.HasRequest(Patient), Is.EqualTo(!fail && !interrupt));
            if (fail || interrupt)
            {
                Assert.That(world.Construction.TryWithdrawSupply(Store, Dressing, interrupt ? 2 : 1), Is.True);
                return;
            }

            world = Reload(world);
            var next = GridWorldPersistence.CaptureForSceneReload(world).medical.rescues.Single(r => r.patient == Patient);
            Assert.That(next.stage, Is.EqualTo(1));
            Assert.That(world.Medicine.CanStart(Staged, Doctor, Patient, Hand, Store, out reason), Is.False);
            Assert.That(world.Medicine.TryStart(Staged, Doctor, Patient, Hand, Store, out var rejected), Is.False);
            Assert.That(rejected, Is.EqualTo(reason).And.Not.Empty);
            Assert.That(world.Medicine.TryCancel(Patient), Is.True);
            Assert.That(world.Medicine.TryStart(Staged, Doctor, Patient, Hand, Store, out _), Is.False,
                "A rescue entry alone cannot authorize a new staged operation.");
            Assert.That(world.Construction.TryWithdrawSupply(Store, Dressing, 1), Is.True);

            void RejectRestore()
            {
                Assert.That(GridWorldPersistence.TryRestoreForSceneReload(save, world, out _, out var error), Is.False);
                Assert.That(error, Is.Not.Null.And.Not.Empty);
                Assert.That(world.Medicine.TryRead(Patient, out _), Is.True);
            }
        }

        private static GridWorld StagedSurgeryWorld()
        {
            const string folder = "Assets/Settings/World/SandboxContent/";
            var catalog = UnityEngine.Object.Instantiate(AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>(folder + "WorldCatalog.asset"));
            var preparation = UnityEngine.ScriptableObject.CreateInstance<SurgicalPreparationEffectSO>();
            var repair = UnityEngine.ScriptableObject.CreateInstance<WoundRepairEffectSO>();
            var operation = UnityEngine.ScriptableObject.CreateInstance<SurgerySO>();
            try
            {
                using var effect = new SerializedObject(preparation);
                effect.FindProperty("dressing").objectReferenceValue = AssetDatabase.LoadAssetAtPath<WorldItemSO>(folder + "Wound dressing.asset");
                effect.ApplyModifiedPropertiesWithoutUndo();
                using var data = new SerializedObject(operation);
                data.FindProperty("id").stringValue = Staged;
                data.FindProperty("displayName").stringValue = "Staged repair";
                var stages = data.FindProperty("stages");
                stages.arraySize = 2;
                for (int i = 0; i < 2; i++)
                {
                    var stage = stages.GetArrayElementAtIndex(i);
                    stage.FindPropertyRelative("label").stringValue = i == 0 ? "Preparation" : "Repair";
                    stage.FindPropertyRelative("effect").objectReferenceValue = i == 0 ? preparation : repair;
                    stage.FindPropertyRelative("workSeconds").doubleValue = 3;
                    stage.FindPropertyRelative("requiredItemCount").intValue = 1;
                    stage.FindPropertyRelative("baseSuccess").doubleValue = .9;
                }
                data.ApplyModifiedPropertiesWithoutUndo();
                using var settings = new SerializedObject(catalog);
                var surgeries = settings.FindProperty("surgeries");
                int index = surgeries.arraySize++;
                surgeries.GetArrayElementAtIndex(index).objectReferenceValue = operation;
                settings.ApplyModifiedPropertiesWithoutUndo();
                return World(catalog: catalog);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(catalog);
                UnityEngine.Object.DestroyImmediate(operation);
                UnityEngine.Object.DestroyImmediate(repair);
                UnityEngine.Object.DestroyImmediate(preparation);
            }
        }

        [Test]
        public static void ArtificialEar_RestoresHearingOnTheOperatedSide()
        {
            const string surgery = "surgery:fit-artificial-ear", item = "item:artificial-ear", ear = "ear:right";
            var world = World();
            Assert.That(world.Construction.TryDepositSupply(Store, item, 1), Is.True);
            Assert.That(world.Medicine.CanStart(surgery, Doctor, Patient, ear, Store, out _), Is.False);
            Assert.That(world.Bodies.TrySever(Patient, ear), Is.True);
            Assert.That(world.Medicine.CanStart(surgery, Doctor, Patient, "ear:left", Store, out _), Is.False);
            Assert.That(world.Medicine.TryStart(surgery, Doctor, Patient, ear, Store, out string error), Is.True, error);
            world.Tick(2, Ambient);
            world = Reload(world);
            Assert.That(world.Construction.TryWithdrawSupply(Store, item, 1), Is.False);
            for (int i = 0; i < 40 && world.Medicine.TryRead(Patient, out _); i++) world.Tick(1, Ambient);
            Assert.That(world.Medicine.TryRead(Patient, out _), Is.False);
            Assert.That(Stock(world, item), Is.Zero);
            world = Reload(world);
            Assert.That(world.Bodies.TryReadPart(Patient, ear, out var fitted), Is.True);
            Assert.That(fitted.ImplantId, Is.EqualTo("implant:artificial-ear"));
            Assert.That(world.Bodies.TryReadCapacity(Patient, "capacity:auditory-sensing", out var hearing), Is.True);
            Assert.That(hearing, Is.EqualTo(.925).Within(1e-5));
        }

        [Test]
        public static void BedsideImplantReservesOnePhysicalComponentAcrossReload()
        {
            var world = World();
            const string remote = "remote-medical-store";
            Assert.That(world.Construction.TryAddSupply(remote, At(11), 4, out var reason), Is.True, reason);
            Assert.That(world.Construction.TryDepositSupply(remote, Implant, 1), Is.True);
            var choices = new System.Collections.Generic.List<string>();
            world.Medicine.ReadSupplyChoices(Replace, Doctor, choices);
            Assert.That(choices, Is.Empty);
            Assert.That(world.Construction.TryDepositSupply(Store,Implant,1),Is.True);
            Assert.That(world.Medicine.CanStart(Replace, Doctor, Patient, Hand, Store, out reason), Is.False);
            Assert.That(world.Medicine.TryStart(Replace,Doctor,Patient,Hand,Store,out _),Is.False);
            Assert.That(world.Bodies.TrySever(Patient,Hand),Is.True);
            Assert.That(world.Medicine.CanStart(Replace, Doctor, Patient, Hand, null, out reason), Is.False);
            Assert.That(world.Medicine.TryStart(Replace, Doctor, Patient, Hand, null, out var missing), Is.False);
            Assert.That(missing, Is.EqualTo(reason));
            Assert.That(world.Medicine.CanStart(Replace, Doctor, Patient, Hand, remote, out reason), Is.False);
            Assert.That(world.Medicine.TryStart(Replace, Doctor, Patient, Hand, remote, out var rejected), Is.False);
            Assert.That(rejected, Is.EqualTo(reason));
            world.Medicine.ReadSupplyChoices(Replace, Doctor, choices);
            Assert.That(choices, Is.EqualTo(new[] { Store }));
            Assert.That(world.Medicine.CanStart(Replace, Doctor, Patient, Hand, Store, out reason), Is.True, reason);
            Assert.That(world.Construction.SupplySnapshots.Single(s => s.Id == Store).Inventory.Available(Implant), Is.EqualTo(1));
            Assert.That(world.Medicine.TryStart(Augment,Doctor,Patient,Hand,Store,out _),Is.False);
            Assert.That(world.Medicine.TryStart(Replace,Doctor,Patient,Hand,Store,out string error),Is.True,error);
            world.Medicine.ReadSupplyChoices(Replace, Doctor, choices);
            Assert.That(choices, Is.Empty, "Another order cannot offer the reserved component.");
            Assert.That(world.Medicine.CanStart(Replace, Doctor, Patient, Hand, Store, out _), Is.False);
            Assert.That(world.Medicine.TryStart(Replace,Doctor,Patient,Hand,Store,out _),Is.False);
            Assert.That(world.Construction.TryWithdrawSupply(Store,Implant,1),Is.False);
            Assert.That(world.TryRemove(Store,out _,out _),Is.False);
            world.Tick(2,Ambient);
            Assert.That(world.Medicine.TryRead(Patient,out var before),Is.True);
            Assert.That(before.Progress,Is.GreaterThan(0).And.LessThan(1));
            world = Reload(world);
            Assert.That(world.Medicine.TryRead(Patient,out var after),Is.True);
            Assert.That(after.Progress,Is.EqualTo(before.Progress).Within(1e-8));
            Assert.That(world.Construction.TryWithdrawSupply(Store,Implant,1),Is.False);
            world.Tick(5,Ambient);
            Assert.That(world.Medicine.TryRead(Patient,out _),Is.False);
            Assert.That(Stock(world,Implant),Is.Zero);
            Assert.That(world.Bodies.TryReadPart(Patient,Hand,out var hand),Is.True);
            Assert.That(hand.Missing,Is.False);
            Assert.That(hand.ImplantId,Is.EqualTo("implant:work-hand"));
            world = Reload(world);
            Assert.That(world.Bodies.TryReadPart(Patient,Hand,out hand),Is.True);
            Assert.That(hand.ImplantId,Is.EqualTo("implant:work-hand"));
            Assert.That(Stock(world,Implant),Is.Zero);
        }

        [Test]
        public static void NewTraumaAndCancellationReleaseBothParticipantsAndStock()
        {
            var world = World();
            Assert.That(world.Construction.TryDepositSupply(Store,Assist,1),Is.True);
            Assert.That(world.Medicine.TryStart(Augment,Doctor,Patient,Hand,Store,out string error),Is.True,error);
            Assert.That(world.Medicine.TryCancel(Patient),Is.True);
            Assert.That(world.Medicine.TryCancel(Patient),Is.False);
            Assert.That(Stock(world,Assist),Is.EqualTo(1));
            Assert.That(world.Medicine.TryStart(Augment,Doctor,Patient,Hand,Store,out error),Is.True,error);
            Assert.That(world.Bodies.TryInjure(Doctor,"arm:right",1),Is.True);
            world = Reload(world);
            world.Tick(.2,Ambient);
            Assert.That(world.Medicine.TryRead(Patient,out _),Is.False);
            Assert.That(world.Construction.TryWithdrawSupply(Store,Assist,1),Is.True);
            Assert.That(world.Bodies.TryReadPart(Patient,Hand,out var hand),Is.True);
            Assert.That(hand.ImplantId,Is.Null);
            Assert.That(world.Construction.TryDepositSupply(Store,Assist,1),Is.True);
            Assert.That(world.Medicine.TryStart(Augment,Doctor,Patient,Hand,Store,out error),Is.True,error);
            world.Tick(10,Ambient);
            Assert.That(world.Bodies.TryReadPart(Patient,Hand,out hand),Is.True);
            Assert.That(hand.ImplantId,Is.EqualTo("implant:grip-assist"));
        }

        [Test]
        public static void FailedCompletedAttemptConsumesOnlyItsOwnComponent()
        {
            var world = World();
            var save = GridWorldPersistence.CaptureForSceneReload(world);
            save.medical.randomState = 15872u; // Next roll exceeds the authored .9 success chance.
            world = Reload(world,save);
            Assert.That(world.Construction.TryDepositSupply(Store,Assist,2),Is.True);
            Assert.That(world.Medicine.TryStart(Augment,Doctor,Patient,Hand,Store,out string error),Is.True,error);
            world.Tick(1,Ambient);
            world = Reload(world);
            world.Tick(6,Ambient);
            Assert.That(world.Medicine.TryRead(Patient,out _),Is.False);
            Assert.That(Stock(world,Assist),Is.EqualTo(1));
            Assert.That(world.Bodies.TryReadPart(Patient,Hand,out var part),Is.True);
            Assert.That(part.ImplantId,Is.Null);
        }

        [Test]
        public static void CaptiveReceivesCareAndKeepsTheOperationRecord()
        {
            var world = ResidentNeedTests.World(s => ResidentNeedTests.HoldNeedsAtFraction(s), height: 3);
            Assert.That(world.Construction.Workforce.SetPaused(ResidentNeedTests.Person, true), Is.True);
            CaptiveMedicalRequestContractTests.PlacePrisonAndSendRaider(world, "medical-jail");
            string patient = world.Defense.ReadInvader(0).CharacterId;
            Assert.That(world.TryCaptureInvader(patient,"medical-jail",out string why),Is.True,why);
            Assert.That(world.Captivity.TryRead(patient,out var captive),Is.True);
            Assert.That(captive.InTransit,Is.False);
            Assert.That(world.Construction.Workforce.TryAdd(Doctor,At(1),4),Is.True);
            Assert.That(world.Bodies.TryInjure(patient,Hand,4),Is.True);
            Assert.That(world.Bodies.TryReadPart(patient,Hand,out var before),Is.True);
            Assert.That(world.Medicine.TryStart(Repair,Doctor,patient,Hand,null,out why),Is.True,why);
            Assert.That(world.Facilities.TryDepositItem("medical-jail","stone",1),Is.True);
            world.Tick(2,Ambient);
            world = Reload(world);
            world.Tick(4,Ambient);
            Assert.That(world.Captivity.TryRead(patient,out captive),Is.True);
            Assert.That(captive.CompletedWork,Is.Zero);
            Assert.That(world.Bodies.TryReadPart(patient,Hand,out var healed),Is.True);
            Assert.That(healed.Health,Is.EqualTo(before.Health).Within(1e-7), "Closing a wound starts recovery.");
            world.Tick(1,Ambient);
            Assert.That(world.Bodies.TryReadPart(patient,Hand,out healed),Is.True);
            Assert.That(healed.Health,Is.GreaterThan(before.Health).And.LessThan(healed.MaxHealth));
            Assert.That(world.Residents.GetRecentActivity(patient).Count(e => e.Description.Contains("상처 봉합 완료")),Is.EqualTo(1));
        }
    }
}
