using System;
using System.Collections;
using System.Linq;
using DungeonStory.World.Authoring;
using DungeonStory.World.Content;
using DungeonStory.World.Environment;
using DungeonStory.World.Industry;
using DungeonStory.World.Persistence;
using DungeonStory.World.Presentation;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UIElements;

namespace DungeonStory.Tests.WorldContracts
{
    [TestFixture]
    public sealed class WorldContentContractTests
    {
        private const string Folder = "Assets/Settings/World/SandboxContent/";
        private static T Asset<T>(string file) where T : ScriptableObject =>
            AssetDatabase.LoadAssetAtPath<T>(Folder + file + ".asset") ?? throw new InvalidOperationException("Missing authored example " + file);

        [Test]
        public static void SceneContentRegistersMultiCellTableAndHarvestSource()
        {
            var grid = AssetDatabase.LoadAssetAtPath<GridDefinitionSO>("Assets/Settings/World/GridSandbox.asset");
            var world = grid.CreateWorld();
            var definition = world.Facilities.Definitions.Single(f => f.Id == "commons-table");
            Assert.That(definition.Seats, Is.EqualTo(6));
            Assert.That(definition.Shape.Count, Is.EqualTo(6));
            Assert.That(definition.Construction.Quantity("wood"), Is.EqualTo(4));
            Assert.That(world.Construction.Ground.HarvestDefinitions.Single(s => s.Id == "source:grass").Item, Is.EqualTo("resource:grass-straw"));
            Assert.That(world.Facilities.MatchesItem("survival:preserved_food", "#food"), Is.True);
            Assert.That(world.Environment.TryGetChannel("gas.metal-fumes", out var fumes), Is.True);
            Assert.That(fumes.OverlayColor.HasValue, Is.True);
            Assert.That(world.Construction.TryStart("wide-table", definition.Id, new CellCoord(2, 0), 0, out var reason), Is.True, reason);
            Assert.That(world.Grid.TryGetPlacement("wide-table", out var table), Is.True);
            Assert.That(table.GetCell(2), Is.EqualTo(new CellCoord(4, 0)));
            Assert.That(table.GetCell(5), Is.EqualTo(new CellCoord(4, 1)));
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(GridWorldPersistence.CaptureForSceneReload(world), world, out var restored, out reason), Is.True, reason);
            Assert.That(restored.Construction.Ground.HarvestDefinitions.Any(h => h.Id == "source:grass"), Is.True);
            Assert.That(restored.Facilities.MatchesItem("survival:preserved_food", "#food"), Is.True);
        }

        [Test]
        public static void SceneTableUsesCatalogBlueprintAndExplicitConstruction()
        {
            var grid = ScriptableObject.CreateInstance<GridDefinitionSO>();
            var catalog = UnityEngine.Object.Instantiate(Asset<WorldContentCatalogSO>("WorldCatalog"));
            var blueprint = ScriptableObject.CreateInstance<FacilityBlueprintSO>();
            var seats = ScriptableObject.CreateInstance<FacilitySeatsSO>();
            var inventory = ScriptableObject.CreateInstance<FacilityInventorySO>();
            var unknown = ScriptableObject.CreateInstance<WorldItemSO>();
            unknown.name = "missing:material";
            try
            {
                using var content = new SerializedObject(catalog);
                var registered = content.FindProperty("items");
                WorldItemSO Item(string id) => Enumerable.Range(0, registered.arraySize)
                    .Select(index => registered.GetArrayElementAtIndex(index).objectReferenceValue as WorldItemSO)
                    .Single(item => item.Id == id);
                using var seatData = new SerializedObject(seats);
                seatData.FindProperty("count").intValue = 3; seatData.ApplyModifiedPropertiesWithoutUndo();
                using var inventoryData = new SerializedObject(inventory);
                inventoryData.FindProperty("capacity").intValue = 8; inventoryData.ApplyModifiedPropertiesWithoutUndo();
                using var table = new SerializedObject(blueprint);
                table.FindProperty("id").stringValue = "scene-table";
                table.FindProperty("buildSeconds").floatValue = 3;
                var features = table.FindProperty("features"); features.arraySize = 2;
                features.GetArrayElementAtIndex(0).objectReferenceValue = seats;
                features.GetArrayElementAtIndex(1).objectReferenceValue = inventory;
                var materials = table.FindProperty("materials"); materials.arraySize = 1;
                var material = materials.GetArrayElementAtIndex(0);
                material.FindPropertyRelative("item").objectReferenceValue = Item("wood");
                material.FindPropertyRelative("units").intValue = 6;
                table.ApplyModifiedPropertiesWithoutUndo();
                var facilities = content.FindProperty("facilities"); int index = facilities.arraySize++;
                facilities.GetArrayElementAtIndex(index).objectReferenceValue = blueprint;
                content.ApplyModifiedPropertiesWithoutUndo();
                using var data = new SerializedObject(grid);
                data.FindProperty("content").objectReferenceValue = catalog;
                data.ApplyModifiedPropertiesWithoutUndo();
                var world = grid.CreateWorld();
                Assert.That(world.Construction.TryStart("new-site", "scene-table", default, 0, out var error), Is.True, error);
                var site = world.Construction.SiteSnapshots.Single();
                Assert.That(site.WorkRequired, Is.EqualTo(3));
                Assert.That(site.RemainingNeed("wood"), Is.EqualTo(6));

                table.FindProperty("buildSeconds").floatValue = 7;
                table.FindProperty("requiresEnclosedRoom").boolValue = true;
                material.FindPropertyRelative("item").objectReferenceValue = Item("stone");
                material.FindPropertyRelative("units").intValue = 2;
                table.ApplyModifiedPropertiesWithoutUndo();
                world = grid.CreateWorld();
                var build = world.Facilities.Definitions.Single(f => f.Id == "scene-table").Construction;
                Assert.That(build.Seconds, Is.EqualTo(7));
                Assert.That(build.Quantity("stone"), Is.EqualTo(2));
                Assert.That(build.Quantity("wood"), Is.Zero);
                Assert.That(world.Construction.CanStart("enclosed-site", "scene-table", default, 0, out error), Is.False);
                Assert.That(error, Does.Contain("enclosed"));

                using var unknownData = new SerializedObject(unknown);
                unknownData.FindProperty("id").stringValue = "missing:material"; unknownData.ApplyModifiedPropertiesWithoutUndo();
                material.FindPropertyRelative("item").objectReferenceValue = unknown;
                table.ApplyModifiedPropertiesWithoutUndo();
                var invalid = Assert.Throws<ArgumentException>(() => grid.CreateWorld());
                Assert.That(invalid.Message, Does.Contain("missing:material"));
            }
            finally
            {
                foreach (var value in new UnityEngine.Object[] { grid, catalog, blueprint, seats, inventory, unknown })
                    UnityEngine.Object.DestroyImmediate(value);
            }
        }

        [Test]
        public static void OutdoorGasRequiresTheRegisteredGasAsset()
        {
            var grid = ScriptableObject.CreateInstance<GridDefinitionSO>();
            var channel = Asset<EnvironmentChannelSO>("Toxic gas");
            var duplicate = UnityEngine.Object.Instantiate(channel);
            try
            {
                using var data = new SerializedObject(grid);
                data.FindProperty("content").objectReferenceValue = Asset<WorldContentCatalogSO>("WorldCatalog");
                var settings = data.FindProperty("outdoorGases");
                settings.arraySize = 1;
                var reference = settings.GetArrayElementAtIndex(0).FindPropertyRelative("channel");
                reference.objectReferenceValue = channel;
                data.ApplyModifiedPropertiesWithoutUndo();
                Assert.DoesNotThrow(() => grid.CreateWorld());

                reference.objectReferenceValue = duplicate;
                data.ApplyModifiedPropertiesWithoutUndo();
                Assert.That(Assert.Throws<ArgumentException>(() => grid.CreateWorld()).Message, Does.Contain(duplicate.name));

                reference.objectReferenceValue = Asset<EnvironmentChannelSO>("RoomHeat");
                data.ApplyModifiedPropertiesWithoutUndo();
                Assert.That(Assert.Throws<ArgumentException>(() => grid.CreateWorld()).Message, Does.Contain("temperature"));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(duplicate);
                UnityEngine.Object.DestroyImmediate(grid);
            }
        }

        [Test]
        public static void KilnConsumesTypedMaterialsOnlyWhileProcessing()
        {
            var world = Asset<WorldContentCatalogSO>("WorldCatalog").CreateWorld(6, 3, new CellData(TerrainKind.Ground, CellArea.Interior));
            OperateKiln(world);
        }

        [Test]
        public static void OlderWorldGainsNewFacilityGasWithoutLosingExistingConcentrations()
        {
            var cell = new CellData(TerrainKind.Ground, CellArea.Interior);
            const string oldGas = "gas.old-dust", newGas = "gas.metal-fumes";
            var older = new GridWorld(6, 3, cell, new[] { new GasDefinition(oldGas, 0, 0, halfLifeSeconds: 0) });
            older.Tick(1, new EnvironmentStepInputs(20, 70, new[] { new EnvironmentSource(default, oldGas, 25) }));
            Assert.That(older.Environment.Query.TryGetValue(oldGas, default, out float original), Is.True);
            Assert.That(original, Is.GreaterThan(1));
            var save = GridWorldPersistence.CaptureForSceneReload(older);
            var scene = Asset<WorldContentCatalogSO>("WorldCatalog").CreateWorld(6, 3, cell);
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(save, scene, out var restored, out var reason), Is.True, reason);
            Assert.That(restored.Environment.Query.TryGetValue(oldGas, default, out float retained), Is.True);
            Assert.That(retained, Is.EqualTo(original).Within(.51f));
            Assert.That(restored.Environment.Query.TryGetValue(newGas, default, out float initial), Is.True);
            Assert.That(initial, Is.Zero);
            OperateKiln(restored);
            var nextSave = GridWorldPersistence.CaptureForSceneReload(restored);
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(nextSave, scene, out _, out reason), Is.True, reason);

            var gasRecord = save.environment.Single(record => record.id == "gas");
            gasRecord.payload = gasRecord.payload.Replace(oldGas, newGas);
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(save, scene, out var rejected, out reason), Is.False);
            Assert.That(rejected, Is.Null);
            Assert.That(reason, Does.Contain("gas"));
        }

        private static void OperateKiln(GridWorld world)
        {
            var industry = world.Facilities;
            var air = new EnvironmentStepInputs(20, 70);
            Assert.That(industry.TryPlaceForSetup("fuelled", "wood-generator", new CellCoord(0, 0), 0, out var reason), Is.True, reason);
            Assert.That(industry.TryPlaceForSetup("kiln", "smelting-kiln", new CellCoord(3, 0), 0, out reason), Is.True, reason);
            Assert.That(industry.TryDepositItem("fuelled", "wood", 2), Is.True);
            Assert.That(industry.TryDepositItem("kiln", "survival:preserved_food", 1), Is.False);
            world.Tick(.5, air);
            var kilnCell = new CellCoord(3, 0);
            Assert.That(world.Environment.Query.TryGetValue("gas.metal-fumes", kilnCell, out float idle), Is.True);
            Assert.That(idle, Is.Zero);
            Assert.That(industry.TryDepositItem("kiln", "wood", 1), Is.True);
            Assert.That(industry.TryDepositItem("kiln", "ore", 2), Is.True);
            world.Tick(2.25, air);
            Assert.That(industry.TryGetSnapshot("kiln", out var kiln), Is.True);
            Assert.That(kiln.Inventory.Count("ingot"), Is.EqualTo(1));
            Assert.That(kiln.Inventory.Count("slag"), Is.EqualTo(1));
            Assert.That(kiln.Inventory.Count("ore"), Is.Zero);
            Assert.That(world.Environment.Query.TryGetValue("gas.metal-fumes", kilnCell, out var running), Is.True);
            Assert.That(running, Is.GreaterThan(0));
        }

        [Test]
        public static void CatalogRejectsMissingAndConflictingReferences()
        {
            var catalog = UnityEngine.Object.Instantiate(Asset<WorldContentCatalogSO>("WorldCatalog"));
            var cell = new CellData(TerrainKind.Ground, CellArea.Interior);
            try
            {
                using var properties = new SerializedObject(catalog);
                var list = properties.FindProperty("items");
                var first = list.GetArrayElementAtIndex(0);
                var original = first.objectReferenceValue;
                first.objectReferenceValue = null;
                properties.ApplyModifiedPropertiesWithoutUndo();
                Assert.Throws<ArgumentException>(() => catalog.CreateWorld(3, 1, cell));
                first.objectReferenceValue = list.GetArrayElementAtIndex(1).objectReferenceValue;
                properties.ApplyModifiedPropertiesWithoutUndo();
                Assert.Throws<ArgumentException>(() => catalog.CreateWorld(3, 1, cell));
                var unregisteredTwin = UnityEngine.Object.Instantiate(original);
                try
                {
                    // Recipes still refer to the original asset. A matching ID does not authorize a different reference.
                    first.objectReferenceValue = unregisteredTwin;
                    properties.ApplyModifiedPropertiesWithoutUndo();
                    Assert.Throws<ArgumentException>(() => catalog.CreateWorld(3, 1, cell));
                }
                finally { UnityEngine.Object.DestroyImmediate(unregisteredTwin); }
                first.objectReferenceValue = original;
                properties.ApplyModifiedPropertiesWithoutUndo();
                // All rows are well formed, but every blueprint must point to items in this catalog.
                list.ClearArray();
                properties.ApplyModifiedPropertiesWithoutUndo();
                Assert.Throws<ArgumentException>(() => catalog.CreateWorld(3, 1, cell));
            }
            finally { UnityEngine.Object.DestroyImmediate(catalog); }
        }

        public static void Verify()
        {
            SceneContentRegistersMultiCellTableAndHarvestSource();
            RotatedWorklightPreviewMatchesInstalledPowerConnection();
            SceneTableUsesCatalogBlueprintAndExplicitConstruction();
            OutdoorGasRequiresTheRegisteredGasAsset();
            KilnConsumesTypedMaterialsOnlyWhileProcessing();
            OlderWorldGainsNewFacilityGasWithoutLosingExistingConcentrations();
            CatalogRejectsMissingAndConflictingReferences();
            AuthoredFluidIntakePreservesBlockedLotsThroughReload();
            WarehouseRecipeSupportsManualWithdrawal();
            PrioritySurvivesFuelledGeneratorReloadAndExhaustion();
            VerifyBeltCargo();
        }

        [Test]
        public static void RotatedWorklightPreviewMatchesInstalledPowerConnection()
        {
            var grid = AssetDatabase.LoadAssetAtPath<GridDefinitionSO>("Assets/Settings/World/GridSandbox.asset");
            var world = grid.CreateWorld();
            var facilities = world.Facilities;
            var neighbour = new CellCoord(2, 0);
            var target = new CellCoord(3, 0);
            const int rotation = 1, westLocalSide = 1;

            Assert.That(facilities.TryPlaceForSetup("pipe", "pipe", neighbour, 0, out var reason), Is.True, reason);
            Assert.That(world.Construction.CanStart("light", "wired-worklight", target, rotation, out _), Is.False);
            Assert.That(facilities.TryPlaceForSetup("light", "wired-worklight", target, rotation, out reason), Is.True, reason);
            Assert.That(facilities.TryGetConnectedSnapshot("light", PortMedium.Power, westLocalSide, out _), Is.False);
            Assert.That(world.TryRemove("light", out _, out var failure), Is.True, failure.ToString());
            Assert.That(world.TryRemove("pipe", out _, out failure), Is.True, failure.ToString());

            Assert.That(facilities.TryPlaceForSetup("wire", "wire", neighbour, 0, out reason), Is.True, reason);
            Assert.That(world.Construction.CanStart("light", "wired-worklight", target, rotation, out reason), Is.True, reason);
            Assert.That(facilities.TryPlaceForSetup("light", "wired-worklight", target, rotation, out reason), Is.True, reason);
            Assert.That(facilities.TryGetConnectedSnapshot("light", PortMedium.Power, westLocalSide, out var connected), Is.True);
            Assert.That(connected.Id, Is.EqualTo("wire"));
        }

        public static void VerifyBeltCargo()
        {
            EjectorDefaultRequiresACountedItem();
            ReplenishmentUsesFinalTransportStrategyAndCountedItems();
            RemovingReservedBeltCargoClearsShipmentBeforeSaving(false);
            RemovingReservedBeltCargoClearsShipmentBeforeSaving(true);
            BufferedSorterCountsAllCargoByItsActualRoute();
            AuthoredSorterUsesItsRotatedOutputsThroughReload();
            BeltSideRoutesShipmentThroughReload(FacilityPortSides.Left, 0, 1);
            BeltSideRoutesShipmentThroughReload(FacilityPortSides.Right, 2, 3);
            FluidSideSendsTheWholeLot(TransportRole.Pipe, FacilityPortSides.Right, 1, 3);
            FluidSideSendsTheWholeLot(TransportRole.FluidSource, FacilityPortSides.Left, 3, 1);
            PlainTransportRequiresOneOutput(FacilityPortSides.None);
            PlainTransportRequiresOneOutput(FacilityPortSides.Forward | FacilityPortSides.Left);
            RejectedInputDoesNotReserveStockAndInvalidClaimsAreRejected();
            UnsupportedLegacySavePreservesLiveCargoAndReservations();
            MultiplePortsOnOneReceiverConsumeOnlyTheSelectedOffer();
        }

        [Test]
        public static void ReplenishmentUsesFinalTransportStrategyAndCountedItems()
        {
            var sorting = ScriptableObject.CreateInstance<FacilityBeltSortingSO>();
            try
            {
                using var sorter = new SerializedObject(sorting);
                sorter.FindProperty("initialItem").objectReferenceValue = Asset<WorldItemSO>("Wood");
                sorter.ApplyModifiedPropertiesWithoutUndo();

                GridWorld Create(WorldItemSO item, bool sort) => CreateBeltWorld(TransportRole.Storage, 4, 1, blueprint =>
                {
                    var features = blueprint.FindProperty("features");
                    using var fields = new SerializedObject(features.GetArrayElementAtIndex(0).objectReferenceValue);
                    var targets = fields.FindProperty("replenishmentTargets");
                    targets.arraySize = 1;
                    var target = targets.GetArrayElementAtIndex(0);
                    target.FindPropertyRelative("item").objectReferenceValue = item;
                    target.FindPropertyRelative("units").intValue = 4;
                    fields.ApplyModifiedPropertiesWithoutUndo();
                    if (sort) features.GetArrayElementAtIndex(1).objectReferenceValue = sorting;
                });

                foreach (var item in new[] { Asset<WorldItemSO>("Wood"), Asset<WorldItemSO>("Longsword") })
                {
                    var facilities = Create(item, false).Facilities;
                    Assert.That(facilities.TryPlaceForSetup("stock", "pickup-belt", default, 0, out var reason), Is.True, reason);
                    Assert.That(facilities.RequestedStock("stock", item.Id), Is.EqualTo(4));
                    var belt = Assert.Throws<ArgumentException>(() => Create(item, true));
                    Assert.That(belt.Message, Does.Contain("pickup-belt").And.Contain(item.Id));
                }
            }
            finally { UnityEngine.Object.DestroyImmediate(sorting); }
        }

        [Test]
        public static void EjectorDefaultRequiresACountedItem()
        {
            var item = ScriptableObject.CreateInstance<WorldItemSO>();
            item.name = "ore";
            var catalog = ScriptableObject.CreateInstance<WorldContentCatalogSO>();
            var blueprint = ScriptableObject.CreateInstance<FacilityBlueprintSO>();
            var inventory = ScriptableObject.CreateInstance<FacilityInventorySO>();
            try
            {
                using var itemData = new SerializedObject(item);
                itemData.FindProperty("id").stringValue = "ore";
                var handling = itemData.FindProperty("handling");
                handling.intValue = (int)WorldItemHandling.Individual;
                itemData.ApplyModifiedPropertiesWithoutUndo();
                using var catalogData = new SerializedObject(catalog);
                var items = catalogData.FindProperty("items");
                items.arraySize = 1;
                items.GetArrayElementAtIndex(0).objectReferenceValue = item;
                using var inventoryData = new SerializedObject(inventory);
                inventoryData.FindProperty("transport").intValue = (int)TransportRole.Ejector;
                inventoryData.FindProperty("capacity").intValue = 1;
                inventoryData.FindProperty("initialDispatchItem").objectReferenceValue = item;
                inventoryData.FindProperty("beltIn").intValue = (int)FacilityPortSides.Rear;
                inventoryData.FindProperty("beltOut").intValue = (int)FacilityPortSides.Forward;
                inventoryData.ApplyModifiedPropertiesWithoutUndo();
                using var blueprintData = new SerializedObject(blueprint);
                blueprintData.FindProperty("id").stringValue = "ejector";
                blueprintData.FindProperty("buildSeconds").floatValue = 1;
                var materials = blueprintData.FindProperty("materials"); materials.arraySize = 1;
                materials.GetArrayElementAtIndex(0).FindPropertyRelative("item").objectReferenceValue = item;
                materials.GetArrayElementAtIndex(0).FindPropertyRelative("units").intValue = 1;
                var features = blueprintData.FindProperty("features"); features.arraySize = 1;
                features.GetArrayElementAtIndex(0).objectReferenceValue = inventory;
                blueprintData.ApplyModifiedPropertiesWithoutUndo();
                var facilities = catalogData.FindProperty("facilities"); facilities.arraySize = 1;
                facilities.GetArrayElementAtIndex(0).objectReferenceValue = blueprint;
                catalogData.ApplyModifiedPropertiesWithoutUndo();

                var cell = new CellData(TerrainKind.Ground, CellArea.Interior);
                var conflict = Assert.Throws<ArgumentException>(() => catalog.CreateWorld(1, 1, cell));
                Assert.That(conflict.Message, Does.Contain("ore"));

                handling.intValue = (int)WorldItemHandling.Counted;
                itemData.ApplyModifiedPropertiesWithoutUndo();
                var world = catalog.CreateWorld(1, 1, cell);
                Assert.That(world.Facilities.TryPlaceForSetup("sender", "ejector", default, 0, out var reason), Is.True, reason);
                var saved = GridWorldPersistence.CaptureForSceneReload(world);
                Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved, world, out var restored, out reason), Is.True, reason);
                Assert.That(restored.Facilities.TryGetSnapshot("sender", out var sender), Is.True);
                Assert.That(sender.Item, Is.EqualTo("ore"));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(catalog);
                UnityEngine.Object.DestroyImmediate(item);
                UnityEngine.Object.DestroyImmediate(blueprint);
                UnityEngine.Object.DestroyImmediate(inventory);
            }
        }

        private static GridWorld AuthoredBeltWorld(TransportRole transport, int capacity, int height = 1)
        {
            var world = CreateBeltWorld(transport, capacity, height);
            void Place(string id, string kind, int x) =>
                Assert.That(world.Facilities.TryPlaceForSetup(id, kind, new CellCoord(x, 0), 0, out var reason), Is.True, reason);
            Place("source", "warehouse", 0);
            Place("sender", "ejector", 1);
            Place("belt", "pickup-belt", 2);
            Place("bin", "warehouse", 3);
            return world;
        }

        private static GridWorld CreateBeltWorld(TransportRole transport, int capacity, int height,
            Action<SerializedObject> editShape = null, FacilityPortSides? outputs = null)
        {
            var inventory = ScriptableObject.CreateInstance<FacilityInventorySO>();
            var sorting = transport == TransportRole.BeltSorter ? ScriptableObject.CreateInstance<FacilityBeltSortingSO>() : null;
            var blueprint = UnityEngine.Object.Instantiate(Asset<FacilityBlueprintSO>("AreaLamp"));
            try
            {
                using (var edit = new SerializedObject(inventory))
                {
                    edit.FindProperty("transport").intValue = (int)transport;
                    edit.FindProperty("capacity").intValue = capacity;
                    edit.FindProperty("beltIn").intValue = (int)FacilityPortSides.Rear;
                    var defaults = transport == TransportRole.Belt ? FacilityPortSides.Forward : FacilityPortSides.Forward | FacilityPortSides.Left;
                    edit.FindProperty("beltOut").intValue = (int)(outputs ?? defaults);
                    edit.FindProperty("offersHauling").boolValue = true;
                    edit.ApplyModifiedPropertiesWithoutUndo();
                }
                using (var edit = new SerializedObject(blueprint))
                {
                    edit.FindProperty("id").stringValue = "pickup-belt";
                    var features = edit.FindProperty("features");
                    features.arraySize = sorting ? 3 : 2;
                    features.GetArrayElementAtIndex(0).objectReferenceValue = inventory;
                    features.GetArrayElementAtIndex(1).objectReferenceValue = Asset<FacilitySeatsSO>("SixSeats");
                    if (sorting)
                    {
                        using var sorterData = new SerializedObject(sorting);
                        sorterData.FindProperty("initialItem").objectReferenceValue = Asset<WorldItemSO>("Ore");
                        sorterData.ApplyModifiedPropertiesWithoutUndo();
                        features.GetArrayElementAtIndex(2).objectReferenceValue = sorting;
                    }
                    editShape?.Invoke(edit);
                    edit.ApplyModifiedPropertiesWithoutUndo();
                }
                return WorldWith(blueprint, 10, height);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(blueprint);
                UnityEngine.Object.DestroyImmediate(inventory);
                if (sorting) UnityEngine.Object.DestroyImmediate(sorting);
            }
        }

        [TestCase(FacilityPortSides.Left, 0, 1)]
        [TestCase(FacilityPortSides.Right, 2, 3)]
        public static void BeltSideRoutesShipmentThroughReload(FacilityPortSides output, int rotation, int side)
        {
            var world = CreateBeltWorld(TransportRole.Belt, 1, 2, outputs: output);
            var f = world.Facilities;
            Assert.That(world.TryChangeBoundary(new BoundaryCoord(2, 1, BoundaryAxis.Horizontal),
                new CellBoundary(BoundaryKind.Floor), out _, out _), Is.True);
            int step = rotation == 0 ? 1 : -1;
            Assert.That(f.TryPlaceForSetup("source", "warehouse", new CellCoord(2 - 2 * step, 0), 0, out var reason), Is.True, reason);
            Assert.That(f.TryPlaceForSetup("sender", "ejector", new CellCoord(2 - step, 0), rotation, out reason), Is.True, reason);
            Assert.That(f.TryPlaceForSetup("turn", "pickup-belt", new CellCoord(2, 0), rotation, out reason), Is.True, reason);
            Assert.That(f.TryPlaceForSetup("bin", "warehouse", new CellCoord(2, 1), 0, out reason), Is.True, reason);
            Assert.That(f.IsOutputConnected("turn", PortMedium.Belt, side), Is.True);
            Assert.That(f.TryDepositItem("source", "wood", 1), Is.True);
            Assert.That(f.ConfigureEjector("sender", "bin", "wood", 1, 10), Is.True);
            var air = new EnvironmentStepInputs(20, 70);
            world.Tick(.1, air);
            Assert.That(f.TryGetSnapshot("turn", out var turn), Is.True);
            Assert.That(turn.BeltOutputSide, Is.EqualTo(side));
            Assert.That(turn.ClaimId, Is.EqualTo("bin"));
            Assert.That(f.IncomingUnits("bin", "wood"), Is.EqualTo(1));
            var save = GridWorldPersistence.CaptureForSceneReload(world);
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(save, world, out var restored, out reason), Is.True, reason);
            Assert.That(restored.Facilities.IncomingUnits("bin", "wood"), Is.EqualTo(1));
            restored.Tick(.5, air);
            Assert.That(restored.Facilities.TryGetSnapshot("bin", out var bin), Is.True);
            Assert.That(bin.Inventory.Count("wood"), Is.EqualTo(1));
            Assert.That(restored.Facilities.IncomingUnits("bin", "wood"), Is.Zero);
        }

        private static GridWorld CreateFluidOutlet(TransportRole role, FacilityPortSides output)
        {
            var inventory = ScriptableObject.CreateInstance<FacilityInventorySO>();
            var blueprint = UnityEngine.Object.Instantiate(Asset<FacilityBlueprintSO>("AreaLamp"));
            try
            {
                using var fields = new SerializedObject(inventory);
                fields.FindProperty("transport").intValue = (int)role;
                fields.FindProperty("fluidCapacity").intValue = 8;
                fields.FindProperty("fluidOut").intValue = (int)output;
                fields.ApplyModifiedPropertiesWithoutUndo();
                using var edit = new SerializedObject(blueprint);
                edit.FindProperty("id").stringValue = "side-outlet";
                var features = edit.FindProperty("features");
                features.arraySize = 1;
                features.GetArrayElementAtIndex(0).objectReferenceValue = inventory;
                edit.ApplyModifiedPropertiesWithoutUndo();
                return WorldWith(blueprint, 2);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(blueprint);
                UnityEngine.Object.DestroyImmediate(inventory);
            }
        }

        [TestCase(TransportRole.Pipe, FacilityPortSides.Right, 1, 3)]
        [TestCase(TransportRole.FluidSource, FacilityPortSides.Left, 3, 1)]
        public static void FluidSideSendsTheWholeLot(TransportRole role, FacilityPortSides output, int rotation, int side)
        {
            var world = CreateFluidOutlet(role, output);
            var f = world.Facilities;
            Assert.That(f.TryPlaceForSetup("outlet", "side-outlet", default, rotation, out var reason), Is.True, reason);
            Assert.That(f.TryPlaceForSetup("sink", "tank", new CellCoord(1, 0), 0, out reason), Is.True, reason);
            Assert.That(f.IsOutputConnected("outlet", PortMedium.Pipe, side), Is.True);
            Assert.That(f.TryFillFluid("outlet", "water", 2, "spring", "clean"), Is.True);
            world.Tick(.2, new EnvironmentStepInputs(20, 70));
            Assert.That(f.TryGetSnapshot("outlet", out var outlet), Is.True);
            Assert.That(outlet.FluidUnits, Is.Zero);
            Assert.That(outlet.FluidTransferSide, Is.EqualTo(side));
            Assert.That(f.TryGetSnapshot("sink", out var sink), Is.True);
            Assert.That(sink.FluidUnits, Is.EqualTo(2));
            Assert.That(sink.FluidLots[0].Origin, Is.EqualTo("spring"));
        }

        [TestCase(FacilityPortSides.None)]
        [TestCase(FacilityPortSides.Forward | FacilityPortSides.Left)]
        public static void PlainTransportRequiresOneOutput(FacilityPortSides outputs)
        {
            var belt = Assert.Throws<ArgumentException>(() => CreateBeltWorld(TransportRole.Belt, 1, 1, outputs: outputs));
            Assert.That(belt.Message, Does.Contain("pickup-belt").And.Contain("beltOut"));
            var pipe = Assert.Throws<ArgumentException>(() => CreateFluidOutlet(TransportRole.Pipe, outputs));
            Assert.That(pipe.Message, Does.Contain("side-outlet").And.Contain("fluidOut"));
        }

        [TestCase(false)]
        [TestCase(true)]
        public static void RemovingReservedBeltCargoClearsShipmentBeforeSaving(bool eating)
        {
            var world = AuthoredBeltWorld(TransportRole.Belt, 1);
            var air = new EnvironmentStepInputs(20, 70);
            FacilitySnapshot Belt()
            {
                Assert.That(world.Facilities.TryGetSnapshot("belt", out var belt), Is.True);
                return belt;
            }
            string item = eating ? "meal" : "wood";
            Assert.That(world.Facilities.TryDepositItem("source", item, 1), Is.True);
            Assert.That(world.Facilities.ConfigureEjector("sender", "bin", item, 1, 10), Is.True);
            for (int i = 0; i < 10 && Belt().ClaimId == null; i++) world.Tick(.1, air);
            Assert.That(Belt().ClaimId, Is.EqualTo("bin"));
            Assert.That(world.Facilities.TryGetSnapshot("bin", out var bin), Is.True);
            Assert.That(world.Facilities.TryDepositItem("bin", "stone", bin.Inventory.Capacity), Is.True);
            Assert.That(world.Construction.Workforce.TryAdd("worker", new CellCoord(6, 0), 1), Is.True);
            if (eating)
            {
                Assert.That(world.Residents.TryEnroll("worker"), Is.True);
                for (int i = 0; i < 600 && Belt().OccupiedSeats == 0; i++) world.Tick(.1, air);
                Assert.That(Belt().OccupiedSeats, Is.EqualTo(1));
            }
            else
            {
                Assert.That(world.Construction.TryStart("site", "table", new CellCoord(8, 0), 0, out var reason), Is.True, reason);
                Assert.That(world.Construction.Workforce.SetExternalDispatch("worker", true), Is.True);
                Assert.That(world.Construction.Workforce.TryAssignSite("worker", "site"), Is.True);
            }
            Assert.That(Belt().Inventory.Available(item), Is.Zero);
            Assert.That(world.Facilities.TryWithdrawItem("belt", item, 1), Is.False);
            Assert.That(Belt().ClaimId, Is.EqualTo("bin"));

            var reserved = GridWorldPersistence.CaptureForSceneReload(world);
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(reserved, world, out var reloaded, out var error), Is.True, error);
            world = reloaded;
            Assert.That(Belt().ClaimId, Is.EqualTo("bin"));
            double hunger = eating ? ResidentNeedTests.Read(world, "worker", ResidentNeedTests.Hunger) : 0;
            for (int i = 0; i < 100 && Belt().Inventory.Total != 0; i++) world.Tick(.1, air);
            if (eating)
            {
                Assert.That(ResidentNeedTests.Read(world, "worker", ResidentNeedTests.Hunger), Is.GreaterThan(hunger));
                Assert.That(Belt().OccupiedSeats, Is.Zero);
            }
            else Assert.That(world.Construction.Workforce.WorkerSnapshots[0].Bag.Count("wood"), Is.EqualTo(1));
            Assert.That(Belt().Inventory.Total, Is.Zero);
            Assert.That(Belt().ClaimId, Is.Null);
            Assert.That(Belt().Credit, Is.Zero);
            var collected = GridWorldPersistence.CaptureForSceneReload(world);
            Assert.That(collected.industry.facilities.Single(f => f.id == "belt").claim, Is.Null);
            Assert.That(Belt().ClaimId, Is.Null);
        }

        [Test]
        public static void BufferedSorterCountsAllCargoByItsActualRoute()
        {
            var world = AuthoredBeltWorld(TransportRole.BeltSorter, 10, 2);
            var facilities = world.Facilities;
            var air = new EnvironmentStepInputs(20, 70);
            Assert.That(world.TryChangeBoundary(new BoundaryCoord(2, 1, BoundaryAxis.Horizontal),
                new CellBoundary(BoundaryKind.Floor), out _, out _), Is.True);
            Assert.That(facilities.TryPlaceForSetup("branch", "warehouse", new CellCoord(2, 1), 0, out var error), Is.True, error);
            Assert.That(facilities.TryDepositItem("belt", "ore", 3), Is.True);
            Assert.That(facilities.TryDepositItem("belt", "stone", 2), Is.True);
            Assert.That(facilities.TryDepositItem("belt", "wood", 2), Is.True);
            Assert.That(facilities.TryGetSnapshot("belt", out var sorter), Is.True);
            Assert.That(sorter.Definition.FilterMedium, Is.EqualTo(PortMedium.Belt));
            Assert.That(sorter.BeltOutputSide, Is.EqualTo(1));
            Assert.That(facilities.IncomingUnits("branch", "ore"), Is.EqualTo(3));
            Assert.That(facilities.IncomingUnits("bin", "wood"), Is.EqualTo(2));
            Assert.That(facilities.ConfigureFilter("belt", "stone"), Is.True);
            Assert.That(facilities.TryGetSnapshot("belt", out sorter), Is.True);
            Assert.That(sorter.BeltOutputSide, Is.EqualTo(0));
            Assert.That(facilities.IncomingUnits("branch", "ore"), Is.Zero);
            Assert.That(facilities.IncomingUnits("branch", "stone"), Is.EqualTo(2));
            Assert.That(facilities.IncomingUnits("bin", "ore"), Is.EqualTo(3));

            Assert.That(facilities.TryDepositItem("source", "wood", 4), Is.True);
            Assert.That(facilities.ConfigureEjector("sender", "bin", "wood", 2, 10), Is.True);
            world.Tick(.1, air);
            Assert.That(facilities.IncomingUnits("bin", "wood"), Is.EqualTo(2));
            Assert.That(facilities.TryGetSnapshot("bin", out var bin), Is.True);
            Assert.That(facilities.TryDepositItem("bin", "stone", bin.Inventory.Capacity - 5), Is.True);
            Assert.That(facilities.TryRequestStock("bin", "wood", 7), Is.True);
            world.Tick(.1, air);
            Assert.That(facilities.IncomingUnits("bin", "wood"), Is.EqualTo(2));

            Assert.That(facilities.TryWithdrawItem("belt", "ore", 1), Is.True);
            world.Tick(.1, air);
            Assert.That(facilities.IncomingUnits("bin", "wood"), Is.EqualTo(3));
            var saved = GridWorldPersistence.CaptureForSceneReload(world);
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved, world, out var restored, out error), Is.True, error);
            Assert.That(restored.Facilities.IncomingUnits("branch", "stone"), Is.EqualTo(2));
            Assert.That(restored.Facilities.IncomingUnits("bin", "ore"), Is.EqualTo(2));
            Assert.That(restored.Facilities.IncomingUnits("bin", "wood"), Is.EqualTo(3));
        }

        [Test]
        public static void AuthoredSorterUsesItsRotatedOutputsThroughReload()
        {
            var sorting = ScriptableObject.CreateInstance<FacilityBeltSortingSO>();
            try
            {
                using (var edit = new SerializedObject(sorting))
                {
                    edit.FindProperty("initialItem").objectReferenceValue = Asset<WorldItemSO>("Wood");
                    edit.FindProperty("matchingOutput").intValue = 3;
                    edit.FindProperty("otherOutput").intValue = 2;
                    edit.ApplyModifiedPropertiesWithoutUndo();
                }
                GridWorld Create(FacilityPortSides outputs) => CreateBeltWorld(TransportRole.Storage, 4, 2, edit =>
                {
                    var features = edit.FindProperty("features");
                    var inventory = features.GetArrayElementAtIndex(0).objectReferenceValue;
                    using var ports = new SerializedObject(inventory);
                    ports.FindProperty("beltOut").intValue = (int)outputs;
                    ports.ApplyModifiedPropertiesWithoutUndo();
                    features.GetArrayElementAtIndex(0).objectReferenceValue = sorting;
                    features.GetArrayElementAtIndex(1).objectReferenceValue = inventory;
                });
                Assert.Throws<ArgumentException>(() => Create(FacilityPortSides.Rear));
                var world = Create(FacilityPortSides.Rear | FacilityPortSides.Right);
                for (int x = 2; x <= 3; x++)
                    Assert.That(world.TryChangeBoundary(new BoundaryCoord(x, 1, BoundaryAxis.Horizontal),
                        new CellBoundary(BoundaryKind.Floor), out _, out _), Is.True);
                var f = world.Facilities;
                Assert.That(f.TryPlaceForSetup("turn", "pickup-belt", new CellCoord(2, 1), 1, out var reason), Is.True, reason);
                Assert.That(f.TryPlaceForSetup("east", "warehouse", new CellCoord(3, 1), 0, out reason), Is.True, reason);
                Assert.That(f.TryPlaceForSetup("opposed", "ejector", new CellCoord(2, 0), 1, out reason), Is.True, reason);
                Assert.That(f.TryGetConnectedSnapshot("turn", PortMedium.Belt, 2, out _), Is.True);
                Assert.That(f.IsOutputConnected("turn", PortMedium.Belt, 2), Is.False);
                Assert.That(world.TryRemove("opposed", out _, out _), Is.True);
                Assert.That(f.TryPlaceForSetup("south", "warehouse", new CellCoord(2, 0), 0, out reason), Is.True, reason);
                Assert.That(f.IsOutputConnected("turn", PortMedium.Belt, 2), Is.True);
                Assert.That(f.TryDepositItem("turn", "wood", 1), Is.True);
                Assert.That(f.TryGetSnapshot("turn", out var turn), Is.True);
                Assert.That(turn.Definition.FilteredOutputSide, Is.EqualTo(3));
                Assert.That(turn.Definition.DefaultOutputSide, Is.EqualTo(2));
                Assert.That(turn.BeltOutputSide, Is.EqualTo(3));
                Assert.That(f.IncomingUnits("east", "wood"), Is.EqualTo(1));
                var save = GridWorldPersistence.CaptureForSceneReload(world);
                var shipment = save.industry.facilities.Single(n => n.id == "turn");
                shipment.claim = "south";
                Assert.That(GridWorldPersistence.TryRestoreForSceneReload(save, world, out _, out _), Is.False);
                shipment.claim = "east";
                Assert.That(GridWorldPersistence.TryRestoreForSceneReload(save, world, out var restored, out reason), Is.True, reason);
                var air = new EnvironmentStepInputs(20, 70);
                restored.Tick(.5, air);
                f = restored.Facilities;
                Assert.That(f.TryGetSnapshot("east", out var east), Is.True);
                Assert.That(east.Inventory.Count("wood"), Is.EqualTo(1));
                Assert.That(f.ConfigureFilter("turn", "ore"), Is.True);
                Assert.That(f.TryDepositItem("turn", "wood", 1), Is.True);
                Assert.That(f.IncomingUnits("south", "wood"), Is.EqualTo(1));
                restored.Tick(.5, air);
                Assert.That(f.TryGetSnapshot("south", out var south), Is.True);
                Assert.That(south.Inventory.Count("wood"), Is.EqualTo(1));
            }
            finally { UnityEngine.Object.DestroyImmediate(sorting); }
        }

        [Test]
        public static void RejectedInputDoesNotReserveStockAndInvalidClaimsAreRejected()
        {
            var world = AuthoredBeltWorld(TransportRole.Belt, 2, 3);
            var facilities = world.Facilities;
            Assert.That(world.TryRemove("bin", out _, out _), Is.True);
            Assert.That(facilities.TryPlaceForSetup("bin", "wood-generator", new CellCoord(3, 0), 0, out var error), Is.True, error);
            Assert.That(facilities.TryDepositItem("belt", "ore", 1), Is.True);
            Assert.That(facilities.IncomingUnits("bin", "ore"), Is.Zero);
            Assert.That(facilities.CanRequestStock("bin", "ore", 1), Is.False);
            Assert.That(facilities.ConfigureEjector("sender", "bin", "ore", 1, 2), Is.False);
            Assert.That(facilities.CanRequestStock("bin", "wood", 1), Is.True);
            Assert.That(facilities.ConfigureEjector("sender", "bin", "wood", 1, 2), Is.True);
            Assert.That(facilities.CanRequestStock("belt", "wood", 1), Is.False);

            var saved = GridWorldPersistence.CaptureForSceneReload(world);
            var belt = saved.industry.facilities.Single(n => n.id == "belt");
            belt.claim = "bin";
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved, world, out _, out _), Is.False);
            belt.claim = "source";
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved, world, out _, out _), Is.False);
        }

        [Test]
        public static void UnsupportedLegacySavePreservesLiveCargoAndReservations()
        {
            var world = AuthoredBeltWorld(TransportRole.Belt, 1);
            var facilities = world.Facilities;
            Assert.That(facilities.TryDepositItem("source", "wood", 1), Is.True);
            Assert.That(facilities.ConfigureEjector("sender", "bin", "wood", 1, 10), Is.True);
            FacilitySnapshot Cargo()
            {
                Assert.That(facilities.TryGetSnapshot("belt", out var cargo), Is.True);
                return cargo;
            }
            for (int i = 0; i < 10 && Cargo().ClaimId == null; i++) world.Tick(.1, new EnvironmentStepInputs(20, 70));
            var before = Cargo();
            Assert.That(before.ClaimId, Is.EqualTo("bin"));
            Assert.That(before.Inventory.Count("wood"), Is.EqualTo(1));
            int available = before.Inventory.Available("wood");
            long incoming = facilities.IncomingUnits("bin", "wood");
            var saved = GridWorldPersistence.CaptureForSceneReload(world);
            // D1 requires explicit rejection of old schemas; legacy cargo migration is no longer a supported contract.
            saved.version = 12;
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved, world, out var restored, out var reason), Is.False);
            Assert.That(restored, Is.Null);
            Assert.That(reason, Does.Contain("Unsupported"));
            var after = Cargo();
            Assert.That(after.Inventory.Count("wood"), Is.EqualTo(1));
            Assert.That(after.Inventory.Available("wood"), Is.EqualTo(available));
            Assert.That(after.ClaimId, Is.EqualTo("bin"));
            Assert.That(after.Credit, Is.EqualTo(before.Credit));
            Assert.That(facilities.IncomingUnits("bin", "wood"), Is.EqualTo(incoming));
        }

        [Test]
        public static void MultiplePortsOnOneReceiverConsumeOnlyTheSelectedOffer()
        {
            // The L-shaped belt reaches the same warehouse from its west and south.
            var world = CreateBeltWorld(TransportRole.BeltSorter, 4, 2, edit =>
            {
                var shape = edit.FindProperty("cells");
                shape.arraySize = 3;
                shape.GetArrayElementAtIndex(0).vector2IntValue = Vector2Int.zero;
                shape.GetArrayElementAtIndex(1).vector2IntValue = Vector2Int.up;
                shape.GetArrayElementAtIndex(2).vector2IntValue = Vector2Int.right;
                var ports = edit.FindProperty("portCells");
                ports.arraySize = 12;
                for (int i = 0; i < ports.arraySize; i++) ports.GetArrayElementAtIndex(i).vector2IntValue = Vector2Int.zero;
                ports.GetArrayElementAtIndex((int)PortMedium.Belt * 4).vector2IntValue = Vector2Int.up;
                ports.GetArrayElementAtIndex((int)PortMedium.Belt * 4 + 1).vector2IntValue = Vector2Int.right;
            });
            for (int x = 0; x < 2; x++)
                Assert.That(world.TryChangeBoundary(new BoundaryCoord(x, 1, BoundaryAxis.Horizontal),
                    new CellBoundary(BoundaryKind.Floor), out _, out _), Is.True);
            Assert.That(world.Facilities.TryPlaceForSetup("turn", "pickup-belt", new CellCoord(0, 0), 0, out var reason), Is.True, reason);
            Assert.That(world.Facilities.TryPlaceForSetup("store", "warehouse", new CellCoord(1, 1), 0, out reason), Is.True, reason);
            Assert.That(world.Facilities.IsOutputConnected("turn", PortMedium.Belt, 0), Is.True);
            Assert.That(world.Facilities.IsOutputConnected("turn", PortMedium.Belt, 1), Is.True);
            Assert.That(world.Facilities.TryDepositItem("turn", "wood", 3), Is.True);
            world.Tick(.5, new EnvironmentStepInputs(20, 70));
            Assert.That(world.Facilities.TryGetSnapshot("store", out var store), Is.True);
            Assert.That(store.Inventory.Count("wood"), Is.EqualTo(1));
            Assert.That(world.Facilities.IncomingUnits("store", "wood"), Is.EqualTo(2));
        }

        [Test]
        public static void ProductionQuantityUsesWholePrimaryOutputBatches()
        {
            var original = Asset<FacilityRecipeSO>("SmeltingRecipe");
            var recipe = UnityEngine.Object.Instantiate(original);
            var blueprint = UnityEngine.Object.Instantiate(Asset<FacilityBlueprintSO>("SmeltingKiln"));
            try
            {
                using (var edit = new SerializedObject(recipe))
                {
                    edit.FindProperty("outputs").GetArrayElementAtIndex(0).FindPropertyRelative("units").intValue = 2;
                    edit.ApplyModifiedPropertiesWithoutUndo();
                }
                ReplaceFeature(blueprint, "double-yield-kiln", original, recipe);
                var world = WorldWith(blueprint, 4, 3);
                var f = world.Facilities;
                Assert.That(f.TryPlaceForSetup("g", "generator", default, 0, out var error), Is.True, error);
                Assert.That(f.TryPlaceForSetup("k", blueprint.Id, new CellCoord(1, 0), 0, out error), Is.True, error);
                Assert.That(f.TryReadProduction("k", out var before), Is.True);
                Assert.That(before.UnitsPerBatch, Is.EqualTo(2));
                Assert.That(f.TryQueueProduction("k", 3), Is.False);
                Assert.That(f.TryReadProduction("k", out var unchanged), Is.True);
                Assert.That(unchanged.QueuedOrders, Is.Zero);
                Assert.That(unchanged.IsContinuous, Is.True);
                Assert.That(f.TryQueueProduction("k", 4), Is.True);
                Assert.That(f.TryReadProduction("k", out var waiting), Is.True);
                Assert.That(waiting.Target, Is.EqualTo(4));
                var air = new EnvironmentStepInputs(20, 70);
                world.Tick(3, air);
                Assert.That(f.TryDepositItem("k", "ore", 6), Is.True);
                Assert.That(f.TryDepositItem("k", "wood", 3), Is.True);
                for (int i = 0; i < 80; i++) world.Tick(.1, air);
                Assert.That(f.TryGetSnapshot("k", out var done), Is.True);
                Assert.That(done.Inventory.Count("ingot"), Is.EqualTo(4));
                Assert.That(done.Inventory.Count("slag"), Is.EqualTo(2));
                Assert.That(done.Inventory.Count("ore"), Is.EqualTo(2));
                Assert.That(done.Inventory.Count("wood"), Is.EqualTo(1));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(blueprint);
                UnityEngine.Object.DestroyImmediate(recipe);
            }
        }

        [Test]
        public static void WarehouseRecipeSupportsManualWithdrawal()
        {
            var warehouse = UnityEngine.Object.Instantiate(Asset<FacilityBlueprintSO>("SmeltingKiln"));
            try
            {
                ReplaceFeature(warehouse, "warehouse-kiln", Asset<FacilityInventorySO>("KilnInventory"), Asset<FacilityInventorySO>("DiningInventory"));
                var world = WorldWith(warehouse, 6, 3);
                var f = world.Facilities;
                Assert.That(f.TryPlaceForSetup("g", "generator", new CellCoord(0, 0), 0, out var reason), Is.True, reason);
                Assert.That(f.TryPlaceForSetup("w", warehouse.Id, new CellCoord(1, 0), 0, out reason), Is.True, reason);
                Assert.That(f.TryPlaceForSetup("belt", "belt", new CellCoord(4, 0), 0, out reason), Is.True, reason);
                Assert.That(f.TryDepositItem("w", "ore", 2), Is.True);
                Assert.That(f.TryDepositItem("w", "wood", 1), Is.True);
                world.Tick(3, new EnvironmentStepInputs(20, 70));
                Assert.That(f.TryGetSnapshot("belt", out var belt), Is.True);
                Assert.That(belt.Inventory.Total, Is.Zero);
                Assert.That(f.TryWithdrawItem("w", "ingot", 1), Is.True);
                Assert.That(f.TryWithdrawItem("w", "slag", 1), Is.True);
                Assert.That(f.TryWithdrawItem("w", "ingot", 1), Is.False);
            }
            finally { UnityEngine.Object.DestroyImmediate(warehouse); }
        }

        [Test]
        public static void PrioritySurvivesFuelledGeneratorReloadAndExhaustion()
        {
            var priorityLamp = UnityEngine.Object.Instantiate(Asset<FacilityBlueprintSO>("AreaLamp"));
            var machinePower = Asset<FacilityPowerSO>("MachinePower");
            var criticalPower = UnityEngine.Object.Instantiate(machinePower);
            var air = new EnvironmentStepInputs(20, 70);
            try
            {
                using (var edit = new SerializedObject(criticalPower))
                {
                    edit.FindProperty("priority").intValue = 5;
                    edit.FindProperty("demand").intValue = 5;
                    edit.ApplyModifiedPropertiesWithoutUndo();
                }
                ReplaceFeature(priorityLamp, "critical-lamp", machinePower, criticalPower);
                var world = WorldWith(priorityLamp, 5, 3);
                var f = world.Facilities;
                Assert.That(f.TryPlaceForSetup("g", "wood-generator", new CellCoord(0, 0), 0, out var reason), Is.True, reason);
                Assert.That(f.TryPlaceForSetup("high", priorityLamp.Id, new CellCoord(3, 0), 0, out reason), Is.True, reason);
                Assert.That(f.TryPlaceForSetup("low", "area-lamp", new CellCoord(4, 0), 0, out reason), Is.True, reason);
                Assert.That(f.TryDepositItem("g", "wood", 1), Is.True);
                world.Tick(1.5, air);
                Assert.That(f.TryGetSnapshot("high", out var high), Is.True);
                Assert.That(f.TryGetSnapshot("low", out var low), Is.True);
                Assert.That(high.PowerFraction, Is.EqualTo(1));
                Assert.That(low.PowerFraction, Is.EqualTo(.5f).Within(.00001));
                var checkpoint = JsonUtility.FromJson<GridWorldSaveData>(JsonUtility.ToJson(GridWorldPersistence.CaptureForSceneReload(world)));
                Assert.That(GridWorldPersistence.TryRestoreForSceneReload(checkpoint, world, out var resumed, out reason), Is.True, reason);
                Assert.That(resumed.Facilities.TryGetSnapshot("g", out var generator), Is.True);
                Assert.That(generator.FuelRemaining, Is.EqualTo(3.5).Within(.00001));
                Assert.That(generator.Inventory.Count("wood"), Is.Zero);
                resumed.Tick(3.1, air);
                Assert.That(resumed.Facilities.TryGetSnapshot("low", out low), Is.True);
                Assert.That(low.PowerFraction, Is.EqualTo(.5f).Within(.00001));
                resumed.Tick(.7, air);
                Assert.That(resumed.Facilities.TryGetSnapshot("high", out high), Is.True);
                Assert.That(high.PowerFraction, Is.Zero);
                Assert.That(resumed.Facilities.TryGetSnapshot("g", out generator), Is.True);
                Assert.That(generator.FuelRemaining, Is.Zero);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(priorityLamp);
                UnityEngine.Object.DestroyImmediate(criticalPower);
            }
        }

        private static GridWorld WorldWith(FacilityBlueprintSO blueprint, int width, int height = 1)
        {
            var catalog = UnityEngine.Object.Instantiate(Asset<WorldContentCatalogSO>("WorldCatalog"));
            try
            {
                using var edit = new SerializedObject(catalog);
                var entries = edit.FindProperty("facilities");
                int index = entries.arraySize;
                entries.arraySize = index + 1;
                entries.GetArrayElementAtIndex(index).objectReferenceValue = blueprint;
                edit.ApplyModifiedPropertiesWithoutUndo();
                return catalog.CreateWorld(width, height, new CellData(TerrainKind.Ground, CellArea.Interior));
            }
            finally { UnityEngine.Object.DestroyImmediate(catalog); }
        }

        private static void ReplaceFeature(FacilityBlueprintSO blueprint, string id, FacilityFeatureSO previous, FacilityFeatureSO replacement)
        {
            using var edit = new SerializedObject(blueprint);
            edit.FindProperty("id").stringValue = id;
            var features = edit.FindProperty("features");
            for (int i = 0; i < features.arraySize; i++)
            {
                var entry = features.GetArrayElementAtIndex(i);
                if (entry.objectReferenceValue != previous) continue;
                entry.objectReferenceValue = replacement;
                edit.ApplyModifiedPropertiesWithoutUndo();
                return;
            }
            Assert.Fail("Expected facility feature " + previous.name);
        }

        [Test]
        public static void AuthoredFluidIntakePreservesBlockedLotsThroughReload()
        {
            var world = Asset<WorldContentCatalogSO>("WorldCatalog").CreateWorld(4, 2, new CellData(TerrainKind.Ground, CellArea.Interior));
            var f = world.Facilities;
            var air = new EnvironmentStepInputs(20, 70);
            Assert.That(f.TryPlaceForSetup("s", "source-tank", new CellCoord(0, 0), 0, out var reason), Is.True, reason);
            Assert.That(f.TryPlaceForSetup("p", "pipe", new CellCoord(1, 0), 0, out reason), Is.True, reason);
            Assert.That(f.TryPlaceForSetup("t", "drinking-tank", new CellCoord(2, 0), 0, out reason), Is.True, reason);
            Assert.That(f.TryFillFluid("t", "water", 1), Is.False);
            Assert.That(f.TryFillFluid("t", "water", 1, "reclaimed", "clean"), Is.False);
            Assert.That(f.TryFillFluid("t", "water", 1, "spring", "contaminated"), Is.False);
            Assert.That(f.TryFillFluid("s", "water", 2, "spring", "clean"), Is.True);
            Assert.That(f.TryFillFluid("s", "oil", 1), Is.False);
            Assert.That(f.TryFillFluid("s", "water", 2, "reclaimed", "contaminated"), Is.True);
            Assert.That(f.TryFillFluid("s", "water", 1, "spring", "clean"), Is.True);
            world.Tick(1.5, air);
            Assert.That(f.TryGetSnapshot("t", out var tank), Is.True);
            Assert.That(tank.FluidUnits, Is.EqualTo(2));
            Assert.That(tank.FluidLots[0].Origin, Is.EqualTo("spring"));
            Assert.That(f.TryGetSnapshot("p", out var blocked), Is.True);
            Assert.That(blocked.FluidUnits, Is.EqualTo(3));
            var checkpoint = JsonUtility.FromJson<GridWorldSaveData>(JsonUtility.ToJson(GridWorldPersistence.CaptureForSceneReload(world)));
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(checkpoint, world, out var resumed, out reason), Is.True, reason);
            var pipeSave = checkpoint.industry.facilities.Single(row => row.id == "p");
            pipeSave.fluidLots[0].units = -1;
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(checkpoint, world, out _, out _), Is.False);
            Assert.That(resumed.TryRemove("t", out _, out _), Is.False);
            Assert.That(resumed.Facilities.TryDrainFluid("t", "water", 2), Is.True);
            Assert.That(resumed.TryRemove("t", out _, out _), Is.True);
            Assert.That(resumed.Facilities.TryPlaceForSetup("unrestricted", "tank", new CellCoord(2, 0), 0, out reason), Is.True, reason);
            resumed.Tick(1, air);
            Assert.That(resumed.Facilities.TryGetSnapshot("unrestricted", out var delivered), Is.True);
            Assert.That(delivered.FluidUnits, Is.EqualTo(3));
            Assert.That(delivered.FluidLots.Count, Is.EqualTo(2));
            Assert.That(delivered.FluidLots[0].Origin, Is.EqualTo("reclaimed"));
            Assert.That(delivered.FluidLots[0].Quality, Is.EqualTo("contaminated"));
            Assert.That(delivered.FluidLots[0].Units, Is.EqualTo(2));
            Assert.That(delivered.FluidLots[1].Quality, Is.EqualTo("clean"));
            Assert.That(delivered.FluidLots[1].Units, Is.EqualTo(1));
        }
    }

    [TestFixture]
    public sealed class WorldContentSceneTests
    {
        [UnitySetUp] public IEnumerator EnterSandbox() => new GridHostPublicContractTests().EnterSandbox();
        [UnityTearDown] public IEnumerator ExitSandbox() => new GridHostPublicContractTests().ExitSandbox();

        [Test]
        public void AuthoredContentAppearsInPlayTools() => Verify(UnityEngine.Object.FindFirstObjectByType<GridWorldBehaviour>());

        public static void Verify(GridWorldBehaviour host)
        {
            var root = host.GetComponent<UIDocument>().rootVisualElement;
            Assert.That(root.Q<DropdownField>("facility-definition").choices, Does.Contain("smelting-kiln"));
            Assert.That(root.Q<DropdownField>("harvest-source").choices, Does.Contain("source:grass"));
            Assert.That(root.Q<DropdownField>("source-channel").choices, Does.Contain("gas.metal-fumes"));
            var overlay = host.GetComponent<GridGasOverlay>();
            string previous = overlay.Channel;
            var channel = root.Q<DropdownField>("gas-channel");
            string previousSelection = channel.value;
            try
            {
                channel.value = "gas.metal-fumes";
                var button = root.Q<Button>("show-gas-channel");
                using var click = NavigationSubmitEvent.GetPooled();
                click.target = button;
                button.SendEvent(click);
                Assert.That(overlay.Channel, Is.EqualTo("gas.metal-fumes"));
            }
            finally { channel.value = previousSelection; overlay.ShowChannel(previous); }
        }
    }
}
