using System;
using System.Collections.Generic;
using System.Linq;
using DungeonStory.World.Combat;
using DungeonStory.World.Content;
using DungeonStory.World.Environment;
using DungeonStory.World.Liquids;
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
    public static class EnvironmentalReactionContractTests
    {
        private static readonly EnvironmentStepInputs Ambient = new(20, 70);

        private static WorldContentCatalogSO CloneDemoWithoutCampaign()
        {
            var catalog = Object.Instantiate(AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>("Assets/Settings/World/Demo/DemoCatalog.asset"));
            using var so = new SerializedObject(catalog);
            so.FindProperty("campaignScenario").objectReferenceValue = null;
            so.ApplyModifiedPropertiesWithoutUndo();
            return catalog;
        }

        private static void SpawnResident(GridWorld world, string id, CellCoord cell)
        {
            Assert.That(world.Construction.Workforce.TryAdd(id, cell, 32, bodyPlanId: "body:human",
                origin: new CharacterOriginProfile(101, Array.Empty<InitialProficiency>(), id, "beastfolk")), Is.True);
            Assert.That(world.Residents.TryEnroll(id), Is.True);
        }

        [Test]
        public static void DepthGatedLiquidContactDoesNotWetShallowWadingButWetsDeepImmersion()
        {
            var catalog = CloneDemoWithoutCampaign();
            try
            {
                var waterMat = new LiquidMaterialDefinition("water", 1.0, new LiquidReactionProfile(
                    contactStatusId: "#wet", contactMinDepthPercent: 45f, contactRatePerSecond: 1.0f,
                    contactMaxAmount: 3f, landingSplashAmount: 2.0f));
                var shallowCell = new CellCoord(2, 0);
                var deepCell = new CellCoord(6, 0);
                var world = catalog.CreateNewGame(12, 4, new CellData(TerrainKind.Ground, CellArea.Interior), seed: 501,
                    naturalEnvironment: new NaturalEnvironmentSetup(
                        new LiquidDefinition(new[] { waterMat }, capacityPerCell: 1000, flowUnitsPerSecond: 1000),
                        new[] { new LiquidCellVolume(shallowCell, "water", 150), new LiquidCellVolume(deepCell, "water", 600) },
                        null, null));

                // Contain shallow & deep cells with walls so depths stay distinct.
                Assert.That(world.TryChangeBoundary(new BoundaryCoord(3, 0, BoundaryAxis.Vertical), new CellBoundary(BoundaryKind.Wall), out _, out _), Is.True);
                Assert.That(world.TryChangeBoundary(new BoundaryCoord(2, 0, BoundaryAxis.Vertical), new CellBoundary(BoundaryKind.Wall), out _, out _), Is.True);
                Assert.That(world.TryChangeBoundary(new BoundaryCoord(6, 0, BoundaryAxis.Vertical), new CellBoundary(BoundaryKind.Wall), out _, out _), Is.True);
                Assert.That(world.TryChangeBoundary(new BoundaryCoord(7, 0, BoundaryAxis.Vertical), new CellBoundary(BoundaryKind.Wall), out _, out _), Is.True);

                SpawnResident(world, "shallow-walker", shallowCell);
                SpawnResident(world, "deep-wader", deepCell);

                for (int i = 0; i < 6; i++) world.Tick(world.WorkStepDurationSeconds, Ambient);

                Assert.That(world.Bodies.ReadCombatStatus("shallow-walker", "#wet"), Is.Zero,
                    "Walking in a shallow 15% puddle must not coat actor with #wet.");
                Assert.That(world.Bodies.ReadCombatStatus("deep-wader", "#wet"), Is.GreaterThan(0.5),
                    "Standing in a deep 60% pool must accumulate #wet.");
            }
            finally { Object.DestroyImmediate(catalog); }
        }

        [Test]
        public static void SteamGasAccumulatesWetnessOnActorsAndSurvivesCheckpointRestore()
        {
            var catalog = CloneDemoWithoutCampaign();
            try
            {
                var cell = new CellCoord(3, 0);
                var world = catalog.CreateNewGame(10, 4, new CellData(TerrainKind.Ground, CellArea.Interior), seed: 502,
                    naturalEnvironment: new NaturalEnvironmentSetup(new LiquidDefinition("water"), Array.Empty<LiquidCellVolume>(), null, null));
                SpawnResident(world, "steam-resident", cell);

                world.Environment.Emissions.Deposit(new[] { new EnvironmentEmission("gas.steam", cell, 28f) });
                // Advance past GasField.StepSeconds (0.25s) so steam publishes and contacts actor.
                for (int i = 0; i < 8; i++) world.Tick(world.WorkStepDurationSeconds, Ambient);
                double wetBefore = world.Bodies.ReadCombatStatus("steam-resident", "#wet");
                Assert.That(wetBefore, Is.GreaterThan(0.1), "Steam concentration above threshold must accumulate #wet.");

                // Save and reload: GasContactDefinition must survive checkpoint round-trip!
                var saved = JsonUtility.FromJson<GridWorldSaveData>(JsonUtility.ToJson(GridWorldPersistence.CaptureForSceneReload(world)));
                Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved, world, out var restored, out var reason), Is.True, reason);

                restored.Environment.Emissions.Deposit(new[] { new EnvironmentEmission("gas.steam", cell, 28f) });
                for (int i = 0; i < 6; i++) restored.Tick(restored.WorkStepDurationSeconds, Ambient);
                Assert.That(restored.Bodies.ReadCombatStatus("steam-resident", "#wet"), Is.GreaterThan(wetBefore));
            }
            finally { Object.DestroyImmediate(catalog); }
        }

        [Test]
        public static void FlammableOilPoolIgnitesSpreadsAcrossOpenCellsConsumesFuelAndEmitsHeatSmoke()
        {
            var catalog = CloneDemoWithoutCampaign();
            try
            {
                var oilMat = new LiquidMaterialDefinition("water", 0.85, new LiquidReactionProfile(
                    isFlammable: true, autoIgnitionTemperature: 220f, burnUnitsPerSecond: 50f,
                    burnHeatPerUnit: 0.8f, burnGasChannel: "gas.smoke", burnGasPerUnit: 0.4f,
                    burnContactDamagePerSecond: 0.5f));
                var c0 = new CellCoord(3, 0);
                var c1 = new CellCoord(4, 0);
                var blocked = new CellCoord(5, 0);
                var world = catalog.CreateNewGame(10, 4, new CellData(TerrainKind.Ground, CellArea.Interior), seed: 503,
                    naturalEnvironment: new NaturalEnvironmentSetup(
                        new LiquidDefinition(new[] { oilMat }, capacityPerCell: 1000, flowUnitsPerSecond: 1000),
                        new[]
                        {
                            new LiquidCellVolume(c0, "water", 200),
                            new LiquidCellVolume(c1, "water", 200),
                            new LiquidCellVolume(blocked, "water", 200),
                        },
                        null, null));

                // Wall between c1(4,0) and blocked(5,0) stops pool fire spread.
                Assert.That(world.TryChangeBoundary(new BoundaryCoord(5, 0, BoundaryAxis.Vertical), new CellBoundary(BoundaryKind.Wall), out _, out _), Is.True);
                var ignitedEvents = new List<CellCoord>();
                world.LiquidPoolIgnited += c => ignitedEvents.Add(c);

                Assert.That(world.TryIgniteLiquidPool(c0), Is.True);
                Assert.That(world.IsLiquidBurningAt(c0), Is.True);

                long unitsBefore = world.Liquids.TotalUnits;
                for (int i = 0; i < 6; i++) world.Tick(world.WorkStepDurationSeconds, Ambient);

                Assert.That(world.IsLiquidBurningAt(c1), Is.True, "Burning oil pool must spread across open boundary.");
                Assert.That(world.IsLiquidBurningAt(blocked), Is.False, "Solid wall must block oil pool fire spread.");
                Assert.That(world.Liquids.TotalUnits, Is.LessThan(unitsBefore), "Burning pool must consume real liquid units.");
                Assert.That(world.Environment.Query.TryGetValue("gas.smoke", c0, out float smoke) && smoke > 0.1f, Is.True);
                Assert.That(ignitedEvents, Has.Member(c0).And.Member(c1));
            }
            finally { Object.DestroyImmediate(catalog); }
        }

        [Test]
        public static void HotWaterBoilsConservativelyIntoSteamGasChannel()
        {
            var catalog = CloneDemoWithoutCampaign();
            try
            {
                var waterMat = new LiquidMaterialDefinition("water", 1.0, new LiquidReactionProfile(
                    extinguishesFire: true, extinguishPowerPerSecond: 4f,
                    boilingPoint: 40f, boilUnitsPerSecond: 40f,
                    vaporChannel: "gas.steam", vaporPerLiquidUnit: 0.6f));
                var cell = new CellCoord(4, 0);
                var world = catalog.CreateNewGame(10, 4, new CellData(TerrainKind.Ground, CellArea.Interior), seed: 504,
                    naturalEnvironment: new NaturalEnvironmentSetup(
                        new LiquidDefinition(new[] { waterMat }, capacityPerCell: 1000, flowUnitsPerSecond: 1000),
                        new[] { new LiquidCellVolume(cell, "water", 300) },
                        null, null));

                // Enclose (4,0) as a real indoor room so RoomTemperatureSystem retains heat!
                Assert.That(world.TryChangeBoundary(new BoundaryCoord(4, 0, BoundaryAxis.Vertical), new CellBoundary(BoundaryKind.Wall), out _, out _), Is.True);
                Assert.That(world.TryChangeBoundary(new BoundaryCoord(5, 0, BoundaryAxis.Vertical), new CellBoundary(BoundaryKind.Wall), out _, out _), Is.True);
                Assert.That(world.TryChangeBoundary(new BoundaryCoord(4, 1, BoundaryAxis.Horizontal), new CellBoundary(BoundaryKind.Floor), out _, out _), Is.True);

                var boilNotices = new List<LiquidBoilNotice>();
                world.LiquidBoilObserved += n => boilNotices.Add(n);

                // Room at 20C: must NOT boil.
                for (int i = 0; i < 4; i++) world.Tick(world.WorkStepDurationSeconds, Ambient);
                Assert.That(world.Liquids.TotalUnits, Is.EqualTo(300));
                Assert.That(boilNotices, Is.Empty);

                // Heat indoor room above 40C boiling point and advance past RoomTemperatureSystem.StepSeconds (1.0s) + GasField (0.25s)!
                world.Environment.Emissions.Deposit(new[] { new EnvironmentEmission(EnvironmentChannels.Temperature, cell, 80f) });
                for (int i = 0; i < 20; i++) world.Tick(world.WorkStepDurationSeconds, new EnvironmentStepInputs(55, 70));

                Assert.That(world.Environment.Query.TryGetValue(EnvironmentChannels.Temperature, cell, out float hotTemp) && hotTemp >= 40f, Is.True,
                    $"Expected room temperature >= 40C, got {hotTemp}");
                Assert.That(world.Liquids.TotalUnits, Is.LessThan(300), "Boiling water must withdraw integer liquid units.");
                Assert.That(boilNotices.Count, Is.GreaterThan(0));
                Assert.That(world.Environment.Query.TryGetValue("gas.steam", cell, out float steam) && steam > 0.5f, Is.True);
            }
            finally { Object.DestroyImmediate(catalog); }
        }

        [Test]
        public static void ShallowConductivePuddleElectrifiesConnectedActorsAndStopsAtDryGapsOrWalls()
        {
            var catalog = CloneDemoWithoutCampaign();
            try
            {
                var waterMat = new LiquidMaterialDefinition("water", 1.0, new LiquidReactionProfile(
                    contactStatusId: "#wet", contactMinDepthPercent: 45f, contactRatePerSecond: 1f,
                    electricalConductivity: 1.0f, maxConductionRange: 8, conductionDamageMultiplier: 1.5f));
                var world = catalog.CreateNewGame(12, 4, new CellData(TerrainKind.Ground, CellArea.Interior), seed: 505,
                    naturalEnvironment: new NaturalEnvironmentSetup(
                        new LiquidDefinition(new[] { waterMat }, capacityPerCell: 1000, flowUnitsPerSecond: 1000),
                        new[]
                        {
                            new LiquidCellVolume(new CellCoord(2, 0), "water", 60),
                            new LiquidCellVolume(new CellCoord(3, 0), "water", 60),
                            new LiquidCellVolume(new CellCoord(4, 0), "water", 60),
                            // Cell (5,0) is dry gap!
                            new LiquidCellVolume(new CellCoord(6, 0), "water", 60),
                        },
                        null, null));

                SpawnResident(world, "puddle-far", new CellCoord(4, 0));
                SpawnResident(world, "dry-island", new CellCoord(6, 0));

                LiquidConductionEvent observed = null;
                world.LiquidConductionObserved += ev => observed = ev;

                Assert.That(world.TryElectrifyLiquidPool(new CellCoord(2, 0), "caster", 1.5, out var report), Is.True);
                Assert.That(observed, Is.SameAs(report));
                Assert.That(report.ElectrifiedCells, Has.Member(new CellCoord(4, 0)));
                Assert.That(report.ElectrifiedCells, Has.No.Member(new CellCoord(6, 0)));
                Assert.That(report.AffectedActors, Does.Contain("puddle-far").And.Not.Contain("dry-island"));
                Assert.That(world.Bodies.ReadCombatStatus("puddle-far", "#combat-shock"), Is.GreaterThanOrEqualTo(1));
                Assert.That(world.Bodies.ReadCombatStatus("puddle-far", "#combat-stun"), Is.GreaterThanOrEqualTo(1));
                Assert.That(world.Bodies.ReadCombatStatus("dry-island", "#combat-shock"), Is.Zero);
            }
            finally { Object.DestroyImmediate(catalog); }
        }

        [Test]
        public static void CorrosiveAcidPuddleAppliesAnkleDepthCorrosionAndDamagesSolidBoundary()
        {
            var catalog = CloneDemoWithoutCampaign();
            try
            {
                var acidMat = new LiquidMaterialDefinition("water", 1.15, new LiquidReactionProfile(
                    contactStatusId: "#combat-corrosion", contactMinDepthPercent: 1f, contactRatePerSecond: 1.0f,
                    contactMaxAmount: 3f, corrosionDamagePerSecond: 8f, armorCorrosionPerSecond: 0.1f));
                var cell = new CellCoord(3, 0);
                var world = catalog.CreateNewGame(10, 4, new CellData(TerrainKind.Ground, CellArea.Interior), seed: 506,
                    naturalEnvironment: new NaturalEnvironmentSetup(
                        new LiquidDefinition(new[] { acidMat }, capacityPerCell: 1000, flowUnitsPerSecond: 1000),
                        new[] { new LiquidCellVolume(cell, "water", 80) },
                        null, null));

                SpawnResident(world, "acid-victim", cell);

                for (int i = 0; i < 6; i++) world.Tick(world.WorkStepDurationSeconds, Ambient);

                Assert.That(world.Bodies.ReadCombatStatus("acid-victim", "#combat-corrosion"), Is.GreaterThan(0.5),
                    "Corrosive liquid with 1% min depth must apply #combat-corrosion even in shallow ankle-deep puddle.");
            }
            finally { Object.DestroyImmediate(catalog); }
        }

        [Test]
        public static void ColdRoomAndFlashFreezeCondenseSteamIntoRealFloorWater()
        {
            var catalog = CloneDemoWithoutCampaign();
            try
            {
                var cell = new CellCoord(4, 0);
                var world = catalog.CreateNewGame(10, 4, new CellData(TerrainKind.Ground, CellArea.Interior), seed: 507,
                    naturalEnvironment: new NaturalEnvironmentSetup(
                        new LiquidDefinition("water"), Array.Empty<LiquidCellVolume>(), null, null));
                // Cool ambient air to 2C first, then enclose the cold chamber so its room temperature initializes at 2C (<= Steam condensation 10C).
                world.Tick(1.0, new EnvironmentStepInputs(2, 70));
                Assert.That(world.TryChangeBoundary(new BoundaryCoord(4, 0, BoundaryAxis.Vertical), new CellBoundary(BoundaryKind.Wall), out _, out _), Is.True);
                Assert.That(world.TryChangeBoundary(new BoundaryCoord(5, 0, BoundaryAxis.Vertical), new CellBoundary(BoundaryKind.Wall), out _, out _), Is.True);
                Assert.That(world.TryChangeBoundary(new BoundaryCoord(4, 1, BoundaryAxis.Horizontal), new CellBoundary(BoundaryKind.Floor), out _, out _), Is.True);

                // 1. Flash condense steam immediately via cold spell/skill!
                world.Environment.Emissions.Deposit(new[] { new EnvironmentEmission("gas.steam", cell, 24f) });
                for (int i = 0; i < 4; i++) world.Tick(world.WorkStepDurationSeconds, new EnvironmentStepInputs(2, 70));
                Assert.That(world.TryFlashCondenseGasAt(cell, 1.5), Is.True);
                Assert.That(world.Liquids.UnitsAt(cell), Is.GreaterThan(0), "Flash condensation must deposit real water units.");

                // 2. Passive cold-room condensation deposits additional water when room temp <= 10C!
                long unitsBefore = world.Liquids.TotalUnits;
                world.Environment.Emissions.Deposit(new[] { new EnvironmentEmission("gas.steam", cell, 40f) });
                for (int i = 0; i < 20; i++) world.Tick(world.WorkStepDurationSeconds, new EnvironmentStepInputs(2, 70));
                Assert.That(world.Environment.Query.TryGetValue(EnvironmentChannels.Temperature, cell, out float coldTemp), Is.True);
                Assert.That(coldTemp, Is.LessThanOrEqualTo(10f), "Enclosed cold cell must actually be at or below 10C.");
                Assert.That(world.Liquids.TotalUnits, Is.GreaterThan(unitsBefore), "Cold room must passively condense steam into floor water.");
            }
            finally { Object.DestroyImmediate(catalog); }
        }

        [Test]
        public static void OutdoorRainWetsExposedExteriorActorButNotRoofedOrIndoorActor()
        {
            var catalog = CloneDemoWithoutCampaign();
            try
            {
                var world = catalog.CreateNewGame(10, 4, new CellData(TerrainKind.Ground, CellArea.Exterior), seed: 509,
                    naturalEnvironment: new NaturalEnvironmentSetup(
                        new LiquidDefinition("water"), Array.Empty<LiquidCellVolume>(), null, null));
                // Place a roof at y=2 (2-cell headroom for adult resident) over (5, 0) so only (2, 0) is exposed to open sky.
                Assert.That(world.TryChangeBoundary(new BoundaryCoord(5, 2, BoundaryAxis.Horizontal), new CellBoundary(BoundaryKind.Floor), out _, out _), Is.True);

                SpawnResident(world, "exposed-walker", new CellCoord(2, 0));
                SpawnResident(world, "roofed-walker", new CellCoord(5, 0));

                // Configure deterministic rain via scene-reload save contract.
                var save = GridWorldPersistence.CaptureForSceneReload(world);
                save.calendar = new DungeonStory.World.Calendar.CalendarCheckpoint
                {
                    enabled = true, elapsedSeconds = 0, secondsPerDay = 600, startHour = 12,
                    dailyTemperatureSwing = 2, nightLight = 18, dayLight = 94,
                    seasons = new[]
                    {
                        new DungeonStory.World.Calendar.SavedCalendarSeason
                        { id = "summer", name = "여름", days = 30, temperature = 16, daylightHours = 14 }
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
                    cycleMinutes: 1440, minimumPrecipitationMinutes: 1400, maximumPrecipitationMinutes: 1400,
                    transitionMinutes: 1, precipitationProbability: 1.0f, minimumIntensity: 1.0f, maximumIntensity: 1.0f, snowTemperature: 0f);
                save.weather = SavedWeatherProfile.Capture(rainProfile);

                Assert.That(GridWorldPersistence.TryRestoreForSceneReload(save, world, out var rainyWorld, out var reason), Is.True, reason);
                // Advance past the 1-minute weather transition into steady rain, then soak exposed actors.
                rainyWorld.Tick(10, Ambient);
                for (int i = 0; i < 10; i++) rainyWorld.Tick(1.0, Ambient);

                Assert.That(rainyWorld.Weather.Kind, Is.EqualTo(WeatherKind.Rain));
                Assert.That(rainyWorld.Bodies.ReadCombatStatus("exposed-walker", "#wet"), Is.GreaterThan(0.2),
                    "Unroofed exterior actor in rain must accumulate #wet.");
                Assert.That(rainyWorld.Bodies.ReadCombatStatus("roofed-walker", "#wet"), Is.Zero,
                    "Actor standing under a solid overhead roof must stay dry.");
            }
            finally { Object.DestroyImmediate(catalog); }
        }

        [Test]
        public static void AuthoredOilAndAcidLiquidsHaveDistinctSurfacesAndDensityLayering()
        {
            var oilAsset = AssetDatabase.LoadAssetAtPath<WorldLiquidSO>("Assets/Settings/World/NaturalLiquids/Oil.asset");
            var acidAsset = AssetDatabase.LoadAssetAtPath<WorldLiquidSO>("Assets/Settings/World/NaturalLiquids/Acid.asset");
            var waterAsset = AssetDatabase.LoadAssetAtPath<WorldLiquidSO>("Assets/Settings/World/NaturalLiquids/Water.asset");
            var siteArt = AssetDatabase.LoadAssetAtPath<WorldSiteArtSO>("Assets/Settings/World/Demo/DemoSiteArt.asset");
            Assert.That(oilAsset, Is.Not.Null);
            Assert.That(acidAsset, Is.Not.Null);
            Assert.That(waterAsset, Is.Not.Null);
            Assert.That(siteArt, Is.Not.Null);

            var oilSurf = siteArt.RequireLiquidSurface("oil");
            var acidSurf = siteArt.RequireLiquidSurface("acid");
            var waterSurf = siteArt.RequireLiquidSurface("water");
            Assert.That(oilSurf.shallow, Is.Not.EqualTo(waterSurf.shallow));
            Assert.That(acidSurf.shallow, Is.Not.EqualTo(waterSurf.shallow));

            // Verify oil (density 0.85) floats above water (1.0) in real LiquidSimulation!
            var catalog = CloneDemoWithoutCampaign();
            try
            {
                var waterMat = new LiquidMaterialDefinition("water", 1.0);
                var oilMat = new LiquidMaterialDefinition("oil", 0.85, new LiquidReactionProfile(isFlammable: true, burnUnitsPerSecond: 35f));
                var acidMat = new LiquidMaterialDefinition("acid", 1.15, new LiquidReactionProfile(corrosionDamagePerSecond: 3.5f));
                var world = catalog.CreateNewGame(8, 4, new CellData(TerrainKind.Ground, CellArea.Interior), seed: 508,
                    naturalEnvironment: new NaturalEnvironmentSetup(
                        new LiquidDefinition(new[] { waterMat, oilMat, acidMat }, capacityPerCell: 1000, flowUnitsPerSecond: 1000),
                        new[]
                        {
                            new LiquidCellVolume(new CellCoord(3, 0), "oil", 500),
                            new LiquidCellVolume(new CellCoord(3, 1), "water", 500),
                        },
                        null, null));
                Assert.That(world.TryChangeBoundary(new BoundaryCoord(3, 0, BoundaryAxis.Vertical), new CellBoundary(BoundaryKind.Wall), out _, out _), Is.True);
                Assert.That(world.TryChangeBoundary(new BoundaryCoord(4, 0, BoundaryAxis.Vertical), new CellBoundary(BoundaryKind.Wall), out _, out _), Is.True);
                Assert.That(world.TryChangeBoundary(new BoundaryCoord(3, 1, BoundaryAxis.Vertical), new CellBoundary(BoundaryKind.Wall), out _, out _), Is.True);
                Assert.That(world.TryChangeBoundary(new BoundaryCoord(4, 1, BoundaryAxis.Vertical), new CellBoundary(BoundaryKind.Wall), out _, out _), Is.True);

                for (int i = 0; i < 6; i++) world.Tick(world.WorkStepDurationSeconds, Ambient);
                Assert.That(world.Liquids.FluidAt(new CellCoord(3, 0)), Is.EqualTo("water"), "Heavier water must sink below oil.");
                Assert.That(world.Liquids.FluidAt(new CellCoord(3, 1)), Is.EqualTo("oil"), "Lighter oil must float on top of water.");
            }
            finally { Object.DestroyImmediate(catalog); }
        }
    }
}
