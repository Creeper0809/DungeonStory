using System;
using System.Linq;
using DungeonStory.World.Construction;
using DungeonStory.World.Content;
using DungeonStory.World.Environment;
using DungeonStory.World.Industry;
using DungeonStory.World.Navigation;
using DungeonStory.World.Persistence;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace DungeonStory.Tests.WorldContracts
{
    public sealed class GroundHaulRoutingContractTests
    {
        [TestCase("wood", false)]
        [TestCase("wood", true)]
        [TestCase("stone", false)]
        [TestCase("stone", true)]
        public void ConstructionClearsResourcesThenBuildsWithoutLosingYield(string item, bool reload)
        {
            var world = ClearanceWorld(item);
            var ground = world.Construction.Ground;
            var cell = At(4);
            Assert.That(world.Facilities.TryPlaceForSetup("instant", "clearance-table", cell, 0, out _), Is.False);
            Assert.That(world.Construction.CanStart("build", "clearance-table", cell, 0, out _), Is.True);
            Assert.That(world.Construction.TryStart("build", "clearance-table", cell, 0, out var reason), Is.True, reason);
            Assert.That(ground.TryReadNode(cell, out var node) && node.Units == 8 && node.OrderedUnits == 8, Is.True);
            Assert.That(world.Construction.TryStart("duplicate", "clearance-table", cell, 0, out _), Is.False);
            Assert.That(world.Construction.Workforce.TryAdd("builder", At(0), 4), Is.True);
            Until(world, () => ground.TryReadNode(cell, out var current) && current.Units < 8);
            if (reload) { world = ReloadClearance(world); ground = world.Construction.Ground; }
            for (int i = 0; i < 2000 && ground.TryReadNode(cell, out _); i++)
            {
                var site = world.Construction.SiteSnapshots.Single(s => s.Id == "build");
                Assert.That(site.Delivered.Total, Is.Zero, "material delivery waits for clearing");
                Assert.That(site.WorkDone, Is.Zero, "construction waits for clearing");
                world.Tick(.05, Ambient);
            }
            Assert.That(ground.TryReadNode(cell, out _), Is.False);
            Until(world, () => world.Facilities.TryGetSnapshot("build", out _) &&
                world.Construction.SupplySnapshots.Single(s => s.Id == "store").Inventory.Count(item) == 4 &&
                Worker(world, "builder").Bag.Total == 0);
            Assert.That(world.Construction.SiteSnapshots, Is.Empty);
            Assert.That(ground.PileSnapshots, Is.Empty);
            Assert.That(world.Construction.SupplySnapshots.Single(s => s.Id == "store").Inventory.Count(item), Is.EqualTo(4),
                "eight harvested units minus four construction units");
        }

        [TestCase(false, false)]
        [TestCase(false, true)]
        [TestCase(true, false)]
        [TestCase(true, true)]
        public void CancellingConstructionKeepsOnlyIndependentHarvestOrder(bool manual, bool reload)
        {
            var world = ClearanceWorld("wood");
            var cell = At(4);
            if (manual) Assert.That(world.Construction.Ground.TryOrderHarvest(cell, 3), Is.True);
            Assert.That(world.Construction.TryStart("build", "clearance-table", cell, 0, out var reason), Is.True, reason);
            Assert.That(world.Construction.Workforce.TryAdd("builder", At(0), 4), Is.True);
            Until(world, () => world.Construction.Ground.TryReadNode(cell, out var n) && n.Units == 7);
            if (reload) world = ReloadClearance(world);
            Assert.That(world.Construction.TryCancel("build", out reason), Is.True, reason);
            Assert.That(world.Construction.Ground.TryReadNode(cell, out var node), Is.True);
            Assert.That(node.OrderedUnits, Is.EqualTo(manual ? 2 : 0));
            for (int i = 0; i < 2000; i++) world.Tick(.05, Ambient);
            Assert.That(world.Construction.Ground.TryReadNode(cell, out node), Is.True);
            Assert.That(node.Units, Is.EqualTo(manual ? 5 : 7));
            Assert.That(node.OrderedUnits, Is.Zero);
            Assert.That(world.Construction.SupplySnapshots.Single(s => s.Id == "store").Inventory.Count("wood"), Is.EqualTo(manual ? 3 : 1));
            Assert.That(world.Construction.SiteSnapshots, Is.Empty);
            Assert.That(world.Facilities.TryGetSnapshot("build", out _), Is.False);
        }

        private static GridWorld ClearanceWorld(string item)
        {
            var world = World(14);
            Assert.That(world.Facilities.TryDefineTable("clearance-table", 2, 8, 1,
                new[] { new ConstructionMaterial(item, 4) }, false), Is.True);
            Assert.That(world.Construction.Ground.TryAddNode(At(4), item, 8), Is.True);
            Assert.That(world.Construction.TryAddSupply("store", At(11), 16, out var reason), Is.True, reason);
            return world;
        }
        private static GridWorld ReloadClearance(GridWorld world)
        {
            var saved = JsonUtility.FromJson<GridWorldSaveData>(JsonUtility.ToJson(GridWorldPersistence.CaptureForSceneReload(world)));
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved, world, out var restored, out var reason), Is.True, reason);
            return restored;
        }
        public static void RunResourcePlacementContracts()
        {
            try
            {
                var tests = new GroundHaulRoutingContractTests();
                foreach (bool reload in new[] { false, true })
                {
                    tests.ConstructionClearsResourcesThenBuildsWithoutLosingYield("wood", reload);
                    tests.ConstructionClearsResourcesThenBuildsWithoutLosingYield("stone", reload);
                    tests.CancellingConstructionKeepsOnlyIndependentHarvestOrder(false, reload);
                    tests.CancellingConstructionKeepsOnlyIndependentHarvestOrder(true, reload);
                }
                Debug.Log("RESOURCE_PLACEMENT_CONTRACTS=PASS 8 cases: automatic clearing/build, yield conservation, cancellation preserves manual orders, mid-harvest save/load");
                EditorApplication.Exit(0);
            }
            catch (Exception error) { Debug.LogException(error); EditorApplication.Exit(1); }
        }

        private static readonly EnvironmentStepInputs Ambient = new(20, 70);
        private static CellCoord At(int x) => new(x, 0);
        private static GridWorld World(int width) => ContractFacilityContent.CreateWorld(width);
        private static int Stored(GridWorld world, string id) => world.Construction.SupplySnapshots.Single(s => s.Id == id).Inventory.Count("wood");
        private static ConstructionWorkerSnapshot Worker(GridWorld world, string id) => world.Construction.Workforce.WorkerSnapshots.Single(w => w.Id == id);
        private static void Boundary(GridWorld world, int x, BoundaryKind kind) => Assert.That(
            world.TryChangeBoundary(new BoundaryCoord(x, 0, BoundaryAxis.Vertical), new CellBoundary(kind), out _, out var failure), Is.True, failure.ToString());
        private static void Until(GridWorld world, Func<bool> condition)
        {
            for (int i = 0; i < 2000 && !condition(); i++) world.Tick(.05, Ambient);
            Assert.That(condition(), Is.True, "The public hauling path must finish its expected handoff.");
        }

        private static void WithPassiveFacility(Action<GridWorld> test)
        {
            var inventory = ScriptableObject.CreateInstance<FacilityInventorySO>();
            var blueprint = ScriptableObject.CreateInstance<FacilityBlueprintSO>();
            var catalog = Object.Instantiate(AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>("Assets/Settings/World/SandboxContent/WorldCatalog.asset"));
            try
            {
                var wood = AssetDatabase.LoadAssetAtPath<WorldItemSO>("Assets/Settings/World/SandboxContent/Wood.asset");
                Assert.That(wood, Is.Not.Null);
                using (var values = new SerializedObject(inventory))
                {
                    values.FindProperty("transport").enumValueIndex = (int)TransportRole.None;
                    values.FindProperty("capacity").intValue = 8;
                    values.FindProperty("offersHauling").boolValue = true;
                    var allowed = values.FindProperty("allowedItems"); allowed.arraySize = 1;
                    allowed.GetArrayElementAtIndex(0).objectReferenceValue = wood;
                    values.ApplyModifiedPropertiesWithoutUndo();
                }
                using (var values = new SerializedObject(blueprint))
                {
                    values.FindProperty("id").stringValue = "routing:passive-work-facility";
                    var materials = values.FindProperty("materials"); materials.arraySize = 1;
                    materials.GetArrayElementAtIndex(0).FindPropertyRelative("item").objectReferenceValue = wood;
                    materials.GetArrayElementAtIndex(0).FindPropertyRelative("units").intValue = 1;
                    var features = values.FindProperty("features"); features.arraySize = 1;
                    features.GetArrayElementAtIndex(0).objectReferenceValue = inventory;
                    values.ApplyModifiedPropertiesWithoutUndo();
                }
                using (var values = new SerializedObject(catalog))
                {
                    var facilities = values.FindProperty("facilities"); int at = facilities.arraySize++;
                    facilities.GetArrayElementAtIndex(at).objectReferenceValue = blueprint;
                    values.ApplyModifiedPropertiesWithoutUndo();
                }
                var world = catalog.CreateWorld(14, 1, new CellData(TerrainKind.Ground, CellArea.Interior));
                Assert.That(world.Facilities.TryPlaceForSetup("work-facility", blueprint.Id, At(3), 0, out var reason), Is.True, reason);
                Assert.That(world.Construction.TryAddSupply("store", At(10), 8, out reason), Is.True, reason);
                test(world);
            }
            finally { Object.DestroyImmediate(catalog); Object.DestroyImmediate(blueprint); Object.DestroyImmediate(inventory); }
        }

        [Test]
        public void LooseGroundCargo_SkipsNearPassiveWorkInventory_AndReloadPreservesItsDeliveryToActualStorage()
        {
            WithPassiveFacility(world =>
            {
                Assert.That(world.Facilities.TryGetSnapshot("work-facility", out var facility), Is.True);
                Assert.That(facility.Definition.IsDispatchStorage, Is.False);
                Assert.That(world.Construction.Ground.TryDrop(At(1), "wood", 4), Is.True);
                Assert.That(world.Construction.Workforce.TryAdd("porter", At(0), 4), Is.True);
                Until(world, () => Worker(world, "porter").Bag.Count("wood") == 4);
                Assert.That(world.Construction.Workforce.SetPaused("porter", true), Is.True);
                var saved = JsonUtility.FromJson<GridWorldSaveData>(JsonUtility.ToJson(GridWorldPersistence.CaptureForSceneReload(world)));
                Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved, world, out var restored, out var reason), Is.True, reason);
                world = restored;
                Assert.That(Worker(world, "porter").Bag.Count("wood"), Is.EqualTo(4));
                Assert.That(world.Construction.Workforce.SetPaused("porter", false), Is.True);
                Until(world, () => Stored(world, "store") == 4);
                Assert.That(Stored(world, "work-facility"), Is.Zero);
                Assert.That(world.Construction.Ground.PileSnapshots, Is.Empty);
                Assert.That(Worker(world, "porter").Bag.Total, Is.Zero);
            });
        }

        [TestCase(false)]
        [TestCase(true)]
        public void ExplicitReplenishment_PicksGroundDirectly_AndRestoresPickupOrLoadedDelivery(bool loaded)
        {
            WithPassiveFacility(world =>
            {
                Assert.That(world.Construction.TryDepositSupply("store", "wood", 4), Is.True);
                Assert.That(world.Construction.Ground.TryDrop(At(2), "wood", 4), Is.True);
                Assert.That(world.Facilities.TryRequestStock("work-facility", "wood", 4), Is.True);
                Assert.That(world.Construction.Workforce.TryAdd("porter", At(0), 4), Is.True);
                Until(world, () => loaded ? Worker(world, "porter").Bag.Count("wood") == 4 :
                    Worker(world, "porter").Stage == ConstructionWorkerStage.ToRestockSupply);
                Assert.That(Worker(world, "porter").SourceId, Does.StartWith("$ground:"));
                var saved = JsonUtility.FromJson<GridWorldSaveData>(JsonUtility.ToJson(GridWorldPersistence.CaptureForSceneReload(world)));
                Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved, world, out var restored, out var reason), Is.True, reason);
                world = restored;
                Until(world, () => Stored(world, "work-facility") == 4);
                Assert.That(Stored(world, "store"), Is.EqualTo(4), "The cheaper ground source supplies the explicit demand directly.");
                Assert.That(world.Construction.Ground.PileSnapshots, Is.Empty);
                Assert.That(Worker(world, "porter").Bag.Total, Is.Zero);
            });
        }

        [Test]
        public void GroundDelivery_RespectsOtherPickup_AndPauseReleasesItsOwnReservation()
        {
            WithPassiveFacility(world =>
            {
                Assert.That(world.Construction.Ground.TryDrop(At(2), "wood", 4), Is.True);
                Assert.That(world.Construction.Ground.TryReservePickup(At(2), "wood", "other-job", 2, out var other), Is.True);
                Assert.That(world.Facilities.TryRequestStock("work-facility", "wood", 2), Is.True);
                Assert.That(world.Construction.Workforce.TryAdd("porter", At(0), 4), Is.True);
                Until(world, () => Worker(world, "porter").Stage == ConstructionWorkerStage.ToRestockSupply);
                Assert.That(world.Construction.Ground.PileSnapshots.Single().Inventory.Available("wood"), Is.Zero);
                Assert.That(world.Construction.Workforce.SetPaused("porter", true), Is.True);
                Assert.That(world.Construction.Ground.PileSnapshots.Single().Inventory.Available("wood"), Is.EqualTo(2));
                Assert.That(world.Construction.Ground.PileSnapshots.Single().Inventory.Count("wood"), Is.EqualTo(4));
                Assert.That(world.Construction.Workforce.SetPaused("porter", false), Is.True);
                Until(world, () => Stored(world, "work-facility") == 2);
                Assert.That(world.Construction.Ground.PileSnapshots.Single().Inventory.Count("wood"), Is.EqualTo(2));
                Assert.That(world.Construction.Ground.PileSnapshots.Single().Inventory.Available("wood"), Is.Zero);
                other.Release();
                Assert.That(world.Construction.Ground.PileSnapshots.Single().Inventory.Available("wood"), Is.EqualTo(2));
            });
        }

        public static void RunDirectGroundDeliveryContracts()
        {
            var tests = new GroundHaulRoutingContractTests();
            tests.ExplicitReplenishment_PicksGroundDirectly_AndRestoresPickupOrLoadedDelivery(false);
            tests.ExplicitReplenishment_PicksGroundDirectly_AndRestoresPickupOrLoadedDelivery(true);
            tests.GroundDelivery_RespectsOtherPickup_AndPauseReleasesItsOwnReservation();
            tests.Construction_UsesGroundMaterialsWithoutIntermediateStorage();
            Debug.Log("DIRECT_GROUND_DELIVERY_CONTRACTS=PASS 4 cases: direct replenishment, pickup/loaded restore, competing reservation, cancellation, direct construction");
        }

        [Test]
        public void Construction_UsesGroundMaterialsWithoutIntermediateStorage()
        {
            var world = World(14);
            Assert.That(world.Facilities.TryDefineTable("ground-build", 1, 2,
                new BuildSpecification(1, new[] { new ConstructionMaterial("wood", 2) })), Is.True);
            Assert.That(world.Construction.Ground.TryDrop(At(2), "wood", 2), Is.True);
            Assert.That(world.Construction.TryStart("build", "ground-build", At(8), 0, out var reason), Is.True, reason);
            Assert.That(world.Construction.Workforce.TryAdd("builder", At(0), 4), Is.True);
            Until(world, () => world.Facilities.TryGetSnapshot("build", out _));
            Assert.That(world.Construction.Ground.PileSnapshots, Is.Empty);
            Assert.That(Worker(world, "builder").Bag.Total, Is.Zero);
            Assert.That(world.Construction.SupplySnapshots.Sum(s => s.Inventory.Total), Is.Zero);
        }

        [Test]
        public void PassiveWorkInventory_StillSuppliesConstructionAndAcceptsExplicitReplenishment_AcrossJsonRestore()
        {
            WithPassiveFacility(world =>
            {
                Assert.That(world.Facilities.TryDepositItem("work-facility", "wood", 2), Is.True);
                Assert.That(world.Facilities.TryDefineTable("routing:wood-job", 1, 2,
                    new BuildSpecification(1, new[] { new ConstructionMaterial("wood", 2) })), Is.True);
                Assert.That(world.Construction.TryStart("job", "routing:wood-job", At(7), 0, out var reason), Is.True, reason);
                Assert.That(world.Construction.Workforce.TryAdd("porter", At(0), 4), Is.True);
                Until(world, () => world.Facilities.TryGetSnapshot("job", out _));
                Assert.That(Stored(world, "work-facility"), Is.Zero);
                Assert.That(Stored(world, "store"), Is.Zero);
                Assert.That(world.Construction.TryDepositSupply("store", "wood", 2), Is.True);
                Assert.That(world.Facilities.TryRequestStock("work-facility", "wood", 2), Is.True);
                Until(world, () => Stored(world, "work-facility") == 2);
                Assert.That(Stored(world, "store"), Is.Zero);
                var saved = JsonUtility.FromJson<GridWorldSaveData>(JsonUtility.ToJson(GridWorldPersistence.CaptureForSceneReload(world)));
                Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved, world, out var restored, out reason), Is.True, reason);
                Assert.That(Stored(restored, "work-facility"), Is.EqualTo(2));
                Assert.That(Stored(restored, "store"), Is.Zero);
                Assert.That(Worker(restored, "porter").Bag.Total, Is.Zero);
                Assert.That(restored.Construction.Ground.PileSnapshots, Is.Empty);
                Assert.That(restored.Facilities.TryGetSnapshot("job", out _), Is.True);
            });
        }

        [Test]
        public void GroundHaul_SkipsInaccessibleNearStore_UsesCheapestReachableStore_AndRestoresLoadedCargo()
        {
            var world = World(15);
            Boundary(world, 4, BoundaryKind.Wall); Boundary(world, 5, BoundaryKind.Wall);
            Assert.That(world.TryAddTraversalLink(new TraversalLink("bypass", At(3), At(5), TraversalKind.Portal, 100), out _), Is.True);
            Assert.That(world.Construction.TryAddSupply("blocked", At(4), 8, out var reason), Is.True, reason);
            Assert.That(world.Construction.TryAddSupply("cheapest", At(8), 4, out reason), Is.True, reason);
            Assert.That(world.Construction.TryAddSupply("farther", At(12), 8, out reason), Is.True, reason);
            Assert.That(world.Construction.Ground.TryDrop(At(1), "wood", 6), Is.True);
            Assert.That(world.Construction.Workforce.TryAdd("other", At(6), 2), Is.True);
            Until(world, () => Worker(world, "other").Stage == ConstructionWorkerStage.GroundPickup);
            Assert.That(world.Construction.Ground.PileSnapshots.Single().Inventory.Available("wood"), Is.EqualTo(4));
            Assert.That(world.Construction.Workforce.TryAdd("porter", At(2), 4), Is.True);
            Until(world, () => Worker(world, "porter").Bag.Count("wood") == 2);
            Assert.That(world.Construction.Ground.PileSnapshots.Single().Inventory.Count("wood"), Is.EqualTo(4));
            Assert.That(world.Construction.Ground.PileSnapshots.Single().Inventory.Available("wood"), Is.EqualTo(2));
            Assert.That(Worker(world, "other").Bag.Total, Is.Zero);
            var saved = JsonUtility.FromJson<GridWorldSaveData>(JsonUtility.ToJson(GridWorldPersistence.CaptureForSceneReload(world)));
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved, world, out var restored, out reason), Is.True, reason);
            world = restored;
            Assert.That(Worker(world, "porter").Bag.Count("wood"), Is.EqualTo(2));
            Until(world, () => Stored(world, "cheapest") == 4);
            Assert.That(Stored(world, "blocked"), Is.Zero);
            Assert.That(Stored(world, "farther"), Is.Zero);
            Assert.That(Stored(world, "cheapest"), Is.EqualTo(4), "The two original inbound promises must share the four-unit capacity.");
        }

        [Test]
        public void GroundHaul_DirectedLinksChooseThePickupFaceWithAnOutboundRoute_AndWallChangeEnablesANewPlan()
        {
            var world = World(11);
            for (int x = 1; x < 11; x++) if (x != 4 && x != 5 && x != 9) Boundary(world, x, BoundaryKind.Wall);
            var barrier = new Footprint(new[] { At(0) }, OccupancyLayer.Structure, blocksMovement: true);
            Assert.That(world.TryPlace(new PlacementRequest("blocked-pile-cell", At(4), barrier), out _, out _), Is.True);
            Assert.That(world.TryAddTraversalLink(new TraversalLink("cheap-stranded-face", At(0), At(3), TraversalKind.Portal, 100, false), out _), Is.True);
            Assert.That(world.TryAddTraversalLink(new TraversalLink("viable-face", At(0), At(5), TraversalKind.Portal, 200, false), out _), Is.True);
            Assert.That(world.TryAddTraversalLink(new TraversalLink("delivery", At(5), At(8), TraversalKind.Portal, 100, false), out _), Is.True);
            Assert.That(world.Construction.TryAddSupply("unreachable-alternative", At(10), 4, out var reason), Is.True, reason);
            Assert.That(world.Grid.GetBoundary(new BoundaryCoord(10, 0, BoundaryAxis.Vertical)).Kind, Is.EqualTo(BoundaryKind.Wall));
            Assert.That(world.Grid.Contains(At(11)), Is.False);
            Assert.That(world.Construction.TryAddSupply("store", At(9), 4, out reason), Is.True, reason);
            Assert.That(world.Construction.Ground.TryDrop(At(4), "wood", 2), Is.True);
            Assert.That(world.Construction.Workforce.TryAdd("first", At(0), 2), Is.True);
            Until(world, () => Stored(world, "store") == 2);
            Assert.That(Stored(world, "unreachable-alternative"), Is.Zero);
            Assert.That(Worker(world, "first").Bag.Total, Is.Zero);
            Assert.That(world.Construction.Workforce.SetPaused("first", true), Is.True);
            Assert.That(world.TryRemoveTraversalLink("delivery", out _), Is.True);
            Assert.That(world.Construction.Ground.TryDrop(At(4), "wood", 2), Is.True);
            Assert.That(world.Construction.Workforce.TryAdd("second", At(0), 2), Is.True);
            for (int i = 0; i < 40; i++) world.Tick(.05, Ambient);
            Assert.That(Worker(world, "second").Bag.Total, Is.Zero);
            Assert.That(Worker(world, "second").Cell, Is.EqualTo(At(0)));
            Assert.That(Stored(world, "store"), Is.EqualTo(2));
            for (int x = 6; x <= 8; x++) Boundary(world, x, BoundaryKind.Open);
            Until(world, () => Stored(world, "store") == 4);
            Assert.That(Stored(world, "unreachable-alternative"), Is.Zero);
            Assert.That(world.Construction.Ground.PileSnapshots, Is.Empty);
            Assert.That(Worker(world, "second").Bag.Total, Is.Zero);
        }
    }
}
