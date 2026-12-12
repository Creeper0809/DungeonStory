using DungeonStory.World.Inventory;
using System;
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

namespace DungeonStory.Tests.WorldContracts
{
    public static class RestockBeltTests
    {
        public static void Verify()
        {
            BeltAndCarrierShareTheShelfTarget(true);
            BeltAndCarrierShareTheShelfTarget(false);
            MixedDestinationsKeepTheirOwnReservations(MixedRoute.RestockFirst);
            MixedDestinationsKeepTheirOwnReservations(MixedRoute.ConstructionFirst);
            MixedDestinationsKeepTheirOwnReservations(MixedRoute.CancelConstruction);
            MixedDestinationsKeepTheirOwnReservations(MixedRoute.OtherWorker);
            GroundDetourTakesOnlyThePortionThatFits(false);
            GroundDetourTakesOnlyThePortionThatFits(true);
            OneDestinationReceivesTwoWeightedItems(false);
            OneDestinationReceivesTwoWeightedItems(true);
            LastStorageSlotGoesToTheFirstWorker(false);
            LastStorageSlotGoesToTheFirstWorker(true);
            RestockRetriesWhenSourceOrDestinationBecomesAvailable(false);
            RestockRetriesWhenSourceOrDestinationBecomesAvailable(true);
            TargetedBeltAndGroundHaulShareTheLastSlot(false);
            TargetedBeltAndGroundHaulShareTheLastSlot(true);
            TargetedBeltAndGroundHaulShareTheLastSlot(false, false);
        }

        [TestCase("raw-water")]
        [TestCase("food:grain")]
        public static void StorageTargetsFeedConsumersWhileRetainingTransferAndReservationBoundaries(string item)
        {
            const string source = "reserve-store", receiver = "other-store", consumer = "planter", worker = "courier", claim = "construction-claim";
            var catalog = AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>("Assets/Settings/World/SandboxContent/WorldCatalog.asset");
            var world = catalog.CreateWorld(40, 1, new CellData(TerrainKind.Ground, CellArea.Interior),
                naturalEnvironment: new NaturalEnvironmentSetup(new DungeonStory.World.Liquids.LiquidDefinition("water"), null, null, null));
            void Place(string id, string definition, int x) => Assert.That(world.Facilities.TryPlaceForSetup(id, definition, At(x), 0, out var error), Is.True, error);
            InventorySnapshot Stock(string id)
            { Assert.That(world.Facilities.TryGetSnapshot(id, out var node), Is.True); return node.Inventory; }
            void Tick(int count) { for (int i = 0; i < count; i++) world.Tick(.1, Air); }
            void Until(Func<bool> done, string message)
            { for (int i = 0; i < 1200 && !done(); i++) world.Tick(.1, Air); Assert.That(done(), Is.True, message); }
            Place(source, "warehouse", 2); Place(receiver, "warehouse", 20); Place(consumer, "soil-planter", 13);
            Assert.That(world.Facilities.TryDepositItem(source, item, 6), Is.True);
            Assert.That(world.Facilities.TryRequestStock(source, item, 6), Is.True);
            Assert.That(world.Facilities.TryRequestStock(receiver, item, 3), Is.True);
            Assert.That(world.Construction.Workforce.TryAdd(worker, At(12), 4), Is.True);
            Tick(30);
            Assert.That(Stock(receiver).Count(item), Is.Zero, "Warehouse-to-warehouse replenishment retains the source target.");
            Assert.That(Stock(source).Count(item), Is.EqualTo(6));

            Assert.That(world.Facilities.TryDefineTable("material-claim", 1, 1,
                new BuildSpecification(1, new[] { new ConstructionMaterial(item, 2) })), Is.True);
            Assert.That(world.Construction.TryStart(claim, "material-claim", At(34), 0, out var reason), Is.True, reason);
            Assert.That(world.Construction.Workforce.TryAdd("claim-owner", At(33), 2), Is.True);
            Assert.That(world.Construction.Workforce.SetExternalDispatch("claim-owner", true), Is.True);
            Assert.That(world.Construction.Workforce.TryAssignSite("claim-owner", claim), Is.True);
            Assert.That(Stock(source).Available(item), Is.EqualTo(4));
            Assert.That(world.Facilities.TryWithdrawItem(source, item, 5), Is.False,
                "A consumer transfer rule must not make another command consume reserved construction material.");
            Assert.That(world.Construction.TryCancel(claim, out reason), Is.True, reason);
            Assert.That(Stock(source).Available(item), Is.EqualTo(6), "Cancellation releases the original physical reservation.");
            Assert.That(world.Construction.Workforce.SetPaused("claim-owner", true), Is.True);

            Assert.That(world.Facilities.TryRequestStock(consumer, item, 5), Is.True);
            Until(() => Stock(consumer).Count(item) == 5, "The consumer must receive physical stock even when the warehouse is below its refill target.");
            Tick(50);
            Assert.That(Stock(source).Count(item), Is.EqualTo(1));
            Assert.That(Stock(consumer).Count(item), Is.EqualTo(5), "Storage must not reclaim the consumer's requested working stock.");
            Assert.That(Stock(receiver).Count(item), Is.Zero);
            Assert.That(world.Facilities.TryDepositItem(consumer, item, 2), Is.True,
                "Two physical units above the consumer target represent an available output surplus.");
            Until(() => Stock(source).Count(item) + Stock(receiver).Count(item) == 3 &&
                world.Construction.Workforce.WorkerSnapshots.Sum(w => w.Bag.Count(item)) == 0,
                "Surplus output must arrive in storage, including the carrier's physical return trip.");
            Assert.That(Stock(source).Count(item) + Stock(receiver).Count(item), Is.EqualTo(3));
            Assert.That(Stock(consumer).Count(item), Is.EqualTo(5));
            Assert.That(world.Construction.Workforce.WorkerSnapshots.Sum(w => w.Bag.Count(item)), Is.Zero);
        }

        public enum MixedRoute { RestockFirst, ConstructionFirst, CancelConstruction, OtherWorker }

        [TestCase(MixedRoute.RestockFirst)]
        [TestCase(MixedRoute.ConstructionFirst)]
        [TestCase(MixedRoute.CancelConstruction)]
        [TestCase(MixedRoute.OtherWorker)]
        public static void MixedDestinationsKeepTheirOwnReservations(MixedRoute scenario)
        {
            const string source = "source", shelf = "shelf", site = "site", worker = "main", helper = "other", water = "drinking-water", wood = "wood";
            var catalog = AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>("Assets/Settings/World/SandboxContent/WorldCatalog.asset");
            var world = catalog.CreateWorld(48, 1, new CellData(TerrainKind.Ground, CellArea.Interior));
            bool constructionFirst = scenario == MixedRoute.ConstructionFirst;
            bool cancelled = scenario == MixedRoute.CancelConstruction;
            bool competing = scenario == MixedRoute.OtherWorker;
            Assert.That(world.Facilities.TryPlaceForSetup(source, "warehouse", At(2), 0, out var error), Is.True, error);
            Assert.That(world.Facilities.TryPlaceForSetup(shelf, "shop-shelf", At(13), 0, out error), Is.True, error);
            Assert.That(world.Facilities.TryDefineTable("two-timber-bench", 1, 1,
                new BuildSpecification(1, new[] { new ConstructionMaterial(wood, 2) })), Is.True);
            Assert.That(world.Construction.Workforce.TryAdd(worker, At(11), 4), Is.True);
            if (constructionFirst)
            {
                // The normal scheduler gives construction first choice after completing a shelf order.
                Assert.That(world.Facilities.TryConfigureShelf(shelf, water, 1, out error), Is.True, error);
                Assert.That(world.Facilities.TryDepositItem(source, water, 1), Is.True);
                WaitFor(() => Stock(shelf).Count(water) == 1, "Complete one normal shelf order.");
            }
            int target = constructionFirst ? 3 : 2;
            Assert.That(world.Facilities.TryConfigureShelf(shelf, water, target, out error), Is.True, error);
            Assert.That(world.Facilities.TryDepositItem(source, water, 2), Is.True);
            Assert.That(world.Facilities.TryDepositItem(source, wood, competing ? 3 : 2), Is.True);
            Assert.That(world.Construction.TryStart(site, "two-timber-bench", At(14), 0, out error), Is.True, error);
            if (competing)
            {
                Assert.That(world.Construction.TryStart("other-site", "two-timber-bench", At(42), 0, out error), Is.True, error);
                Assert.That(world.Construction.Workforce.TryAdd(helper, At(45), 2), Is.True);
                Assert.That(world.Construction.Workforce.SetExternalDispatch(helper, true), Is.True);
                Assert.That(world.Construction.Workforce.TryAssignSite(helper, "other-site"), Is.True);
                Assert.That(Stock(source).Available(wood), Is.EqualTo(1));
            }
            WaitFor(() => Carrier().Stage == (constructionFirst ? ConstructionWorkerStage.ToSupply : ConstructionWorkerStage.ToRestockSupply),
                "The selected source trip must use the intended kind of primary order.");
            int extraWood = competing ? 1 : 2;
            Assert.That(Carrier().Bag.Total, Is.Zero);
            Assert.That(Stock(source).Count(water), Is.EqualTo(2));
            Assert.That(Stock(source).Available(water), Is.Zero);
            Assert.That(Stock(source).Count(wood), Is.EqualTo(competing ? 3 : 2));
            Assert.That(Stock(source).Available(wood), Is.Zero);
            Assert.That(world.Construction.Workforce.AssignedUnits(site, wood), Is.EqualTo(extraWood));
            Assert.That(world.Facilities.IncomingUnits(shelf, water), Is.EqualTo(2));
            var transit = GridWorldPersistence.CaptureForSceneReload(world);
            var savedCarrier = transit.construction.workers.Single(row => row.id == worker);
            Assert.That(savedCarrier.drops, Has.Length.EqualTo(1));
            string savedKind = savedCarrier.drops[0].destinationKind;
            savedCarrier.drops[0].destinationKind = "unregistered";
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(transit, world, out var invalid, out var readError), Is.False);
            Assert.That(invalid, Is.Null);
            Assert.That(readError, Does.Contain("delivery destination"));
            savedCarrier.drops[0].destinationKind = savedKind;
            if (constructionFirst)
            {
                // v52 derived the first stop from the worker stage and flagged each later restock.
                transit.version = 52;
                foreach (var row in transit.construction.workers)
                {
                    row.destinationKind = null;
                    if (row.drops == null) continue;
                    for (int i = 0; i < row.drops.Length; i++)
                    {
                        row.drops[i].restock = row.drops[i].destinationKind == "replenishment";
                        row.drops[i].destinationKind = null;
                    }
                }
            }
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(transit, world, out var resumed, out readError), Is.True, readError);
            world = resumed;
            Assert.That(Stock(source).Available(water) + Stock(source).Available(wood), Is.Zero);
            Assert.That(world.Construction.Workforce.AssignedUnits(site, wood), Is.EqualTo(extraWood));
            Assert.That(world.Facilities.IncomingUnits(shelf, water), Is.EqualTo(2));
            WaitFor(() => Carrier().Bag.Count(wood) == extraWood && Carrier().Bag.Count(water) == 2,
                "Both actual item stacks must be in the same bag before leaving the warehouse.");
            Assert.That(Carrier().Cell.X, Is.InRange(1, 3));
            Assert.That(world.Construction.Workforce.AssignedUnits(site, wood), Is.EqualTo(extraWood));
            Assert.That(world.Facilities.IncomingUnits(shelf, water), Is.EqualTo(2));
            if (competing)
            {
                Assert.That(Stock(source).Count(wood), Is.EqualTo(2));
                Assert.That(Stock(source).Available(wood), Is.Zero);
                Assert.That(world.Construction.Workforce.AssignedUnits("other-site", wood), Is.EqualTo(2));
            }
            world = Reload(world);
            Assert.That(Carrier().Bag.Count(wood), Is.EqualTo(extraWood));
            Assert.That(Carrier().Bag.Count(water), Is.EqualTo(2));
            Assert.That(world.Construction.Workforce.AssignedUnits(site, wood), Is.EqualTo(extraWood));
            Assert.That(world.Facilities.IncomingUnits(shelf, water), Is.EqualTo(2));
            if (cancelled)
            {
                Assert.That(world.Construction.TryCancel(site, out error), Is.True, error);
                Assert.That(world.Construction.Workforce.AssignedUnits(site, wood), Is.Zero);
                world = Reload(world);
            }
            WaitFor(() =>
            {
                Assert.That(Stock(source).Count(water), Is.Zero, "Loaded shelf cargo must not make a second warehouse trip.");
                return Stock(shelf).Count(water) == target;
            }, "The shelf must receive exactly its requested water.");
            Assert.That(world.Facilities.IncomingUnits(shelf, water), Is.Zero);
            Assert.That(Stock(shelf).Count(wood), Is.Zero);
            if (cancelled)
            {
                WaitFor(() => Stock(source).Available(wood) == 2 && Carrier().Bag.Total == 0, "Return both cancelled building materials.");
                Assert.That(world.Facilities.TryGetSnapshot(site, out _), Is.False);
            }
            else if (competing)
            {
                WaitFor(() => (world.Facilities.TryGetSnapshot("other-site", out _) ||
                    world.Construction.SiteSnapshots.Any(s => s.Id == "other-site" && s.Delivered.Count(wood) == 2)) &&
                    world.Construction.SiteSnapshots.Single(s => s.Id == site).Delivered.Count(wood) == 1,
                    "The competing claimant must deliver its own two reserved units and the near site gets only the spare.");
                Assert.That(Stock(source).Count(wood), Is.Zero);
            }
            else
            {
                WaitFor(() => world.Facilities.TryGetSnapshot(site, out _), "Construction must consume its own two units and finish.");
                Assert.That(Stock(source).Count(wood), Is.Zero);
            }

            ConstructionWorkerSnapshot Carrier()
            {
                Assert.That(world.Construction.Workforce.TryReadWorker(worker, out var result), Is.True);
                return result;
            }
            InventorySnapshot Stock(string id)
            {
                Assert.That(world.Facilities.TryGetSnapshot(id, out var node), Is.True, id);
                return node.Inventory;
            }
            void WaitFor(Func<bool> done, string message)
            {
                for (int i = 0; i < 2500 && !done(); i++) world.Tick(.1, Air);
                Assert.That(done(), Is.True, scenario + ": " + message);
            }
        }

        [TestCase(false)]
        [TestCase(true)]
        public static void GroundDetourTakesOnlyThePortionThatFits(bool storeLimitsLoad)
        {
            var world = ContractFacilityContent.CreateWorld(14);
            Assert.That(world.Construction.TryAddSupply("depot", At(12), storeLimitsLoad ? 3 : 10, out var error), Is.True, error);
            Assert.That(world.Construction.Ground.TryDrop(At(2), "wood", 1), Is.True);
            Assert.That(world.Construction.Ground.TryDrop(At(6), "stone", 8), Is.True);
            Assert.That(world.Construction.Workforce.TryAdd("collector", At(0), 4), Is.True);
            int portion = storeLimitsLoad ? 2 : 3;
            WaitFor(() => Bag().Count("wood") == 1 && Pile().Available("stone") == 8 - portion,
                "The on-route pile must reserve only the portion that fits beside the wood.");
            world = Reload(world);
            Assert.That(Bag().Count("wood"), Is.EqualTo(1));
            Assert.That(Pile().Count("stone"), Is.EqualTo(8));
            Assert.That(Pile().Available("stone"), Is.EqualTo(8 - portion));
            WaitFor(() => Bag().Count("stone") == portion && Bag().Count("wood") == 1, "The same trip should carry both items.");
            Assert.That(Stored().Total, Is.Zero);
            Assert.That(Pile().Count("stone"), Is.EqualTo(8 - portion));
            world = Reload(world);
            WaitFor(() => Stored().Count("wood") == 1, "The first mixed load must reach storage.");
            Assert.That(Stored().Count("stone"), Is.EqualTo(portion));
            Assert.That(Pile().Count("stone"), Is.EqualTo(8 - portion));

            InventorySnapshot Bag()
            {
                Assert.That(world.Construction.Workforce.TryReadWorker("collector", out var worker), Is.True);
                return worker.Bag;
            }
            InventorySnapshot Pile() => world.Construction.Ground.ReadPilesAt(At(6)).Single().Inventory;
            InventorySnapshot Stored() => world.Construction.SupplySnapshots.Single().Inventory;
            void WaitFor(Func<bool> done, string message)
            {
                for (int i = 0; i < 400 && !done(); i++) world.Tick(.1, Air);
                Assert.That(done(), Is.True, message);
            }
        }

        private static readonly EnvironmentStepInputs Air = new(20, 70);

        [TestCase(false)]
        [TestCase(true)]
        public static void OneDestinationReceivesTwoWeightedItems(bool construction)
        {
            const string source = "source", destination = "destination", worker = "carrier";
            const string ore = "ore", straw = "resource:grass-straw";
            var catalog = AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>("Assets/Settings/World/SandboxContent/WorldCatalog.asset");
            var ground = new CellData(TerrainKind.Ground, CellArea.Interior);
            var world = construction ? catalog.CreateWorld(20, 1, ground) : CreatePantryWorld(catalog, ground);
            Assert.That(world.Facilities.TryPlaceForSetup(source, "warehouse", At(2), 0, out var error), Is.True, error);
            if (construction)
            {
                Assert.That(world.Facilities.TryDefineTable("weighted-bench", 1, 1, new BuildSpecification(1,
                    new[] { new ConstructionMaterial(ore, 1), new ConstructionMaterial(straw, 4) })), Is.True);
                Assert.That(world.Construction.TryStart(destination, "weighted-bench", At(13), 0, out error), Is.True, error);
            }
            else
            {
                Assert.That(world.Facilities.TryPlaceForSetup(destination, "weighted-pantry", At(13), 0, out error), Is.True, error);
                Assert.That(world.Facilities.RequestedStock(destination, ore), Is.EqualTo(1));
                Assert.That(world.Facilities.RequestedStock(destination, straw), Is.EqualTo(4));
            }
            Assert.That(world.Facilities.TryDepositItem(source, ore, 2), Is.True);
            Assert.That(world.Facilities.TryDepositItem(source, straw, 5), Is.True);
            Assert.That(world.Construction.Workforce.TryAdd(worker, At(12), 3), Is.True);
            Assert.That(Carrier().Bag.FreeUnitsFor(ore), Is.EqualTo(1));
            Assert.That(Carrier().Bag.FreeUnitsFor(straw), Is.EqualTo(12));
            var pickup = construction ? ConstructionWorkerStage.ToSupply : ConstructionWorkerStage.ToRestockSupply;
            WaitFor(() => Carrier().Stage == pickup, "The resident must reserve both lines before approaching the source.");
            CheckClaims();
            // Each kind fits in a two-kilogram bag on its own. Their reserved load does not.
            var invalid = GridWorldPersistence.CaptureForSceneReload(world);
            invalid.construction.workers.Single(w => w.id == worker).capacity = 2;
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(invalid, world, out var rejected, out _), Is.False);
            Assert.That(rejected, Is.Null);
            CheckClaims();
            if (construction)
            {
                var injured = Reload(world);
                Assert.That(injured.Bodies.TryInjure(worker, "leg:left", 60), Is.True);
                Assert.That(injured.TryReadPerformance(worker, "performance:survival:haul-capacity", out double limit), Is.True);
                Assert.That(limit, Is.InRange(double.Epsilon, .999999));
                // A shorter-lived strength reduction does not make the physical save invalid.
                injured = Reload(injured);
                bool released = false;
                for (int i = 0; i < 1200 && !released; i++)
                {
                    injured.Tick(.1, Air);
                    Assert.That(injured.Construction.Workforce.TryReadWorker(worker, out var recovering), Is.True);
                    Assert.That(injured.Facilities.TryGetSnapshot(source, out var warehouse), Is.True);
                    Assert.That(recovering.Bag.Total, Is.Zero, "Reject the entire mixed claim at pickup.");
                    released = warehouse.Inventory.Available(ore) == 2 && warehouse.Inventory.Available(straw) == 5;
                }
                Assert.That(released, Is.True, "The injured carrier must release both uncollected lines.");
                Assert.That(injured.Construction.Workforce.AssignedUnits(destination, ore), Is.Zero);
                Assert.That(injured.Construction.Workforce.AssignedUnits(destination, straw), Is.Zero);
            }
            world = Reload(world);
            CheckClaims();
            WaitFor(() => Carrier().Bag.Total > 0, "The warehouse must physically release the complete mixed load.");
            CheckBag();
            world = Reload(world);
            CheckBag();
            WaitFor(() => construction ? world.Facilities.TryGetSnapshot(destination, out _) :
                Stock(destination).Count(ore) == 1 && Stock(destination).Count(straw) == 4,
                "The single destination must receive both of its requested lines.");
            Assert.That(Carrier().Bag.Total, Is.Zero);
            Assert.That(Stock(source).Count(ore), Is.EqualTo(1));
            Assert.That(Stock(source).Count(straw), Is.EqualTo(1));
            if (!construction)
            {
                Assert.That(world.Facilities.IncomingUnits(destination, ore), Is.Zero);
                Assert.That(world.Facilities.IncomingUnits(destination, straw), Is.Zero);
            }

            void CheckClaims()
            {
                Assert.That(Carrier().Stage, Is.EqualTo(pickup));
                Assert.That(Carrier().Bag.Total, Is.Zero);
                var stock = Stock(source);
                Assert.That(stock.Count(ore), Is.EqualTo(2));
                Assert.That(stock.Available(ore), Is.EqualTo(1));
                Assert.That(stock.Count(straw), Is.EqualTo(5));
                Assert.That(stock.Available(straw), Is.EqualTo(1));
                Assert.That(Incoming(ore), Is.EqualTo(1));
                Assert.That(Incoming(straw), Is.EqualTo(4));
            }
            void CheckBag()
            {
                var carrier = Carrier();
                Assert.That(carrier.Cell.X, Is.InRange(1, 3));
                Assert.That(carrier.Bag.Count(ore), Is.EqualTo(1));
                Assert.That(carrier.Bag.Count(straw), Is.EqualTo(4));
                Assert.That(carrier.Bag.Overweight || carrier.Bag.CanAdd(straw, 1), Is.False,
                    "One 2000 g ore and four 250 g straw exactly fill a 3 kg bag.");
                Assert.That(Incoming(ore), Is.EqualTo(1));
                Assert.That(Incoming(straw), Is.EqualTo(4));
            }
            long Incoming(string item) => construction ? world.Construction.Workforce.AssignedUnits(destination, item) :
                world.Facilities.IncomingUnits(destination, item);
            ConstructionWorkerSnapshot Carrier()
            {
                Assert.That(world.Construction.Workforce.TryReadWorker(worker, out var result), Is.True);
                return result;
            }
            InventorySnapshot Stock(string id)
            {
                Assert.That(world.Facilities.TryGetSnapshot(id, out var result), Is.True, id);
                return result.Inventory;
            }
            void WaitFor(Func<bool> done, string message)
            {
                for (int i = 0; i < 800 && !done(); i++) world.Tick(.1, Air);
                Assert.That(done(), Is.True, (construction ? "construction: " : "facility: ") + message);
            }
        }

        private static GridWorld CreatePantryWorld(WorldContentCatalogSO original, CellData ground, bool singleSlot = false)
        {
            const string folder = "Assets/Settings/World/SandboxContent/";
            var catalog = UnityEngine.Object.Instantiate(original);
            var blueprint = UnityEngine.Object.Instantiate(AssetDatabase.LoadAssetAtPath<FacilityBlueprintSO>(folder + "Medical bed.asset"));
            var pantry = UnityEngine.Object.Instantiate(AssetDatabase.LoadAssetAtPath<FacilityInventorySO>(folder + "Kitchen pantry.asset"));
            try
            {
                using var stock = new SerializedObject(pantry);
                if (singleSlot)
                {
                    SetTarget(0, "Drinking water", 1);
                    stock.FindProperty("replenishmentTargets").arraySize = 1;
                    stock.FindProperty("allowedItems").arraySize = 0;
                    stock.FindProperty("capacity").intValue = 1;
                    stock.FindProperty("offersHauling").boolValue = true;
                    stock.FindProperty("beltIn").intValue = (int)FacilityPortSides.All;
                    stock.FindProperty("beltOut").intValue = (int)FacilityPortSides.All;
                }
                else
                {
                    SetTarget(0, "Ore", 1);
                    SetTarget(1, "GrassStraw", 4);
                }
                stock.ApplyModifiedPropertiesWithoutUndo();
                using var facility = new SerializedObject(blueprint);
                facility.FindProperty("id").stringValue = singleSlot ? SlotDepot : "weighted-pantry";
                var features = facility.FindProperty("features");
                features.arraySize = 1;
                features.GetArrayElementAtIndex(0).objectReferenceValue = pantry;
                facility.ApplyModifiedPropertiesWithoutUndo();
                using var settings = new SerializedObject(catalog);
                var facilities = settings.FindProperty("facilities");
                int index = facilities.arraySize++;
                facilities.GetArrayElementAtIndex(index).objectReferenceValue = blueprint;
                settings.ApplyModifiedPropertiesWithoutUndo();
                return catalog.CreateWorld(20, 1, ground);

                void SetTarget(int slot, string name, int quantity)
                {
                    var item = AssetDatabase.LoadAssetAtPath<WorldItemSO>(folder + name + ".asset");
                    Assert.That(item, Is.Not.Null, name);
                    stock.FindProperty("allowedItems").GetArrayElementAtIndex(slot).objectReferenceValue = item;
                    var target = stock.FindProperty("replenishmentTargets").GetArrayElementAtIndex(slot);
                    target.FindPropertyRelative("item").objectReferenceValue = item;
                    target.FindPropertyRelative("units").intValue = quantity;
                }
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(catalog);
                UnityEngine.Object.DestroyImmediate(blueprint);
                UnityEngine.Object.DestroyImmediate(pantry);
            }
        }
        private static CellCoord At(int x) => new(x, 0);

        private const string SlotDepot = "one-slot-depot", Supply = "water-store", Receiver = "receiving-store",
            Water = "drinking-water", Wood = "wood";

        // Both instances share the same authored inventory and stock target. The filled supplier
        // keeps zero water locally, so only the receiving instance has space for the wood.
        private static GridWorld OneSlotWorld(int sourceX, int destinationX)
        {
            var catalog = AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>("Assets/Settings/World/SandboxContent/WorldCatalog.asset");
            var world = CreatePantryWorld(catalog, new CellData(TerrainKind.Ground, CellArea.Interior), singleSlot: true);
            Assert.That(world.Facilities.TryPlaceForSetup(Supply, SlotDepot, At(sourceX), 0, out var error), Is.True, error);
            Assert.That(world.Facilities.TryPlaceForSetup(Receiver, SlotDepot, At(destinationX), 0, out error), Is.True, error);
            Assert.That(world.Facilities.TryRequestStock(Supply, Water, 0), Is.True);
            Assert.That(world.Facilities.RequestedStock(Receiver, Water), Is.EqualTo(1));
            Assert.That(world.Facilities.TryDepositItem(Supply, Water, 1), Is.True);
            return world;
        }

        [TestCase(false)]
        [TestCase(true)]
        public static void RestockRetriesWhenSourceOrDestinationBecomesAvailable(bool fullDestination)
        {
            const string carrier = "carrier";
            var world = OneSlotWorld(1, 12);
            var facilities = world.Facilities;
            if (fullDestination)
                Assert.That(facilities.TryDepositItem(Receiver, Wood, 1), Is.True);
            else
                Assert.That(facilities.TryWithdrawItem(Supply, Water, 1), Is.True);

            Assert.That(world.Construction.Workforce.TryAdd(carrier, At(18), 1), Is.True);
            world.Tick(1, Air);
            Assert.That(world.Construction.Workforce.TryReadWorker(carrier, out var worker), Is.True);
            Assert.That(worker.Stage, Is.EqualTo(ConstructionWorkerStage.Idle));
            Assert.That(worker.Bag.Total, Is.Zero);
            Assert.That(facilities.IncomingUnits(Receiver, Water), Is.Zero);
            Assert.That(Stock(Supply).Count(Water), Is.EqualTo(fullDestination ? 1 : 0));
            Assert.That(Stock(Supply).Available(Water), Is.EqualTo(fullDestination ? 1 : 0));
            Assert.That(Stock(Receiver).Count(Wood), Is.EqualTo(fullDestination ? 1 : 0));

            if (fullDestination)
                Assert.That(facilities.TryWithdrawItem(Receiver, Wood, 1), Is.True);
            else
                Assert.That(facilities.TryDepositItem(Supply, Water, 1), Is.True);

            for (int i = 0; i < 800 && Stock(Receiver).Count(Water) == 0; i++)
                world.Tick(.1, Air);
            Assert.That(Stock(Receiver).Count(Water), Is.EqualTo(1));
            Assert.That(Stock(Supply).Total, Is.Zero);
            Assert.That(facilities.IncomingUnits(Receiver, Water), Is.Zero);
            Assert.That(world.Construction.Workforce.TryReadWorker(carrier, out worker), Is.True);
            Assert.That(worker.Bag.Total, Is.Zero);

            InventorySnapshot Stock(string id)
            {
                Assert.That(facilities.TryGetSnapshot(id, out var node), Is.True, id);
                return node.Inventory;
            }
        }

        [TestCase(true)]
        [TestCase(false)]
        public static void LastStorageSlotGoesToTheFirstWorker(bool groundFirst)
        {
            const string first = "first-worker", next = "second-worker";
            var world = OneSlotWorld(1, 12);
            var ground = world.Construction.Ground;
            if (groundFirst)
            {
                Assert.That(world.Facilities.TryRequestStock(Receiver, Water, 0), Is.True);
                Assert.That(ground.TryDrop(At(8), Wood, 1), Is.True);
            }
            Assert.That(world.Construction.Workforce.TryAdd(first, At(18), 1), Is.True);
            Wait(() => Worker(first).Stage == (groundFirst ? ConstructionWorkerStage.GroundPickup : ConstructionWorkerStage.ToRestockSupply));
            if (groundFirst) Assert.That(world.Facilities.TryRequestStock(Receiver, Water, 1), Is.True);
            else Assert.That(ground.TryDrop(At(8), Wood, 1), Is.True);
            Assert.That(world.Construction.Workforce.TryAdd(next, At(17), 1), Is.True);
            CheckSingleClaim(groundFirst);
            world = Reload(world);
            world.Tick(1, Air);
            CheckSingleClaim(groundFirst);
            Assert.That(Worker(next).Stage, Is.EqualTo(ConstructionWorkerStage.Idle), "No second claim on the reserved last slot.");

            Assert.That(world.Construction.Workforce.SetPaused(first, true), Is.True);
            Assert.That(PileAvailable(), Is.EqualTo(1));
            Assert.That(Stock(Supply).Available(Water), Is.EqualTo(1));
            Assert.That(world.Facilities.IncomingUnits(Receiver, Water), Is.Zero);
            if (!groundFirst) Assert.That(world.Facilities.TryRequestStock(Receiver, Water, 0), Is.True);
            Wait(() => Worker(next).Stage == (groundFirst ? ConstructionWorkerStage.ToRestockSupply : ConstructionWorkerStage.GroundPickup));
            CheckSingleClaim(!groundFirst);
            string winner = groundFirst ? Water : Wood;
            Wait(() => Worker(next).Bag.Count(winner) == 1);
            Assert.That(Stock(Receiver).Total, Is.Zero);
            world = Reload(world);
            Assert.That(Worker(next).Bag.Count(winner), Is.EqualTo(1));
            Wait(() => Stock(Receiver).Count(winner) == 1);
            Assert.That(Worker(next).Bag.Total, Is.Zero);
            Assert.That(Stock(Receiver).Total, Is.EqualTo(1));
            Assert.That(Stock(Supply).Count(Water), Is.EqualTo(groundFirst ? 0 : 1));
            Assert.That(PileAvailable(), Is.EqualTo(groundFirst ? 1 : 0));
            Assert.That(world.Facilities.IncomingUnits(Receiver, Water), Is.Zero);

            void CheckSingleClaim(bool woodReserved)
            {
                Assert.That(Stock(Supply).Count(Water), Is.EqualTo(1));
                Assert.That(Stock(Supply).Available(Water), Is.EqualTo(woodReserved ? 1 : 0));
                Assert.That(world.Construction.Ground.ReadPilesAt(At(8)).Single().Inventory.Count(Wood), Is.EqualTo(1));
                Assert.That(PileAvailable(), Is.EqualTo(woodReserved ? 0 : 1));
                Assert.That(world.Facilities.IncomingUnits(Receiver, Water), Is.EqualTo(woodReserved ? 0 : 1));
                Assert.That(Stock(Receiver).Total, Is.Zero);
            }
            int PileAvailable() => world.Construction.Ground.ReadPilesAt(At(8)).Sum(p => p.Inventory.Available(Wood));
            ConstructionWorkerSnapshot Worker(string id)
            {
                Assert.That(world.Construction.Workforce.TryReadWorker(id, out var result), Is.True, id);
                return result;
            }
            InventorySnapshot Stock(string id) => world.Construction.SupplySnapshots.Single(s => s.Id == id).Inventory;
            void Wait(Func<bool> done)
            {
                for (int i = 0; i < 800 && !done(); i++) world.Tick(.1, Air);
                Assert.That(done(), Is.True, "First claim=" + (groundFirst ? Wood : Water));
            }
        }

        [TestCase(true, true)]
        [TestCase(false, true)]
        [TestCase(false, false)]
        public static void TargetedBeltAndGroundHaulShareTheLastSlot(bool beltFirst, bool targeted = true)
        {
            var world = OneSlotWorld(0, 5);
            foreach (var (id, type, x) in new[] { ("ejector", "ejector", 1), ("belt1", "belt", 2), ("belt2", "belt", 3), ("belt3", "belt", 4) })
                Assert.That(world.Facilities.TryPlaceForSetup(id, type, At(x), 0, out var reason), Is.True, reason);
            if (beltFirst)
            {
                StartBelt();
                world.Tick(.1, Air);
                Assert.That(Node("belt1").Inventory.Count(Water), Is.EqualTo(1));
                Assert.That(world.Facilities.TryDepositItem(Supply, Water, 1), Is.True, "Keep the supplier full so it cannot accept the competing wood.");
            }
            else Assert.That(world.Facilities.TryRequestStock(Receiver, Water, 0), Is.True);
            Assert.That(world.Construction.Ground.TryDrop(At(9), Wood, 1), Is.True);
            Assert.That(world.Construction.Workforce.TryAdd("collector", At(18), 1), Is.True);
            world.Tick(.1, Air);
            if (!beltFirst)
            {
                Assert.That(PileAvailable(), Is.Zero);
                Assert.That(world.Facilities.TryRequestStock(Receiver, Water, 1), Is.True);
                StartBelt();
                world.Tick(.1, Air);
            }
            Assert.That(Node("ejector").UnitsDispatched, Is.EqualTo(beltFirst ? 1 : 0));
            CheckContention();
            world = Reload(world);
            CheckContention();
            if (!beltFirst) Assert.That(world.Construction.Workforce.SetPaused("collector", true), Is.True);
            for (int i = 0; i < 200 && Node(Receiver).Inventory.Count(Water) < 1; i++) world.Tick(.1, Air);
            Assert.That(Node(Receiver).Inventory.Count(Water), Is.EqualTo(1));
            Assert.That(Node("belt1").Inventory.Total + Node("belt2").Inventory.Total + Node("belt3").Inventory.Total, Is.Zero);
            Assert.That(Node(Supply).Inventory.Count(Water), Is.EqualTo(beltFirst ? 1 : 0));
            Assert.That(world.Facilities.IncomingUnits(Receiver, Water), Is.Zero);
            Assert.That(PileAvailable(), Is.EqualTo(1));

            void StartBelt() => Assert.That(world.Facilities.TryRouteEjector("ejector", targeted ? Receiver : null, Water, 10), Is.True);
            int PileAvailable() => world.Construction.Ground.ReadPilesAt(At(9)).Single().Inventory.Available(Wood);
            FacilitySnapshot Node(string id)
            {
                Assert.That(world.Facilities.TryGetSnapshot(id, out var node), Is.True, id);
                return node;
            }
            void CheckContention()
            {
                Assert.That(Node(Receiver).Inventory.Total, Is.Zero);
                Assert.That(world.Facilities.IncomingUnits(Receiver, Water), Is.EqualTo(beltFirst ? 1 : 0));
                Assert.That(PileAvailable(), Is.EqualTo(beltFirst ? 1 : 0));
                Assert.That(Node("belt1").Inventory.Count(Water) + Node("belt2").Inventory.Count(Water) +
                    Node("belt3").Inventory.Count(Water), Is.EqualTo(beltFirst ? 1 : 0));
            }
        }
        private static GridWorld Reload(GridWorld world)
        {
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(GridWorldPersistence.CaptureForSceneReload(world), world,
                out var loaded, out string error), Is.True, error);
            return loaded;
        }

        [TestCase(true)]
        [TestCase(false)]
        public static void BeltAndCarrierShareTheShelfTarget(bool beltFirst)
        {
            const string item = "drinking-water";
            const int target = 3;
            var catalog = AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>("Assets/Settings/World/SandboxContent/WorldCatalog.asset");
            var world = catalog.CreateWorld(15, 1, new CellData(TerrainKind.Ground, CellArea.Interior));
            var facilities = world.Facilities;
            var air = new EnvironmentStepInputs(20, 70);
            Place("source", "warehouse", 0);
            Place("sender", "ejector", 1);
            Place("belt", "belt", 2);
            Place("shelf", "shop-shelf", 3);
            Assert.That(facilities.TryDepositItem("source", item, 9), Is.True);
            Assert.That(facilities.TryRequestStock("shelf", item, target), Is.True);

            if (beltFirst)
            {
                Assert.That(facilities.TryRouteEjector("sender", "shelf", item, 10), Is.True);
                world.Tick(.1, air);
                Assert.That(Read("belt").Inventory.Count(item), Is.EqualTo(1));
            }
            Assert.That(world.Construction.Workforce.TryAdd("porter", new CellCoord(12, 0), 4), Is.True);
            world.Tick(.1, air);
            Assert.That(world.Construction.Workforce.TryReadWorker("porter", out var worker), Is.True);
            Assert.That(worker.Stage, Is.EqualTo(ConstructionWorkerStage.ToRestockSupply));
            Assert.That(worker.Units, Is.EqualTo(beltFirst ? 2 : 3));
            Assert.That(facilities.IncomingUnits("shelf", item), Is.EqualTo(target));
            if (!beltFirst) Assert.That(facilities.TryRouteEjector("sender", "shelf", item, 10), Is.True);

            // The source still holds unreserved merchandise while the porter approaches it.
            world.Tick(1, air);
            Assert.That(Read("sender").UnitsDispatched, Is.EqualTo(beltFirst ? 1 : 0));
            for (int i = 0; i < 600 && Read("shelf").Inventory.Count(item) < target; i++) world.Tick(.1, air);
            world.Tick(1, air);
            Assert.That(Read("shelf").Inventory.Count(item), Is.EqualTo(target));
            Assert.That(Read("source").Inventory.Count(item), Is.EqualTo(6));
            Assert.That(Read("belt").Inventory.Count(item), Is.Zero);
            Assert.That(Read("sender").UnitsDispatched, Is.EqualTo(beltFirst ? 1 : 0));
            Assert.That(facilities.IncomingUnits("shelf", item), Is.Zero);
            Assert.That(world.Construction.Workforce.TryReadWorker("porter", out worker), Is.True);
            Assert.That(worker.Bag.Total, Is.Zero);

            void Place(string id, string kind, int x) =>
                Assert.That(facilities.TryPlaceForSetup(id, kind, new CellCoord(x, 0), 0, out var reason), Is.True, reason);

            FacilitySnapshot Read(string id)
            {
                Assert.That(facilities.TryGetSnapshot(id, out var snapshot), Is.True, id);
                return snapshot;
            }
        }
    }
}
