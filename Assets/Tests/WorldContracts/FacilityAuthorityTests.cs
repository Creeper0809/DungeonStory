using System.Linq;
using DungeonStory.World.Content;
using DungeonStory.World.Industry;
using DungeonStory.World.Inventory;
using DungeonStory.World.Persistence;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEditor;
using Object = UnityEngine.Object;

namespace DungeonStory.Tests.WorldContracts
{
    public static class FacilityAuthorityTests
    {
        public static void Verify()
        {
            ShelfRestoreValidatesStockAndTargetsAgainstItsCurrentOfferAndOtherUses();
            RaidTargetOnlyWithdrawsRegisteredLootFromItsOwnLiveWarehouse();
        }

        [Test]
        public static void ShelfRestoreValidatesStockAndTargetsAgainstItsCurrentOfferAndOtherUses()
        {
            const string folder = "Assets/Settings/World/SandboxContent/";
            const string id = "rack", definition = "contract-retail-pantry", oldOffer = "drinking-water";
            var blueprint = Object.Instantiate(AssetDatabase.LoadAssetAtPath<FacilityBlueprintSO>(folder + "Shop shelf.asset"));
            var inventory = Object.Instantiate(AssetDatabase.LoadAssetAtPath<FacilityInventorySO>(folder + "Retail shelf stock.asset"));
            try
            {
                using (var feature = new SerializedObject(inventory))
                {
                    var targets = feature.FindProperty("replenishmentTargets");
                    targets.arraySize++;
                    var wood = targets.GetArrayElementAtIndex(targets.arraySize - 1);
                    wood.FindPropertyRelative("item").objectReferenceValue = AssetDatabase.LoadAssetAtPath<WorldItemSO>(folder + "Wood.asset");
                    wood.FindPropertyRelative("units").intValue = 3;
                    feature.ApplyModifiedPropertiesWithoutUndo();
                }
                using (var design = new SerializedObject(blueprint))
                {
                    design.FindProperty("id").stringValue = definition;
                    var features = design.FindProperty("features");
                    for (int i = 0; i < features.arraySize; i++)
                        if (features.GetArrayElementAtIndex(i).objectReferenceValue is FacilityInventorySO)
                            features.GetArrayElementAtIndex(i).objectReferenceValue = inventory;
                    design.ApplyModifiedPropertiesWithoutUndo();
                }
                var world = ResidentNeedTests.World(routine => ResidentNeedTests.HoldNeedsAtFraction(routine), catalog =>
                {
                    var list = catalog.FindProperty("facilities");
                    list.arraySize++;
                    list.GetArrayElementAtIndex(list.arraySize - 1).objectReferenceValue = blueprint;
                }, height: 3);
                var facilities = world.Facilities;
                Assert.That(facilities.TryPlaceForSetup(id, definition, new CellCoord(4, 0), 0, out var error), Is.True, error);
                Assert.That(facilities.TryConfigureShelf(id, "meal", 4, out error), Is.True, error);
                Assert.That(facilities.TryDepositItem(id, "meal", 1), Is.True);
                Assert.That(facilities.TryDepositItem(id, "wood", 2), Is.True);
                Assert.That(facilities.TryDepositItem(id, oldOffer, 1), Is.False);
                Assert.That(facilities.TryRequestStock(id, oldOffer, 1), Is.False);
                var valid = ResidentNeedTests.Save(world);
                Assert.That(GridWorldPersistence.TryRestoreForSceneReload(valid, world, out var restored, out error), Is.True, error);
                Assert.That(restored.Facilities.TryGetSnapshot(id, out var shelf), Is.True);
                Assert.That(shelf.Inventory.Count("meal"), Is.EqualTo(1));
                Assert.That(shelf.Inventory.Count("wood"), Is.EqualTo(2));
                Assert.That(restored.Facilities.RequestedStock(id, "wood"), Is.EqualTo(3));

                var invalidStock = ResidentNeedTests.Save(world);
                invalidStock.industry.facilities.Single(f => f.id == id).stock[0].item = oldOffer;
                Assert.That(GridWorldPersistence.TryRestoreForSceneReload(invalidStock, world, out var rejected, out error), Is.False);
                Assert.That(rejected, Is.Null);
                Assert.That(error, Does.Contain(id));

                var invalidTarget = ResidentNeedTests.Save(world);
                invalidTarget.industry.facilities.Single(f => f.id == id).stockTargets[0].item = oldOffer;
                Assert.That(GridWorldPersistence.TryRestoreForSceneReload(invalidTarget, world, out rejected, out error), Is.False);
                Assert.That(rejected, Is.Null);
                Assert.That(error, Does.Contain(id));
            }
            finally
            {
                Object.DestroyImmediate(inventory);
                Object.DestroyImmediate(blueprint);
            }
        }

        [Test]
        public static void RaidTargetOnlyWithdrawsRegisteredLootFromItsOwnLiveWarehouse()
        {
            var space = new FacilitySpace();
            var simulation = new FacilitySimulation(space, _ => false, (_, _, _) => false);
            ContractFacilityContent.Register(simulation);
            var facilities = simulation.Facilities;
            var access = simulation.CreateRaidAccess();
            var bag = new StockInventory(4);
            var cell = new CellCoord(2, 0);
            Assert.That(facilities.TryPlaceForSetup("dining", "table", new CellCoord(0, 0), 0, out var error), Is.True, error);
            Assert.That(facilities.TryPlaceForSetup("store", "warehouse", cell, 0, out error), Is.True, error);
            Assert.That(facilities.TryDepositItem("dining", "wood", 1), Is.True);
            Assert.That(facilities.TryDepositItem("store", "wood", 1), Is.True);
            Assert.That(access.TryGet("dining", out var dining), Is.True);
            Assert.That(dining.OffersLoot, Is.False);
            Assert.That(dining.TryTransferTo(bag.Transfers, "wood", 1), Is.False);
            Assert.That(facilities.TryGetSnapshot("dining", out var table), Is.True);
            Assert.That(table.Inventory.Count("wood"), Is.EqualTo(1));
            Assert.That(access.TryGet("store", out var first), Is.True);
            Assert.That(access.TryGet("store", out var same), Is.True);
            Assert.That(same, Is.SameAs(first));
            Assert.That(first.AvailableItem("wood"), Is.EqualTo(1));
            Assert.That(first.TryTransferTo(bag.Transfers, "wood", 1), Is.True);
            Assert.That(bag.Count("wood"), Is.EqualTo(1));
            Assert.That(first.TryTransferTo(bag.Transfers, "wood", 1), Is.False);

            Assert.That(space.RemoveRegisteredPlacement("store", out _, out _), Is.True);
            simulation.Removed("store");
            Assert.That(facilities.TryPlaceForSetup("store", "warehouse", cell, 0, out error), Is.True, error);
            Assert.That(facilities.TryDepositItem("store", "wood", 1), Is.True);
            Assert.That(first.TryTransferTo(bag.Transfers, "wood", 1), Is.False);
            Assert.That(access.TryGet("store", out var replacement), Is.True);
            Assert.That(replacement, Is.Not.SameAs(first));
            Assert.That(replacement.TryTransferTo(bag.Transfers, "wood", 1), Is.True);
            Assert.That(bag.Count("wood"), Is.EqualTo(2));

            var other = new FacilitySimulation(new FacilitySpace(), _ => false, (_, _, _) => false);
            ContractFacilityContent.Register(other);
            var core = PlaceCore(simulation);
            var otherCore = PlaceCore(other);
            int before = core.CoreHealth;
            Assert.That(other.CreateRaidAccess().TryDamageCore(core, 1), Is.False);
            Assert.That(core.CoreHealth, Is.EqualTo(before));
            Assert.That(access.TryDamageCore(core, 1), Is.True);
            Assert.That(core.CoreHealth, Is.EqualTo(before - 1));
            Assert.That(otherCore.CoreHealth, Is.EqualTo(before));
        }

        private static IRaidTarget PlaceCore(FacilitySimulation simulation)
        {
            const string folder = "Assets/Settings/World/SandboxContent/";
            var definition = AssetDatabase.LoadAssetAtPath<FacilityBlueprintSO>(folder + "Dungeon core.asset");
            var relations = new ContentRelations(simulation.Facilities.AcceptsCountedItem, (_, _, _) => { },
                new() { AssetDatabase.LoadAssetAtPath<WorldItemSO>(folder + "Wood.asset"),
                    AssetDatabase.LoadAssetAtPath<WorldItemSO>(folder + "Stone.asset") },
                new(), new(), new(), new(), new(), new(), new(), null);
            definition.Register(simulation, relations);
            Assert.That(simulation.Facilities.TryPlaceForSetup("core", definition.Id, new CellCoord(3, 0), 0, out var error), Is.True, error);
            Assert.That(simulation.CreateRaidAccess().TryGet("core", out var core), Is.True);
            return core;
        }

        private sealed class FacilitySpace : IFacilityWorld
        {
            private readonly WorldGridSimulation space = new(6, 3, new CellData(TerrainKind.Ground, CellArea.Interior),
                ContractFacilityContent.CompileGases());

            public double WorkStepRemainder => 0;
            public double SimulatedWorkSeconds => 0;
            public bool CanIntroduceItem(string item, bool individual) => true;
            public bool HasEnvironmentChannel(string channel) => space.Environment.TryGetChannel(channel, out _);
            public bool RemoveRegisteredPlacement(string id, out GridChange change, out GridFailure failure) =>
                space.TryRemove(id, out change, out failure);
            public bool CanPlace(PlacementRequest request, out GridFailure failure, bool allowResourceClearance = false) => space.Grid.CanPlace(request, out failure);
            public bool TryPlaceFootprint(PlacementRequest request, out GridChange change, out GridFailure failure, bool allowResourceClearance = false) =>
                space.TryPlace(request, out change, out failure);
            public void Publish(GridChange change) { }
        }
    }
}
