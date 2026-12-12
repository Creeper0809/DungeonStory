using System;
using System.Linq;
using DungeonStory.World.Content;
using DungeonStory.World.Environment;
using DungeonStory.World.Industry;
using DungeonStory.World.Inventory;
using DungeonStory.World.Persistence;
using DungeonStory.World.Research;
using DungeonStory.World.Residents;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace DungeonStory.Tests.WorldContracts
{
    public static class FacilityAuditRegressionTests
    {
        private static readonly EnvironmentStepInputs Air = new(20, 70);

        [TestCase(false)] [TestCase(true)]
        public static void ResearchQueuePriorityPrecedesBenchRegistrationOrder(bool firstReachable)
        {
            var benches = new[] { new ResearchBench("lab", 1, new[] { "#lab" }), new ResearchBench("core", 1, new[] { "#core" }) };
            var simulation = new ResearchSimulation(() => true, () => benches.Length, i => benches[i], (_, _) => 1,
                (_, _, _) => { }, (_, _) => { });
            ResearchDefinition Project(string id, string tag) => new(id, id, 10, Array.Empty<string>(), Array.Empty<string>(),
                Array.Empty<ResearchRecipeTarget>(), Array.Empty<ResearchMaterialRequirement>(), new[] { tag });
            simulation.Configure(new[] { Project("core-first", "#core"), Project("lab-second", "#lab") }, "speed");
            Assert.That(simulation.Research.TryQueue("lab-second", out _), Is.True);
            Assert.That(simulation.Research.TryQueue("core-first", out _), Is.True);
            Assert.That(simulation.Research.TryMove("core-first", 0), Is.True);
            var work = (IResidentStationWork)simulation;
            Assert.That(work.TryClaimStation("researcher", ResidentWorkKinds.Research, id => firstReachable || id != "core"), Is.True);
            Assert.That(simulation.Research.TryRead(firstReachable ? "core-first" : "lab-second", out var selected), Is.True);
            Assert.That(selected.ResearcherId, Is.EqualTo("researcher"));
        }

        [Test]
        public static void FluidPreviewAndCompletionUseTheSamePollutionAndIntakeRules()
        {
            var source = new FluidStock(10);
            var destination = new FluidStock(10, intake: new FluidIntake(new[] { "water" }, Array.Empty<string>(), Array.Empty<string>(), .5));
            Assert.That(source.TryFill("water", new FluidLot("first", null, 2, .2)), Is.True);
            Assert.That(source.TryFill("water", new FluidLot("second", null, 3, .9)), Is.True);
            Assert.That(source.TryReadDrainPollution("water", 4, out double mass), Is.True);
            Assert.That(mass, Is.EqualTo(.8).Within(1e-8));
            var rejected = new FluidLot(null, null, 4, mass + 2);
            Assert.That(destination.CanFill("water", rejected), Is.False);
            Assert.That(source.TryDrainIf("water", 4, actual => destination.TryFill("water", new FluidLot(null, null, 4, actual + 2))), Is.False);
            Assert.That(source.Units, Is.EqualTo(5)); Assert.That(destination.Units, Is.Zero);
            Assert.That(destination.CanFill("water", new FluidLot(null, null, 4, mass + 1)), Is.True);
            Assert.That(source.TryDrainIf("water", 4, actual => destination.TryFill("water", new FluidLot(null, null, 4, actual + 1))), Is.True);
            Assert.That(source.Units, Is.EqualTo(1)); Assert.That(destination.Units, Is.EqualTo(4));
            Assert.That(source.TryReadDrainPollution("water", 2, out _), Is.False);
        }

        [Test]
        public static void ReleasingFilledFeatureStockNotifiesHaulingWithoutConsumingStock()
        {
            var simulation = new FacilitySimulation(new Space(), _ => false, (_, _, _) => false);
            ContractFacilityContent.Register(simulation);
            Assert.That(simulation.Facilities.TryPlaceForSetup("store", "warehouse", new CellCoord(2, 0), 0, out var error), Is.True, error);
            Assert.That(simulation.Facilities.TryDepositItem("store", "ore", 3), Is.True);
            var demand = StockLoad.FromRequirements(new[] { ("ore", 3) }, row => row);
            simulation.RequestStock("research", "store", demand);
            int changes = 0; simulation.Restocking.Changed += () => changes++;
            simulation.ReleaseStockRequest("research", "store");
            Assert.That(changes, Is.GreaterThan(0));
            Assert.That(simulation.Facilities.TryGetSnapshot("store", out var store), Is.True);
            Assert.That(store.Inventory.Count("ore"), Is.EqualTo(3));
            Assert.That(simulation.Facilities.RequestedStock("store", "ore"), Is.Zero);
        }

        [TestCase(false)] [TestCase(true)]
        public static void ServiceAssemblyValidatesTheOutputReservoirIntake(bool reverseTanks)
        {
            var facility = Object.Instantiate(AssetDatabase.LoadAssetAtPath<FacilityBlueprintSO>("Assets/Settings/World/Hygiene/Shower.asset"));
            var catalog = Object.Instantiate(AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>("Assets/Settings/World/SandboxContent/WorldCatalog.asset"));
            FacilityServiceResourcesSO service = null;
            try
            {
                using (var edit = new SerializedObject(facility))
                {
                    edit.FindProperty("id").stringValue = "audit-service-reservoir";
                    var features = edit.FindProperty("features");
                    for (int i = 0; i < features.arraySize; i++)
                        if (features.GetArrayElementAtIndex(i).objectReferenceValue is FacilityServiceResourcesSO source)
                        { service = Object.Instantiate(source); features.GetArrayElementAtIndex(i).objectReferenceValue = service; }
                    edit.ApplyModifiedPropertiesWithoutUndo();
                }
                Assert.That(service, Is.Not.Null);
                if (reverseTanks)
                    using (var edit = new SerializedObject(service))
                    {
                        edit.FindProperty("outputTank").objectReferenceValue = edit.FindProperty("inputTank").objectReferenceValue;
                        edit.FindProperty("inputTank").objectReferenceValue = null;
                        edit.ApplyModifiedPropertiesWithoutUndo();
                    }
                using (var edit = new SerializedObject(catalog))
                {
                    var rows = edit.FindProperty("facilities"); rows.GetArrayElementAtIndex(rows.arraySize++).objectReferenceValue = facility;
                    edit.ApplyModifiedPropertiesWithoutUndo();
                }
                if (reverseTanks)
                    Assert.That(Assert.Throws<ArgumentException>(() => catalog.CreateWorld(16, 3, new CellData(TerrainKind.Ground, CellArea.Interior))).Message,
                        Does.Contain("Service reservoir intake rejects"));
                else Assert.DoesNotThrow(() => catalog.CreateWorld(16, 3, new CellData(TerrainKind.Ground, CellArea.Interior)));
            }
            finally { if (service) Object.DestroyImmediate(service); Object.DestroyImmediate(facility); Object.DestroyImmediate(catalog); }
        }

        [Test]
        public static void ParkedAssignedProductionAndAnotherWorkersRepairRestoreTheirOwnProgress()
        {
            const string station = "audit-smith", recipe = "outfitting:longsword", armor = "equipment-item:armor:cuirass";
            string actor = EquipmentWorldTests.Actor, other = EquipmentWorldTests.Other;
            var world = EquipmentWorldTests.Create();
            ProductionOrderTests.Place(world, station, "blacksmith-workbench", 6);
            Assert.That(world.TryCreateIndividualItemForSetup(station, armor, out string item), Is.True);
            var setup = ResidentNeedTests.Save(world);
            setup.itemInstances.Single(row => row.id == item).condition = 0;
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(setup, world, out var restored, out var reason), Is.True, reason);
            world = restored;
            ProductionOrderTests.Deposit(world, station, "ingot", 2);
            ProductionOrderTests.Deposit(world, station, "wood", 1);
            ProductionOrderTests.Deposit(world, station, "ore", 1);
            Assert.That(world.Residents.TrySetWorkPriority(actor, ResidentWorkKinds.Production, 1), Is.True);
            Assert.That(world.Residents.TrySetWorkPriority(other, ResidentWorkKinds.Production, 0), Is.True);
            Assert.That(world.Facilities.TryQueueProduction(station, recipe, 1), Is.True);
            long order = world.Facilities.ReadProductionQueue(station).Single().OrderId;
            Assert.That(world.Facilities.TrySetProductionWorker(station, order, actor), Is.True);
            Until(world, () => ProductionOrderTests.Facility(world, station).Progress > .1, "Manual batch must start.");
            double progress = ProductionOrderTests.Facility(world, station).Progress;
            Assert.That(world.CharacterOrderCommands.TrySetDrafted(actor, true, out reason), Is.True, reason);
            Assert.That(world.Residents.TrySetWorkPriority(other, ResidentWorkKinds.Production, 1), Is.True);
            Until(world, () => Queue(world, station).itemService is { progress: > 0 }, "The other worker must repair while the assigned batch is parked.");
            var before = Queue(world, station);
            Assert.That(before.started, Is.False); Assert.That(before.hasItemService, Is.True);
            Assert.That(before.orders[0].started, Is.True);
            Assert.That(before.orders[0].progress, Is.EqualTo(progress).Within(.02));
            world = ProductionOrderTests.Reload(world);
            var after = Queue(world, station);
            Assert.That(after.orders[0].progress, Is.EqualTo(before.orders[0].progress).Within(1e-6));
            Assert.That(after.itemService.progress, Is.EqualTo(before.itemService.progress).Within(1e-6));
            Assert.That(world.Facilities.TryCancelProduction(station, order), Is.True);
            Assert.That(ProductionOrderTests.Facility(world, station).Inventory.Available("ingot"), Is.EqualTo(2));
            Until(world, () => world.IndividualItems.TryRead(item, out var value) && value.Condition == 1, "Repair must finish once after restore.");
            Assert.That(ProductionOrderTests.Facility(world, station).Inventory.Count("ore"), Is.Zero);
        }

        [Test]
        public static void AuthoredLatrineRetainsHaulingWithoutGeneralStorageEligibility()
        {
            var world = EquipmentWorldTests.Create();
            var definition = world.Facilities.Definitions.Single(row => row.Id == "toilet");
            Assert.That(definition.IsDispatchStorage, Is.False);
            Assert.That(definition.StockExport.StartFillFraction, Is.EqualTo(.8));
        }

        [TestCase(false)] [TestCase(true)]
        public static void PipedWashingHonorsTheAuthoredSupplyTag(bool matchingTag)
        {
            var world = ResidentFacilityNeedTests.NeedWorld("need:hygiene", "activity:wash", out _, out _, content =>
            {
                if (matchingTag) return;
                var tags = content.FindProperty("tags"); WorldTagSO food = null;
                for (int i = 0; i < tags.arraySize; i++)
                    if (tags.GetArrayElementAtIndex(i).objectReferenceValue is WorldTagSO tag && tag.Key == "#food") food = tag;
                Assert.That(food, Is.Not.Null);
                using var routine = new SerializedObject(content.FindProperty("residentRoutine").objectReferenceValue);
                var activities = routine.FindProperty("activities");
                for (int i = 0; i < activities.arraySize; i++)
                {
                    using var activity = new SerializedObject(activities.GetArrayElementAtIndex(i).objectReferenceValue);
                    if (activity.FindProperty("id").stringValue != "activity:wash") continue;
                    using var action = new SerializedObject(activity.FindProperty("action").objectReferenceValue);
                    action.FindProperty("supplyTag").objectReferenceValue = food; action.ApplyModifiedPropertiesWithoutUndo();
                }
            });
            ProductionOrderTests.Place(world, "wash", "washbasin", 5);
            Assert.That(world.Facilities.TryFillReservoir("wash", "supply", "water", 10), Is.True);
            for (int i = 0; i < 300; i++) world.Tick(.1, Air);
            double relief = ResidentNeedTests.Read(world, ResidentNeedTests.Person, "need:hygiene");
            if (matchingTag) Assert.That(relief, Is.GreaterThan(0)); else Assert.That(relief, Is.Zero);
            var water = ProductionOrderTests.Facility(world, "wash").Reservoirs.Single(row => row.Key == "supply").Units;
            if (matchingTag) Assert.That(water, Is.LessThan(10)); else Assert.That(water, Is.EqualTo(10));
        }

        [TestCase(false)] [TestCase(true)]
        public static void UnregisteredResearchTagsAreRejectedByTheirOwningCompiler(bool station)
        {
            var tag = ScriptableObject.CreateInstance<WorldTagSO>();
            using (var edit = new SerializedObject(tag)) { edit.FindProperty("id").stringValue = "#audit-unregistered"; edit.ApplyModifiedPropertiesWithoutUndo(); }
            var catalog = ScriptableObject.CreateInstance<ResearchCatalogSO>();
            var project = ScriptableObject.CreateInstance<ResearchProjectSO>();
            FacilityBlueprintSO blueprint = null; FacilityResearchStationSO feature = null; WorldContentCatalogSO content = null;
            try
            {
                if (station)
                {
                    content = Object.Instantiate(AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>("Assets/Settings/World/SandboxContent/WorldCatalog.asset"));
                    using var data = new SerializedObject(content);
                    var facilities = data.FindProperty("facilities");
                    for (int i = 0; i < facilities.arraySize && feature == null; i++)
                    {
                        var original = (FacilityBlueprintSO)facilities.GetArrayElementAtIndex(i).objectReferenceValue;
                        using var scan = new SerializedObject(original);
                        var features = scan.FindProperty("features");
                        for (int j = 0; j < features.arraySize; j++)
                        {
                            if (features.GetArrayElementAtIndex(j).objectReferenceValue is not FacilityResearchStationSO source) continue;
                            feature = Object.Instantiate(source); blueprint = Object.Instantiate(original);
                            using var replacement = new SerializedObject(blueprint);
                            replacement.FindProperty("features").GetArrayElementAtIndex(j).objectReferenceValue = feature;
                            replacement.ApplyModifiedPropertiesWithoutUndo();
                            facilities.GetArrayElementAtIndex(i).objectReferenceValue = blueprint;
                            break;
                        }
                    }
                    Assert.That(feature, Is.Not.Null);
                    using (var edit = new SerializedObject(feature)) { var tags = edit.FindProperty("tags"); tags.arraySize = 1; tags.GetArrayElementAtIndex(0).objectReferenceValue = tag; edit.ApplyModifiedPropertiesWithoutUndo(); }
                    data.ApplyModifiedPropertiesWithoutUndo();
                    Assert.Throws<ArgumentException>(() => content.CreateWorld(16, 3, new CellData(TerrainKind.Ground, CellArea.Interior)));
                }
                else
                {
                    using (var edit = new SerializedObject(project))
                    {
                        edit.FindProperty("id").stringValue = "audit-project"; edit.FindProperty("label").stringValue = "Audit";
                        var tags = edit.FindProperty("stationTags"); tags.arraySize = 1; tags.GetArrayElementAtIndex(0).objectReferenceValue = tag;
                        edit.ApplyModifiedPropertiesWithoutUndo();
                    }
                    using (var edit = new SerializedObject(catalog)) { var rows = edit.FindProperty("projects"); rows.arraySize = 1; rows.GetArrayElementAtIndex(0).objectReferenceValue = project; edit.ApplyModifiedPropertiesWithoutUndo(); }
                    Assert.Throws<ArgumentException>(() => catalog.Compile(Array.Empty<FacilityBlueprintSO>(), null, _ => throw new ArgumentException("Unregistered tag")));
                    Assert.That(catalog.Compile(Array.Empty<FacilityBlueprintSO>(), null, candidate => candidate == tag ? tag.Key : throw new ArgumentException()).Single().StationTags.Single(), Is.EqualTo(tag.Key));
                }
            }
            finally
            {
                if (feature) Object.DestroyImmediate(feature); if (blueprint) Object.DestroyImmediate(blueprint); if (content) Object.DestroyImmediate(content);
                Object.DestroyImmediate(project); Object.DestroyImmediate(catalog); Object.DestroyImmediate(tag);
            }
        }

        private static SavedProductionQueue Queue(GridWorld world, string station) => ResidentNeedTests.Save(world).industry.facilities.Single(row => row.id == station).production;
        private static void Until(GridWorld world, Func<bool> done, string message)
        {
            for (int i = 0; i < 1800 && !done(); i++) world.Tick(.05, Air);
            Assert.That(done(), Is.True, message);
        }

        private sealed class Space : IFacilityWorld
        {
            private readonly WorldGridSimulation space = new(8, 3, new CellData(TerrainKind.Ground, CellArea.Interior), ContractFacilityContent.CompileGases());
            public double WorkStepRemainder => 0;
            public double SimulatedWorkSeconds => 0;
            public bool CanIntroduceItem(string item, bool individual) => true;
            public bool HasEnvironmentChannel(string channel) => space.Environment.TryGetChannel(channel, out _);
            public bool RemoveRegisteredPlacement(string id, out GridChange change, out GridFailure failure) => space.TryRemove(id, out change, out failure);
            public bool CanPlace(PlacementRequest request, out GridFailure failure, bool allowResourceClearance = false) => space.Grid.CanPlace(request, out failure);
            public bool TryPlaceFootprint(PlacementRequest request, out GridChange change, out GridFailure failure, bool allowResourceClearance = false) => space.TryPlace(request, out change, out failure);
            public void Publish(GridChange change) { }
        }
    }
}
