using System;
using DungeonStory.World.Authoring;
using DungeonStory.World.Construction;
using DungeonStory.World.Content;
using DungeonStory.World.Environment;
using DungeonStory.World.Liquids;
using DungeonStory.World.Navigation;
using DungeonStory.World.ResourceSites;
using DungeonStory.World.Persistence;
using DungeonStory.World.Residents;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace DungeonStory.Tests.WorldContracts
{
    public static class ResidentEvacuationTests
    {
        private const string Resident = "resident-under-test";
        private const string Gas = EnvironmentChannels.ToxicGas;
        private static readonly EnvironmentStepInputs Ambient = new EnvironmentStepInputs(20, 70);

        public static void Verify()
        {
            InterruptedMealReleasesStockAndResumesAfterEvacuationReload();
            LadenWorkerReleasesDeliveryAndReturnsCargoAfterSiteCancellation();
            HealthyResidentCompletesTheInterruptedHaulWhileTheFirstShelters();
            ContaminatedDestinationIsReplacedByAReachableRefuge();
            EvacuationStartsAtTheSameWorkStepAcrossFrameSizes();
            NoRefugeHoldsUntilGasDropsThroughTheLowerThreshold();
            ASecondGasCanTriggerEvacuationAndBothRulesConstrainTheRefuge();
            RoomHeatUsesTheAuthoredResponseAndResumesAfterReload();
            VerifyFloodRefugeTermination();
        }

        public static void VerifyFloodRefugeTermination()
        {
            FloodRefugeCanFinishAtSafetyAfterReload();
            FloodRefugeCanKeepWaitingForItsOrigin();
        }

        [Test]
        public static void FloodRefugeCanFinishAtSafetyAfterReload() => CheckFloodRefuge(false);

        [Test]
        public static void FloodRefugeCanKeepWaitingForItsOrigin() => CheckFloodRefuge(true);

        private static void CheckFloodRefuge(bool waitForOriginClear)
        {
            const string folder = "Assets/Settings/World/Demo/";
            var catalog = UnityEngine.Object.Instantiate(AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>(folder + "DemoCatalog.asset"));
            var routine = UnityEngine.Object.Instantiate(AssetDatabase.LoadAssetAtPath<ResidentRoutineSO>(folder + "NaturalTerrain/ImmersionRoutine.asset"));
            var hazard = UnityEngine.Object.Instantiate(AssetDatabase.LoadAssetAtPath<ResidentImmersionHazardSO>(folder + "NaturalTerrain/FloodHazard.asset"));
            var response = ScriptableObject.CreateInstance<ResidentRefugeResponseSO>();
            try
            {
                // Author a private fixture definition; no resident or saved runtime state is overwritten.
                using var responseData = new SerializedObject(response);
                responseData.FindProperty("id").stringValue = "emergency:flood-contract";
                responseData.FindProperty("waitForOriginClear").boolValue = waitForOriginClear;
                responseData.ApplyModifiedPropertiesWithoutUndo();
                using var hazardData = new SerializedObject(hazard);
                hazardData.FindProperty("response").objectReferenceValue = response;
                hazardData.ApplyModifiedPropertiesWithoutUndo();
                using var routineData = new SerializedObject(routine);
                var hazards = routineData.FindProperty("hazards");
                hazards.arraySize = 1;
                hazards.GetArrayElementAtIndex(0).objectReferenceValue = hazard;
                routineData.ApplyModifiedPropertiesWithoutUndo();
                using var catalogData = new SerializedObject(catalog);
                catalogData.FindProperty("residentRoutine").objectReferenceValue = routine;
                catalogData.ApplyModifiedPropertiesWithoutUndo();

                var origin = new CellCoord(1, 0);
                var setup = new NaturalEnvironmentSetup(new LiquidDefinition("water", 1000, 1, 1),
                    Array.Empty<LiquidCellVolume>(), new[] { new ResourceSiteDefinition("flood-source", "water", 10000, true) },
                    new[] { new ResourceSitePlacement("source", "flood-source", origin) });
                var world = catalog.CreateWorld(3, 1, new CellData(TerrainKind.Ground, CellArea.Interior), naturalEnvironment: setup);
                Assert.That(world.Construction.Workforce.TryAdd(Resident, origin, 4, new TraversalPolicy(canSwim: false)), Is.True);
                Assert.That(world.Residents.TryEnroll(Resident), Is.True);
                Until(world, () => Actor(world).Evacuating && Actor(world).EvacuationDestination.HasValue,
                    "A non-swimmer must select a dry refuge from the flooded source.");
                Assert.That(Worker(world).Cell, Is.EqualTo(origin), "Capture while the resident is still leaving the flooded origin.");
                var save = JsonUtility.FromJson<GridWorldSaveData>(JsonUtility.ToJson(GridWorldPersistence.CaptureForSceneReload(world)));
                Assert.That(GridWorldPersistence.TryRestoreForSceneReload(save, world, out var restored, out var error), Is.True, error);
                Assert.That(Actor(restored).Evacuating, Is.True);
                Until(restored, () => Worker(restored).Cell != origin && restored.Liquids.DepthAt(Worker(restored).Cell) <= .1f,
                    "The restored response must reach a dry cell.");
                Assert.That(restored.Liquids.DepthAt(origin), Is.GreaterThanOrEqualTo(.65f));
                if (waitForOriginClear)
                {
                    for (int i = 0; i < 30; i++) restored.Tick(.1, Ambient);
                    Assert.That(Actor(restored).Evacuating, Is.True);
                    Assert.That(Actor(restored).Evacuations, Is.Zero);
                    Assert.That(Actor(restored).ActivityId, Is.EqualTo("emergency:flood-contract"));
                }
                else
                {
                    Until(restored, () => !Actor(restored).Evacuating && Actor(restored).ActivityId != "emergency:flood-contract",
                        "Safety must release the emergency owner so the normal routine can select an activity.");
                    Assert.That(Actor(restored).Evacuations, Is.EqualTo(1));
                }
                Assert.That(restored.Liquids.DepthAt(origin), Is.GreaterThanOrEqualTo(.65f),
                    "Finishing the response must not drain or clear the original hazard.");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(response);
                UnityEngine.Object.DestroyImmediate(hazard);
                UnityEngine.Object.DestroyImmediate(routine);
                UnityEngine.Object.DestroyImmediate(catalog);
            }
        }

        private static GridWorld Hall(int width)
        {
            var catalog = AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>(
                "Assets/Settings/World/SandboxContent/WorldCatalog.asset");
            Assert.That(catalog, Is.Not.Null);
            return catalog.CreateWorld(width, 1, new CellData(TerrainKind.Ground, CellArea.Interior));
        }

        private static void Enroll(GridWorld world, int x)
        {
            Assert.That(world.Construction.Workforce.TryAdd(Resident, new CellCoord(x, 0), 4), Is.True);
            Assert.That(world.Residents.TryEnroll(Resident), Is.True);
        }

        private static ResidentSnapshot Actor(GridWorld world)
        {
            Assert.That(world.Residents.TryRead(Resident, out var snapshot), Is.True);
            return snapshot;
        }

        private static ConstructionWorkerSnapshot Worker(GridWorld world)
        {
            Assert.That(world.Construction.Workforce.TryReadWorker(Resident, out var snapshot), Is.True);
            return snapshot;
        }

        private static float Concentration(GridWorld world, CellCoord cell)
        {
            Assert.That(world.Environment.Query.TryGetValue(Gas, cell, out var value), Is.True);
            return value;
        }

        private static void Expose(GridWorld world, CellCoord cell, float amount)
        {
            Assert.That(world.Environment.TryAddDebugValue(Gas, cell, amount, out var applied, out var error), Is.True, error);
            Assert.That(applied, Is.GreaterThan(0));
        }

        private static EnvironmentStepInputs Ventilate(GridWorld world, float rate)
        {
            var vents = new EnvironmentSource[world.Grid.CellCount];
            for (int i = 0; i < vents.Length; i++)
                vents[i] = new EnvironmentSource(new CellCoord(i % world.Grid.Width, i / world.Grid.Width),
                    EnvironmentChannels.Ventilation, rate);
            return new EnvironmentStepInputs(20, 70, vents);
        }

        private static void Until(GridWorld world, Func<bool> done, string expectation, EnvironmentStepInputs inputs = null)
        {
            for (int i = 0; i < 1000 && !done(); i++) world.Tick(.1, inputs ?? Ambient);
            Assert.That(done(), Is.True, expectation);
        }

        [Test]
        public static void InterruptedMealReleasesStockAndResumesAfterEvacuationReload()
        {
            var sandbox = AssetDatabase.LoadAssetAtPath<GridDefinitionSO>("Assets/Settings/World/GridSandbox.asset");
            Assert.That(sandbox, Is.Not.Null);
            var world = sandbox.CreateWorld();
            const string table = "dining";
            Assert.That(world.Facilities.TryPlaceForSetup(table, "table", new CellCoord(10, 0), 0, out var error), Is.True, error);
            Assert.That(world.Facilities.TryDepositItem(table, "meal", 1), Is.True);
            Enroll(world, 1);
            Until(world, () => world.Facilities.TryGetSnapshot(table, out var snapshot) && snapshot.OccupiedSeats == 1,
                "The diner must book a seat and food before exposure.");
            Assert.That(world.Facilities.TryWithdrawItem(table, "meal", 1), Is.False);
            var origin = Worker(world).Cell;
            Expose(world, origin, 75);
            Until(world, () => Actor(world).Evacuating && Actor(world).EvacuationDestination.HasValue,
                "The diner must interrupt the meal and choose a refuge.");
            Assert.That(world.Facilities.TryGetSnapshot(table, out var released), Is.True);
            Assert.That(released.OccupiedSeats, Is.Zero);
            Assert.That(world.Facilities.TryReserveSeat(table, "next-diner", out _), Is.True);
            Assert.That(world.Facilities.TryReleaseSeat(table, "next-diner"), Is.True);
            Assert.That(released.Inventory.Count("meal"), Is.EqualTo(1));
            Assert.That(Actor(world).Meals, Is.Zero);
            Assert.That(world.Facilities.TryWithdrawItem(table, "meal", 1), Is.True);
            Assert.That(world.Facilities.TryDepositItem(table, "meal", 1), Is.True);

            var savedCell = Worker(world).Cell;
            var saved = JsonUtility.FromJson<GridWorldSaveData>(
                JsonUtility.ToJson(GridWorldPersistence.CaptureForSceneReload(world)));
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved, world, out var restored, out error), Is.True, error);
            Assert.That(Worker(restored).Cell, Is.EqualTo(savedCell));
            Assert.That(Actor(restored).Evacuating, Is.True);
            Assert.That(Actor(restored).Evacuations, Is.Zero);
            Until(restored, () => Worker(restored).Cell != origin && Concentration(restored, Worker(restored).Cell) <= 3,
                "The restored diner must walk to clean air.");
            Assert.That(Concentration(restored, origin), Is.GreaterThan(3));
            Assert.That(Actor(restored).Evacuating, Is.True);
            Assert.That(Actor(restored).Meals, Is.Zero);
            Until(restored, () => Actor(restored).Meals == 1, "The diner must consume the released food once after clearance.",
                Ventilate(restored, 100));
            Assert.That(Actor(restored).Evacuations, Is.EqualTo(1));
            Assert.That(restored.Facilities.TryGetSnapshot(table, out var finished), Is.True);
            Assert.That(finished.Inventory.Count("meal"), Is.Zero);
        }

        [Test]
        public static void LadenWorkerReleasesDeliveryAndReturnsCargoAfterSiteCancellation()
        {
            var world = Hall(18);
            var construction = world.Construction;
            Assert.That(construction.TryAddSupply("depot", new CellCoord(1, 0), 12, out var error), Is.True, error);
            Assert.That(construction.TryDepositSupply("depot", "wood", 4), Is.True);
            Assert.That(construction.TryStart("building", "table", new CellCoord(15, 0), 0, out error), Is.True, error);
            Enroll(world, 3);
            Until(world, () => Worker(world).Bag.Count("wood") == 4, "The worker must collect the site's actual wood.");
            Assert.That(construction.Workforce.AssignedUnits("building", "wood"), Is.EqualTo(4));
            Expose(world, Worker(world).Cell, 80);
            Until(world, () => Actor(world).Evacuating, "Exposure must interrupt a delivery.");
            Assert.That(Worker(world).Bag.Count("wood"), Is.EqualTo(4));
            Assert.That(construction.Workforce.AssignedUnits("building", "wood"), Is.Zero);
            Assert.That(construction.SiteSnapshots[0].Delivered.Total, Is.Zero);
            Assert.That(construction.TryCancel("building", out error), Is.True, error);
            Until(world, () => construction.SupplySnapshots[0].Inventory.Count("wood") == 4,
                "The released haul must return exactly four units to the depot.", Ventilate(world, 100));
            Assert.That(Worker(world).Bag.Total, Is.Zero);
            Assert.That(Actor(world).Evacuations, Is.EqualTo(1));
        }

        [Test]
        public static void HealthyResidentCompletesTheInterruptedHaulWhileTheFirstShelters()
        {
            const string site = "shared-table", relief = "relief-carrier";
            var world = Hall(18);
            var construction = world.Construction;
            var workforce = construction.Workforce;
            Assert.That(construction.TryAddSupply("west-stock", new CellCoord(1, 0), 8, out var error), Is.True, error);
            Assert.That(construction.TryDepositSupply("west-stock", "wood", 4), Is.True);
            Assert.That(construction.TryStart(site, "table", new CellCoord(15, 0), 0, out error), Is.True, error);
            Enroll(world, 3);
            Until(world, () => Worker(world).Bag.Count("wood") == 4, "First carrier must physically collect the order.");
            Assert.That(Worker(world).SiteId, Is.EqualTo(site));
            Assert.That(workforce.AssignedUnits(site, "wood"), Is.EqualTo(4));

            // Stock a separate depot so the relief carrier can work without crossing the incident.
            Assert.That(construction.TryAddSupply("east-stock", new CellCoord(10, 0), 8, out error), Is.True, error);
            Assert.That(construction.TryDepositSupply("east-stock", "wood", 4), Is.True);
            var origin = Worker(world).Cell;
            var sources = new EnvironmentSource[world.Grid.Width];
            for (int x = 0; x < sources.Length; x++)
            {
                var cell = new CellCoord(x, 0);
                sources[x] = new EnvironmentSource(cell, cell == origin ? Gas : EnvironmentChannels.Ventilation, 100);
            }
            var incident = new EnvironmentStepInputs(20, 70, sources);
            Expose(world, origin, 20);
            Until(world, () => Actor(world).Evacuating && Actor(world).Action == "Sheltering",
                "The first resident must physically reach refuge during the localized gas release.", incident);
            Assert.That(Worker(world).Cell, Is.Not.EqualTo(origin));
            Assert.That(workforce.AssignedUnits(site, "wood"), Is.Zero);
            Assert.That(construction.SiteSnapshots[0].RemainingNeed("wood"), Is.EqualTo(4));
            Assert.That(Worker(world).Bag.Count("wood"), Is.EqualTo(4));

            Assert.That(workforce.TryAdd(relief, new CellCoord(12, 0), 4), Is.True);
            Assert.That(world.Residents.TryEnroll(relief), Is.True);
            Until(world, () => workforce.TryReadWorker(relief, out var carrier) && carrier.SiteId == site &&
                carrier.SourceId == "east-stock" && carrier.Bag.Count("wood") == 4,
                "The second resident must physically collect four units for the same site.", incident);
            Assert.That(workforce.AssignedUnits(site, "wood"), Is.EqualTo(4));
            Until(world, () => construction.SiteSnapshots.Count == 1 && construction.SiteSnapshots[0].RemainingNeed("wood") == 0,
                "The relief carrier must deliver all four units before the incident ends.", incident);
            Assert.That(workforce.TryReadWorker(relief, out var delivered), Is.True);
            Assert.That(delivered.Bag.Total, Is.Zero);
            Assert.That(workforce.AssignedUnits(site, "wood"), Is.Zero);
            Until(world, () => world.Facilities.TryGetSnapshot(site, out _),
                "The replacement delivery must supply a finished facility.", incident);
            Assert.That(world.Residents.TryRead(relief, out var healthy), Is.True);
            Assert.That(healthy.Evacuations, Is.Zero);
            Assert.That(Actor(world).Action, Is.EqualTo("Sheltering"));
            Assert.That(Concentration(world, origin), Is.GreaterThan(10));
            Assert.That(Actor(world).Evacuations, Is.Zero);
            Assert.That(Worker(world).Bag.Count("wood"), Is.EqualTo(4));
            Assert.That(StoredWood(), Is.Zero);

            // Turning off the emission lets the incident clear and the full first load return to storage.
            Until(world, () => !Actor(world).Evacuating && Worker(world).Bag.Total == 0 && StoredWood() == 4,
                "After clearance, exactly four unused units must return to stock.", Ventilate(world, 100));
            Assert.That(Actor(world).Evacuations, Is.EqualTo(1));
            Assert.That(world.Facilities.Snapshots.Count, Is.EqualTo(1));
            Assert.That(construction.SiteSnapshots.Count, Is.Zero);
            Assert.That(workforce.TryReadWorker(relief, out var finished), Is.True);
            Assert.That(finished.Bag.Total, Is.Zero);

            int StoredWood()
            {
                int units = 0;
                foreach (var supply in construction.SupplySnapshots) units += supply.Inventory.Count("wood");
                return units;
            }
        }

        [Test]
        public static void ContaminatedDestinationIsReplacedByAReachableRefuge()
        {
            var world = Hall(12);
            Enroll(world, 5);
            for (int x = 3; x <= 7; x++) Expose(world, new CellCoord(x, 0), 70);
            Until(world, () => Actor(world).EvacuationDestination.HasValue, "A refuge outside the plume must be chosen.");
            var first = Actor(world).EvacuationDestination.Value;
            Assert.That(Worker(world).Cell, Is.Not.EqualTo(first));
            Assert.That(Concentration(world, first), Is.LessThanOrEqualTo(3));
            Expose(world, first, 80);
            Until(world, () => Actor(world).EvacuationDestination.HasValue && Actor(world).EvacuationDestination.Value != first,
                "The newly contaminated destination must be replaced.");
            Assert.That(Concentration(world, Actor(world).EvacuationDestination.Value), Is.LessThanOrEqualTo(3));
            Until(world, () => Worker(world).Cell != first && Concentration(world, Worker(world).Cell) <= 3,
                "The worker must reach a clean cell after replanning.");
            Assert.That(Actor(world).Evacuating, Is.True);
        }

        [Test]
        public static void EvacuationStartsAtTheSameWorkStepAcrossFrameSizes()
        {
            var source = new CellCoord(0, 0);
            var leak = new EnvironmentStepInputs(20, 70, new[] { new EnvironmentSource(source, Gas, 80) });
            var split = Hall(6);
            Enroll(split, 0);
            split.Tick(.1, leak);
            split.Tick(.1, leak);
            Assert.That(Actor(split).Evacuating, Is.False);
            split.Tick(.1, leak);
            Assert.That(Actor(split).Evacuating, Is.True);
            var expected = Worker(split);
            Assert.That(expected.NextCell, Is.EqualTo(new CellCoord(1, 0)));
            Assert.That(expected.TravelFraction, Is.GreaterThan(0));

            foreach (bool withGenerator in new[] { false, true })
            {
                var batched = Hall(6);
                if (withGenerator)
                    Assert.That(batched.Facilities.TryPlaceForSetup("idle-generator", "wood-generator", new CellCoord(5, 0),
                        0, out var reason), Is.True, reason);
                Enroll(batched, 0);
                batched.Tick(.3, leak);
                Assert.That(Actor(batched).Evacuating, Is.True);
                var actual = Worker(batched);
                Assert.That(actual.Cell, Is.EqualTo(expected.Cell));
                Assert.That(actual.NextCell, Is.EqualTo(expected.NextCell));
                Assert.That(actual.TravelFraction, Is.EqualTo(expected.TravelFraction).Within(1e-6));
            }
        }

        [Test]
        public static void NoRefugeHoldsUntilGasDropsThroughTheLowerThreshold()
        {
            var world = Hall(1);
            Enroll(world, 0);
            var cell = Worker(world).Cell;
            Expose(world, cell, 8);
            world.Tick(.1, Ambient);
            Assert.That(Actor(world).Evacuating, Is.False);
            Expose(world, cell, 10);
            Until(world, () => Actor(world).Evacuating && Actor(world).Action == "No reachable refuge",
                "A trapped resident must report that no refuge can be reached.");
            Assert.That(Actor(world).EvacuationDestination.HasValue, Is.False);
            var vent = Ventilate(world, 8);
            Until(world, () => Concentration(world, cell) < 10, "Ventilation must lower exposure below the entry threshold.", vent);
            Assert.That(Concentration(world, cell), Is.GreaterThan(3));
            Assert.That(Actor(world).Evacuating, Is.True);
            Until(world, () => !Actor(world).Evacuating, "The resident must resume when the gas clears.", vent);
            Assert.That(Concentration(world, cell), Is.LessThanOrEqualTo(3));
            Assert.That(Actor(world).Evacuations, Is.EqualTo(1));
        }

        [Test]
        public static void RoomHeatUsesTheAuthoredResponseAndResumesAfterReload()
        {
            const string folder = "Assets/Settings/World/SandboxContent/";
            const string heatResponseId = "emergency:room-heat-test";
            var catalog = UnityEngine.Object.Instantiate(AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>(folder + "WorldCatalog.asset"));
            var routine = UnityEngine.Object.Instantiate(AssetDatabase.LoadAssetAtPath<ResidentRoutineSO>(folder + "Daily resident routine.asset"));
            var heat = ScriptableObject.CreateInstance<ResidentHighExposureSO>();
            var response = ScriptableObject.CreateInstance<ResidentRefugeResponseSO>();
            try
            {
                using var responseData = new SerializedObject(response);
                responseData.FindProperty("id").stringValue = heatResponseId;
                responseData.ApplyModifiedPropertiesWithoutUndo();
                using var rule = new SerializedObject(heat);
                rule.FindProperty("channel").objectReferenceValue = AssetDatabase.LoadAssetAtPath<EnvironmentChannelSO>(folder + "RoomHeat.asset");
                rule.FindProperty("dangerAt").floatValue = 45;
                rule.FindProperty("safeAt").floatValue = 30;
                rule.FindProperty("response").objectReferenceValue = response;
                rule.ApplyModifiedPropertiesWithoutUndo();
                using var schedule = new SerializedObject(routine);
                var hazards = schedule.FindProperty("hazards");
                hazards.arraySize++;
                hazards.GetArrayElementAtIndex(hazards.arraySize - 1).objectReferenceValue = heat;
                schedule.ApplyModifiedPropertiesWithoutUndo();
                using var settings = new SerializedObject(catalog);
                settings.FindProperty("residentRoutine").objectReferenceValue = routine;
                settings.ApplyModifiedPropertiesWithoutUndo();

                var ground = new CellData(TerrainKind.Ground, CellArea.Interior);
                var world = catalog.CreateWorld(5, 1, ground);
                var origin = new CellCoord(0, 0);
                // Bound the heated room on three exposed edges. The adjacent room stays at outdoor temperature.
                var enclosure = new[]
                {
                    new BoundaryEdit(new BoundaryCoord(0, 0, BoundaryAxis.Vertical), new CellBoundary(BoundaryKind.Wall)),
                    new BoundaryEdit(new BoundaryCoord(2, 0, BoundaryAxis.Vertical), new CellBoundary(BoundaryKind.ClosedDoor)),
                    new BoundaryEdit(new BoundaryCoord(0, 1, BoundaryAxis.Horizontal), new CellBoundary(BoundaryKind.Roof)),
                    new BoundaryEdit(new BoundaryCoord(1, 1, BoundaryAxis.Horizontal), new CellBoundary(BoundaryKind.Roof))
                };
                Assert.That(world.TryChangeBoundaries(enclosure, out _, out var boundaryFailure), Is.True, boundaryFailure.ToString());
                Enroll(world, 0);
                Assert.That(world.Environment.TryAddDebugValue(EnvironmentChannels.Temperature, origin, 100,
                    out _, out var error), Is.True, error);
                Until(world, () => Actor(world).EvacuationDestination.HasValue, "Room temperature alone must trigger the selected response.");
                Assert.That(Actor(world).ActivityId, Is.EqualTo(heatResponseId));
                Assert.That(Actor(world).EvacuationDestination.Value.X, Is.GreaterThanOrEqualTo(2));

                var saved = GridWorldPersistence.CaptureForSceneReload(world);
                Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved, world, out var restored, out error), Is.True, error);
                Assert.That(Actor(restored).ActivityId, Is.EqualTo(heatResponseId));
                Until(restored, () => Worker(restored).Cell.X >= 2, "Restored resident must reach the cooler room.");
                Assert.That(Actor(restored).Evacuating, Is.True);

                rule.FindProperty("response").objectReferenceValue = null;
                rule.ApplyModifiedPropertiesWithoutUndo();
                Assert.Throws<ArgumentException>(() => catalog.CreateWorld(5, 1, ground));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(response);
                UnityEngine.Object.DestroyImmediate(heat);
                UnityEngine.Object.DestroyImmediate(routine);
                UnityEngine.Object.DestroyImmediate(catalog);
            }
        }

        [Test]
        public static void ASecondGasCanTriggerEvacuationAndBothRulesConstrainTheRefuge()
        {
            const string folder = "Assets/Settings/World/SandboxContent/";
            var catalog = UnityEngine.Object.Instantiate(AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>(folder + "WorldCatalog.asset"));
            var routine = UnityEngine.Object.Instantiate(AssetDatabase.LoadAssetAtPath<ResidentRoutineSO>(folder + "Daily resident routine.asset"));
            var smokeRule = UnityEngine.Object.Instantiate(AssetDatabase.LoadAssetAtPath<ResidentHighExposureSO>(folder + "Evacuate toxic gas.asset"));
            try
            {
                var smoke = AssetDatabase.LoadAssetAtPath<EnvironmentChannelSO>(folder + "Smoke.asset");
                Assert.That(smoke, Is.Not.Null);
                using var catalogData = new SerializedObject(catalog);
                catalogData.FindProperty("residentRoutine").objectReferenceValue = routine;
                catalogData.ApplyModifiedPropertiesWithoutUndo();
                using var ruleData = new SerializedObject(smokeRule);
                ruleData.FindProperty("channel").objectReferenceValue = smoke;
                ruleData.FindProperty("dangerAt").floatValue = 20;
                ruleData.FindProperty("safeAt").floatValue = 4;
                ruleData.ApplyModifiedPropertiesWithoutUndo();
                using var routineData = new SerializedObject(routine);
                var rules = routineData.FindProperty("hazards");
                Assert.That(rules.arraySize, Is.EqualTo(1));
                rules.arraySize = 2;
                rules.GetArrayElementAtIndex(1).objectReferenceValue = smokeRule;
                routineData.ApplyModifiedPropertiesWithoutUndo();
                var cell = new CellData(TerrainKind.Ground, CellArea.Interior);
                var world = catalog.CreateWorld(4, 1, cell);
                Enroll(world, 0);
                Expose(world, new CellCoord(1, 0), 9);
                Assert.That(world.Environment.TryAddDebugValue(EnvironmentChannels.Smoke, new CellCoord(0, 0), 50,
                    out _, out var error), Is.True, error);
                Until(world, () => Actor(world).EvacuationDestination.HasValue, "Smoke alone must trigger the second rule.");
                Assert.That(Actor(world).EvacuationDestination.Value.X, Is.GreaterThan(1),
                    "The nearer, smoke-free cell still exceeds the toxin clearance threshold.");

                rules.GetArrayElementAtIndex(1).objectReferenceValue = rules.GetArrayElementAtIndex(0).objectReferenceValue;
                routineData.ApplyModifiedPropertiesWithoutUndo();
                Assert.Throws<ArgumentException>(() => catalog.CreateWorld(4, 1, cell));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(smokeRule);
                UnityEngine.Object.DestroyImmediate(routine);
                UnityEngine.Object.DestroyImmediate(catalog);
            }
        }
    }
}
