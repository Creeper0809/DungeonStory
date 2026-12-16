using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DungeonStory.World.Calendar;
using DungeonStory.World.Content;
using DungeonStory.World.Cultivation;
using DungeonStory.World.Environment;
using DungeonStory.World.Navigation;
using DungeonStory.World.Persistence;
using DungeonStory.World.Presentation;
using DungeonStory.World.Residents;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;

namespace DungeonStory.World.Editor
{
    [InitializeOnLoad]
    public static class VisualOverhaulCultivationCapture
    {
        private const string ActiveKey = "DungeonStory.VisualOverhaulCultivation";
        private const double StepSeconds = 0.05;
        private const int W = 28, H = 16;
        private const int GroundY = 6;

        private static GridWorldBehaviour host;
        private static GridWorld world;
        private static GridWorldSaveData baseSave;
        private static string outputDir, failure;
        private static int stage, ticks, lastUnityFrame;
        private static RenderTexture fullRt;
        private static Texture2D fullTex;

        static VisualOverhaulCultivationCapture()
        {
            EditorApplication.update += Update;
            Application.logMessageReceived += (message, stack, type) =>
            {
                if (SessionState.GetBool(ActiveKey, false) &&
                    (type == LogType.Error || type == LogType.Exception || type == LogType.Assert))
                {
                    if (stack != null && stack.Contains("UnityEditor.Search.SearchInit")) return;
                    failure = message + "\n" + stack;
                }
            };
        }

        [MenuItem("DungeonStory/Verification/Capture Cultivation Overhaul (Sunny & Rainy)")]
        public static void Run()
        {
            EditorSceneManager.OpenScene(GridSandboxVerification.ScenePath);
            SessionState.SetBool(ActiveKey, true);
            SessionState.SetFloat(ActiveKey + ".start", (float)EditorApplication.timeSinceStartup);
            host = null;
            world = null;
            baseSave = null;
            stage = 0;
            ticks = 0;
            failure = null;
            EditorApplication.isPlaying = true;
        }

        private static void Update()
        {
            if (!SessionState.GetBool(ActiveKey, false)) return;
            try
            {
                Require(failure == null, failure);
                Require(EditorApplication.timeSinceStartup - SessionState.GetFloat(ActiveKey + ".start", 0) < 240,
                    "Cultivation capture timed out.");
                if (!EditorApplication.isPlaying || Time.frameCount == lastUnityFrame) return;
                lastUnityFrame = Time.frameCount;

                if (host == null)
                {
                    host = UnityEngine.Object.FindFirstObjectByType<GridWorldBehaviour>();
                    if (host == null || host.World == null) { host = null; return; }
                    outputDir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Artifacts", "QA", "Runs", "2026-12", "visual-overhaul-cultivation"));
                    Directory.CreateDirectory(outputDir);
                    fullRt = CreateTarget(1664, 768);
                    fullTex = new Texture2D(1664, 768, TextureFormat.RGB24, false);

                    world = BuildCultivationShowcase(host);
                    baseSave = GridWorldPersistence.CaptureForSceneReload(world);
                    stage = 0;
                    ticks = 0;
                    return;
                }

                if (stage == 0)
                {
                    ApplyWeatherCondition(rainy: false);
                    PositionCamera(1664, 768, centerX: 13.5f, centerY: 6.5f, pixelScale: 1f);
                    stage = 1;
                    ticks = 0;
                    return;
                }

                if (stage == 1)
                {
                    world.Tick(StepSeconds, new EnvironmentStepInputs(26f, 88f));
                    ticks++;
                    if (ticks >= 16)
                    {
                        RenderToTarget(fullRt, fullTex, Path.Combine(outputDir, "cultivation_01_sunny.png"),
                            1664, 768, centerX: 13.5f, centerY: 6.5f, pixelScale: 1f);
                        Debug.Log("CULTIVATION_SUNNY=PASS");
                        stage = 2;
                        ticks = 0;
                    }
                    return;
                }

                if (stage == 2)
                {
                    ApplyWeatherCondition(rainy: true);
                    PositionCamera(1664, 768, centerX: 13.5f, centerY: 6.5f, pixelScale: 1f);
                    stage = 3;
                    ticks = 0;
                    return;
                }

                if (stage == 3)
                {
                    // 24s of rain ticks + 30 visual frames @ 0.05s (25.5s total rain)
                    world.Tick(ticks < 24 ? 1.0 : StepSeconds, new EnvironmentStepInputs(18f, 65f));
                    ticks++;
                    if (ticks >= 54)
                    {
                        world.Crops.TryRead("soil-bed-a", "slot-1", out var openPlot);
                        world.Crops.TryRead("irrig-bed-a", "slot-1", out var roofPlot);
                        world.Crops.TryRead("mush-bed-a", "slot-1", out var cellarPlot);
                        Debug.Log($"CULTIVATION_RAIN_DIAG weather={world.Weather.Kind} int={world.Weather.PrecipitationIntensity:F2} openMoisture={openPlot.Moisture:F3} openJob={openPlot.Job} roofMoisture={roofPlot.Moisture:F3} roofJob={roofPlot.Job} cellarMoisture={cellarPlot.Moisture:F3}");
                        Require(openPlot.Moisture > 0.35, $"Outdoor plot must be auto-watered by rain, got {openPlot.Moisture:F3}");
                        Require(openPlot.Job == CultivationJob.None, $"Outdoor plot watering job must clear after rain, got {openPlot.Job}");
                        Require(roofPlot.Moisture < 0.05, $"Roofed plot must NOT receive outdoor rain, got {roofPlot.Moisture:F3}");
                        Require(cellarPlot.Moisture < 0.05, $"Cellar mushroom bed must NOT receive outdoor rain, got {cellarPlot.Moisture:F3}");

                        RenderToTarget(fullRt, fullTex, Path.Combine(outputDir, "cultivation_02_rainy.png"),
                            1664, 768, centerX: 13.5f, centerY: 6.5f, pixelScale: 1f);
                        Debug.Log("CULTIVATION_CAPTURE=PASS");
                        Finish(null);
                    }
                }
            }
            catch (Exception ex)
            {
                Finish(ex.ToString());
            }
        }

        private static GridWorld BuildCultivationShowcase(GridWorldBehaviour behaviour)
        {
            var catalog = AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>("Assets/Settings/World/Demo/DemoCatalog.asset");
            Require(catalog != null, "Missing DemoCatalog.asset");

            var cells = new CellData[W * H];
            for (int y = 0; y < H; y++)
                for (int x = 0; x < W; x++)
                {
                    bool below = y < GroundY;
                    cells[y * W + x] = new CellData(TerrainKind.Ground,
                        below ? CellArea.Blocked : CellArea.Exterior,
                        isNaturalTerrain: below);
                }

            void Carve(int xMin, int yMin, int xMax, int yMax, CellArea area = CellArea.Interior)
            {
                for (int y = yMin; y < yMax; y++)
                    for (int x = xMin; x < xMax; x++)
                        cells[y * W + x] = new CellData(TerrainKind.Ground, area);
            }

            // Covered Greenhouse / Stone Shed: x=13..25, y=6..10
            Carve(13, 6, 25, 10);
            // Underground Fungal Cellar: x=13..25, y=2..6
            Carve(13, 2, 25, 6);

            var w = catalog.CreateWorld(W, H, new CellData(TerrainKind.Ground, CellArea.Exterior),
                null, Array.Empty<BuilderProfileSO>(), cells,
                new NaturalEnvironmentSetup(
                    new DungeonStory.World.Liquids.LiquidDefinition("water", 100, 50, 0.1),
                    Array.Empty<DungeonStory.World.Liquids.LiquidCellVolume>(),
                    Array.Empty<DungeonStory.World.ResourceSites.ResourceSiteDefinition>(),
                    Array.Empty<DungeonStory.World.ResourceSites.ResourceSitePlacement>()));

            var edges = new Dictionary<BoundaryCoord, CellBoundary>();
            void SetEdge(int x, int y, BoundaryAxis axis, BoundaryKind kind)
            {
                bool isDoor = kind == BoundaryKind.ClosedDoor || kind == BoundaryKind.OpenDoor;
                edges[new BoundaryCoord(x, y, axis)] = new CellBoundary(kind, connectsServices: isDoor);
            }

            for (int x = 13; x < 25; x++)
            {
                SetEdge(x, 6, BoundaryAxis.Horizontal, BoundaryKind.Floor);
                SetEdge(x, 10, BoundaryAxis.Horizontal, BoundaryKind.Roof);
                SetEdge(x, 2, BoundaryAxis.Horizontal, BoundaryKind.Floor);
            }
            for (int y = 6; y < 10; y++)
            {
                SetEdge(13, y, BoundaryAxis.Vertical, y == 6 ? BoundaryKind.ClosedDoor : BoundaryKind.Wall);
                SetEdge(25, y, BoundaryAxis.Vertical, BoundaryKind.Wall);
            }
            for (int y = 2; y < 6; y++)
            {
                SetEdge(13, y, BoundaryAxis.Vertical, BoundaryKind.Wall);
                SetEdge(25, y, BoundaryAxis.Vertical, BoundaryKind.Wall);
            }

            Require(w.TryChangeBoundaries(edges.Select(e => new BoundaryEdit(e.Key, e.Value)).ToArray(), out _, out var bErr),
                "Boundaries failed: " + bErr);
            Require(w.TryAddTraversalLink(new TraversalLink("온실-지하실 계단", new CellCoord(23, 2), new CellCoord(22, 6), TraversalKind.Stairs, 420, openingWidth: 2), out var stErr),
                stErr.ToString());

            void Place(string id, string blueprint, int x, int y)
            {
                Require(w.Facilities.TryPlaceForSetup(id, blueprint, new CellCoord(x, y), 0, out var err),
                    $"Place {id} ({blueprint}) at ({x},{y}): {err}");
            }

            // 1. Outdoor Farmyard (open sky, unpaved natural earth underneath!)
            Place("야외 참나무", "decor:oak-tree", 1, GroundY);
            Place("soil-bed-a", "soil-planter", 4, GroundY);
            Place("soil-bed-b", "soil-planter", 8, GroundY);
            Place("야외 통나무 수레", "decor:wood-cart", 11, GroundY);
            Place("야외 가로등", "decor:terrace-lamp", 12, GroundY);

            // 2. Covered Greenhouse (roofed, stone + copper hydro-irrigated planters)
            Place("온실 창문 1", "decor:window-infirmary", 15, GroundY + 1);
            Place("온실 창문 2", "decor:window-infirmary", 19, GroundY + 1);
            Place("irrig-bed-a", "irrigated-planter", 14, GroundY);
            Place("irrig-bed-b", "irrigated-planter", 18, GroundY);
            Place("온실 허브 선반", "decor:herb-shelf", 21, GroundY + 2);
            Place("온실 천장등 1", "decor:ceiling-lantern", 15, 9);
            Place("온실 천장등 2", "decor:ceiling-lantern", 20, 9);

            // 3. Underground Fungal Cellar (mossy timber mushroom racks + cave mushroom stages!)
            Place("mush-bed-a", "mushroom-bed", 14, 2);
            Place("mush-bed-b", "mushroom-bed", 18, 2);
            Place("지하실 등 1", "decor:ceiling-lantern", 15, 5);
            Place("지하실 등 2", "decor:ceiling-lantern", 20, 5);
            Place("지하실 깃발", "decor:banner", 21, 4);

            // 4. Living farmers tending each zone
            var cast = new (string Name, int X, int Y, int Seed, string Species, string[] Gear)[]
            {
                ("마당 농부",   7, GroundY, 2101, "beastfolk", new[] { "equipment-item:clothing:underwear", "equipment-item:clothing:shirt", "equipment-item:clothing:trousers", "equipment-item:clothing:shoes" }),
                ("온실 관리인", 17, GroundY, 2102, "human",     new[] { "equipment-item:clothing:underwear", "equipment-item:clothing:shirt", "equipment-item:clothing:trousers", "equipment-item:clothing:shoes" }),
                ("버섯지기",   17, 2,       2103, "goblin",    new[] { "equipment-item:clothing:underwear", "equipment-item:clothing:coat",  "equipment-item:clothing:trousers", "equipment-item:clothing:shoes" }),
            };
            foreach (var r in cast)
            {
                Require(w.Construction.Workforce.TryAdd(r.Name, new CellCoord(r.X, r.Y), 8,
                    origin: new CharacterOriginProfile(r.Seed, Array.Empty<InitialProficiency>(), r.Name, r.Species)),
                    "Add " + r.Name);
                Require(w.Residents.TryEnroll(r.Name), "Enroll " + r.Name);
                Require(w.TryGrantStartingEquipmentForSetup(r.Name, r.Gear), "Equip " + r.Name);
                w.Residents.TrySetWorkPriority(r.Name, ResidentWorkKinds.Cultivation, 0);
                w.Residents.TrySetWorkPriority(r.Name, ResidentWorkKinds.Hauling, 0);
                w.Residents.TrySetWorkPriority(r.Name, ResidentWorkKinds.Construction, 0);
            }

            behaviour.ReplaceWorld(w, behaviour.Coordinates);
            behaviour.SetSimulationSpeed(0);
            return w;
        }

        private static void ApplyWeatherCondition(bool rainy)
        {
            var save = JsonUtility.FromJson<GridWorldSaveData>(JsonUtility.ToJson(baseSave));
            save.cultivation = new CultivationCheckpoint
            {
                plots = new[]
                {
                    // Outdoor soil-bed-a: sprout, growing, ripening (start dry so rain visibly auto-waters!)
                    Plot("soil-bed-a", "slot-1", "sun-grain", "sprout",   20, 0.0, CultivationJob.Water),
                    Plot("soil-bed-a", "slot-2", "sun-grain", "growing",  40, 0.0, CultivationJob.Water),
                    Plot("soil-bed-a", "slot-3", "sun-grain", "ripening", 15, 0.0, CultivationJob.Water),
                    // Outdoor soil-bed-b: growing, ripening, ripe
                    Plot("soil-bed-b", "slot-1", "sun-grain", "growing",  45, 0.0, CultivationJob.Water),
                    Plot("soil-bed-b", "slot-2", "sun-grain", "ripening", 18, 0.0, CultivationJob.Water),
                    Plot("soil-bed-b", "slot-3", "sun-grain", null,       0,  0.5, CultivationJob.Harvest),
                    // Covered irrigated-bed-a: growing, ripening, ripe (slot-1 starts dry to prove roof blocks rain)
                    Plot("irrig-bed-a", "slot-1", "sun-grain", "growing",  35, 0.0, CultivationJob.Water),
                    Plot("irrig-bed-a", "slot-2", "sun-grain", "ripening", 15, 0.7, CultivationJob.None),
                    Plot("irrig-bed-a", "slot-3", "sun-grain", null,       0,  0.8, CultivationJob.Harvest),
                    // Covered irrigated-bed-b: sprout, ripening, ripe
                    Plot("irrig-bed-b", "slot-1", "sun-grain", "sprout",   25, 0.7, CultivationJob.None),
                    Plot("irrig-bed-b", "slot-2", "sun-grain", "ripening", 12, 0.7, CultivationJob.None),
                    Plot("irrig-bed-b", "slot-3", "sun-grain", null,       0,  0.8, CultivationJob.Harvest),
                    // Underground mushroom-bed-a: sprout, growing, ripe (slot-1 starts dry to prove cellar blocks rain)
                    Plot("mush-bed-a", "slot-1", "cave-mushroom", "sprout",  20, 0.0, CultivationJob.Water),
                    Plot("mush-bed-a", "slot-2", "cave-mushroom", "growing", 45, 0.7, CultivationJob.None),
                    Plot("mush-bed-a", "slot-3", "cave-mushroom", null,      0,  0.8, CultivationJob.Harvest),
                    // Underground mushroom-bed-b: growing, ripe, ripe
                    Plot("mush-bed-b", "slot-1", "cave-mushroom", "growing", 55, 0.7, CultivationJob.None),
                    Plot("mush-bed-b", "slot-2", "cave-mushroom", null,      0,  0.8, CultivationJob.Harvest),
                    Plot("mush-bed-b", "slot-3", "cave-mushroom", null,      0,  0.8, CultivationJob.Harvest),
                }
            };

            save.calendar = new CalendarCheckpoint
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
                    new SavedCalendarSeason
                    {
                        id = "summer",
                        name = "여름",
                        days = 30,
                        temperature = rainy ? 18 : 26,
                        daylightHours = 15
                    }
                }
            };

            if (rainy)
            {
                var def = new WeatherDefinition(
                    seed: 42,
                    clearWeather: new WeatherEventDefinition("weather:clear", "맑음", WeatherKind.Clear),
                    choices: new[]
                    {
                        new WeatherWeightedChoice(
                            new WeatherEventDefinition("weather:rain", "비", WeatherKind.Rain, lightMultiplier: 0.72f, temperatureOffset: -2f, fogOpacity: 0.12f, fogColor: new Color32(165, 185, 205, 255), windMultiplier: 1.2f),
                            new WeatherEventDefinition("weather:snow", "눈", WeatherKind.Snow, lightMultiplier: 0.78f, temperatureOffset: -4f, fogOpacity: 0.16f, fogColor: new Color32(215, 228, 240, 255), windMultiplier: 1.1f),
                            1.0)
                    },
                    cycleMinutes: 1440,
                    minimumPrecipitationMinutes: 1400,
                    maximumPrecipitationMinutes: 1400,
                    transitionMinutes: 10,
                    precipitationProbability: 1.0f,
                    minimumIntensity: 0.90f,
                    maximumIntensity: 0.90f,
                    snowTemperature: 0f);
                save.weather = SavedWeatherProfile.Capture(def);
                save.naturalEnvironment.hasPrecipitation = true;
                save.naturalEnvironment.precipitationFluid = "water";
                save.naturalEnvironment.rainUnitsPerSecond = 0.05;
                save.naturalEnvironment.snowUnitsPerSecond = 0.05;
                save.naturalEnvironment.naturalDrainageUnitsPerSecond = 0.08;
                save.naturalEnvironment.meltTemperature = 0f;
                save.naturalEnvironment.meltUnitsPerSecond = 0.1;
                save.naturalEnvironment.snowThicknessRatio = 4.5f;
                save.naturalEnvironment.precipitation = "{\"version\":2,\"width\":28,\"height\":16,\"overflow\":0,\"cells\":[]}";
            }
            else
            {
                save.weather = new SavedWeatherProfile { enabled = false };
                save.naturalEnvironment.hasPrecipitation = false;
                save.naturalEnvironment.precipitationFluid = null;
                save.naturalEnvironment.rainUnitsPerSecond = 0;
                save.naturalEnvironment.snowUnitsPerSecond = 0;
                save.naturalEnvironment.meltTemperature = 0;
                save.naturalEnvironment.meltUnitsPerSecond = 0;
                save.naturalEnvironment.naturalDrainageUnitsPerSecond = 0;
                save.naturalEnvironment.snowThicknessRatio = 0;
                save.naturalEnvironment.precipitation = null;
                save.naturalEnvironment.surfaceFreezingVersion = 0;
                save.naturalEnvironment.freezingEnabled = false;
                save.naturalEnvironment.freezeTemperature = 0;
                save.naturalEnvironment.freezeUnitsPerSecond = 0;
                save.naturalEnvironment.maximumSurfaceIceUnits = 0;
            }

            Require(GridWorldPersistence.TryRestoreForSceneReload(save, world, out var restored, out var err),
                "Failed to restore cultivation showcase: " + err);
            world = restored;
            host.ReplaceWorld(world, host.Coordinates);
            host.SetSimulationSpeed(0);
        }

        private static SavedCultivationPlot Plot(string facility, string slot, string crop, string stage,
            double growth, double moisture, CultivationJob job) => new()
        {
            facility = facility,
            slot = slot,
            selected = crop,
            crop = crop,
            stage = stage,
            growth = growth,
            moisture = moisture,
            ripeAge = 0,
            harvests = 0,
            work = 0,
            workSequence = 1,
            job = job,
            worker = null,
            once = false,
            damage = 0
        };

        private static void PositionCamera(int w, int h, float centerX, float centerY, float pixelScale)
        {
            var cam = host.WorldCamera;
            cam.rect = new Rect(0, 0, 1, 1);
            cam.aspect = (float)w / h;
            float cellH = host.Coordinates.CellToWorld.MultiplyVector(Vector3.up).magnitude;
            const float ppu = 64f;
            float step = cellH / (ppu * pixelScale);
            float snappedX = Mathf.Round(centerX / step) * step;
            float snappedY = Mathf.Round(centerY / step) * step;
            var center = host.Coordinates.CellToWorld.MultiplyPoint3x4(new Vector3(snappedX, snappedY, 0f));
            cam.transform.position = center - host.Coordinates.Normal * 10f;
            cam.orthographicSize = (h * cellH) / (2f * ppu * pixelScale);
        }

        private static RenderTexture CreateTarget(int w, int h)
        {
            var rt = new RenderTexture(w, h, 24, RenderTextureFormat.ARGB32) { filterMode = FilterMode.Point };
            Require(rt.Create(), $"Failed to create RT {w}x{h}");
            return rt;
        }

        private static void RenderToTarget(RenderTexture rt, Texture2D tex, string filePath, int w, int h,
            float centerX, float centerY, float pixelScale)
        {
            PositionCamera(w, h, centerX, centerY, pixelScale);
            var cam = host.WorldCamera;
            RenderPipeline.SubmitRenderRequest(cam, new RenderPipeline.StandardRequest { destination = rt });
            var prev = RenderTexture.active;
            try
            {
                RenderTexture.active = rt;
                tex.ReadPixels(new Rect(0, 0, w, h), 0, 0, false);
                tex.Apply();
                File.WriteAllBytes(filePath, tex.EncodeToPNG());
            }
            finally { RenderTexture.active = prev; }
        }

        private static void Require(bool ok, string message)
        {
            if (!ok) throw new InvalidOperationException(message);
        }

        private static void Finish(string error)
        {
            SessionState.SetBool(ActiveKey, false);
            if (fullRt != null) { fullRt.Release(); UnityEngine.Object.DestroyImmediate(fullRt); fullRt = null; }
            if (fullTex != null) { UnityEngine.Object.DestroyImmediate(fullTex); fullTex = null; }
            if (error == null) Debug.Log("CULTIVATION_CAPTURE=PASS");
            else Debug.LogError("CULTIVATION_CAPTURE=FAIL " + error);
            EditorApplication.Exit(error == null ? 0 : 1);
        }
    }
}
