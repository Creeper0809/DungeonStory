using System;
using System.Linq;
using System.Collections.Generic;
using DungeonStory.World.Authoring;
using DungeonStory.World.Content;
using DungeonStory.World.Construction;
using DungeonStory.World.Presentation;
using DungeonStory.World.Environment;
using DungeonStory.World.Liquids;
using DungeonStory.World.ResourceSites;
using DungeonStory.World.Residents;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace DungeonStory.Tests.WorldContracts
{
    public static class HygieneWorldContractTests
    {
        private const string Actor = ResidentNeedTests.Person;
        private const string Toilet = "hygiene-toilet", Basin = "hygiene-basin", Shower = "hygiene-shower", Food = "hygiene-food";
        private static readonly EnvironmentStepInputs Ambient = new(20, 70);
        public static void Verify()
        {
            AuthoredCatalogHealthBindingsCompile();
            ActualCookingInputContactContaminatesTheProducedFood();
            ActualPickupDirtiesHandsBeforeDeliveryAndPreservesTheLoadedSave();
            ActualSmeltingRaisesAuthoredHotWorkContact();
            BodyStatesAndMoodFollowTheActualWorldClock();
            FacilitylessRoughWashConsumesWaterWithoutFreshMood();
            CompletedToiletUsesNearbyHandwashOnce();
            FarBasinDoesNotBlockEatingWithDirtyHands();
            InterruptedBodyWashResumesAcrossJsonWithoutDuplicateCompletion();
        }

        private static GridWorld Create(bool toiletNeed, bool hungerDrain = false, double dailySoil = 0, double daySeconds = 600, int width = 20)
        {
            var source = AssetDatabase.LoadAssetAtPath<ResidentHygieneProfileSO>("Assets/Settings/World/Hygiene/Character hygiene.asset");
            Assert.That(source, Is.Not.Null, "Run HygieneContentAuthoring.Install before this contract.");
            var profile = Object.Instantiate(source);
            try
            {
                using (var settings = new SerializedObject(profile))
                { settings.FindProperty("dailySoil").doubleValue = dailySoil; settings.FindProperty("daySeconds").doubleValue = daySeconds; settings.ApplyModifiedPropertiesWithoutUndo(); }
                const string folder = "Assets/Settings/World/SandboxContent/";
                var catalog = Object.Instantiate(AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>(folder + "WorldCatalog.asset"));
                var routine = Object.Instantiate(AssetDatabase.LoadAssetAtPath<ResidentRoutineSO>(folder + "Daily resident routine.asset"));
                try
                {
                    using (var settings = new SerializedObject(routine))
                    {
                        ResidentNeedTests.HoldNeedsAtFraction(settings);
                        if (toiletNeed) ResidentNeedTests.ConfigureNeed(settings, "need:excretion", .1f, 0);
                        if (hungerDrain) ResidentNeedTests.ConfigureNeed(settings, ResidentNeedTests.Hunger, 1, .03f);
                        settings.FindProperty("hygiene").objectReferenceValue = profile;
                        settings.FindProperty("maxBreakdownChance").floatValue = 0;
                        settings.FindProperty("startingTraitGroups").arraySize = 0;
                        settings.ApplyModifiedPropertiesWithoutUndo();
                    }
                    using (var content = new SerializedObject(catalog))
                    {
                        content.FindProperty("residentRoutine").objectReferenceValue = routine;
                        content.ApplyModifiedPropertiesWithoutUndo();
                    }
                    // Stored feces can expose initially dry terrain through the actual world stock path.
                    var setup = new NaturalEnvironmentSetup(new LiquidDefinition("water"), Array.Empty<LiquidCellVolume>(),
                        Array.Empty<ResourceSiteDefinition>(), Array.Empty<ResourceSitePlacement>());
                    var world = catalog.CreateWorld(width, 3, new CellData(TerrainKind.Ground, CellArea.Interior), naturalEnvironment: setup);
                    Assert.That(world.Construction.Workforce.TryAdd(Actor, new CellCoord(1, 0), 4), Is.True);
                    Assert.That(world.Residents.TryEnroll(Actor), Is.True);
                    return world;
                }
                finally { Object.DestroyImmediate(routine); Object.DestroyImmediate(catalog); }
            }
            finally { Object.DestroyImmediate(profile); }
        }
        private static void Place(GridWorld world, string id, string definition, int x)
        { Assert.That(world.Facilities.TryPlaceForSetup(id, definition, new CellCoord(x, 0), 0, out var reason), Is.True, reason); }
        private static void Deposit(GridWorld world, string id, string item, int units)
        { Assert.That(world.Facilities.TryDepositItem(id, item, units), Is.True, id + " / " + item); }
        private static int Stock(GridWorld world, string id, string item)
        { Assert.That(world.Facilities.TryGetSnapshot(id, out var facility), Is.True); return facility.Inventory.Count(item); }
        private static ResidentSnapshot Read(GridWorld world)
        { Assert.That(world.Residents.TryRead(Actor, out var state), Is.True); return state; }
        private static HygieneReading Hygiene(GridWorld world)
        { Assert.That(world.Residents.TryReadHygiene(Actor, out var state), Is.True); Assert.That(state.Enabled, Is.True); return state; }
        private static int Uses(GridWorld world, string facility) => world.Residents.GetRecentActivity(Actor)
            .Where(e => e.KindId == "journal:facility-use" && e.Description.Contains(facility)).Sum(e => e.Count);
        private static void Until(GridWorld world, Func<bool> done, string expected, Func<string> diagnostics = null)
        {
            for (int i = 0; i < 1600 && !done(); i++) world.Tick(.1, Ambient);
            Assert.That(done(), Is.True, expected + " / " + Read(world).ActivityId + " / " + Read(world).SelfCareStatus + $" / action={Read(world).Action}; target={Read(world).TargetId}; using={Read(world).UsingFacility}; elapsed={Read(world).FacilityUseSeconds}/{Read(world).FacilityUseDuration}; liquids={world.Liquids?.TotalUnits}" + (diagnostics == null ? "" : " / " + diagnostics()));
        }

        [Test] public static void AuthoredCatalogHealthBindingsCompile()
        {
            var scenario = AssetDatabase.LoadAssetAtPath<DemoScenarioSO>("Assets/Settings/World/Demo/DemoScenario.asset");
            Assert.That(scenario, Is.Not.Null);
            using var scenarioData = new SerializedObject(scenario);
            var demo = scenarioData.FindProperty("grid").objectReferenceValue as GridDefinitionSO;
            var sandbox = AssetDatabase.LoadAssetAtPath<GridDefinitionSO>("Assets/Settings/World/GridSandbox.asset");
            foreach (var (grid, catalogPath) in new[]
            {
                (demo, "Assets/Settings/World/Demo/DemoCatalog.asset"),
                (sandbox, "Assets/Settings/World/SandboxContent/WorldCatalog.asset")
            })
            {
                Assert.That(grid, Is.Not.Null, catalogPath);
                using var gridData = new SerializedObject(grid);
                Assert.That(gridData.FindProperty("content").objectReferenceValue,
                    Is.SameAs(AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>(catalogPath)), catalogPath);
                Assert.DoesNotThrow(() => grid.CreateWorld(), catalogPath);
            }
        }
        [Test] public static void ActualSmeltingRaisesAuthoredHotWorkContact()
        {
            var world=ProductionOrderTests.CreateStaffedScene();
            Assert.That(world.Residents.TrySetWorkPriority(Actor,ResidentWorkKinds.Production,1),Is.True);
            Assert.That(world.Facilities.TryQueueProduction("kiln",1),Is.True);
            Until(world,()=>Stock(world,"kiln","ingot")==1,"The actual staffed kiln must finish a physical ingot.");
            var state=Hygiene(world);
            Assert.That(state.Soil,Is.GreaterThanOrEqualTo(.4).And.LessThan(.5),"One authored hot-work completion adds one unit's contact, without a repeated start/finish charge.");
            Assert.That(state.DirtyHands,Is.False,"Hot work must not be confused with refuse or raw meat.");
            double before=state.Soil;world=ProductionOrderTests.Reload(world);
            Assert.That(Hygiene(world).Soil,Is.EqualTo(before).Within(1e-8));
        }
        [Test] public static void ActualCookingInputContactContaminatesTheProducedFood()
        {
            const string kitchen = "hygiene-cook", grain = "food:grain", ration = "food:grain-ration";
            var source = AssetDatabase.LoadAssetAtPath<ResidentHygieneProfileSO>("Assets/Settings/World/Hygiene/Character hygiene.asset");
            Assert.That(source, Is.Not.Null);
            var profile = Object.Instantiate(source);
            try
            {
                var input = AssetDatabase.LoadAssetAtPath<WorldItemSO>("Assets/Settings/World/SandboxContent/Cultivation/Grain.asset");
                Assert.That(input, Is.Not.Null);
                using (var settings = new SerializedObject(profile))
                {
                    settings.FindProperty("dailySoil").doubleValue = 0;
                    var contacts = settings.FindProperty("itemContacts");
                    contacts.arraySize = 1;
                    var row = contacts.GetArrayElementAtIndex(0);
                    row.FindPropertyRelative("item").objectReferenceValue = input;
                    row.FindPropertyRelative("use").enumValueIndex = (int)HygieneItemUse.ProcessingInput;
                    row.FindPropertyRelative("contact").enumValueIndex = (int)HygieneContact.RawMeat;
                    settings.ApplyModifiedPropertiesWithoutUndo();
                }
                var world = ResidentNeedTests.World(settings =>
                {
                    ResidentNeedTests.HoldNeedsAtFraction(settings);
                    settings.FindProperty("hygiene").objectReferenceValue = profile;
                    settings.FindProperty("workSeconds").floatValue = 120;
                    settings.FindProperty("freeSeconds").floatValue = 0;
                    settings.FindProperty("maxBreakdownChance").floatValue = 0;
                    settings.FindProperty("startingTraitGroups").arraySize = 0;
                }, height: 3);
                Assert.That(Hygiene(world).DirtyHands, Is.False);
                Place(world, kitchen, "buffet-counter", 8);
                Deposit(world, kitchen, grain, 1); Deposit(world, kitchen, "raw-water", 1);
                Assert.That(world.Residents.TrySetWorkPriority(Actor, ResidentWorkKinds.Cooking, 1), Is.True);
                Assert.That(world.Shops.TryAssignCook(kitchen, Actor), Is.True);
                Assert.That(world.Shops.TrySetBuffetPlan(kitchen, "buffet-cultivation-grain-ration", 0, 1), Is.True);
                Until(world, () => Stock(world, kitchen, ration) == 1, "The real cook must complete the authored grain recipe.", () =>
                {
                    world.Shops.TryReadCook(kitchen, out var cook);
                    world.Shops.TryReadBuffetPlan(kitchen, "buffet-cultivation-grain-ration", out var plan);
                    world.Construction.Workforce.TryReadWorker(Actor, out var worker);
                    var batch = ResidentNeedTests.Save(world).shops.kitchens.SingleOrDefault(row => row.kitchen == kitchen);
                    return $"cook={cook}; selected={plan.Selected}; ready={plan.Ready}; inProgress={plan.InProgress}; remaining={plan.Remaining}; paused={plan.Paused}; " +
                        $"grain={Stock(world, kitchen, grain)}; raw-water={Stock(world, kitchen, "raw-water")}; action={Read(world).Action}; target={Read(world).TargetId}; " +
                        $"worker={worker.Stage}@{worker.Cell}; paused={worker.Paused}; escort={worker.Escorting}; batchSeconds={batch?.batchSeconds}";
                });
                Assert.That(Hygiene(world).DirtyHands, Is.True, "The successful recipe must report its typed processing input contact.");
                Assert.That(Hygiene(world).Soil, Is.EqualTo(.1).Within(1e-8), "The single actual input unit must be reported once.");
                Assert.That(Stock(world, kitchen, grain), Is.Zero);
                Assert.That(Stock(world, kitchen, "raw-water"), Is.Zero);
                var saved = ResidentNeedTests.Save(world);
                var food = saved.industry.facilities.Single(f => f.id == kitchen).food.Single(lot => lot.item == ration);
                Assert.That(food.units, Is.EqualTo(1));
                Assert.That(food.exposures, Has.Length.EqualTo(1));
                Assert.That(food.exposures[0].pathogen, Is.EqualTo(profile.FoodPathogen));
                Assert.That(food.exposures[0].dosePerUnit, Is.EqualTo(profile.DirtyMealDose).Within(1e-8));
                world = ProductionOrderTests.Reload(world);
                Assert.That(Hygiene(world).Soil, Is.EqualTo(.1).Within(1e-8));
                var restored = ResidentNeedTests.Save(world).industry.facilities.Single(f => f.id == kitchen).food.Single(lot => lot.item == ration);
                Assert.That(restored.exposures[0].pathogen, Is.EqualTo(profile.FoodPathogen));
                Assert.That(restored.exposures[0].dosePerUnit, Is.EqualTo(profile.DirtyMealDose).Within(1e-8));
            }
            finally { Object.DestroyImmediate(profile); }
        }
        [Test] public static void ActualPickupDirtiesHandsBeforeDeliveryAndPreservesTheLoadedSave()
        {
            const string sourceId = "hygiene-source", destinationId = "hygiene-destination", grain = "food:grain";
            var source = AssetDatabase.LoadAssetAtPath<ResidentHygieneProfileSO>("Assets/Settings/World/Hygiene/Character hygiene.asset");
            Assert.That(source, Is.Not.Null);
            var profile = Object.Instantiate(source);
            try
            {
                var input = AssetDatabase.LoadAssetAtPath<WorldItemSO>("Assets/Settings/World/SandboxContent/Cultivation/Grain.asset");
                Assert.That(input, Is.Not.Null);
                using (var settings = new SerializedObject(profile))
                {
                    settings.FindProperty("dailySoil").doubleValue = 0;
                    settings.FindProperty("contactSoil").GetArrayElementAtIndex((int)HygieneContact.RawMeat).doubleValue = .1;
                    var contacts = settings.FindProperty("itemContacts"); contacts.arraySize = 1;
                    var row = contacts.GetArrayElementAtIndex(0);
                    row.FindPropertyRelative("item").objectReferenceValue = input;
                    row.FindPropertyRelative("use").enumValueIndex = (int)HygieneItemUse.Handling;
                    row.FindPropertyRelative("contact").enumValueIndex = (int)HygieneContact.RawMeat;
                    settings.ApplyModifiedPropertiesWithoutUndo();
                }
                var world = ResidentNeedTests.World(settings =>
                {
                    ResidentNeedTests.HoldNeedsAtFraction(settings);
                    settings.FindProperty("hygiene").objectReferenceValue = profile;
                    settings.FindProperty("workSeconds").floatValue = 120;
                    settings.FindProperty("freeSeconds").floatValue = 0;
                    settings.FindProperty("maxBreakdownChance").floatValue = 0;
                    settings.FindProperty("startingTraitGroups").arraySize = 0;
                }, height: 3);
                Place(world, sourceId, "warehouse", 3); Place(world, destinationId, "warehouse", 14);
                Deposit(world, sourceId, grain, 2);
                Assert.That(Hygiene(world).DirtyHands, Is.False);
                Assert.That(world.Residents.TrySetWorkPriority(Actor, ResidentWorkKinds.Hauling, 1), Is.True);
                Assert.That(world.Facilities.TryRequestStock(destinationId, grain, 2), Is.True);
                Until(world, () => world.Construction.Workforce.TryReadWorker(Actor, out var worker) &&
                    worker.Stage == ConstructionWorkerStage.ToRestockDestination && worker.Bag.Count(grain) == 2,
                    "The actual hauler must hold both units before reaching the destination.");
                Assert.That(Stock(world, sourceId, grain), Is.Zero);
                Assert.That(Stock(world, destinationId, grain), Is.Zero);
                Assert.That(Hygiene(world).DirtyHands, Is.True);
                Assert.That(Hygiene(world).Soil, Is.EqualTo(.2).Within(1e-8));
                world = ProductionOrderTests.Reload(world);
                Assert.That(world.Construction.Workforce.TryReadWorker(Actor, out var loaded), Is.True);
                Assert.That(loaded.Bag.Count(grain), Is.EqualTo(2));
                Assert.That(Stock(world, sourceId, grain) + Stock(world, destinationId, grain), Is.Zero);
                Assert.That(Hygiene(world).DirtyHands, Is.True);
                Assert.That(Hygiene(world).Soil, Is.EqualTo(.2).Within(1e-8));
                Until(world, () => Stock(world, destinationId, grain) == 2, "The restored physical cargo must finish its real delivery.");
                Assert.That(world.Construction.Workforce.TryReadWorker(Actor, out var delivered), Is.True);
                Assert.That(delivered.Bag.Count(grain), Is.Zero);
                Assert.That(Stock(world, sourceId, grain), Is.Zero);
                Assert.That(Hygiene(world).DirtyHands, Is.True);
                Assert.That(Hygiene(world).Soil, Is.EqualTo(.2).Within(1e-8), "Delivery must not repeat the pickup contact.");
            }
            finally { Object.DestroyImmediate(profile); }
        }
        private static double BodyMood(GridWorld world,string label)
        {
            var contributions=new List<MoodContribution>();
            Assert.That(world.Residents.TryReadMoodBreakdown(Actor,contributions,out _),Is.True);
            return contributions.Where(c=>c.Label==label).Sum(c=>c.Amount);
        }
        [Test] public static void BodyStatesAndMoodFollowTheActualWorldClock()
        {
            var world=Create(false,dailySoil:.5,daySeconds:1);
            Assert.That(Hygiene(world).Body,Is.EqualTo(BodyCleanliness.Fresh));
            Assert.That(BodyMood(world,"상쾌함"),Is.EqualTo(.03).Within(1e-8));
            world.Tick(.2,Ambient);
            Assert.That(Hygiene(world).Body,Is.EqualTo(BodyCleanliness.Normal));
            Assert.That(BodyMood(world,"상쾌함"),Is.Zero);
            world.Tick(.8,Ambient);
            Assert.That(Hygiene(world).Body,Is.EqualTo(BodyCleanliness.Dusty));
            Assert.That(BodyMood(world,"땀·먼지"),Is.EqualTo(-.03).Within(1e-8));
            world.Tick(.7,Ambient);
            Assert.That(Hygiene(world).Body,Is.EqualTo(BodyCleanliness.Foul));
            Assert.That(BodyMood(world,"핏자국·악취"),Is.EqualTo(-.08).Within(1e-8));
        }
        [Test] public static void FacilitylessRoughWashConsumesWaterWithoutFreshMood()
        {
            const string folder = "Assets/Settings/World/SandboxContent/";
            var catalog = Object.Instantiate(AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>(folder + "WorldCatalog.asset"));
            var routine = Object.Instantiate(AssetDatabase.LoadAssetAtPath<ResidentRoutineSO>(folder + "Daily resident routine.asset"));
            var profile = Object.Instantiate(AssetDatabase.LoadAssetAtPath<ResidentHygieneProfileSO>("Assets/Settings/World/Hygiene/Character hygiene.asset"));
            try
            {
                using (var data = new SerializedObject(profile))
                {
                    data.FindProperty("dailySoil").doubleValue = 0;
                    data.FindProperty("roughWashResidualSoil").doubleValue = .25;
                    data.ApplyModifiedPropertiesWithoutUndo();
                }
                using (var data = new SerializedObject(routine))
                {
                    ResidentNeedTests.HoldNeedsAtFraction(data);
                    data.FindProperty("hygiene").objectReferenceValue = profile;
                    data.FindProperty("maxBreakdownChance").floatValue = 0;
                    data.FindProperty("startingTraitGroups").arraySize = 0;
                    data.ApplyModifiedPropertiesWithoutUndo();
                }
                using (var data = new SerializedObject(catalog))
                {
                    data.FindProperty("residentRoutine").objectReferenceValue = routine;
                    data.ApplyModifiedPropertiesWithoutUndo();
                }
                var cells = new CellData[40];
                for (int x = 0; x < 20; x++)
                {
                    cells[x] = new CellData(TerrainKind.Ground, x == 16 ? CellArea.Interior : CellArea.Blocked);
                    cells[x + 20] = new CellData(TerrainKind.Ground, CellArea.Interior);
                }
                var setup = new NaturalEnvironmentSetup(new LiquidDefinition("water"),
                    new[] { new LiquidCellVolume(new CellCoord(16, 0), "water", 1000) },
                    Array.Empty<ResourceSiteDefinition>(), Array.Empty<ResourceSitePlacement>());
                var world = catalog.CreateWorld(20, 2, new CellData(TerrainKind.Ground, CellArea.Interior), null,
                    Array.Empty<BuilderProfileSO>(), cells, setup);
                Assert.That(world.Construction.Workforce.TryAdd(Actor, new CellCoord(1, 1), 4), Is.True);
                Assert.That(world.Residents.TryEnroll(Actor), Is.True);
                Assert.That(world.TryApplyCombatHitForSetup(Actor, 421u, .001, out _), Is.True);
                Assert.That(Hygiene(world).Body, Is.EqualTo(BodyCleanliness.Foul));
                long water = world.Liquids.TotalUnits;
                Until(world, () => Hygiene(world).Soil < .8, "Without a shower, the actual emergency wash must finish at the finite natural water source.");
                Assert.That(world.Liquids.TotalUnits, Is.EqualTo(water - 1));
                Assert.That(Hygiene(world).Soil, Is.EqualTo(.25).Within(1e-8));
                Assert.That(Hygiene(world).Body, Is.EqualTo(BodyCleanliness.Normal));
                Assert.That(Hygiene(world).DirtyHands, Is.False);
                Assert.That(BodyMood(world, "상쾌함"), Is.Zero, "Rough washing must not grant the full-shower mood bonus.");
            }
            finally { Object.DestroyImmediate(profile); Object.DestroyImmediate(routine); Object.DestroyImmediate(catalog); }
        }
        [Test] public static void CompletedToiletUsesNearbyHandwashOnce()
        {
            var world = Create(true);
            Place(world, Toilet, "toilet", 2); Place(world, Basin, "wash-tub", 6); Deposit(world, Basin, "drinking-water", 2);
            Until(world, () => Hygiene(world).DirtyHands, "Actual completed toilet use must dirty the hands.");
            Assert.That(Stock(world, Toilet, "raw-feces"), Is.EqualTo(1), "The real latrine completion must commit one physical feces item.");
            Assert.That(world.Liquids.TotalUnits, Is.Zero, "The dry latrine does not create flush water.");
            Assert.That(Uses(world, Toilet), Is.EqualTo(1));
            Until(world, () => Read(world).ActivityId == "activity:handwash" && Read(world).UsingFacility, "Nearby handwashing must begin.");
            Assert.That(Read(world).FacilityUseDuration, Is.EqualTo(2).Within(1e-6));
            Assert.That(Stock(world, Basin, "drinking-water"), Is.EqualTo(1));
            world.Tick(1.5, Ambient);
            Assert.That(Hygiene(world).DirtyHands, Is.True, "Hands are cleaned only after the authored two seconds.");
            Until(world, () => !Hygiene(world).DirtyHands, "Handwashing must finish.");
            Assert.That(Uses(world, Basin), Is.EqualTo(1));
            world = ProductionOrderTests.Reload(world); world.Tick(.5, Ambient);
            Assert.That(Hygiene(world).DirtyHands, Is.False);
            Assert.That(Stock(world, Basin, "drinking-water"), Is.EqualTo(1));
            Assert.That(Uses(world, Basin), Is.EqualTo(1));
        }

        [Test] public static void FarBasinDoesNotBlockEatingWithDirtyHands()
        {
            var world = Create(true, hungerDrain: true, width: 40);
            Place(world, Toilet, "toilet", 2); Place(world, Basin, "wash-tub", 35); Deposit(world, Basin, "drinking-water", 2);
            int exposures = 0;
            world.Residents.UnwashedContact += (source, kind, recipient, pathogen, dose) =>
            { if (source == Actor && recipient == Actor && kind == HygieneRisk.Eating && !string.IsNullOrWhiteSpace(pathogen) && dose > 0) exposures++; };
            Until(world, () => Hygiene(world).DirtyHands, "Actual toilet use must finish before the meal.");
            Assert.That(Uses(world, Toilet), Is.EqualTo(1));
            int mealsBefore = Read(world).Meals;
            // Offer the serving after the completed toilet: an earlier clean-handed meal is not this contract's intake.
            Place(world, Food, "warehouse", 10); Deposit(world, Food, "meal", 3);
            string IntakeState() => $"actorCell={(world.Construction.Workforce.TryReadWorker(Actor, out var worker) ? worker.Cell.ToString() : "missing")}; foodX=10; basinX=35; meals={Read(world).Meals}/{mealsBefore}; stock={Stock(world, Food, "meal")}; " +
                $"pickupEating={Read(world).EatingStockedMeal}; progress={Read(world).StockedMealProgress}; hands={Hygiene(world).DirtyHands}; " +
                $"basinWater={Stock(world, Basin, "drinking-water")}; basinUses={Uses(world, Basin)}; exposures={exposures}";
            Until(world, () => Read(world).Meals > mealsBefore, "A distant basin must not prevent a newly completed dirty-handed meal.", IntakeState);
            Assert.That(Read(world).Meals, Is.EqualTo(mealsBefore + 1), IntakeState());
            Assert.That(exposures, Is.EqualTo(1), "The successful dirty-handed meal must report its actual pathogen exposure. " + IntakeState());
            Assert.That(Stock(world, Food, "meal"), Is.EqualTo(2));
            Assert.That(Stock(world, Basin, "drinking-water"), Is.EqualTo(2));
            Assert.That(Uses(world, Basin), Is.Zero);
            Assert.That(Hygiene(world).DirtyHands, Is.True);
            const string followup = "hygiene-after-meal-stock";
            Place(world, followup, "warehouse", 14);
            Assert.That(world.Residents.TrySetWorkPriority(Actor, ResidentWorkKinds.Hauling, 1), Is.True);
            Assert.That(world.Facilities.TryRequestStock(followup, "meal", 1), Is.True);
            Until(world, () => Stock(world, followup, "meal") == 1, "After the completed meal, the resident must resume actual hauling work.", IntakeState);
        }

        [Test] public static void InterruptedBodyWashResumesAcrossJsonWithoutDuplicateCompletion()
        {
            var world = Create(false);
            Place(world, Shower, "shower", 5);
            Assert.That(world.Facilities.TryFillReservoir(Shower, "supply", "water", 10), Is.True);
            Assert.That(world.TryApplyCombatHitForSetup(Actor, 421u, .001, out _), Is.True);
            Assert.That(Hygiene(world).Body, Is.EqualTo(BodyCleanliness.Foul));
            Assert.That(BodyMood(world,"핏자국·악취"),Is.EqualTo(-.08).Within(1e-8));
            Until(world, () => Read(world).ActivityId == "activity:wash" && Read(world).FacilityUseSeconds >= 2, "Combat soil must lead to a real shower.");
            Assert.That(Read(world).FacilityUseDuration, Is.EqualTo(20).Within(1e-6));
            Assert.That(world.Construction.Workforce.SetPaused(Actor, true), Is.True); world.Tick(.1, Ambient);
            Assert.That(Hygiene(world).Body, Is.EqualTo(BodyCleanliness.Foul));
            Assert.That(Uses(world, Shower), Is.Zero);
            Assert.That(world.Construction.Workforce.SetPaused(Actor, false), Is.True);
            Until(world, () => Read(world).ActivityId == "activity:wash" && Read(world).FacilityUseSeconds >= 2, "An interrupted wash must retry without granting recovery.");
            Assert.That(ShowerSupply(world), Is.EqualTo(10), "Interrupted use leaves completion water in its supply tank.");
            world = ProductionOrderTests.Reload(world);
            Assert.That(Hygiene(world).Body, Is.EqualTo(BodyCleanliness.Foul));
            Assert.That(ShowerSupply(world), Is.EqualTo(10));
            Until(world, () => Hygiene(world).Body == BodyCleanliness.Fresh, "The restored remaining shower time must complete.");
            Assert.That(Uses(world, Shower), Is.EqualTo(1));
            Assert.That(BodyMood(world,"핏자국·악취"),Is.Zero);
            Assert.That(BodyMood(world,"상쾌함"),Is.EqualTo(.03).Within(1e-8));
            world = ProductionOrderTests.Reload(world); world.Tick(.5, Ambient);
            Assert.That(Hygiene(world).Body, Is.EqualTo(BodyCleanliness.Fresh));
            Assert.That(BodyMood(world,"상쾌함"),Is.EqualTo(.03).Within(1e-8));
            Assert.That(ShowerSupply(world), Is.EqualTo(5));
            Assert.That(world.Facilities.TryGetSnapshot(Shower, out var usedShower), Is.True);
            Assert.That(usedShower.FluidUnits, Is.EqualTo(5));
            Assert.That(Uses(world, Shower), Is.EqualTo(1));
        }
        private static int ShowerSupply(GridWorld world)
        { Assert.That(world.Facilities.TryGetSnapshot(Shower, out var shower), Is.True); return shower.Reservoirs.Single(row => row.Key == "supply").Units; }
    }
}
