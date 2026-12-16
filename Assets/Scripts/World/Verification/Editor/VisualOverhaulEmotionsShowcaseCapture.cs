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
        private static GameObject arcticProp;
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
            StartRun(arcticStill: false);
        }

        [MenuItem("DungeonStory/Verification/Capture Arctic Fox In-Game Preview")]
        public static void RunArcticFoxStill()
        {
            StartRun(mode: 1);
        }

        [MenuItem("DungeonStory/Verification/Capture Hot Spring Soak Bliss GIF")]
        public static void RunHotSpringSoak()
        {
            StartRun(mode: 2);
        }

        private static void StartRun(bool arcticStill) => StartRun(arcticStill ? 1 : 0);

        private static void StartRun(int mode)
        {
            EditorSceneManager.OpenScene(GridSandboxVerification.ScenePath);
            SessionState.SetBool(ActiveKey, true);
            SessionState.SetBool(ActiveKey + ".arctic", mode == 1);
            SessionState.SetInt(ActiveKey + ".mode", mode);
            SessionState.SetFloat(ActiveKey + ".start", (float)EditorApplication.timeSinceStartup);
            host = null;
            world = null;
            gridView = null;
            arcticProp = null;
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

                    framesDir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Artifacts", "QA", "Runs", "2026-12",
                        SessionState.GetInt(ActiveKey + ".mode", 0) == 2 ? "hotspring-soak-gif" : "emotions-shake-gif"));
                    if (Directory.Exists(framesDir)) Directory.Delete(framesDir, true);
                    Directory.CreateDirectory(framesDir);

                    rt = CreateTarget(FrameW, FrameH);
                    tex = new Texture2D(FrameW, FrameH, TextureFormat.RGB24, false);

                    world = SessionState.GetInt(ActiveKey + ".mode", 0) == 2 ? BuildHotSpringShowcase(host) : BuildShowcase(host);
                    gridView = host.GetComponentInChildren<GridView>();
                    stage = 0;
                    ticks = 0;
                    frameIndex = 0;
                    return;
                }

                if (stage == 0)
                {
                    int mode = SessionState.GetInt(ActiveKey + ".mode", 0);
                    if (mode == 2)
                    {
                        // Brief settle so water surface & bathers stabilize, then capture blush ramping up 0 -> 1 + steam!
                        world.Tick(StepSeconds, new EnvironmentStepInputs(24f, 88f));
                        ticks++;
                        if (ticks >= 4)
                        {
                            stage = 1;
                            frameIndex = 0;
                        }
                        return;
                    }
                    bool arcticStill = SessionState.GetBool(ActiveKey + ".arctic", false);
                    if (arcticStill)
                    {
                        world.Tick(StepSeconds, new EnvironmentStepInputs(20f, 88f));
                        ticks++;
                        if (ticks >= 4)
                        {
                            SpawnArcticFoxInScene();
                            stage = 1;
                            frameIndex = 0;
                        }
                        return;
                    }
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
                    int mode = SessionState.GetInt(ActiveKey + ".mode", 0);
                    if (mode == 2)
                    {
                        world.Tick(StepSeconds, new EnvironmentStepInputs(24f, 88f));
                        double nowHs = world.Facilities.SimulatedSeconds;
                        var hsBubbles = gridView?.EmotionBubbles;
                        if (hsBubbles != null && frameIndex == 24)
                        {
                            hsBubbles.NotifyIcon("온천 소녀", "hotspring", false, nowHs, priority: 4, duration: 3.6);
                            hsBubbles.NotifyIcon("온천 청년", "hotspring", false, nowHs, priority: 4, duration: 3.6);
                        }
                        RenderToTarget(rt, tex, Path.Combine(framesDir, $"frame_{frameIndex:D4}.png"),
                            FrameW, FrameH, centerX: 11.5f, centerY: 5.5f, pixelScale: 1f);
                        frameIndex++;
                        if (frameIndex >= 88)
                        {
                            Debug.Log($"HOTSPRING_SOAK_CAPTURE=PASS frames={frameIndex} dir={framesDir}");
                            Finish(null);
                        }
                        return;
                    }
                    bool arcticStill = SessionState.GetBool(ActiveKey + ".arctic", false);
                    if (arcticStill)
                    {
                        world.Tick(StepSeconds, new EnvironmentStepInputs(20f, 88f));
                        string recDir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Recordings", "02_야생동물_작물"));
                        Directory.CreateDirectory(recDir);
                        RenderToTarget(rt, tex, Path.Combine(recDir, "arctic_fox_ingame_full.png"),
                            FrameW, FrameH, centerX: 9.5f, centerY: 5.4f, pixelScale: 1f);
                        Debug.Log("ARCTIC_FOX_INGAME=PASS");
                        Finish(null);
                        return;
                    }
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

            bool arcticStill = SessionState.GetBool(ActiveKey + ".arctic", false);
            var cast = arcticStill
                ? new (string Name, int X, int Y, int Seed, string Species, string[] Gear)[]
                {
                    ("여우 소녀", 5,  GroundY, 2101, "beastfolk", new[] { "equipment-item:clothing:underwear", "equipment-item:clothing:shirt", "equipment-item:clothing:trousers", "equipment-item:clothing:shoes" }),
                    ("여우 청년", 8,  GroundY, 2108, "beastfolk", new[] { "equipment-item:clothing:underwear", "equipment-item:clothing:shirt", "equipment-item:clothing:trousers", "equipment-item:clothing:shoes" }),
                    ("실내 주민", 13, GroundY, 2105, "beastfolk", new[] { "equipment-item:clothing:underwear", "equipment-item:clothing:shirt", "equipment-item:clothing:trousers", "equipment-item:clothing:shoes" }),
                }
                : new (string Name, int X, int Y, int Seed, string Species, string[] Gear)[]
                {
                    ("비 맞은 여우", 7,  GroundY, 2101, "beastfolk", new[] { "equipment-item:clothing:underwear", "equipment-item:clothing:shirt", "equipment-item:clothing:trousers", "equipment-item:clothing:shoes" }),
                    ("온천 여우",   13, GroundY, 2108, "beastfolk", new[] { "equipment-item:clothing:underwear", "equipment-item:clothing:shirt", "equipment-item:clothing:trousers", "equipment-item:clothing:shoes" }),
                    ("식당 주민",   15, GroundY, 2102, "beastfolk", new[] { "equipment-item:clothing:underwear", "equipment-item:clothing:shirt", "equipment-item:clothing:trousers", "equipment-item:clothing:shoes" }),
                    ("휴식 주민",   17, GroundY, 2105, "beastfolk", new[] { "equipment-item:clothing:underwear", "equipment-item:clothing:shirt", "equipment-item:clothing:trousers", "equipment-item:clothing:shoes" }),
                    ("경비 수인",   19, GroundY, 2109, "beastfolk", new[] { "equipment-item:clothing:underwear", "equipment-item:clothing:shirt", "equipment-item:clothing:trousers", "equipment-item:clothing:shoes" }),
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
                precipitationProbability: arcticStill ? 0.0f : 1.0f,
                minimumIntensity: arcticStill ? 0.0f : 0.92f,
                maximumIntensity: arcticStill ? 0.0f : 0.92f,
                snowTemperature: 0f);
            save.weather = SavedWeatherProfile.Capture(rainDef);
            if (save.residents?.actors != null)
            {
                foreach (var a in save.residents.actors)
                {
                    if (a.needs != null)
                    {
                        double targetNeed = a.id switch
                        {
                            "온천 여우" => 0.98,
                            "식당 주민" => 0.94,
                            "휴식 주민" => 0.55,
                            "경비 수인" => 0.42, // Keep above ground-rest collapse threshold
                            _ => 0.58,
                        };
                        foreach (var n in a.needs) n.value = targetNeed;
                    }
                    if (a.id == "온천 여우")
                    {
                        a.impressions = new[] { new SavedMoodImpression { source = "showcase:happy", effect = "mood:happy", label = "기분 좋음", amount = 0.35, remaining = 300 } };
                    }
                    else if (a.id == "경비 수인")
                    {
                        a.impressions = new[] { new SavedMoodImpression { source = "showcase:sad", effect = "mood:sad", label = "기운 없음", amount = -0.46, remaining = 300 } };
                    }
                }
            }

            Require(GridWorldPersistence.TryRestoreForSceneReload(save, w, out var restored, out var err),
                "Failed to restore emotion showcase: " + err);
            // Re-draft after restore so residents hold staging spots until ordered
            foreach (var r in cast)
            {
                restored.CharacterOrderCommands.TrySetDrafted(r.Name, true, out _);
                restored.Appearance.TryRead(r.Name, out var ap);
                restored.Residents.TryRead(r.Name, out var rs);
                Debug.Log($"EMOTION_SHOWCASE_CAST name={r.Name} form={ap.Form} mood={rs.Mood:F2}");
            }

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

        private static void SpawnArcticFoxInScene()
        {
            if (arcticProp != null) UnityEngine.Object.DestroyImmediate(arcticProp);
            const string path = "Assets/Art/Animals/arctic-fox.png";
            var sprite = AssetDatabase.LoadAssetAtPath<Sprite>(path);
            Require(sprite != null, "Missing sprite: " + path);
            var rabSprite = AssetDatabase.LoadAssetAtPath<Sprite>("Assets/Art/Animals/wild-rabbit.png");

            arcticProp = new GameObject("ArcticFoxShowcase");
            float cellW = host.Coordinates.CellToWorld.MultiplyVector(Vector3.right).magnitude;
            float cellH = host.Coordinates.CellToWorld.MultiplyVector(Vector3.up).magnitude;
            float walkOff = -(16f / 64f) * (cellW / cellH);
            Vector3 normal = host.Coordinates.Normal;

            void PlaceAnimal(string name, Sprite sp, float x, bool flipX, int order)
            {
                if (sp == null) return;
                var go = new GameObject(name);
                go.transform.SetParent(arcticProp.transform, false);
                var sr = go.AddComponent<SpriteRenderer>();
                sr.sprite = sp;
                sr.flipX = flipX;
                sr.sortingOrder = order;
                var pos = host.Coordinates.CellToWorld.MultiplyPoint3x4(new Vector3(x, GroundY, 0f));
                pos.y += walkOff;
                go.transform.position = pos + normal * 0.18f;
            }

            PlaceAnimal("ArcticFox_Outdoor", sprite, 6.75f, false, 30);
            PlaceAnimal("ArcticFox_Indoor", sprite, 14.3f, true, 31);
            PlaceAnimal("WildRabbit_Ref", rabSprite, 4.15f, false, 29);
        }

        private static GridWorld BuildHotSpringShowcase(GridWorldBehaviour behaviour)
        {
            var catalog = AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>("Assets/Settings/World/Demo/DemoCatalog.asset");
            Require(catalog != null, "Missing DemoCatalog.asset");

            var cells = new CellData[W * H];
            for (int y = 0; y < H; y++)
                for (int x = 0; x < W; x++)
                    cells[y * W + x] = new CellData(TerrainKind.Ground, CellArea.Blocked, isNaturalTerrain: true);

            const int DeckY = 5;
            // Cozy indoor cavern hot spring room: x=4..19, y=5..10; brimming 2-cell-deep pool at x=8..14, y=3..4
            for (int y = DeckY; y < DeckY + 5; y++)
                for (int x = 4; x < 19; x++)
                    cells[y * W + x] = new CellData(TerrainKind.Ground, CellArea.Interior);
            for (int x = 8; x <= 14; x++)
            {
                cells[(DeckY - 1) * W + x] = new CellData(TerrainKind.Ground, CellArea.Interior);
                cells[(DeckY - 2) * W + x] = new CellData(TerrainKind.Ground, CellArea.Interior);
            }

            var waterCells = new List<DungeonStory.World.Liquids.LiquidCellVolume>();
            for (int x = 8; x <= 14; x++)
            {
                waterCells.Add(new DungeonStory.World.Liquids.LiquidCellVolume(new CellCoord(x, DeckY - 2), "water", 100));
                waterCells.Add(new DungeonStory.World.Liquids.LiquidCellVolume(new CellCoord(x, DeckY - 1), "water", 92));
            }

            var w = catalog.CreateWorld(W, H, new CellData(TerrainKind.Ground, CellArea.Blocked),
                null, Array.Empty<BuilderProfileSO>(), cells,
                new NaturalEnvironmentSetup(
                    new DungeonStory.World.Liquids.LiquidDefinition("water", 100, 50, 0.1),
                    waterCells.ToArray(),
                    Array.Empty<DungeonStory.World.ResourceSites.ResourceSiteDefinition>(),
                    Array.Empty<DungeonStory.World.ResourceSites.ResourceSitePlacement>()));

            var edges = new Dictionary<BoundaryCoord, CellBoundary>();
            void SetEdge(int x, int y, BoundaryAxis axis, BoundaryKind kind)
            {
                edges[new BoundaryCoord(x, y, axis)] = new CellBoundary(kind, connectsServices: false);
            }
            for (int x = 4; x < 19; x++)
            {
                SetEdge(x, DeckY + 5, BoundaryAxis.Horizontal, BoundaryKind.Roof);
                if (x < 8 || x > 14) SetEdge(x, DeckY, BoundaryAxis.Horizontal, BoundaryKind.Floor);
                else SetEdge(x, DeckY - 2, BoundaryAxis.Horizontal, BoundaryKind.Floor);
            }
            for (int y = DeckY; y < DeckY + 5; y++)
            {
                SetEdge(4, y, BoundaryAxis.Vertical, BoundaryKind.Wall);
                SetEdge(19, y, BoundaryAxis.Vertical, BoundaryKind.Wall);
            }
            SetEdge(8, DeckY - 1, BoundaryAxis.Vertical, BoundaryKind.Wall);
            SetEdge(8, DeckY - 2, BoundaryAxis.Vertical, BoundaryKind.Wall);
            SetEdge(15, DeckY - 1, BoundaryAxis.Vertical, BoundaryKind.Wall);
            SetEdge(15, DeckY - 2, BoundaryAxis.Vertical, BoundaryKind.Wall);
            Require(w.TryChangeBoundaries(edges.Select(e => new BoundaryEdit(e.Key, e.Value)).ToArray(), out _, out var bErr),
                "HotSpring boundaries failed: " + bErr);

            void Place(string id, string blueprint, int x, int y)
            {
                if (!w.Facilities.TryPlaceForSetup(id, blueprint, new CellCoord(x, y), 0, out var err))
                    Debug.LogWarning($"HotSpring decor skip {id} ({blueprint}) at ({x},{y}): {err}");
            }
            Place("온천 석등 1", "decor:stone-lantern", 5, DeckY);
            Place("온천 폭포", "decor:cave-waterfall", 8, DeckY);
            Place("온천 김", "decor:hot-spring-steam", 12, DeckY);
            Place("온천 토출구", "decor:spring-spout", 14, DeckY);
            Place("온천 석등 2", "decor:stone-lantern", 15, DeckY);
            Place("온천 히노끼", "decor:onsen-relax-set", 16, DeckY);
            Place("천장등 1", "decor:ceiling-lantern", 8, DeckY + 4);
            Place("천장등 2", "decor:ceiling-lantern", 12, DeckY + 4);
            Place("천장등 3", "decor:ceiling-lantern", 16, DeckY + 4);

            var cast = new (string Name, int X, int Y, int Seed, string[] Gear)[]
            {
                ("바깥 여우", 6,  DeckY,     2105, new[] { "equipment-item:clothing:underwear", "equipment-item:clothing:shirt", "equipment-item:clothing:trousers", "equipment-item:clothing:shoes" }),
                ("온천 소녀", 10, DeckY - 1, 2101, new[] { "equipment-item:clothing:underwear" }),
                ("온천 청년", 13, DeckY - 1, 2108, new[] { "equipment-item:clothing:underwear" }),
            };
            foreach (var r in cast)
            {
                Require(w.Construction.Workforce.TryAdd(r.Name, new CellCoord(r.X, r.Y), 8,
                    origin: new CharacterOriginProfile(r.Seed, Array.Empty<InitialProficiency>(), r.Name, "beastfolk")),
                    "Add " + r.Name);
                Require(w.Residents.TryEnroll(r.Name), "Enroll " + r.Name);
                Require(w.TryGrantStartingEquipmentForSetup(r.Name, r.Gear), "Equip " + r.Name);
                w.CharacterOrderCommands.TrySetDrafted(r.Name, true, out _);
            }

            behaviour.ReplaceWorld(w, behaviour.Coordinates);
            behaviour.SetSimulationSpeed(0);
            return w;
        }

        private static void Finish(string error)
        {
            SessionState.SetBool(ActiveKey, false);
            SessionState.SetBool(ActiveKey + ".arctic", false);
            SessionState.SetInt(ActiveKey + ".mode", 0);
            if (arcticProp != null) { UnityEngine.Object.DestroyImmediate(arcticProp); arcticProp = null; }
            if (rt != null) { rt.Release(); UnityEngine.Object.DestroyImmediate(rt); rt = null; }
            if (tex != null) { UnityEngine.Object.DestroyImmediate(tex); tex = null; }
            if (error == null) Debug.Log("EMOTION_SHOWCASE=PASS");
            else Debug.LogError("EMOTION_SHOWCASE=FAIL " + error);
            EditorApplication.Exit(error == null ? 0 : 1);
        }
    }
}
