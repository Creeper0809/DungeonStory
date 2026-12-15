using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DungeonStory.World.Calendar;
using DungeonStory.World.CharacterOrders;
using DungeonStory.World.Content;
using DungeonStory.World.Environment;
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
    public static class VisualOverhaulEmotionsShowcaseCapture
    {
        private const string ActiveKey = "DungeonStory.VisualOverhaulEmotionsShowcase";
        private const double StepSeconds = 1.0 / 16.0; // 16 fps smooth GIF
        private const int TotalFrames = 112; // 7.0 seconds so indoor wet shake + droplets play out completely!
        private const int W = 22, H = 13;
        private const int GroundY = 4;
        private const int FrameW = 1280, FrameH = 480;

        private static GridWorldBehaviour host;
        private static GridWorld world;
        private static GridView gridView;
        private static string framesDir, failure;
        private static int stage, ticks, frameIndex, lastUnityFrame;
        private static bool wetShakeObserved;
        private static RenderTexture rt;
        private static Texture2D tex;

        static VisualOverhaulEmotionsShowcaseCapture()
        {
            EditorApplication.update += Update;
            CharacterSpriteBatch.WetShakeTriggered += OnWetShake;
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

        private static void OnWetShake(string actor)
        {
            if (SessionState.GetBool(ActiveKey, false))
            {
                wetShakeObserved = true;
                Debug.Log($"EMOTION_SHOWCASE_WET_SHAKE actor={actor} frame={frameIndex}");
            }
        }

        [MenuItem("DungeonStory/Verification/Capture Emotion Bubbles & Wet Shake-Off GIF")]
        public static void Run()
        {
            EditorSceneManager.OpenScene(GridSandboxVerification.ScenePath);
            SessionState.SetBool(ActiveKey, true);
            SessionState.SetFloat(ActiveKey + ".start", (float)EditorApplication.timeSinceStartup);
            host = null;
            world = null;
            gridView = null;
            stage = 0;
            ticks = 0;
            frameIndex = 0;
            wetShakeObserved = false;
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
                    "Emotion showcase capture timed out.");
                if (!EditorApplication.isPlaying || Time.frameCount == lastUnityFrame) return;
                lastUnityFrame = Time.frameCount;

                if (host == null)
                {
                    host = UnityEngine.Object.FindFirstObjectByType<GridWorldBehaviour>();
                    if (host == null || host.World == null) { host = null; return; }

                    framesDir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Artifacts", "QA", "Runs", "2026-12", "emotions-shake-gif"));
                    if (Directory.Exists(framesDir)) Directory.Delete(framesDir, true);
                    Directory.CreateDirectory(framesDir);

                    rt = CreateTarget(FrameW, FrameH);
                    tex = new Texture2D(FrameW, FrameH, TextureFormat.RGB24, false);

                    world = BuildShowcase(host);
                    gridView = host.GetComponentInChildren<GridView>();
                    stage = 0;
                    ticks = 0;
                    frameIndex = 0;
                    return;
                }

                if (stage == 0)
                {
                    // Soak outdoor foxgirl genuinely in pouring rain (18s of rain ticks, keeping her outside)
                    world.Tick(ticks < 18 ? 1.0 : StepSeconds, new EnvironmentStepInputs(18f, 70f));
                    ticks++;
                    if (ticks >= 24)
                    {
                        stage = 1;
                        frameIndex = 0;
                    }
                    return;
                }

                if (stage == 1)
                {
                    world.Tick(StepSeconds, new EnvironmentStepInputs(18f, 70f));
                    double now = world.Facilities.SimulatedSeconds;

                    // Frame 6: issue real player move order so soaked foxgirl walks indoors through doorway!
                    if (frameIndex == 6)
                    {
                        var offers = new List<CharacterOrderOffer>();
                        world.CollectCharacterOrdersAt("비 맞은 여우", new CellCoord(12, GroundY), offers);
                        if (offers.Count > 0)
                            world.CharacterOrderCommands.TryIssue("비 맞은 여우", offers[0].Target, out _);
                    }

                    // Trigger crisp staggered overhead emotion bubbles on indoor residents via real EmotionBubbles view
                    var bubbles = gridView?.EmotionBubbles;
                    if (bubbles != null)
                    {
                        if (frameIndex == 4) bubbles.NotifyIcon("온천 여우", "hotspring", false, now, priority: 4, duration: 2.7);
                        if (frameIndex == 14) bubbles.NotifyIcon("식당 주민", "hungry", false, now, priority: 4, duration: 2.5);
                        if (frameIndex == 24) bubbles.NotifyIcon("휴식 주민", "love", false, now, priority: 4, duration: 2.6);
                        if (frameIndex == 34) bubbles.NotifyIcon("경비 수인", "alert", true, now, priority: 5, duration: 2.4);

                        if (frameIndex == 50) bubbles.NotifyIcon("온천 여우", "happy", false, now, priority: 4, duration: 2.6);
                        if (frameIndex == 58) bubbles.NotifyIcon("식당 주민", "trade", false, now, priority: 4, duration: 2.5);
                        if (frameIndex == 66) bubbles.NotifyIcon("휴식 주민", "sleepy", false, now, priority: 4, duration: 2.5);
                        if (frameIndex == 74) bubbles.NotifyIcon("경비 수인", "combat", true, now, priority: 5, duration: 2.4);
                    }

                    RenderToTarget(rt, tex, Path.Combine(framesDir, $"frame_{frameIndex:D4}.png"),
                        FrameW, FrameH, centerX: 11.5f, centerY: 5.5f, pixelScale: 1f);

                    frameIndex++;
                    if (frameIndex >= TotalFrames)
                    {
                        Debug.Log($"EMOTION_SHOWCASE_CAPTURE=PASS frames={frameIndex} wetShakeObserved={wetShakeObserved} dir={framesDir}");
                        Finish(null);
                    }
                }
            }
            catch (Exception ex)
            {
                Finish(ex.ToString());
            }
        }

        private static GridWorld BuildShowcase(GridWorldBehaviour behaviour)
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

            // Cozy indoor shelter on the right: x=10..20, y=4..8
            for (int y = GroundY; y < GroundY + 4; y++)
                for (int x = 10; x < 20; x++)
                    cells[y * W + x] = new CellData(TerrainKind.Ground, CellArea.Interior);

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

            for (int x = 10; x < 20; x++)
            {
                SetEdge(x, GroundY, BoundaryAxis.Horizontal, BoundaryKind.Floor);
                SetEdge(x, GroundY + 4, BoundaryAxis.Horizontal, BoundaryKind.Roof);
            }
            for (int y = GroundY; y < GroundY + 4; y++)
            {
                SetEdge(10, y, BoundaryAxis.Vertical, y == GroundY ? BoundaryKind.OpenDoor : BoundaryKind.Wall);
                SetEdge(20, y, BoundaryAxis.Vertical, BoundaryKind.Wall);
            }
            Require(w.TryChangeBoundaries(edges.Select(e => new BoundaryEdit(e.Key, e.Value)).ToArray(), out _, out var bErr),
                "Boundaries failed: " + bErr);

            void Place(string id, string blueprint, int x, int y)
            {
                Require(w.Facilities.TryPlaceForSetup(id, blueprint, new CellCoord(x, y), 0, out var err),
                    $"Place {id} ({blueprint}): {err}");
            }

            // Rainy yard decor
            Place("야외 참나무", "decor:oak-tree", 3, GroundY);
            Place("야외 가로등", "decor:terrace-lamp", 9, GroundY);
            // Cozy indoor shelter decor
            Place("실내 창문 1", "decor:window-infirmary", 12, GroundY + 1);
            Place("실내 창문 2", "decor:window-infirmary", 16, GroundY + 1);
            Place("실내 천장등 1", "decor:ceiling-lantern", 12, GroundY + 3);
            Place("실내 천장등 2", "decor:ceiling-lantern", 15, GroundY + 3);
            Place("실내 천장등 3", "decor:ceiling-lantern", 18, GroundY + 3);

            var cast = new (string Name, int X, int Y, int Seed, string Species, string[] Gear)[]
            {
                ("비 맞은 여우", 7,  GroundY, 2101, "beastfolk", new[] { "equipment-item:clothing:underwear", "equipment-item:clothing:shirt", "equipment-item:clothing:trousers", "equipment-item:clothing:shoes" }),
                ("온천 여우",   13, GroundY, 2108, "beastfolk", new[] { "equipment-item:clothing:underwear", "equipment-item:clothing:shirt", "equipment-item:clothing:trousers", "equipment-item:clothing:shoes" }),
                ("식당 주민",   15, GroundY, 2102, "human",     new[] { "equipment-item:clothing:underwear", "equipment-item:clothing:coat",  "equipment-item:clothing:trousers", "equipment-item:clothing:shoes" }),
                ("휴식 주민",   17, GroundY, 2105, "beastfolk", new[] { "equipment-item:clothing:underwear", "equipment-item:clothing:shirt", "equipment-item:clothing:trousers", "equipment-item:clothing:shoes" }),
                ("경비 수인",   19, GroundY, 2109, "beastfolk", new[] { "equipment-item:clothing:underwear", "equipment-item:clothing:coat",  "equipment-item:clothing:trousers", "equipment-item:clothing:shoes" }),
            };
            foreach (var r in cast)
            {
                Require(w.Construction.Workforce.TryAdd(r.Name, new CellCoord(r.X, r.Y), 8,
                    origin: new CharacterOriginProfile(r.Seed, Array.Empty<InitialProficiency>(), r.Name, r.Species)),
                    "Add " + r.Name);
                Require(w.Residents.TryEnroll(r.Name), "Enroll " + r.Name);
                Require(w.TryGrantStartingEquipmentForSetup(r.Name, r.Gear), "Equip " + r.Name);
                // Keep showcase residents neatly staged in place unless ordered to walk indoors
                w.CharacterOrderCommands.TrySetDrafted(r.Name, true, out _);
            }

            behaviour.ReplaceWorld(w, behaviour.Coordinates);
            behaviour.SetSimulationSpeed(0);

            var save = GridWorldPersistence.CaptureForSceneReload(w);
            save.calendar = new CalendarCheckpoint
            {
                enabled = true,
                elapsedSeconds = 0,
                secondsPerDay = 600,
                startHour = 14,
                dailyTemperatureSwing = 2,
                nightLight = 18,
                dayLight = 86,
                seasons = new[]
                {
                    new SavedCalendarSeason { id = "spring", name = "봄", days = 30, temperature = 18, daylightHours = 15 }
                }
            };
            var rainDef = new WeatherDefinition(
                seed: 42,
                clearWeather: new WeatherEventDefinition("weather:clear", "맑음", WeatherKind.Clear),
                choices: new[]
                {
                    new WeatherWeightedChoice(
                        new WeatherEventDefinition("weather:rain", "비", WeatherKind.Rain, lightMultiplier: 0.78f, temperatureOffset: -2f, fogOpacity: 0.10f, fogColor: new Color32(165, 185, 205, 255), windMultiplier: 1.2f),
                        new WeatherEventDefinition("weather:snow", "눈", WeatherKind.Snow, lightMultiplier: 0.80f, temperatureOffset: -4f, fogOpacity: 0.14f, fogColor: new Color32(215, 228, 240, 255), windMultiplier: 1.1f),
                        1.0)
                },
                cycleMinutes: 1440,
                minimumPrecipitationMinutes: 1400,
                maximumPrecipitationMinutes: 1400,
                transitionMinutes: 10,
                precipitationProbability: 1.0f,
                minimumIntensity: 0.92f,
                maximumIntensity: 0.92f,
                snowTemperature: 0f);
            save.weather = SavedWeatherProfile.Capture(rainDef);

            Require(GridWorldPersistence.TryRestoreForSceneReload(save, w, out var restored, out var err),
                "Failed to restore emotion showcase: " + err);
            // Re-draft after restore so residents hold staging spots until ordered
            foreach (var r in cast) restored.CharacterOrderCommands.TrySetDrafted(r.Name, true, out _);

            behaviour.ReplaceWorld(restored, behaviour.Coordinates);
            behaviour.SetSimulationSpeed(0);
            return restored;
        }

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
            var rtNew = new RenderTexture(w, h, 24, RenderTextureFormat.ARGB32) { filterMode = FilterMode.Point };
            Require(rtNew.Create(), $"Failed to create RT {w}x{h}");
            return rtNew;
        }

        private static void RenderToTarget(RenderTexture targetRt, Texture2D targetTex, string filePath, int w, int h,
            float centerX, float centerY, float pixelScale)
        {
            PositionCamera(w, h, centerX, centerY, pixelScale);
            var cam = host.WorldCamera;
            RenderPipeline.SubmitRenderRequest(cam, new RenderPipeline.StandardRequest { destination = targetRt });
            var prev = RenderTexture.active;
            try
            {
                RenderTexture.active = targetRt;
                targetTex.ReadPixels(new Rect(0, 0, w, h), 0, 0, false);
                targetTex.Apply();
                File.WriteAllBytes(filePath, targetTex.EncodeToPNG());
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
            if (rt != null) { rt.Release(); UnityEngine.Object.DestroyImmediate(rt); rt = null; }
            if (tex != null) { UnityEngine.Object.DestroyImmediate(tex); tex = null; }
            if (error == null) Debug.Log("EMOTION_SHOWCASE=PASS");
            else Debug.LogError("EMOTION_SHOWCASE=FAIL " + error);
            EditorApplication.Exit(error == null ? 0 : 1);
        }
    }
}
