using System;
using System.Collections.Generic;
using System.Linq;
using DungeonStory.World.Construction;
using DungeonStory.World.Content;
using DungeonStory.World.Environment;
using DungeonStory.World.Industry;
using DungeonStory.World.Persistence;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;
using static DungeonStory.Tests.WorldContracts.FacilityCompositionTests;

namespace DungeonStory.Tests.WorldContracts
{
    public sealed class MultiShelfContractTests
    {
        public static GridWorld CreateInspectionPreview()
        {
            using var scene = new Scene();
            var world = scene.Create();
            Assert.That(world.Facilities.TryDepositItem(Shop, "drinking-water", 2), Is.True);
            Assert.That(world.Facilities.TryDepositItem(Shop, "wood", 2), Is.True);
            return world;
        }
        private const string Folder = "Assets/Settings/World/SandboxContent/";
        private const string Shop = "multi-shelf", Depot = "multi-shelf-depot", Water = "drinking-water", Timber = "wood";
        private static readonly EnvironmentStepInputs Air = new(20, 70);

        [Test]
        public void TwoFacesSellDistinctPhysicalItemsAndKeepHistoricalPricesAfterReorderedContentAndJson()
        {
            using var scene = new Scene();
            var world = scene.Create();
            string water = Offer(world, "water").StationId, timber = Offer(world, "timber").StationId;
            string checkout = scene.Checkout(world);
            ConfigureOffer(world, water, Water, 0);
            ConfigureOffer(world, timber, Timber, 0);
            Assert.That(world.Facilities.TryDepositItem(Shop, Water, 2), Is.True);
            Assert.That(world.Facilities.TryDepositItem(Shop, Timber, 2), Is.True);
            Assert.That(world.Shops.TryAssignCashier(checkout, ResidentNeedTests.Person), Is.True);
            Assert.That(world.Shops.TryAdmit(new CellCoord(0, 0), 20, 2), Is.True);
            Until(world, () => world.Shops.Customers.Any(c => c.BasketUnits == 2 && c.Phase == ShopPhase.Paying && c.Progress > 0));
            Assert.That(world.Shops.Customers.Single().ArrivalOffsetX, Is.Zero, "The visitor must actually enter through the open map edge.");
            Assert.That(Stock(world, Shop, Water), Is.EqualTo(1));
            Assert.That(Stock(world, Shop, Timber), Is.EqualTo(1));
            var saved = ResidentNeedTests.Save(world);
            AssertBasket(saved, water, timber);

            // Authored prices and feature order can change between sessions. Carried basket lines keep their sale prices.
            Edit(scene.WaterFace, data => data.FindProperty("unitPrice").intValue = 13);
            Edit(scene.TimberFace, data => data.FindProperty("unitPrice").intValue = 15);
            Configure(scene.Blueprint, scene.Blueprint.Id, Features(scene.Blueprint).Reverse().ToArray());
            var changedContent = scene.Template();
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved, changedContent, out var restored, out var reason), Is.True, reason);
            world = restored;
            Assert.That(Offer(world, "water").StationId, Is.EqualTo(water));
            Assert.That(Offer(world, "timber").StationId, Is.EqualTo(timber));
            Assert.That(Offer(world, "water").UnitPrice, Is.EqualTo(13));
            Assert.That(Offer(world, "timber").UnitPrice, Is.EqualTo(15));
            Assert.That(world.Shops.Customers.Single().CheckoutId, Is.EqualTo(checkout));
            AssertBasket(ResidentNeedTests.Save(world), water, timber);
            Until(world, () => world.Shops.CompletedSales == 1);
            Assert.That(world.Shops.Customers.Single().Wallet, Is.EqualTo(12));
            Assert.That(world.Shops.Customers.Single().PurchasedUnits, Is.EqualTo(2));
            Assert.That(ResidentNeedTests.Save(world).shops.customers.Single().boughtItems, Is.EquivalentTo(new[] { Water, Timber }));
            Assert.That(world.Shops.Revenue, Is.EqualTo(8));
            Assert.That(world.Shops.ReturnedUnits, Is.Zero);
            Assert.That(Stock(world, Shop, Water), Is.EqualTo(1));
            Assert.That(Stock(world, Shop, Timber), Is.EqualTo(1));
            Assert.That(world.Residents.GetRecentActivity(ResidentNeedTests.Person)
                .Where(row => row.KindId == "journal:checkout").Sum(row => row.Count), Is.EqualTo(1));
            world = Reload(world);
            Tick(world, 30);
            Assert.That(world.Shops.CompletedSales, Is.EqualTo(1));
            Assert.That(world.Shops.Revenue, Is.EqualTo(8));
            Assert.That(Stock(world, Shop, Water) + Stock(world, Shop, Timber), Is.EqualTo(2));
            Assert.That(world.Residents.GetRecentActivity(ResidentNeedTests.Person)
                .Where(row => row.KindId == "journal:checkout").Sum(row => row.Count), Is.EqualTo(1));
        }

        [Test]
        public void SameSkuFacesShareOneTargetAndShipmentWhileFaceSelectionStaysIndependentAcrossJson()
        {
            using var scene = new Scene(sameSku: true);
            var world = scene.Create(withDepot: true);
            string water = Offer(world, "water").StationId, timber = Offer(world, "timber").StationId;
            ConfigureOffer(world, water, Water, 2);
            ConfigureOffer(world, timber, Water, 2);
            Assert.That(world.Facilities.RequestedStock(Shop, Water), Is.EqualTo(2));
            Assert.That(SavedShop(ResidentNeedTests.Save(world)).stockTargets.Count(row => row.item == Water), Is.EqualTo(1));
            Assert.That(world.Facilities.TryDepositItem(Depot, Water, 6), Is.True);
            Until(world, () => Worker(world).Stage == ConstructionWorkerStage.ToRestockSupply);
            Assert.That(Worker(world).SourceId, Is.EqualTo(Depot));
            Assert.That(Worker(world).SiteId, Is.EqualTo(Shop));
            Assert.That(Worker(world).Units, Is.EqualTo(2));
            Assert.That(world.Facilities.IncomingUnits(Shop, Water), Is.EqualTo(2));
            Assert.That(Inventory(world, Depot).Available(Water), Is.EqualTo(4));

            var previous = world.Facilities.ReadShelfOffers(Shop);
            ConfigureOffer(world, timber, Timber, 0);
            Assert.That(previous.Single(row => row.Key == "timber").Item, Is.EqualTo(Water), "An already-read offer is an immutable value.");
            AssertOffer(world, water, Water, 2);
            AssertOffer(world, timber, Timber, 0);
            RejectOffer(world, Shop, Water, 2); // Physical ID is ambiguous with two shelf faces.
            RejectOffer(world, scene.Checkout(world), Water, 2); // A checkout address is not a shelf address.
            RejectOffer(world, water, "unknown-item", 2);
            RejectOffer(world, water, "equipment-item:weapon:longsword", 2);
            RejectOffer(world, timber, Timber, -1);
            RejectOffer(world, water, "meal", 0); // The only water face still owns a real incoming promise.
            Assert.That(world.Facilities.TryReadShelfOffer(Shop, out _, out _), Is.False);
            Assert.That(world.Facilities.CanOfferOnShelf(Shop, Water), Is.False);
            Assert.That(world.Facilities.CanOfferOnShelf(scene.Checkout(world), Water), Is.False);
            AssertOffer(world, water, Water, 2);
            AssertOffer(world, timber, Timber, 0);
            Assert.That(world.Facilities.IncomingUnits(Shop, Water), Is.EqualTo(2));
            Assert.That(Inventory(world, Depot).Available(Water), Is.EqualTo(4));

            Until(world, () => Worker(world).Stage == ConstructionWorkerStage.ToRestockDestination && Worker(world).Bag.Count(Water) == 2);
            world = Reload(world);
            Assert.That(Worker(world).Stage, Is.EqualTo(ConstructionWorkerStage.ToRestockDestination));
            Assert.That(Worker(world).Bag.Count(Water), Is.EqualTo(2));
            Assert.That(world.Facilities.IncomingUnits(Shop, Water), Is.EqualTo(2));
            Assert.That(Stock(world, Depot, Water), Is.EqualTo(4));
            AssertOffer(world, water, Water, 2);
            AssertOffer(world, timber, Timber, 0);
            ConfigureOffer(world, timber, Water, 2);
            AssertOffer(world, water, Water, 2);
            Until(world, () => Stock(world, Shop, Water) == 2 && Worker(world).Bag.Count(Water) == 0);
            Tick(world, 50);
            Assert.That(Stock(world, Shop, Water), Is.EqualTo(2));
            Assert.That(Stock(world, Depot, Water), Is.EqualTo(4));
            Assert.That(world.Facilities.IncomingUnits(Shop, Water), Is.Zero);
            AssertOffer(world, water, Water, 2);
            AssertOffer(world, timber, Water, 2);
            var physical = SavedShop(ResidentNeedTests.Save(world));
            Assert.That(physical.stockTargets.Count(row => row.item == Water), Is.EqualTo(1));
            Assert.That(physical.stockTargets.Single(row => row.item == Water).count, Is.EqualTo(2));
            Assert.That(world.Facilities.ReadShelfOffers(Shop).Select(row => row.StationId).Distinct().Count(), Is.EqualTo(2));
        }

        [Test]
        public void LocalKeysRejectDuplicateEmptyAndAddressSeparatorsWithoutChangingOriginalContent()
        {
            using var scene = new Scene();
            foreach (string invalid in new[] { "water", "", "bad:key", "bad key" })
            {
                Edit(scene.TimberFace, data => data.FindProperty("interactionKey").stringValue = invalid);
                Assert.Throws<ArgumentException>(() => scene.Template(), invalid);
            }
            Edit(scene.TimberFace, data => data.FindProperty("interactionKey").stringValue = "timber");
            var world = scene.Create();
            Assert.That(world.Facilities.ReadShelfOffers(Shop).Select(row => row.Key), Is.EquivalentTo(new[] { "water", "timber" }));
        }

        [Test]
        public void MalformedSavedFaceKeysAndItemTypesRejectWithoutMutatingTheLiveStockOrOffers()
        {
            using var scene = new Scene();
            var world = scene.Create();
            string water = Offer(world, "water").StationId, timber = Offer(world, "timber").StationId;
            ConfigureOffer(world, water, Water, 0);
            ConfigureOffer(world, timber, "meal", 0);
            Assert.That(world.Facilities.TryDepositItem(Shop, Water, 2), Is.True);
            Assert.That(world.Facilities.TryDepositItem(Shop, "meal", 1), Is.True);
            var corruptions = new Action<SavedFacility>[]
            {
                row => row.shelfOffers[0].key = "missing-face",
                row => row.shelfOffers[0].key = "Checkout",
                row => row.shelfOffers[1].key = row.shelfOffers[0].key,
                row => row.shelfOffers = row.shelfOffers.Take(1).ToArray(),
                row => row.shelfOffers = null,
                row => row.shelfOffers[0].item = "equipment-item:weapon:longsword"
            };
            foreach (var corrupt in corruptions)
            {
                var saved = ResidentNeedTests.Save(world);
                corrupt(SavedShop(saved));
                Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved, world, out var rejected, out var reason), Is.False);
                Assert.That(rejected, Is.Null);
                Assert.That(reason, Is.Not.Null.And.Not.Empty);
                AssertOffer(world, water, Water, 0);
                AssertOffer(world, timber, "meal", 0);
                Assert.That(Stock(world, Shop, Water), Is.EqualTo(2));
                Assert.That(Stock(world, Shop, "meal"), Is.EqualTo(1));
                Assert.That(world.Shops.TotalAdmitted, Is.Zero);
            }
            world = Reload(world);
            AssertOffer(world, water, Water, 0);
            AssertOffer(world, timber, "meal", 0);
            Assert.That(Stock(world, Shop, Water) + Stock(world, Shop, "meal"), Is.EqualTo(3));
        }

        [Test]
        public void SeatsAndInventoryNeedAnExplicitDiningFeatureBeforeARealGuestCanUseThem()
        {
            var plain = Object.Instantiate(Load<FacilityBlueprintSO>("CommonsTable"));
            var dining = Object.Instantiate(plain);
            var capability = ScriptableObject.CreateInstance<FacilityDiningSO>();
            try
            {
                var storageAndSeats = Features(plain).Where(feature => feature is FacilityInventorySO || feature is FacilitySeatsSO).ToArray();
                Assert.That(storageAndSeats.Count(feature => feature is FacilityInventorySO), Is.EqualTo(1));
                Assert.That(storageAndSeats.Count(feature => feature is FacilitySeatsSO), Is.EqualTo(1));
                Configure(plain, "contract-seats-with-stock", storageAndSeats);
                Configure(dining, "contract-explicit-dining", storageAndSeats.Concat(new FacilityFeatureSO[] { capability }).ToArray());
                var world = FacilityCompositionTests.World(plain, catalog =>
                {
                    var entries = catalog.FindProperty("facilities");
                    int index = entries.arraySize++;
                    entries.GetArrayElementAtIndex(index).objectReferenceValue = dining;
                });
                Place(world, "plain", plain.Id, 5);
                Place(world, "kitchen", "restaurant-kitchen", 15);
                Assert.That(world.Facilities.Definitions.Single(row => row.Id == plain.Id).HasDiningService, Is.False);
                Assert.That(world.Facilities.Definitions.Single(row => row.Id == dining.Id).HasDiningService, Is.True);
                Assert.That(world.Facilities.TryDepositItem("kitchen", "survival:preserved_food", 1), Is.True);
                Assert.That(world.Facilities.TryDepositItem("kitchen", Water, 1), Is.True);
                Assert.That(world.Shops.TrySetMenuPrice("kitchen", "stew", 3), Is.True);
                Assert.That(world.Shops.TryAssignCook("kitchen", ResidentNeedTests.Person), Is.True);
                Assert.That(world.Shops.TryAdmitDiner(new CellCoord(0, 0), 10, "kitchen", "stew"), Is.False);
                Assert.That(world.Shops.TotalAdmitted, Is.Zero);
                Place(world, "dining", dining.Id, 10);
                Assert.That(world.Shops.TryAdmitDiner(new CellCoord(0, 0), 10, "kitchen", "stew"), Is.True);
                Until(world, () => world.Shops.Customers.Any(row => row.Phase == ShopPhase.AwaitingMeal));
                string station = world.Facilities.Definitions.Single(row => row.Id == dining.Id).DiningStationId("dining");
                Assert.That(world.Shops.Customers.Single().TableId, Is.EqualTo(station));
                world = Reload(world);
                Assert.That(world.Shops.Customers.Single().TableId, Is.EqualTo(station));
                Until(world, () => world.Shops.CompletedSales == 1);
                Assert.That(world.Shops.Revenue, Is.EqualTo(3));
                Assert.That(world.Facilities.TryGetSnapshot("dining", out var table), Is.True);
                Assert.That(table.OccupiedSeats, Is.Zero);
                Assert.That(Stock(world, "kitchen", "survival:preserved_food"), Is.Zero);
                Assert.That(Stock(world, "kitchen", Water), Is.Zero);
            }
            finally { Object.DestroyImmediate(capability); Object.DestroyImmediate(dining); Object.DestroyImmediate(plain); }
        }

        private static void AssertBasket(GridWorldSaveData saved, string water, string timber)
        {
            var lines = saved.shops.customers.Single().basket;
            Assert.That(lines.Length, Is.EqualTo(2));
            Assert.That(lines.Single(row => row.shelf == water).item, Is.EqualTo(Water));
            Assert.That(lines.Single(row => row.shelf == water).unitPrice, Is.EqualTo(3));
            Assert.That(lines.Single(row => row.shelf == timber).item, Is.EqualTo(Timber));
            Assert.That(lines.Single(row => row.shelf == timber).unitPrice, Is.EqualTo(5));
        }

        private static SavedFacility SavedShop(GridWorldSaveData saved) => saved.industry.facilities.Single(row => row.id == Shop);
        private static ShelfOfferView Offer(GridWorld world, string key) => world.Facilities.ReadShelfOffers(Shop).Single(row => row.Key == key);
        private static DungeonStory.World.Inventory.InventorySnapshot Inventory(GridWorld world, string id)
        {
            Assert.That(world.Facilities.TryGetSnapshot(id, out var snapshot), Is.True, id);
            return snapshot.Inventory;
        }
        private static int Stock(GridWorld world, string id, string item) => Inventory(world, id).Count(item);
        private static ConstructionWorkerSnapshot Worker(GridWorld world) => world.Construction.Workforce.WorkerSnapshots.Single(row => row.Id == ResidentNeedTests.Person);
        private static void ConfigureOffer(GridWorld world, string id, string item, int target) =>
            Assert.That(world.Facilities.TryConfigureShelf(id, item, target, out var reason), Is.True, reason);
        private static void AssertOffer(GridWorld world, string id, string item, int target)
        {
            Assert.That(world.Facilities.TryReadShelfOffer(id, out var actualItem, out var actualTarget), Is.True, id);
            Assert.That(actualItem, Is.EqualTo(item), id);
            Assert.That(actualTarget, Is.EqualTo(target), id);
        }
        private static void RejectOffer(GridWorld world, string id, string item, int target)
        {
            Assert.That(world.Facilities.TryConfigureShelf(id, item, target, out var reason), Is.False);
            Assert.That(reason, Is.Not.Null.And.Not.Empty);
        }
        private static void Tick(GridWorld world, int count) { for (int i = 0; i < count; i++) world.Tick(.1, Air); }
        private static T Load<T>(string name) where T : Object
        {
            var asset = AssetDatabase.LoadAssetAtPath<T>(Folder + name + ".asset");
            Assert.That(asset, Is.Not.Null, name);
            return asset;
        }
        private static void Edit(Object asset, Action<SerializedObject> edit)
        {
            using var data = new SerializedObject(asset);
            edit(data);
            data.ApplyModifiedPropertiesWithoutUndo();
        }

        // The original 3x3 shop footprint, support and public service execution are retained.
        // Only definition clones select the extra shelf face, item, price and local station key.
        private sealed class Scene : IDisposable
        {
            internal FacilityBlueprintSO Blueprint { get; }
            internal FacilityInteractionSO WaterFace { get; }
            internal FacilityInteractionSO TimberFace { get; }
            private readonly Dictionary<Object, string> originals;

            internal Scene(bool sameSku = false)
            {
                var blueprint = Load<FacilityBlueprintSO>("Shop shelf");
                var interaction = Load<FacilityInteractionSO>("Water for sale");
                var checkout = Load<FacilityBlueprintSO>("Shop checkout");
                originals = new[] { (Object)blueprint, interaction, checkout }
                    .Concat(Features(blueprint)).Concat(Features(checkout)).Distinct()
                    .ToDictionary(asset => asset, asset => EditorJsonUtility.ToJson(asset));
                Blueprint = Object.Instantiate(blueprint);
                WaterFace = Object.Instantiate(interaction);
                TimberFace = Object.Instantiate(interaction);
                Face(WaterFace, "water", Load<WorldItemSO>("Drinking water"), 3, new Vector2(0, .15f));
                Face(TimberFace, "timber", Load<WorldItemSO>(sameSku ? "Drinking water" : "Wood"), 5, new Vector2(2, .15f));
                Configure(Blueprint, "contract-multi-shelf", Features(blueprint).Where(feature => feature is not FacilityInteractionSO)
                    .Concat(new FacilityFeatureSO[] { WaterFace, TimberFace }).Concat(Features(checkout)).ToArray());
            }

            internal GridWorld Template() => FacilityCompositionTests.World(Blueprint);
            internal GridWorld Create(bool withDepot = false)
            {
                var world = Template();
                Assert.That(world.Grid.Height, Is.EqualTo(3));
                Assert.That(world.Rooms.IsExterior(new CellCoord(0, 0)), Is.True);
                Assert.That(world.Shops.TryResolveEntrance(new CellCoord(0, 0), out var entrance), Is.True);
                Assert.That(entrance, Is.EqualTo(new CellCoord(0, 0)));
                Place(world, Shop, Blueprint.Id, 5);
                if (withDepot) Place(world, Depot, "warehouse", 15);
                var definition = world.Facilities.Definitions.Single(row => row.Id == Blueprint.Id);
                foreach (var offer in world.Facilities.ReadShelfOffers(Shop))
                    Assert.That(offer.StationId, Is.EqualTo(definition.InteractionStationId(Shop,
                        definition.Interactions.Single(row => row.Key == offer.Key))));
                Assert.That(world.Facilities.TryGetSnapshot(Shop, out var snapshot), Is.True);
                Assert.That(snapshot.ShelfOffers.Select(row => row.StationId),
                    Is.EquivalentTo(world.Facilities.ReadShelfOffers(Shop).Select(row => row.StationId)));
                return world;
            }

            internal string Checkout(GridWorld world)
            {
                var definition = world.Facilities.Definitions.Single(row => row.Id == Blueprint.Id);
                return definition.InteractionStationId(Shop, definition.Interactions.Single(row => row.Kind == FacilityInteractionKind.Checkout));
            }

            private static void Face(FacilityInteractionSO face, string key, WorldItemSO item, int price, Vector2 anchor) => Edit(face, data =>
            {
                data.FindProperty("interactionKey").stringValue = key;
                data.FindProperty("item").objectReferenceValue = item;
                data.FindProperty("unitPrice").intValue = price;
                data.FindProperty("anchor").vector2Value = anchor;
            });

            public void Dispose()
            {
                try
                {
                    foreach (var original in originals)
                        Assert.That(EditorJsonUtility.ToJson(original.Key), Is.EqualTo(original.Value), original.Key.name);
                }
                finally { Object.DestroyImmediate(TimberFace); Object.DestroyImmediate(WaterFace); Object.DestroyImmediate(Blueprint); }
            }
        }
    }
}
