using System;
using System.Collections.Generic;
using System.Linq;
using DungeonStory.World.Content;
using DungeonStory.World.Cultivation;
using DungeonStory.World.Environment;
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
    public sealed class CultivationIntegrationTests
    {
        private const string Farm = "actual-farm", Second = "second-grower";
        private const string Folder = "Assets/Settings/World/SandboxContent/";
        private readonly List<Object> copies = new();

        private T Make<T>(string name, Action<SerializedObject> configure = null) where T : ScriptableObject
        {
            var asset = ScriptableObject.CreateInstance<T>(); asset.name = name; copies.Add(asset);
            if (configure != null) Edit(asset, configure);
            return asset;
        }
        private static void Edit(Object asset, Action<SerializedObject> configure)
        { using var values = new SerializedObject(asset); configure(values); values.ApplyModifiedPropertiesWithoutUndo(); }
        private static void References(SerializedProperty list, params Object[] assets)
        {
            list.arraySize = assets.Length;
            for (int i = 0; i < assets.Length; i++) list.GetArrayElementAtIndex(i).objectReferenceValue = assets[i];
        }
        private static void Append(SerializedProperty list, Object asset)
        { int index = list.arraySize++; list.GetArrayElementAtIndex(index).objectReferenceValue = asset; }
        private static void Materials(SerializedProperty list, WorldItemSO item, int units)
        {
            list.arraySize = 1; var row = list.GetArrayElementAtIndex(0);
            row.FindPropertyRelative("item").objectReferenceValue = item;
            row.FindPropertyRelative("units").intValue = units;
        }
        private WorldItemSO Item(string id, PerishabilityProfileSO preservation = null) => Make<WorldItemSO>(id, values =>
        {
            values.FindProperty("id").stringValue = id; values.FindProperty("displayName").stringValue = id;
            values.FindProperty("preservation").objectReferenceValue = preservation;
        });
        private ChannelGrowthRuleSO LightRule(EnvironmentChannelSO light, bool dark) => Make<ChannelGrowthRuleSO>(dark ? "dark" : "sun", values =>
        {
            values.FindProperty("channel").objectReferenceValue = light;
            var points = values.FindProperty("points"); points.arraySize = 4;
            for (int i = 0; i < 4; i++)
            {
                var point = points.GetArrayElementAtIndex(i);
                point.FindPropertyRelative("value").doubleValue = new[] { 0d, 20d, 80d, 100d }[i];
                point.FindPropertyRelative("scale").doubleValue = dark ? i < 2 ? 1 : 0 : i < 2 ? 0 : 1;
            }
        });
        private CropDefinitionSO Crop(string id, WorldItemSO seed, WorldItemSO food, WorldItemSO water,
            ChannelGrowthRuleSO light, MoistureGrowthRuleSO moisture) => Make<CropDefinitionSO>(id, values =>
        {
            values.FindProperty("id").stringValue = id; values.FindProperty("displayName").stringValue = id;
            Materials(values.FindProperty("seeds"), seed, 1); Materials(values.FindProperty("harvest"), food, 2);
            var stages = values.FindProperty("stages"); stages.arraySize = 1;
            stages.GetArrayElementAtIndex(0).FindPropertyRelative("key").stringValue = "growing";
            stages.GetArrayElementAtIndex(0).FindPropertyRelative("seconds").doubleValue = 4;
            References(values.FindProperty("growthRules"), light, moisture);
            values.FindProperty("waterItem").objectReferenceValue = water;
            values.FindProperty("waterGain").doubleValue = 1;
            values.FindProperty("waterThreshold").doubleValue = .1;
            values.FindProperty("waterLossPerSecond").doubleValue = 0;
            values.FindProperty("sowWork").doubleValue = 4;
            values.FindProperty("waterWork").doubleValue = 1;
            values.FindProperty("harvestWork").doubleValue = 2;
            values.FindProperty("ripeSeconds").doubleValue = 200;
        });

        [TestCase(false, false)]
        [TestCase(true, false)]
        [TestCase(false, true)]
        [TestCase(true, true)]
        public void AuthoredTwoSlots_UseActualHaulingAutonomousWorkersAndFoodLots_AcrossReload(bool pipeWater, bool groundOutput)
        {
            try
            {
                var profile = Make<PerishabilityProfileSO>("harvest preservation", values =>
                { values.FindProperty("id").stringValue = "crop:preservation"; values.FindProperty("lifetimeSeconds").doubleValue = 1000; });
                var spores = Item("crop:spores"); var seed = Item("crop:seed");
                var mushroom = Item("crop:mushroom", profile); var grain = Item("crop:grain", profile);
                var water = AssetDatabase.LoadAssetAtPath<WorldItemSO>(Folder + "Water.asset");
                var moisture = Make<MoistureGrowthRuleSO>("moisture");
                var inventory = Make<FacilityInventorySO>("farm storage", values =>
                { values.FindProperty("capacity").intValue = 20; values.FindProperty("fluidCapacity").intValue = pipeWater ? 8 : 0; });
                var blueprint = Make<FacilityBlueprintSO>("farm", values =>
                {
                    values.FindProperty("id").stringValue = "crop:farm";
                    Materials(values.FindProperty("materials"), AssetDatabase.LoadAssetAtPath<WorldItemSO>(Folder + "Wood.asset"), 1);
                    var cells = values.FindProperty("cells"); cells.arraySize = 3;
                    for (int i = 0; i < 3; i++) cells.GetArrayElementAtIndex(i).vector2IntValue = new Vector2Int(i, 0);
                    References(values.FindProperty("features"), inventory);
                });
                CropDefinitionSO dark = null, bright = null;
                var catalog = Make<CultivationCatalogSO>("cultivation");
                var site = Make<CultivationSiteSO>("farm plan");
                var world = ResidentNeedTests.World(routine =>
                {
                    ResidentNeedTests.HoldNeedsAtFraction(routine, .8f);
                    routine.FindProperty("workSeconds").floatValue = 10000;
                    routine.FindProperty("freeSeconds").floatValue = 0;
                }, content =>
                {
                    var channels = content.FindProperty("channels"); EnvironmentChannelSO light = null;
                    for (int i = 0; i < channels.arraySize; i++)
                        if (channels.GetArrayElementAtIndex(i).objectReferenceValue is EnvironmentChannelSO channel && channel.Id == EnvironmentChannels.Light) light = channel;
                    Assert.That(light, Is.Not.Null);
                    dark = Crop("crop:dark", spores, mushroom, water, LightRule(light, true), moisture);
                    bright = Crop("crop:bright", seed, grain, water, LightRule(light, false), moisture);
                    Edit(site, values =>
                    {
                        values.FindProperty("facility").objectReferenceValue = blueprint;
                        values.FindProperty("usesPipeWater").boolValue = pipeWater;
                        values.FindProperty("autoWater").boolValue = pipeWater;
                        values.FindProperty("harvestOnGround").boolValue = groundOutput;
                        var slots = values.FindProperty("slots"); slots.arraySize = 2;
                        for (int i = 0; i < 2; i++)
                        {
                            var row = slots.GetArrayElementAtIndex(i);
                            row.FindPropertyRelative("key").stringValue = i == 0 ? "left" : "right";
                            row.FindPropertyRelative("offset").vector2IntValue = new Vector2Int(i * 2, 0);
                            References(row.FindPropertyRelative("crops"), dark, bright);
                        }
                    });
                    Edit(catalog, values => { References(values.FindProperty("crops"), dark, bright); References(values.FindProperty("sites"), site); });
                    foreach (var item in new[] { spores, seed, mushroom, grain }) Append(content.FindProperty("items"), item);
                    Append(content.FindProperty("facilities"), blueprint);
                    content.FindProperty("cultivation").objectReferenceValue = catalog;
                });
                Assert.That(world.Construction.Workforce.TryAdd(Second, new CellCoord(2, 0), 4), Is.True);
                Assert.That(world.Residents.TryEnroll(Second), Is.True);
                foreach (string person in new[] { ResidentNeedTests.Person, Second })
                    foreach (string kind in ResidentWorkKinds.Supported)
                        Assert.That(world.Residents.TrySetWorkPriority(person, kind, kind == ResidentWorkKinds.Cultivation ? 1 : kind == ResidentWorkKinds.Hauling ? 2 : 0), Is.True);
                Assert.That(world.Facilities.TryPlaceForSetup(Farm, blueprint.Id, new CellCoord(6, 0), 0, out string reason), Is.True, reason);
                Assert.That(world.Construction.TryAddSupply("seed-store", new CellCoord(3, 0), 20, out reason), Is.True, reason);
                foreach (var item in new[] { spores, seed, water })
                    Assert.That(world.Construction.TryDepositSupply("seed-store", item.Id, item == water ? 4 : 1), Is.True);
                if (pipeWater) Assert.That(world.Facilities.TryFillFluid(Farm, water.Id, 4), Is.True);
                Assert.That(world.Crops.TrySelectCrop(Farm, "left", dark.Id, out reason), Is.True, reason);
                Assert.That(world.Crops.TrySelectCrop(Farm, "right", bright.Id, out reason), Is.True, reason);
                bool restoredMidSow = false, restoredHarvest = false, cancelledHarvest = false;
                for (int i = 0; i < 1600; i++)
                {
                    world.Tick(.1, new EnvironmentStepInputs(20, 0));
                    Assert.That(world.Crops.TryRead(Farm, "left", out var left), Is.True);
                    if (groundOutput && left.Job == CultivationJob.Harvest)
                        foreach (string id in new[] { ResidentNeedTests.Person, Second })
                            Assert.That(world.Residents.TrySetWorkPriority(id, ResidentWorkKinds.Hauling, 0), Is.True);
                    if (!restoredMidSow && left.Job == CultivationJob.Sow && left.Work > 0)
                    {
                        var save = ResidentNeedTests.Save(world);
                        Assert.That(GridWorldPersistence.TryRestoreForSceneReload(save, world, out var loaded, out reason), Is.True, reason);
                        world = loaded; restoredMidSow = true;
                    }
                    if (groundOutput && !restoredHarvest && left.Job == CultivationJob.Harvest && left.Work > 0)
                    {
                        var save = ResidentNeedTests.Save(world);
                        Assert.That(save.construction.groundStock.Any(p => p.item == mushroom.Id), Is.False, "An output reservation is not a physical empty pile.");
                        Assert.That(GridWorldPersistence.TryRestoreForSceneReload(save, world, out var loaded, out reason), Is.True, reason);
                        world = loaded; restoredHarvest = true;
                        Assert.That(world.Crops.TryClearPlant(Farm, "left", out reason), Is.True, reason);
                        Assert.That(world.Construction.Ground.PileSnapshots.Any(p => p.Item == mushroom.Id), Is.False);
                        Assert.That(world.Construction.TryDepositSupply("seed-store", spores.Id, 1), Is.True);
                        Assert.That(world.Crops.TrySelectCrop(Farm, "left", dark.Id, out reason), Is.True, reason);
                        foreach (string id in new[] { ResidentNeedTests.Person, Second })
                            Assert.That(world.Residents.TrySetWorkPriority(id, ResidentWorkKinds.Hauling, 2), Is.True);
                        cancelledHarvest = true;
                    }
                    if (left.Harvests == 1) break;
                }
                Assert.That(restoredMidSow, Is.True, "A real resident must reach the sowing slot and resume from a scene reload.");
                Assert.That(world.Crops.TryRead(Farm, "left", out var harvested), Is.True);
                Assert.That(harvested.Harvests, Is.EqualTo(1));
                if (groundOutput)
                {
                    Assert.That(restoredHarvest && cancelledHarvest, Is.True);
                    Assert.That(world.Construction.Ground.PileSnapshots.Where(p => p.Item == mushroom.Id).Sum(p => p.Inventory.Count(mushroom.Id)), Is.EqualTo(2));
                    foreach (string id in new[] { ResidentNeedTests.Person, Second })
                        Assert.That(world.Residents.TrySetWorkPriority(id, ResidentWorkKinds.Hauling, 2), Is.True);
                }
                Assert.That(world.Crops.TryRead(Farm, "right", out var shaded), Is.True);
                Assert.That(shaded.Harvests, Is.Zero);
                Assert.That(shaded.Growth, Is.Zero, "The light-dependent crop must not grow in darkness.");
                Assert.That(world.Crops.TrySelectCrop(Farm, "left", null, out reason), Is.True, reason);
                // This fixture is an interior. Outdoor light does not illuminate an indoor
                // plot; supply a real local light at the right-hand cultivation slot.
                var illuminated = new EnvironmentStepInputs(20, 100).WithSources(new[]
                {
                    new EnvironmentSource(new CellCoord(8, 0), EnvironmentChannels.Light, 100, 0, "contract:crop-light")
                });
                for (int i = 0; i < 1600; i++)
                {
                    world.Tick(.1, illuminated);
                    if (i == 0)
                    {
                        Assert.That(world.Environment.Query.TryGetValue(EnvironmentChannels.Light, new CellCoord(8, 0), out float light), Is.True);
                        Assert.That(light, Is.EqualTo(100).Within(1e-5));
                    }
                    Assert.That(world.Crops.TryRead(Farm, "right", out var right), Is.True);
                    if (groundOutput && right.Job == CultivationJob.Harvest)
                        foreach (string id in new[] { ResidentNeedTests.Person, Second })
                            Assert.That(world.Residents.TrySetWorkPriority(id, ResidentWorkKinds.Hauling, 0), Is.True);
                    if (right.Harvests == 1) break;
                }
                Assert.That(world.Crops.TryRead(Farm, "right", out var sunlit), Is.True);
                Assert.That(sunlit.Harvests, Is.EqualTo(1));
                var final = ResidentNeedTests.Save(world);
                var savedFarm = final.industry.facilities.Single(f => f.id == Farm);
                if (!groundOutput)
                {
                    Assert.That(savedFarm.food.Where(f => f.item == mushroom.Id).Sum(f => f.units), Is.EqualTo(2));
                    Assert.That(savedFarm.food.Where(f => f.item == grain.Id).Sum(f => f.units), Is.EqualTo(2));
                    Assert.That(savedFarm.food.Where(f => f.item == mushroom.Id).All(f => f.remaining < 1000), Is.True);
                }
                else
                {
                    Assert.That(savedFarm.food.Any(f => f.item == mushroom.Id || f.item == grain.Id), Is.False);
                    Assert.That(final.construction.groundStock.Where(p => p.item == grain.Id).SelectMany(p => p.food).Sum(f => f.units), Is.EqualTo(2));
                    var food = final.construction.groundStock.SelectMany(p => p.food ?? Array.Empty<DungeonStory.World.Inventory.SavedStockLot>())
                        .Concat(final.construction.workers.SelectMany(p => p.food ?? Array.Empty<DungeonStory.World.Inventory.SavedStockLot>()))
                        .Concat(final.construction.piles.SelectMany(p => p.food ?? Array.Empty<DungeonStory.World.Inventory.SavedStockLot>()));
                    Assert.That(food.Where(f => f.item == mushroom.Id).Sum(f => f.units), Is.EqualTo(2));
                    Assert.That(food.Where(f => f.item == grain.Id).Sum(f => f.units), Is.EqualTo(2));
                }
                Assert.That(GridWorldPersistence.TryRestoreForSceneReload(final, world, out var resumed, out reason), Is.True, reason);
                resumed.Tick(.1, new EnvironmentStepInputs(20, 100));
                Assert.That(resumed.Crops.TryRead(Farm, "right", out sunlit), Is.True);
                Assert.That(sunlit.Harvests, Is.EqualTo(1));
            }
            finally { foreach (var copy in copies) Object.DestroyImmediate(copy); copies.Clear(); }
        }

        [Test]
        public void OutdoorRainWatersOpenSkyPlotWhileRoofedPlotRemainsDry()
        {
            var catalog = AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>(Folder + "WorldCatalog.asset");
            var cells = new CellData[12 * 5];
            for (int y = 0; y < 5; y++)
                for (int x = 0; x < 12; x++)
                    cells[y * 12 + x] = new CellData(TerrainKind.Ground, y == 0 ? CellArea.Blocked : CellArea.Exterior,
                        isNaturalTerrain: y == 0);
            var world = catalog.CreateWorld(12, 5, new CellData(TerrainKind.Ground, CellArea.Exterior),
                null, Array.Empty<BuilderProfileSO>(), cells,
                new NaturalEnvironmentSetup(
                    new DungeonStory.World.Liquids.LiquidDefinition("water", 100, 50, 0.1),
                    Array.Empty<DungeonStory.World.Liquids.LiquidCellVolume>(),
                    Array.Empty<DungeonStory.World.ResourceSites.ResourceSiteDefinition>(),
                    Array.Empty<DungeonStory.World.ResourceSites.ResourceSitePlacement>()));
            var edges = new List<BoundaryEdit>();
            // Build a solid roof at y=3 over x=6..10 so the right planter is sheltered from rain.
            for (int x = 6; x <= 10; x++) edges.Add(new BoundaryEdit(new BoundaryCoord(x, 3, BoundaryAxis.Horizontal), new CellBoundary(BoundaryKind.Roof)));
            Assert.That(world.TryChangeBoundaries(edges.ToArray(), out _, out var boundaryFailure), Is.True, boundaryFailure.ToString());
            // Place two soil planters on ground level y=1: open-sky (x=1..3) and roofed (x=7..9).
            Assert.That(world.Facilities.TryPlaceForSetup("open-farm", "soil-planter", new CellCoord(1, 1), 0, out var reason), Is.True, reason);
            Assert.That(world.Facilities.TryPlaceForSetup("roofed-farm", "soil-planter", new CellCoord(7, 1), 0, out reason), Is.True, reason);
            Assert.That(world.Crops.TrySelectCrop("open-farm", "slot-1", "sun-grain", out reason), Is.True, reason);
            Assert.That(world.Crops.TrySelectCrop("roofed-farm", "slot-1", "sun-grain", out reason), Is.True, reason);
            Assert.That(world.Construction.Workforce.TryAdd("farmer", new CellCoord(5, 1), 8), Is.True);
            Assert.That(world.Residents.TryEnroll("farmer"), Is.True);
            Assert.That(world.Residents.TrySetWorkPriority("farmer", ResidentWorkKinds.Cultivation, 1), Is.True);

            // Advance until both slots are sown (no water supplied so both enter CultivationJob.Water at Moisture == 0).
            var clearEnv = new EnvironmentStepInputs(22, 80);
            for (int i = 0; i < 600; i++)
            {
                world.Tick(0.1, clearEnv);
                world.Crops.TryRead("open-farm", "slot-1", out var a);
                world.Crops.TryRead("roofed-farm", "slot-1", out var b);
                if (a.GrowingCrop == "sun-grain" && b.GrowingCrop == "sun-grain") break;
            }
            Assert.That(world.Crops.TryRead("open-farm", "slot-1", out var openBefore), Is.True);
            Assert.That(world.Crops.TryRead("roofed-farm", "slot-1", out var roofBefore), Is.True);
            Assert.That(openBefore.GrowingCrop, Is.EqualTo("sun-grain"));
            Assert.That(roofBefore.GrowingCrop, Is.EqualTo("sun-grain"));
            Assert.That(openBefore.Job, Is.EqualTo(CultivationJob.Water));
            Assert.That(roofBefore.Job, Is.EqualTo(CultivationJob.Water));
            Assert.That(openBefore.Moisture, Is.Zero);
            Assert.That(roofBefore.Moisture, Is.Zero);

            // Configure deterministic rainy weather + surface precipitation via the public scene-reload save contract.
            var save = GridWorldPersistence.CaptureForSceneReload(world);
            save.calendar = new DungeonStory.World.Calendar.CalendarCheckpoint
            {
                enabled = true,
                elapsedSeconds = 0,
                secondsPerDay = 600,
                startHour = 12,
                dailyTemperatureSwing = 2,
                nightLight = 18,
                dayLight = 94,
                seasons = new[]
                {
                    new DungeonStory.World.Calendar.SavedCalendarSeason
                    { id = "summer", name = "여름", days = 30, temperature = 18, daylightHours = 14 }
                }
            };
            var rainProfile = new WeatherDefinition(
                seed: 7,
                clearWeather: new WeatherEventDefinition("weather:clear", "맑음", WeatherKind.Clear),
                choices: new[]
                {
                    new WeatherWeightedChoice(
                        new WeatherEventDefinition("weather:rain", "비", WeatherKind.Rain, lightMultiplier: 0.7f, temperatureOffset: -2f),
                        new WeatherEventDefinition("weather:snow", "눈", WeatherKind.Snow, lightMultiplier: 0.8f, temperatureOffset: -4f),
                        1.0)
                },
                cycleMinutes: 1440,
                minimumPrecipitationMinutes: 1400,
                maximumPrecipitationMinutes: 1400,
                transitionMinutes: 1,
                precipitationProbability: 1.0f,
                minimumIntensity: 1.0f,
                maximumIntensity: 1.0f,
                snowTemperature: 0f);
            save.weather = SavedWeatherProfile.Capture(rainProfile);
            save.naturalEnvironment.hasPrecipitation = true;
            save.naturalEnvironment.precipitationFluid = "water";
            save.naturalEnvironment.rainUnitsPerSecond = 0.05;
            save.naturalEnvironment.snowUnitsPerSecond = 0.05;
            save.naturalEnvironment.naturalDrainageUnitsPerSecond = 0.08;
            save.naturalEnvironment.meltTemperature = 0f;
            save.naturalEnvironment.meltUnitsPerSecond = 0.1;
            save.naturalEnvironment.snowThicknessRatio = 4.5f;
            save.naturalEnvironment.precipitation = "{\"version\":2,\"width\":12,\"height\":5,\"overflow\":0,\"cells\":[]}";

            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(save, world, out var rainyWorld, out reason), Is.True, reason);
            // Advance 120s? No, calendar start minute 0 is already past transition after 1 minute; tick 15s into full rain.
            rainyWorld.Tick(10, clearEnv);
            Assert.That(rainyWorld.Weather.Kind, Is.EqualTo(WeatherKind.Rain));
            Assert.That(rainyWorld.Weather.PrecipitationIntensity, Is.GreaterThan(0.5f));
            for (int i = 0; i < 20; i++) rainyWorld.Tick(1, clearEnv);

            Assert.That(rainyWorld.Crops.TryRead("open-farm", "slot-1", out var openAfter), Is.True);
            Assert.That(rainyWorld.Crops.TryRead("roofed-farm", "slot-1", out var roofAfter), Is.True);
            Assert.That(openAfter.Moisture, Is.GreaterThan(0.35), "Open-sky plot must gain moisture during rain.");
            Assert.That(openAfter.Job, Is.EqualTo(CultivationJob.None), "Open-sky plot watering job must clear once rain raises moisture above threshold.");
            Assert.That(roofAfter.Moisture, Is.Zero, "Roofed plot must not receive outdoor rain.");
            Assert.That(roofAfter.Job, Is.EqualTo(CultivationJob.Water));
        }
    }
}
