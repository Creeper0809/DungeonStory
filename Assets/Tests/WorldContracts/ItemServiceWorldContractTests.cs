using System.Linq;
using DungeonStory.World.Content;
using DungeonStory.World.Environment;
using DungeonStory.World.Inventory;
using DungeonStory.World.Persistence;
using DungeonStory.World.Residents;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using UnityEditor;
using UnityEngine;
using NUnit.Framework;
using static DungeonStory.Tests.WorldContracts.EquipmentWorldTests;

namespace DungeonStory.Tests.WorldContracts
{
    public static class ItemServiceWorldContractTests
    {
        private const string Station = "service-bench", Cuirass = "equipment-item:armor:cuirass";
        private static readonly EnvironmentStepInputs Air = new(20, 70);

        private static GridWorld Workshop(string blueprint, string equipment, out string instance)
        {
            var world = Create();
            ProductionOrderTests.Place(world, Station, blueprint, 6);
            Assert.That(world.Residents.TrySetWorkPriority(Actor, ResidentWorkKinds.Production, 1), Is.True);
            Assert.That(world.Residents.TrySetWorkPriority(Other, ResidentWorkKinds.Production, 0), Is.True);
            Assert.That(world.TryCreateIndividualItemForSetup(Station, equipment, out instance), Is.True);
            // Import a genuinely broken workpiece through the public save contract.
            string id = instance;
            var saved = ResidentNeedTests.Save(world);
            saved.itemInstances.Single(row => row.id == id).condition = 0;
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved, world, out var loaded, out var reason), Is.True, reason);
            return loaded;
        }

        private static void Tick(GridWorld world, int steps)
        {
            for (int i = 0; i < steps; i++) world.Tick(.1, Air);
        }
        private static SavedItemService Service(GridWorld world) =>
            GridWorldPersistence.CaptureForSceneReload(world).industry.facilities.Single(n => n.id == Station).production.itemService;
        private static int Stock(GridWorld world, string item) => ProductionOrderTests.Facility(world, Station).Inventory.Count(item);
        private static int Records(GridWorld world, string text) => world.Residents.GetRecentActivity(Actor)
            .Where(entry => entry.KindId == "journal:facility-use" && entry.Description.Contains(text)).Sum(entry => entry.Count);
        private static void BeginAtStation(GridWorld world)
        {
            for (int step = 0; step < 1800 && ProductionOrderTests.Facility(world, Station).OperatingFraction <= 0; step++)
                world.Tick(.05, Air);
            if (ProductionOrderTests.Facility(world, Station).OperatingFraction <= 0)
            {
                var queue = GridWorldPersistence.CaptureForSceneReload(world).industry.facilities.Single(n => n.id == Station).production;
                world.Facilities.TryReadProduction(Station, out var order);
                world.Facilities.TryReadProductionPlan(Station, order.RecipeKey, out var plan);
                Assert.Fail($"No station operation after 90 s. Selected={order.RecipeKey}, automatic={order.IsAutomatic}, " +
                    $"plan={plan.Status}, worker={queue.worker}, incoming={queue.incomingWorker}, service={queue.itemService?.instance}, " +
                    $"cloth={Stock(world, "material:cloth")}, ore={Stock(world, "ore")}.");
            }
            var service = Service(world);
            Assert.That(service, Is.Not.Null);
            Assert.That(service.worker, Is.EqualTo(Actor));
            Assert.That(service.progress, Is.GreaterThan(0).And.LessThan(1), "The worker must arrive and perform work.");
        }

        [TestCase(true)]
        [TestCase(false)]
        public static void FilteredRestockPreservesTheExactItemAcrossPickupAndLoadedJsonSave(bool retail)
        {
            var world = Create();
            ProductionOrderTests.Place(world, Station, retail ? "shop-shelf" : "tailoring-workbench", 6);
            if (retail) Assert.That(world.Facilities.TryConfigureShelf(Station, Shirt, 1, out var reason), Is.True, reason);
            else Assert.That(world.Facilities.TryRequestStock(Station, Shirt, 1), Is.True);
            Assert.That(world.Residents.TrySetWorkPriority(Actor, ResidentWorkKinds.Hauling, 1), Is.True);
            Assert.That(world.Residents.TrySetWorkPriority(Other, ResidentWorkKinds.Hauling, 0), Is.True);
            foreach (var worker in new[] { Actor, Other })
                Assert.That(world.Residents.TrySetWorkPriority(worker, ResidentWorkKinds.Production, 0), Is.True);
            string excluded = CreateShirt(world), chosen = CreateShirt(world);
            var setup = ResidentNeedTests.Save(world);
            setup.itemInstances.Single(row => row.id == (retail ? excluded : chosen)).condition = 0;
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(setup, world, out var staged, out var error), Is.True, error);
            world = staged;

            string source = IndividualContainerKey.Facility(Storage), bag = IndividualContainerKey.Character(Actor);
            bool Located(string id, string container, bool reserved) => world.IndividualItems.TryRead(id, out var row) &&
                row.Container == container && row.Reserved == reserved;
            foreach (string stop in new[] { source, bag })
            {
                Advance(world, () => Located(chosen, stop, true));
                var invalid = ResidentNeedTests.Save(world);
                invalid.itemInstances.Single(row => row.id == chosen).reservation = null;
                Assert.That(GridWorldPersistence.TryRestoreForSceneReload(invalid, world, out _, out _), Is.False,
                    "A saved trip with a missing item claim must fail.");
                world = Reload(world);
                Assert.That(Located(chosen, stop, true), Is.True);
                Assert.That(Located(excluded, source, false), Is.True);
            }
            Advance(world, () => Located(chosen, IndividualContainerKey.Facility(Station), false));
            world = Reload(world);
            Assert.That(Located(chosen, IndividualContainerKey.Facility(Station), false), Is.True);
            Assert.That(Located(excluded, source, false), Is.True);
            Assert.That(ResidentNeedTests.Save(world).itemInstances.Count(row => row.id == chosen), Is.EqualTo(1));
        }

        [TestCase(1)]
        [TestCase(2)]
        public static void SpoilageInLoadedHaulDropsOnlyTheExpiredIdentityAndRestoresOutstandingDelivery(int load)
        {
            const string product = "contract:perishable-individual", actor = ResidentNeedTests.Person;
            var template = AssetDatabase.LoadAssetAtPath<WorldItemSO>("Assets/Settings/World/HealthExpansion/Preserved left lung.asset");
            var sample = Object.Instantiate(template);
            GridWorld world;
            try
            {
                using (var item = new SerializedObject(sample))
                {
                    item.FindProperty("id").stringValue = product;
                    item.ApplyModifiedPropertiesWithoutUndo();
                }
                world = ResidentNeedTests.World(routine =>
                {
                    ResidentNeedTests.HoldNeedsAtFraction(routine);
                    routine.FindProperty("workSeconds").floatValue = 120;
                    routine.FindProperty("freeSeconds").floatValue = 0;
                }, catalog =>
                {
                    var items = catalog.FindProperty("items");
                    items.GetArrayElementAtIndex(items.arraySize++).objectReferenceValue = sample;
                }, height: 3);
            }
            finally { Object.DestroyImmediate(sample); }
            ProductionOrderTests.Place(world, Storage, "warehouse", 15);
            ProductionOrderTests.Place(world, Station, "shop-shelf", 3);
            Assert.That(world.Facilities.TryConfigureShelf(Station, product, load, out var reason), Is.True, reason);
            Assert.That(world.Residents.TrySetWorkPriority(actor, ResidentWorkKinds.Hauling, 1), Is.True);
            var ids = new string[load];
            for (int i = 0; i < load; i++)
                Assert.That(world.TryCreateIndividualItemForSetup(Storage, product, out ids[i]), Is.True);
            bool InBag(string id) => world.IndividualItems.TryRead(id, out var v) && v.Reserved &&
                v.Container == IndividualContainerKey.Character(actor);
            Advance(world, () => ids.All(InBag));
            var saved = ResidentNeedTests.Save(world);
            saved.itemInstances.Single(row => row.id == ids[0]).preservationRemaining = .02;
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved, world, out var loaded, out reason), Is.True, reason);
            world = loaded;
            bool Dropped() => world.IndividualItems.TryRead(ids[0], out var v) && v.Spoiled && !v.Reserved &&
                ItemInstances.TryReadLooseLocation(v.Container, out var site, out _, out _) && site == WorldSites.Local;
            Advance(world, Dropped);
            Assert.That(world.Construction.Workforce.TryReadWorker(actor, out var carrier), Is.True);
            Assert.That(carrier.CarriedIndividualUnits, Is.EqualTo(load - 1));
            world = Reload(world);
            Assert.That(Dropped(), Is.True);
            if (load == 2)
                Advance(world, () => world.IndividualItems.TryRead(ids[1], out var fresh) && !fresh.Spoiled && !fresh.Reserved &&
                    fresh.Container == IndividualContainerKey.Facility(Station));
            Tick(world, 20);
            world = Reload(world);
            Assert.That(world.Construction.Workforce.TryReadWorker(actor, out carrier), Is.True);
            Assert.That(carrier.CarriedIndividualUnits, Is.Zero);
            Assert.That(Dropped(), Is.True);
            var physical = ResidentNeedTests.Save(world).itemInstances.Where(row => row.item == product).ToArray();
            Assert.That(physical.Select(row => row.id), Is.EquivalentTo(ids));
            Assert.That(physical.Count(row => row.container == IndividualContainerKey.Facility(Station)), Is.EqualTo(load - 1));
        }

        [Test]
        public static void BrokenArmor_WaitsForOre_ResumesAfterDraftAndJsonReload_ConsumesOneOreForSameIdentity()
        {
            var world = Workshop("blacksmith-workbench", Cuirass, out string armor);
            Tick(world, 40);
            Assert.That(Service(world), Is.Null);
            Assert.That(world.IndividualItems.TryRead(armor, out var waiting), Is.True);
            Assert.That(waiting.Condition, Is.Zero);
            Assert.That(waiting.Reserved, Is.False);
            Assert.That(world.Facilities.TryDepositItem(Station, "unregistered:supply", 1), Is.False);
            ProductionOrderTests.Deposit(world, Station, "ore", 1);
            BeginAtStation(world);
            Tick(world, 15);
            Assert.That(world.CharacterOrderCommands.TrySetDrafted(Actor, true, out var reason), Is.True, reason);
            Tick(world, 10);
            var paused = Service(world);
            Assert.That(paused, Is.Not.Null);
            Assert.That(paused.worker, Is.Null.Or.Empty);
            Assert.That(paused.progress, Is.GreaterThan(0).And.LessThan(1));
            Tick(world, 20);
            Assert.That(Service(world).progress, Is.EqualTo(paused.progress).Within(1e-7));
            world = Reload(world);
            Assert.That(Service(world).progress, Is.EqualTo(paused.progress).Within(1e-6));
            Assert.That(world.IndividualItems.TryRead(armor, out var workpiece) && workpiece.Reserved, Is.True);
            Assert.That(world.CharacterOrderCommands.TrySetDrafted(Actor, false, out reason), Is.True, reason);
            Advance(world, () => world.IndividualItems.TryRead(armor, out var repaired) && repaired.Condition == 1);
            Assert.That(world.IndividualItems.TryRead(armor, out var result), Is.True);
            Assert.That(result.Reserved, Is.False);
            Assert.That(result.Container, Is.EqualTo(DungeonStory.World.Inventory.IndividualContainerKey.Facility(Station)));
            Assert.That(Service(world), Is.Null);
            Assert.That(Stock(world, "ore"), Is.Zero);
            Assert.That(Records(world, "수선 완료 · "), Is.EqualTo(1));
            Assert.That(Records(world, Station + " / " + Cuirass), Is.Zero, "Repair must not credit production of armor.");
        }

        [Test]
        public static void WornShirt_DismantlesAfterArrival_ProducesOneClothAndNoShirtCraftCredit()
        {
            var world = Workshop("tailoring-workbench", Shirt, out string shirt);
            BeginAtStation(world);
            Assert.That(Stock(world, "material:cloth"), Is.Zero);
            world = Reload(world);
            Assert.That(world.IndividualItems.TryRead(shirt, out var held) && held.Reserved, Is.True);
            double operatedSeconds = Service(world).progress * 20;
            for (int step = 0; step < 900 && world.IndividualItems.TryRead(shirt, out _); step++)
            {
                world.Tick(.1, Air);
                operatedSeconds += ProductionOrderTests.Facility(world, Station).OperatingFraction * .1;
            }
            Assert.That(world.IndividualItems.TryRead(shirt, out _), Is.False);
            Assert.That(operatedSeconds, Is.EqualTo(20).Within(.11), "Travel, waiting and reload must not advance the 20-second service.");
            Tick(world, 10);
            Assert.That(Stock(world, "material:cloth"), Is.EqualTo(1));
            Assert.That(Records(world, "분해 완료 · "), Is.EqualTo(1));
            Assert.That(Records(world, Station + " / " + Shirt), Is.Zero);
            world = Reload(world);
            Assert.That(Service(world), Is.Null);
            Assert.That(world.IndividualItems.TryRead(shirt, out _), Is.False);
            Assert.That(Stock(world, "material:cloth"), Is.EqualTo(1));
            Assert.That(Records(world, "분해 완료 · "), Is.EqualTo(1));
            Advance(world, () => Stock(world, "material:cloth") == 0);
            var made = ResidentNeedTests.Save(world).itemInstances;
            Assert.That(made.Any(item => item.id != shirt && item.container == IndividualContainerKey.Facility(Station) &&
                item.condition == 1), Is.True, "The automatic clothing plan must make an actual garment using the recovered cloth.");
        }

        [Test]
        public static void ServiceRestore_RejectsTargetOutsideWorkstation_AndKeepsOriginalWorkpiece()
        {
            var world = Workshop("tailoring-workbench", Shirt, out string workpiece);
            string otherShirt = CreateShirt(world);
            BeginAtStation(world);
            var invalid = ResidentNeedTests.Save(world);
            var production = invalid.industry.facilities.Single(node => node.id == Station).production;
            Assert.That(production.hasItemService, Is.True);
            production.hasItemService = false;
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(invalid, world, out _, out _), Is.False,
                "An inactive queue may contain an empty Unity placeholder, but cannot hide an actual workpiece.");
            production.hasItemService = true;
            production.itemService.instance = otherShirt;
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(invalid, world, out var rejected, out _), Is.False);
            Assert.That(rejected, Is.Null);
            Assert.That(world.IndividualItems.TryRead(workpiece, out var original) && original.Reserved, Is.True);
            Assert.That(world.IndividualItems.TryRead(otherShirt, out var untouched) && !untouched.Reserved, Is.True);
            Advance(world, () => !world.IndividualItems.TryRead(workpiece, out _));
            Assert.That(Stock(world, "material:cloth"), Is.EqualTo(1));
        }

        [Test]
        public static void CancelRepair_ReleasesOreAndArmor_HoldsOnlyThisIdentityUntilExplicitRestart() =>
            VerifyHeldWork(false);

        [Test]
        public static void PauseDismantling_ReleasesTheShirtAndResumesFromItsSavedProgress() =>
            VerifyHeldWork(true);

        private static void VerifyHeldWork(bool pause)
        {
            string product = pause ? Shirt : Cuirass;
            var world = Workshop(pause ? "tailoring-workbench" : "blacksmith-workbench", product, out string id);
            if (!pause) ProductionOrderTests.Deposit(world, Station, "ore", 1);
            BeginAtStation(world);
            Tick(world, 25);
            var started = Service(world);
            Assert.That(started.progress, Is.GreaterThan(.05));
            Assert.That(pause ? world.Facilities.TryPauseProductionPlan(Station, started.rule) :
                world.Facilities.TryCancelProduction(Station), Is.True);
            Assert.That(world.IndividualItems.TryRead(id, out var released) && !released.Reserved && released.Condition == 0, Is.True);
            if (!pause)
                Assert.That(ProductionOrderTests.Facility(world, Station).Inventory.Available("ore"), Is.EqualTo(1));
            Tick(world, 25);
            world = Reload(world);
            Tick(world, 30);
            Assert.That(Service(world), Is.Null, "An explicitly held target must not immediately start again.");
            Assert.That(world.IndividualItems.TryRead(id, out released) && !released.Reserved && released.Condition == 0, Is.True);
            if (!pause)
            {
                Assert.That(world.TryCreateIndividualItemForSetup(Station, product, out var second), Is.True);
                var fixture = ResidentNeedTests.Save(world);
                fixture.itemInstances.Single(item => item.id == second).condition = 0;
                Assert.That(GridWorldPersistence.TryRestoreForSceneReload(fixture, world, out var staged, out var error), Is.True, error);
                world = staged;
                Advance(world, () => world.IndividualItems.TryRead(second, out var other) && other.Reserved);
                Assert.That(Service(world).instance, Is.EqualTo(second));
                Assert.That(world.Facilities.TryCancelProduction(Station), Is.True);
                Tick(world, 10);
            }
            Assert.That(world.Facilities.TryResumeItemService(Station, "missing-instance"), Is.False);
            Assert.That(world.Facilities.TryResumeItemService(Station, id), Is.True);
            Assert.That(world.Facilities.TryResumeItemService(Station, id), Is.False);
            Advance(world, () => world.IndividualItems.TryRead(id, out var work) && work.Reserved);
            var resumed = Service(world);
            Assert.That(resumed.instance, Is.EqualTo(id));
            Assert.That(resumed.progress, Is.EqualTo(pause ? started.progress : 0).Within(.01));
            Advance(world, () => pause ? !world.IndividualItems.TryRead(id, out _) :
                world.IndividualItems.TryRead(id, out var result) && result.Condition == 1);
            Assert.That(Stock(world, pause ? "material:cloth" : "ore"), Is.EqualTo(pause ? 1 : 0));
            Assert.That(Records(world, pause ? "분해 완료 · " : "수선 완료 · "), Is.EqualTo(1));
        }
    }
}
