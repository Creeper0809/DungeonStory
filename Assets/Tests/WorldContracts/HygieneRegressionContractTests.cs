using System;
using System.Collections.Generic;
using System.Linq;
using DungeonStory.World.Content;
using DungeonStory.World.Environment;
using DungeonStory.World.Inventory;
using DungeonStory.World.Persistence;
using DungeonStory.World.Residents;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace DungeonStory.Tests.WorldContracts
{
    public sealed class HygieneRegressionContractTests
    {
        private const string Actor = ResidentNeedTests.Person;
        private const string Shared = "Assets/Settings/World/SandboxContent/";
        private static readonly EnvironmentStepInputs Air = new(20, 70);

        [Test]
        public void ActualDemoRoutineWashesPhysicalDirtAndResumesWithoutDuplicateCompletion()
        {
            var catalog = AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>("Assets/Settings/World/Demo/DemoCatalog.asset");
            var world = catalog.CreateWorld(20, 4, new CellData(TerrainKind.Ground, CellArea.Interior),
                naturalEnvironment: new NaturalEnvironmentSetup(new DungeonStory.World.Liquids.LiquidDefinition("water"), null, null, null));
            Assert.That(world.Construction.Workforce.TryAdd(Actor, new CellCoord(1, 0), 4), Is.True);
            Assert.That(world.Residents.TryEnroll(Actor), Is.True);
            Assert.That(world.Residents.TryReadHygiene(Actor, out var initial) && initial.Enabled, Is.True,
                "The actual Demo routine must retain its authored physical hygiene profile.");
            Assert.That(world.Facilities.TryPlaceForSetup("actual-demo-shower", "shower", new CellCoord(3, 0), 0, out var failure), Is.True, failure);
            Assert.That(world.Facilities.TryGetSnapshot("actual-demo-shower", out var shower), Is.True);
            var resources = shower.Definition.ServiceResources;
            Assert.That(world.Facilities.TryFillReservoir(shower.Id, resources.InputReservoir, resources.Fluid, resources.Units * 2), Is.True);
            var saved = ResidentNeedTests.Save(world);
            saved.residents.actors.Single(row => row.id == Actor).hygiene = new SavedHygiene { soil = .9, hands = false };
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved, world, out var loaded, out failure), Is.True, failure);
            world = loaded;
            int completed = 0;
            world.Residents.ActivityCompleted += (kind, id, activity, target, serial, cell) =>
            { if (id == Actor && target == "actual-demo-shower" && kind == ResidentActivityKind.FacilityUse) completed++; };
            for (int i = 0; i < 1200 && completed == 0; i++) world.Tick(.1, Air);
            Assert.That(completed, Is.EqualTo(1), "Actual Demo body care must finish at the shower.");
            Assert.That(world.Residents.TryReadHygiene(Actor, out var clean) && clean.Body == BodyCleanliness.Fresh, Is.True);
            Assert.That(world.Facilities.TryGetSnapshot(shower.Id, out var after), Is.True);
            Assert.That(after.Reservoirs.Single(row => row.Key == resources.InputReservoir).Units, Is.EqualTo(resources.Units));
            saved = ResidentNeedTests.Save(world);
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved, world, out loaded, out failure), Is.True, failure);
            loaded.Residents.ActivityCompleted += (kind, id, activity, target, serial, cell) =>
            { if (id == Actor && target == "actual-demo-shower" && kind == ResidentActivityKind.FacilityUse) completed++; };
            loaded.Tick(.1, Air);
            Assert.That(completed, Is.EqualTo(1));
        }

        [Test]
        public void BodyDistressCanTriggerAnEpisodeWithoutStackingMoodPenalties()
        {
            const string person = "episode-resident";
            var world = ResidentBreakdownEpisodeTests.Create(ResidentBreakdownKind.CompulsiveWash, natural: true,
                configureEpisodes: cause =>
                {
                    using var data = new SerializedObject(cause);
                    data.FindProperty("moodLoss").floatValue = 0;
                    data.ApplyModifiedPropertiesWithoutUndo();
                });
            var saved = ResidentNeedTests.Save(world);
            saved.residents.actors.Single(row => row.id == person).hygiene = new SavedHygiene { hands = true, soil = .9 };
            world = Restore(world, saved);
            Assert.That(world.Residents.TryReadHygiene(person, out var initialBody), Is.True);
            Assert.That(initialBody.Body, Is.EqualTo(BodyCleanliness.Foul));
            AssertBodyMood(world, person);
            Until(world, () => Read(world, person).BreakdownKind == ResidentBreakdownKind.CompulsiveWash, "Actual body dirt must trigger the existing breakdown definition.");
            Assert.That(Read(world, person).BreakdownKind, Is.EqualTo(ResidentBreakdownKind.CompulsiveWash));
            Assert.That(Read(world, person).MoodEffectCount, Is.Zero);
            // An already-running survival wash can finish before episode selection.
            // The mood row must track the current body state, with no timed copy.
            AssertBodyMood(world, person);
            var state = ResidentNeedTests.Save(world).residents.actors.Single(row => row.id == person);
            Assert.That((state.distress ?? Array.Empty<SavedDistress>()).All(row => row.remaining == null || row.remaining.Length == 0), Is.True);
        }

        [TestCase(ResidentBreakdownKind.CompulsiveWash)]
        [TestCase(ResidentBreakdownKind.AccidentWithdrawal)]
        public void BodyRecoveryFinishesWithAnUnrecoveredLegacyNeedAcrossReload(ResidentBreakdownKind kind)
        {
            const string person = "episode-resident";
            var world = ResidentBreakdownEpisodeTests.Create(kind);
            var saved = ResidentNeedTests.Save(world);
            var actor = saved.residents.actors.Single(row => row.id == person);
            actor.needs.Single(row => row.id == "need:hygiene").value = .03;
            actor.hygiene = new SavedHygiene { hands = true, soil = .9 };
            world = Restore(world, saved);
            Until(world, () => Read(world, person).ActivityId == "activity:wash", "A dirty episode must start physical washing.");
            world = ProductionOrderTests.Reload(world);
            Until(world, () => Read(world, person).FixationCause == null, "Completed body care must release the episode.");
            Assert.That(world.Residents.TryReadHygiene(person, out var clean), Is.True);
            Assert.That(clean.DirtyHands, Is.False);
            Assert.That((int)clean.Body, Is.LessThan((int)BodyCleanliness.Dusty));
            Assert.That(ResidentNeedTests.Read(world, person, "need:hygiene"), Is.EqualTo(.03).Within(1e-6));
        }

        [Test]
        public void AccidentDirtiesTheCharacterOnceAndPreservesTheLegacyNeed()
        {
            const string person = "episode-resident";
            var world = ResidentBreakdownEpisodeTests.Create(ResidentBreakdownKind.ReliefPanic);
            double legacy = ResidentNeedTests.Read(world, person, "need:hygiene");
            Until(world, () => ResidentNeedTests.Save(world).residents.actors.Single(row => row.id == person).breakdown?.hadAccident == true,
                "The accident must commit its physical output.");
            Assert.That(world.Residents.TryReadHygiene(person, out var dirty), Is.True);
            Assert.That(dirty.DirtyHands, Is.True);
            Assert.That(dirty.Soil, Is.GreaterThanOrEqualTo(.35));
            Assert.That(ResidentNeedTests.Read(world, person, "need:hygiene"), Is.EqualTo(legacy).Within(1e-6));
            world = ProductionOrderTests.Reload(world);
            Assert.That(world.Residents.TryReadHygiene(person, out var restored), Is.True);
            Assert.That(restored.Soil, Is.EqualTo(dirty.Soil).Within(1e-6));
        }

        [Test]
        public void UrgentMealInterruptsAStationThroughNearbyHandwashing()
        {
            var world = ProductionOrderTests.CreateStaffedScene();
            Assert.That(world.Construction.Workforce.SetPaused("relief-worker", true), Is.True);
            Place(world, "wash", "wash-tub", 2);
            Deposit(world, "wash", "drinking-water", 2);
            Place(world, "food", "warehouse", 0);
            Deposit(world, "food", "meal", 2);
            Assert.That(world.Facilities.TryQueueProduction("kiln", 2), Is.True);
            Assert.That(world.Residents.TrySetWorkPriority(Actor, ResidentWorkKinds.Production, 1), Is.True);
            Until(world, () => Read(world, Actor).ActivityId == "station-duty", "The resident must be doing assigned work.");
            var saved = ResidentNeedTests.Save(world);
            var actor = saved.residents.actors.Single(row => row.id == Actor);
            actor.hygiene = new SavedHygiene { hands = true, soil = .1 };
            actor.needs.Single(row => row.id == ResidentNeedTests.Hunger).value = .05;
            world = Restore(world, saved);
            int meals = Read(world, Actor).Meals;
            int waterBeforeUrgentWash = Stock(world, "wash", "drinking-water");
            Assert.That(waterBeforeUrgentWash, Is.GreaterThan(0));
            Until(world, () => Read(world, Actor).ActivityId == "activity:handwash", "Urgent takeover must prepare dirty hands.");
            Assert.That(Read(world, Actor).Meals, Is.EqualTo(meals));
            Until(world, () => world.Residents.TryReadHygiene(Actor, out var hygiene) && !hygiene.DirtyHands,
                "The target resident must complete the urgent hand wash.");
            Assert.That(Stock(world, "wash", "drinking-water"), Is.EqualTo(waterBeforeUrgentWash - 1),
                "Only the target resident is active, and this urgent hand wash consumes exactly one unit.");
            Until(world, () => Read(world, Actor).Meals > meals, "The actual meal must follow washing.");
            Assert.That(world.Residents.TryReadHygiene(Actor, out var clean), Is.True);
            Assert.That(clean.DirtyHands, Is.False);
            Assert.That(Stock(world, "wash", "drinking-water"), Is.EqualTo(waterBeforeUrgentWash - 1));
        }

        [TestCase("cultivation-grain-ration", "food:grain-ration", 1, true, false)]
        [TestCase("cultivation-grain-ration", "food:grain-ration", 1, true, true)]
        [TestCase("boil-drinking-water", "drinking-water", 4, false, false)]
        public void ProductionHandwashingFollowsTheActiveKitchenRecipe(string recipe, string output, int units, bool preparesFood, bool automatic)
        {
            var world = WorkingWorld();
            Place(world, "wash", "wash-tub", 2);
            Deposit(world, "wash", "drinking-water", 2);
            Place(world, "kitchen", "restaurant-kitchen", 8);
            foreach (var choice in world.Facilities.Definitions.Single(d => d.Id == "restaurant-kitchen").ProductionOptions)
                if (world.Facilities.TryReadProductionPlan("kitchen", choice.Key, out var plan) && plan.Configured && !plan.Paused)
                    Assert.That(world.Facilities.TryPauseProductionPlan("kitchen", choice.Key), Is.True);
            Deposit(world, "kitchen", "raw-water", units);
            Deposit(world, "kitchen", preparesFood ? "food:grain" : "wood", 1);
            if (automatic) Assert.That(world.Facilities.TrySetProductionPlan("kitchen", recipe, 0, units), Is.True);
            else Assert.That(world.Facilities.TryQueueProduction("kitchen", recipe, units), Is.True);
            Assert.That(world.Residents.TrySetWorkPriority(Actor, ResidentWorkKinds.Production, 1), Is.True);
            Until(world, () => Read(world, Actor).ActivityId == "station-duty" && Read(world, Actor).TargetId == "kitchen",
                "The production worker must claim the kitchen.");

            var saved = ResidentNeedTests.Save(world);
            saved.residents.actors.Single(row => row.id == Actor).hygiene = new SavedHygiene { hands = true, soil = .1 };
            world = Restore(world, saved);
            int washes = 0;
            world.Residents.ActivityCompleted += (kind, id, activity, target, serial, cell) =>
            {
                if (id == Actor && activity == "activity:handwash" && target == "wash")
                {
                    Assert.That(Stock(world, "kitchen", output), Is.Zero);
                    washes++;
                }
            };
            Until(world, () => Stock(world, "kitchen", output) == units, "The assigned batch must complete.");
            Assert.That(washes, Is.EqualTo(preparesFood ? 1 : 0));
            Assert.That(Stock(world, "wash", "drinking-water"), Is.EqualTo(2 - washes));
            Assert.That(Stock(world, "kitchen", "raw-water"), Is.Zero);
            Assert.That(world.Residents.TryReadHygiene(Actor, out var hygiene), Is.True);
            Assert.That(hygiene.DirtyHands, Is.EqualTo(!preparesFood));
            if (preparesFood)
            {
                var batch = ResidentNeedTests.Save(world).industry.facilities.Single(f => f.id == "kitchen").food.Single(lot => lot.item == output);
                Assert.That(batch.exposures, Is.Null.Or.Empty);
            }
        }

        [Test]
        public void RawFecesHaulingDirtiesHandsAndPreservesThePhysicalCargo()
        {
            var world = WorkingWorld();
            Place(world, "bin", "sealed-waste-bin", 12);
            Assert.That(world.Construction.Ground.TryDrop(new CellCoord(2, 0), "raw-feces", 1), Is.True);
            Assert.That(world.Facilities.TryRequestStock("bin", "raw-feces", 1), Is.True);
            Assert.That(world.Residents.TrySetWorkPriority(Actor, ResidentWorkKinds.Hauling, 1), Is.True);
            Until(world, () => Stock(world, "bin", "raw-feces") == 1, "The collected feces must arrive at storage.");
            Assert.That(world.Residents.TryReadHygiene(Actor, out var dirty), Is.True);
            Assert.That(dirty.DirtyHands, Is.True);
            world = ProductionOrderTests.Reload(world);
            Assert.That(Stock(world, "bin", "raw-feces"), Is.EqualTo(1));
            Assert.That(world.Residents.TryReadHygiene(Actor, out dirty) && dirty.DirtyHands, Is.True);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void CatalogRejectsHygieneReferencesOutsideItsRegisteredContent(bool pathogen)
        {
            var source = AssetDatabase.LoadAssetAtPath<ResidentHygieneProfileSO>("Assets/Settings/World/Hygiene/Character hygiene.asset");
            var profile = Object.Instantiate(source);
            Object unregistered = pathogen
                ? Object.Instantiate(AssetDatabase.LoadAssetAtPath<BodyPathogenSO>("Assets/Settings/World/Hygiene/Food pathogen.asset"))
                : Object.Instantiate(AssetDatabase.LoadAssetAtPath<WorldItemSO>("Assets/Settings/World/PlumbedHygiene/Raw feces.asset"));
            try
            {
                using (var settings = new SerializedObject(profile))
                {
                    if (pathogen) settings.FindProperty("foodPathogen").objectReferenceValue = unregistered;
                    else
                    {
                        var contacts = settings.FindProperty("itemContacts"); contacts.arraySize = 1;
                        contacts.GetArrayElementAtIndex(0).FindPropertyRelative("item").objectReferenceValue = unregistered;
                    }
                    settings.ApplyModifiedPropertiesWithoutUndo();
                }
                var error = Assert.Throws<ArgumentException>(() => ResidentNeedTests.World(settings =>
                    settings.FindProperty("hygiene").objectReferenceValue = profile));
                Assert.That(error.Message, Does.Contain(pathogen ? "hygiene pathogen" : "hygiene contact item"));
            }
            finally { Object.DestroyImmediate(unregistered); Object.DestroyImmediate(profile); }
        }

        [Test]
        public void CaptiveMealAppliesItsStoredFoodExposureOnlyAtCompletion()
        {
            const string serving = "survival:preserved_food";
            var world = WorkingWorld();
            Place(world, "jail", "prison-workshop", 0);
            Deposit(world, "jail", serving, 1);
            // Entrances resolve to a map edge. Put custody at that actual entry cell.
            Assert.That(world.Defense.TryEnter("invader:scout", new CellCoord(0, 0), new CellCoord(6, 0)), Is.True);
            string captive = world.Defense.ReadInvader(0).CharacterId;
            Assert.That(world.TryCaptureInvader(captive, "jail", out var reason), Is.True, reason);
            Assert.That(world.Captivity.TryRead(captive, out var held) && !held.InTransit, Is.True);
            var saved = ResidentNeedTests.Save(world);
            saved.residents.visitors.Single(row => row.id == captive).needs.Single(row => row.id == ResidentNeedTests.Hunger).value = .05;
            var food = saved.industry.facilities.Single(row => row.id == "jail").food.Single(row => row.item == serving);
            food.exposures = Exposure();
            world = Restore(world, saved);
            Assert.That(ExposureAt(world, captive), Is.Zero);
            Until(world, () => Stock(world, "jail", serving) == 0, "The captive must finish consuming the reserved meal.");
            Assert.That(ExposureAt(world, captive), Is.GreaterThan(0));
            double dose = ExposureAt(world, captive);
            world = ProductionOrderTests.Reload(world);
            Assert.That(ExposureAt(world, captive), Is.EqualTo(dose).Within(1e-8));
            world.Tick(.1, Air);
            Assert.That(Stock(world, "jail", serving), Is.Zero);
            Assert.That(ExposureAt(world, captive), Is.LessThanOrEqualTo(dose));
        }

        [Test]
        public void RaiderConsumesTheExposureOfItsActualLootOnce()
        {
            const string food = "survival:preserved_food";
            var objective = Object.Instantiate(AssetDatabase.LoadMainAssetAtPath(Shared + "Warehouse raid.asset"));
            try
            {
                using (var data = new SerializedObject(objective))
                { data.FindProperty("item").objectReferenceValue = AssetDatabase.LoadMainAssetAtPath(Shared + "PreservedFood.asset"); data.ApplyModifiedPropertiesWithoutUndo(); }
                var world = ResidentNeedTests.World(settings => ResidentNeedTests.HoldNeedsAtFraction(settings), catalog =>
                {
                    var objectives = catalog.FindProperty("raidObjectives"); objectives.arraySize = 1;
                    objectives.GetArrayElementAtIndex(0).objectReferenceValue = objective;
                }, height: 3);
                Place(world, "store", "warehouse", 6); Deposit(world, "store", food, 2);
                Assert.That(world.Defense.TryAnnounceRaid("warehouse-raid", "store", out var warning), Is.True);
                Assert.That(world.Defense.TrySendRaider(warning, "invader:scout", new CellCoord(0, 0)), Is.True);
                Until(world, () => world.Defense.LootTaken == 2, "The raider must obtain physical food.");
                string actor = world.Defense.ReadInvader(0).CharacterId;
                var saved = ResidentNeedTests.Save(world);
                saved.defense.invaders.Single().food.Single().exposures = Exposure();
                saved.residents.visitors.Single(row => row.id == actor).needs.Single(row => row.id == ResidentNeedTests.Hunger).value = .05;
                world = Restore(world, saved);
                Until(world, () => world.Defense.LootConsumed == 1, "The hungry raider must eat one carried serving.");
                Assert.That(ExposureAt(world, actor), Is.GreaterThan(0));
                double dose = ExposureAt(world, actor);
                world.Tick(.1, Air);
                Assert.That(world.Defense.LootConsumed, Is.EqualTo(1));
                Assert.That(ExposureAt(world, actor), Is.LessThanOrEqualTo(dose));
            }
            finally { Object.DestroyImmediate(objective); }
        }

        [Test]
        public void BuffetExposureBelongsToDinerAfterReload()
        {
            // A second serving could be legitimately eaten by the cashier during the visit.
            var world = PreparedBuffetContractTests.CreatePaidBuffet(servings: 1);
            var saved = ResidentNeedTests.Save(world);
            saved.industry.facilities.Single(f => f.id == "counter").food.Single().exposures = Exposure();
            world = Restore(world, saved);
            Assert.That(world.Shops.TryAdmitDiner(new CellCoord(0, 0), 20, "counter", "buffet-stew"), Is.True);
            saved = ResidentNeedTests.Save(world);
            string diner = saved.shops.customers.Single().characterId;
            world = Restore(world, saved);
            Assert.That(ExposureAt(world, diner), Is.Zero);
            Until(world, () => ExposureAt(world, diner) > 0, "Food exposure must reach the diner after eating.");
            Assert.That(ExposureAt(world, "cashier"), Is.Zero);
            Assert.That(world.Shops.CompletedSales, Is.EqualTo(1));
        }

        [Test]
        public void CustomerConsumesTheExposureOfThePaidPurchase()
        {
            const string food = "survival:preserved_food";
            var world = WorkingWorld();
            Place(world, "shelf", "shop-shelf", 3); Place(world, "checkout", "shop-checkout", 12);
            Assert.That(world.Facilities.TryConfigureShelf("shelf", food, 1, out var error), Is.True, error);
            Deposit(world, "shelf", food, 1);
            Assert.That(world.Shops.TryAssignCashier("checkout", Actor), Is.True);
            Assert.That(world.Shops.TryAdmit(new CellCoord(0, 0), 10, 1), Is.True);
            Until(world, () => world.Shops.CompletedSales == 1, "The customer must pay for the food.");
            var saved = ResidentNeedTests.Save(world);
            var customer = saved.shops.customers.Single();
            customer.boughtFood.Single().exposures = Exposure();
            saved.residents.visitors.Single(row => row.id == customer.characterId).needs.Single(row => row.id == ResidentNeedTests.Hunger).value = .05;
            world = Restore(world, saved);
            Until(world, () => ExposureAt(world, customer.characterId) > 0, "The purchased serving must deliver its stored exposure.");
            var after = ResidentNeedTests.Save(world).shops.customers.Single();
            Assert.That(after.nonCarriedPurchases, Is.EqualTo(1));
            Assert.That(after.boughtFood, Is.Empty);
        }

        private static GridWorld WorkingWorld() => ResidentNeedTests.World(settings =>
        {
            ResidentNeedTests.HoldNeedsAtFraction(settings);
            settings.FindProperty("workSeconds").floatValue = 120;
            settings.FindProperty("freeSeconds").floatValue = 0;
            settings.FindProperty("maxBreakdownChance").floatValue = 0;
            settings.FindProperty("startingTraitGroups").arraySize = 0;
        }, height: 3);
        private static SavedFoodExposure[] Exposure() => new[] { new SavedFoodExposure {
            pathogen = AssetDatabase.LoadAssetAtPath<ResidentHygieneProfileSO>("Assets/Settings/World/Hygiene/Character hygiene.asset").FoodPathogen, dosePerUnit = .2 } };
        private static double ExposureAt(GridWorld world, string actor)
        {
            var values = new List<BodyImmunitySnapshot>(); world.Bodies.CollectImmunity(actor, values);
            return values.Where(row => row.Pathogen == Exposure()[0].pathogen).Sum(row => row.Exposure);
        }
        private static GridWorld Restore(GridWorld world, GridWorldSaveData saved)
        {
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved, world, out var loaded, out var error), Is.True, error);
            return loaded;
        }
        private static ResidentSnapshot Read(GridWorld world, string actor)
        { Assert.That(world.Residents.TryRead(actor, out var value), Is.True); return value; }
        private static void Place(GridWorld world, string id, string definition, int x) =>
            Assert.That(world.Facilities.TryPlaceForSetup(id, definition, new CellCoord(x, 0), 0, out var error), Is.True, error);
        private static void Deposit(GridWorld world, string id, string item, int units) =>
            Assert.That(world.Facilities.TryDepositItem(id, item, units), Is.True);
        private static int Stock(GridWorld world, string id, string item)
        { Assert.That(world.Facilities.TryGetSnapshot(id, out var value), Is.True); return value.Inventory.Count(item); }
        private static void AssertBodyMood(GridWorld world, string actor)
        {
            Assert.That(world.Residents.TryReadHygiene(actor, out var body), Is.True);
            var effects = new List<MoodContribution>();
            Assert.That(world.Residents.TryReadMoodBreakdown(actor, effects, out _), Is.True);
            string diagnostic = $"Body={body.Body}, Enabled={body.Enabled}, Soil={body.Soil}; " +
                string.Join(", ", effects.Select(row => $"{row.Label}={row.Amount}"));
            Assert.That(body.Enabled, Is.True, diagnostic);
            double amount = body.Body switch { BodyCleanliness.Fresh => .03, BodyCleanliness.Normal => 0, BodyCleanliness.Dusty => -.03, _ => -.08 };
            var bodyRows = effects.Where(row => row.Label is "상쾌함" or "보통" or "땀·먼지" or "핏자국·악취").ToArray();
            Assert.That(bodyRows.Length, Is.EqualTo(amount == 0 ? 0 : 1), diagnostic);
            if (amount != 0)
            {
                Assert.That(bodyRows[0].Label, Is.EqualTo(body.BodyLabel), diagnostic);
                Assert.That(bodyRows[0].Amount, Is.EqualTo(amount).Within(1e-6), diagnostic);
            }
            Assert.That(effects.Any(row => row.Label == "몸이 더러움"), Is.False, diagnostic);
        }
        private static void Until(GridWorld world, Func<bool> done, string expected)
        {
            for (int i = 0; i < 1800 && !done(); i++) world.Tick(.1, Air);
            Assert.That(done(), Is.True, expected);
        }
    }
}
