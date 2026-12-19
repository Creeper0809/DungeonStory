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
    public static class VisualOverhaulWildlifeCropsCapture
    {
        private const string ActiveKey = "DungeonStory.VisualOverhaulWildlifeCrops";
        private const double StepSeconds = 1.0 / 16.0; // 16 fps smooth GIF
        private const int TotalFrames = 96; // 6.0 seconds
        private const int WarmupTicks = 10;
        private const int W = 34, H = 16;
        private const int GroundY = 6;

        // Overview: full wild meadow (5 animals) + 4 outdoor crops + greenhouse (2 crops) + cellar (2 crops)
        private const int OverviewW = 2048, OverviewH = 608;
        // Close-up: open wild meadow + 5 grounded single-pose wild animals + resident + Potato & Berry beds
        private const int CloseupW = 1024, CloseupH = 448;

        private sealed class WildAnimalActor
        {
            public string Name;
            public GameObject Root;
            public SpriteRenderer Body;
            public SpriteRenderer Shadow;
            public float X;
            public float MinX;
            public float MaxX;
            public float Speed;
            public float Dir;
            public float PauseTimer;
            public float NextPauseAt;
            public float WalkTimer;
            public float HopHeight;
            public float TiltDeg;
            public float Stride;
            public float Phase;
            public float Blend;
            public float Seed;
            public float ShadowBaseW;
            public float ShadowBaseH;
            public float BaseYOffset;
        }

        private static GridWorldBehaviour host;
        private static GridWorld world;
        private static string overviewDir, closeupDir, failure;
        private static int phaseStage, ticks, frameIndex, lastUnityFrame;
        private static RenderTexture overRt, closeRt;
        private static Texture2D overTex, closeTex;
        private static GameObject wildlifeContainer;
        private static readonly List<WildAnimalActor> animals = new();
        private static Texture2D shadowTex;
        private static Sprite shadowSprite;
        private static double simClock;

        static VisualOverhaulWildlifeCropsCapture()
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

        [MenuItem("DungeonStory/Verification/Capture Wildlife & Crops Showcase GIF")]
        public static void Run()
        {
            StartCapture(stillOnly: false);
        }

        [MenuItem("DungeonStory/Verification/Capture Arctic Fox In-Game Still")]
        public static void RunArcticFoxStill()
        {
            StartCapture(stillOnly: true);
        }

        private static void StartCapture(bool stillOnly)
        {
            EditorSceneManager.OpenScene(GridSandboxVerification.ScenePath);
            SessionState.SetBool(ActiveKey, true);
            SessionState.SetBool(ActiveKey + ".still", stillOnly);
            SessionState.SetFloat(ActiveKey + ".start", (float)EditorApplication.timeSinceStartup);
            host = null;
            world = null;
            phaseStage = 0;
            ticks = 0;
            frameIndex = 0;
            simClock = 0;
            failure = null;
            animals.Clear();
            EditorApplication.isPlaying = true;
        }

        private static void Update()
        {
            if (!SessionState.GetBool(ActiveKey, false)) return;
            try
            {
                Require(failure == null, failure);
                Require(EditorApplication.timeSinceStartup - SessionState.GetFloat(ActiveKey + ".start", 0) < 240,
                    "Wildlife & crops GIF capture timed out.");
                if (!EditorApplication.isPlaying || Time.frameCount == lastUnityFrame) return;
                lastUnityFrame = Time.frameCount;

                if (host == null)
                {
                    host = UnityEngine.Object.FindFirstObjectByType<GridWorldBehaviour>();
                    if (host == null || host.World == null) { host = null; return; }

                    string baseOut = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Artifacts", "QA", "Runs", "2026-12", "wildlife-crops-gif"));
                    overviewDir = Path.Combine(baseOut, "overview");
                    closeupDir = Path.Combine(baseOut, "closeup");
                    if (Directory.Exists(overviewDir)) Directory.Delete(overviewDir, true);
                    if (Directory.Exists(closeupDir)) Directory.Delete(closeupDir, true);
                    Directory.CreateDirectory(overviewDir);
                    Directory.CreateDirectory(closeupDir);

                    overRt = CreateTarget(OverviewW, OverviewH);
                    overTex = new Texture2D(OverviewW, OverviewH, TextureFormat.RGB24, false);
                    closeRt = CreateTarget(CloseupW, CloseupH);
                    closeTex = new Texture2D(CloseupW, CloseupH, TextureFormat.RGB24, false);

                    world = BuildShowcase(host);
                    SpawnWildAnimals();
                    phaseStage = 0;
                    ticks = 0;
                    frameIndex = 0;
                    simClock = 0;
                    return;
                }

                if (phaseStage == 0)
                {
                    world.Tick(StepSeconds, new EnvironmentStepInputs(24f, 92f));
                    simClock += StepSeconds;
                    UpdateWildAnimals((float)StepSeconds);
                    ticks++;
                    if (ticks >= WarmupTicks)
                    {
                        phaseStage = 1;
                        frameIndex = 0;
                    }
                    return;
                }

                if (phaseStage == 1)
                {
                    world.Tick(StepSeconds, new EnvironmentStepInputs(24f, 92f));
                    simClock += StepSeconds;
                    UpdateWildAnimals((float)StepSeconds);

                    string fn = $"frame_{frameIndex:D4}.png";
                    // Full overview (1:1 native 64px/cell): meadow + 5 animals + all 8 crops + greenhouse + cellar
                    RenderToTarget(overRt, overTex, Path.Combine(overviewDir, fn),
                        OverviewW, OverviewH, centerX: 17.0f, centerY: 6.1f, pixelScale: 1f);
                    // Close-up (1:1 native 64px/cell): open wild meadow + 5 grounded animals + resident + Potato/Berry beds
                    RenderToTarget(closeRt, closeTex, Path.Combine(closeupDir, fn),
                        CloseupW, CloseupH, centerX: 8.2f, centerY: 6.6f, pixelScale: 1f);

                    frameIndex++;
                    int targetFrames = SessionState.GetBool(ActiveKey + ".still", false) ? 2 : TotalFrames;
                    if (frameIndex >= targetFrames)
                    {
                        Debug.Log($"WILDLIFE_CROPS_GIF_FRAMES=PASS frames={frameIndex} overview={overviewDir} closeup={closeupDir}");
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

            void Carve(int xMin, int yMin, int xMax, int yMax, CellArea area = CellArea.Interior)
            {
                for (int y = yMin; y < yMax; y++)
                    for (int x = xMin; x < xMax; x++)
                        cells[y * W + x] = new CellData(TerrainKind.Ground, area);
            }

            // Greenhouse: x=24..33, y=6..10
            Carve(24, 6, 33, 10);
            // Underground Fungal Cellar: x=24..33, y=2..6
            Carve(24, 2, 33, 6);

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

            for (int x = 24; x < 33; x++)
            {
                SetEdge(x, 6, BoundaryAxis.Horizontal, BoundaryKind.Floor);
                SetEdge(x, 10, BoundaryAxis.Horizontal, BoundaryKind.Roof);
                SetEdge(x, 2, BoundaryAxis.Horizontal, BoundaryKind.Floor);
            }
            for (int y = 6; y < 10; y++)
            {
                SetEdge(24, y, BoundaryAxis.Vertical, y == 6 ? BoundaryKind.ClosedDoor : BoundaryKind.Wall);
                SetEdge(33, y, BoundaryAxis.Vertical, BoundaryKind.Wall);
            }
            for (int y = 2; y < 6; y++)
            {
                SetEdge(24, y, BoundaryAxis.Vertical, BoundaryKind.Wall);
                SetEdge(33, y, BoundaryAxis.Vertical, BoundaryKind.Wall);
            }

            Require(w.TryChangeBoundaries(edges.Select(e => new BoundaryEdit(e.Key, e.Value)).ToArray(), out _, out var bErr),
                "Boundaries failed: " + bErr);
            Require(w.TryAddTraversalLink(new TraversalLink("온실-지하실 계단", new CellCoord(31, 2), new CellCoord(31, 6), TraversalKind.Stairs, 420, openingWidth: 2), out var stErr),
                stErr.ToString());

            void Place(string id, string blueprint, int x, int y)
            {
                Require(w.Facilities.TryPlaceForSetup(id, blueprint, new CellCoord(x, y), 0, out var err),
                    $"Place {id} ({blueprint}) at ({x},{y}): {err}");
            }

            // 1. Left Wild Meadow (x=1..10, open grass for the 5 single-pose wild animals!)
            Place("야외 참나무", "decor:oak-tree", 1, GroundY);

            // 2. Middle Outdoor Farmyard (4 new outdoor crops!)
            Place("soil-bed-a", "soil-planter", 11, GroundY);   // Potato
            Place("soil-bed-b", "soil-planter", 14, GroundY);   // Berry Bush
            Place("soil-bed-c", "soil-planter", 17, GroundY);   // Cotton
            Place("soil-bed-d", "soil-planter", 20, GroundY);   // Hops Vine
            Place("야외 가로등", "decor:terrace-lamp", 23, GroundY);

            // 3. Covered Greenhouse (Medicinal Herb + Sun Grain)
            Place("온실 창문 1", "decor:window-infirmary", 25, GroundY + 1);
            Place("온실 창문 2", "decor:window-infirmary", 29, GroundY + 1);
            Place("irrig-bed-a", "irrigated-planter", 25, GroundY); // Medicinal Herb
            Place("irrig-bed-b", "irrigated-planter", 28, GroundY); // Sun Grain
            Place("온실 천장등 1", "decor:ceiling-lantern", 26, 9);
            Place("온실 천장등 2", "decor:ceiling-lantern", 29, 9);

            // 4. Underground Fungal Cellar (Glow-Spore + Cave Mushroom)
            Place("mush-bed-a", "mushroom-bed", 25, 2); // Glow-Spore
            Place("mush-bed-b", "mushroom-bed", 28, 2); // Cave Mushroom
            Place("지하실 등 1", "decor:ceiling-lantern", 26, 5);
            Place("지하실 등 2", "decor:ceiling-lantern", 29, 5);

            // 5. Residents walking around right beside wild animals & crops for direct scale/motion comparison
            var cast = new (string Name, int X, int Y, int Seed, string Species, string[] Gear)[]
            {
                ("숲 산책자",   6,  GroundY, 2101, "beastfolk", new[] { "equipment-item:clothing:underwear", "equipment-item:clothing:shirt", "equipment-item:clothing:trousers", "equipment-item:clothing:shoes" }),
                ("여우 청년",   8,  GroundY, 2108, "beastfolk", new[] { "equipment-item:clothing:underwear", "equipment-item:clothing:shirt", "equipment-item:clothing:trousers", "equipment-item:clothing:shoes" }),
                ("마당 농부",   15, GroundY, 2104, "human",     new[] { "equipment-item:clothing:underwear", "equipment-item:clothing:coat",  "equipment-item:clothing:trousers", "equipment-item:clothing:shoes" }),
                ("온실 관리인", 26, GroundY, 2102, "human",     new[] { "equipment-item:clothing:underwear", "equipment-item:clothing:shirt", "equipment-item:clothing:trousers", "equipment-item:clothing:shoes" }),
                ("버섯지기",   26, 2,       2103, "goblin",    new[] { "equipment-item:clothing:underwear", "equipment-item:clothing:coat",  "equipment-item:clothing:trousers", "equipment-item:clothing:shoes" }),
            };
            bool stillOnly = SessionState.GetBool(ActiveKey + ".still", false);
            foreach (var r in cast)
            {
                Require(w.Construction.Workforce.TryAdd(r.Name, new CellCoord(r.X, r.Y), 8,
                    origin: new CharacterOriginProfile(r.Seed, Array.Empty<InitialProficiency>(), r.Name, r.Species)),
                    "Add " + r.Name);
                Require(w.Residents.TryEnroll(r.Name), "Enroll " + r.Name);
                Require(w.TryGrantStartingEquipmentForSetup(r.Name, r.Gear), "Equip " + r.Name);
                w.Residents.TrySetWorkPriority(r.Name, ResidentWorkKinds.Cultivation, 0);
                w.Residents.TrySetWorkPriority(r.Name, ResidentWorkKinds.Hauling, 0);
                if (stillOnly) w.CharacterOrderCommands.TrySetDrafted(r.Name, true, out _);
            }

            behaviour.ReplaceWorld(w, behaviour.Coordinates);
            behaviour.SetSimulationSpeed(0);

            // Populate all 8 crop species across the beds via save-restore checkpoint!
            var save = GridWorldPersistence.CaptureForSceneReload(w);
            save.cultivation = new CultivationCheckpoint
            {
                plots = new[]
                {
                    // Outdoor Bed A: Potato (growing, ripening, ripe)
                    Plot("soil-bed-a", "slot-1", "potato", "growing",  35, 0.75, CultivationJob.None),
                    Plot("soil-bed-a", "slot-2", "potato", "ripening", 15, 0.75, CultivationJob.None),
                    Plot("soil-bed-a", "slot-3", "potato", null,       0,  0.80, CultivationJob.Harvest),
                    // Outdoor Bed B: Berry Bush (growing, ripening, ripe)
                    Plot("soil-bed-b", "slot-1", "berry-bush", "growing",  45, 0.75, CultivationJob.None),
                    Plot("soil-bed-b", "slot-2", "berry-bush", "ripening", 20, 0.75, CultivationJob.None),
                    Plot("soil-bed-b", "slot-3", "berry-bush", null,       0,  0.80, CultivationJob.Harvest),
                    // Outdoor Bed C: Cotton (growing, ripening, ripe)
                    Plot("soil-bed-c", "slot-1", "cotton", "growing",  50, 0.75, CultivationJob.None),
                    Plot("soil-bed-c", "slot-2", "cotton", "ripening", 20, 0.75, CultivationJob.None),
                    Plot("soil-bed-c", "slot-3", "cotton", null,       0,  0.80, CultivationJob.Harvest),
                    // Outdoor Bed D: Hops Vine (growing, ripening, ripe)
                    Plot("soil-bed-d", "slot-1", "hops", "growing",  50, 0.75, CultivationJob.None),
                    Plot("soil-bed-d", "slot-2", "hops", "ripening", 20, 0.75, CultivationJob.None),
                    Plot("soil-bed-d", "slot-3", "hops", null,       0,  0.80, CultivationJob.Harvest),
                    // Greenhouse Bed A: Medicinal Herb (growing, ripening, ripe)
                    Plot("irrig-bed-a", "slot-1", "medicinal-herb", "growing",  55, 0.75, CultivationJob.None),
                    Plot("irrig-bed-a", "slot-2", "medicinal-herb", "ripening", 20, 0.75, CultivationJob.None),
                    Plot("irrig-bed-a", "slot-3", "medicinal-herb", null,       0,  0.80, CultivationJob.Harvest),
                    // Greenhouse Bed B: Sun Grain (growing, ripening, ripe)
                    Plot("irrig-bed-b", "slot-1", "sun-grain", "growing",  50, 0.75, CultivationJob.None),
                    Plot("irrig-bed-b", "slot-2", "sun-grain", "ripening", 18, 0.75, CultivationJob.None),
                    Plot("irrig-bed-b", "slot-3", "sun-grain", null,       0,  0.80, CultivationJob.Harvest),
                    // Underground Cellar Bed A: Cave Glow-Spore (sprout, growing, ripe)
                    Plot("mush-bed-a", "slot-1", "glow-spore", "sprout",  25, 0.75, CultivationJob.None),
                    Plot("mush-bed-a", "slot-2", "glow-spore", "growing", 45, 0.75, CultivationJob.None),
                    Plot("mush-bed-a", "slot-3", "glow-spore", null,      0,  0.80, CultivationJob.Harvest),
                    // Underground Cellar Bed B: Cave Mushroom (sprout, growing, ripe)
                    Plot("mush-bed-b", "slot-1", "cave-mushroom", "sprout",  25, 0.75, CultivationJob.None),
                    Plot("mush-bed-b", "slot-2", "cave-mushroom", "growing", 45, 0.75, CultivationJob.None),
                    Plot("mush-bed-b", "slot-3", "cave-mushroom", null,      0,  0.80, CultivationJob.Harvest),
                }
            };

            save.calendar = new CalendarCheckpoint
            {
                enabled = true,
                elapsedSeconds = 0,
                secondsPerDay = 600,
                startHour = 11,
                dailyTemperatureSwing = 2,
                nightLight = 18,
                dayLight = 94,
                seasons = new[]
                {
                    new SavedCalendarSeason { id = "spring", name = "봄", days = 30, temperature = 22, daylightHours = 15 }
                }
            };
            save.weather = new SavedWeatherProfile { enabled = false };

            Require(GridWorldPersistence.TryRestoreForSceneReload(save, w, out var restored, out var err),
                "Failed to restore showcase: " + err);
            behaviour.ReplaceWorld(restored, behaviour.Coordinates);
            behaviour.SetSimulationSpeed(0);
            return restored;
        }

        private static void SpawnWildAnimals()
        {
            if (wildlifeContainer != null) UnityEngine.Object.DestroyImmediate(wildlifeContainer);
            wildlifeContainer = new GameObject("WildAnimalsShowcase");
            animals.Clear();

            CreateContactShadowSprite();

            // Place all 5 single-pose wild animals cleanly on the open left meadow grass (x=1.6..10.6)
            // grounded flush on the exact walk surface (-floorWalkDepthPixels / 64 = -0.25 cells)!
            // Ensure arctic-fox.png is imported with matching 64 PPU Point BottomCenter settings
            const string arcticPath = "Assets/Art/Animals/arctic-fox.png";
            if (File.Exists(Path.GetFullPath(arcticPath)))
            {
                AssetDatabase.ImportAsset(arcticPath, ImportAssetOptions.ForceSynchronousImport);
                if (AssetImporter.GetAtPath(arcticPath) is TextureImporter aimp)
                {
                    aimp.textureType = TextureImporterType.Sprite;
                    aimp.spriteImportMode = SpriteImportMode.Single;
                    aimp.spritePixelsPerUnit = 64;
                    aimp.filterMode = FilterMode.Point;
                    aimp.mipmapEnabled = false;
                    aimp.textureCompression = TextureImporterCompression.Uncompressed;
                    aimp.npotScale = TextureImporterNPOTScale.None;
                    var texSettings = new TextureImporterSettings();
                    aimp.ReadTextureSettings(texSettings);
                    texSettings.spriteAlignment = (int)SpriteAlignment.BottomCenter;
                    texSettings.spritePivot = new Vector2(0.5f, 0f);
                    aimp.SetTextureSettings(texSettings);
                    aimp.SaveAndReimport();
                }
            }

            var specs = new (string name, string file, float startX, float minX, float maxX, float speed, float dir,
                float hopH, float tiltDeg, float stride, float shW, float shH, float pauseAfter)[]
            {
                ("ForestDeer", "forest-deer.png",  2.4f,  1.6f,  4.2f, 0.72f,  1f, 0.085f, 3.2f, 0.78f, 1.18f, 0.18f, 2.2f),
                ("WildRabbit", "wild-rabbit.png",  4.2f,  3.3f,  5.5f, 1.25f,  1f, 0.190f, 6.8f, 0.44f, 0.48f, 0.11f, 1.3f),
                ("ArcticFox",  "arctic-fox.png",   7.0f,  6.5f,  7.6f, 0.00f, -1f, 0.100f, 4.0f, 0.55f, 0.62f, 0.12f, 9.9f),
                ("WildFox",    "wild-fox.png",     9.3f,  8.6f, 10.3f, 1.12f, -1f, 0.120f, 4.8f, 0.60f, 0.96f, 0.15f, 1.8f),
                ("WildBoar",   "wild-boar.png",   10.6f,  9.5f, 11.4f, 0.90f,  1f, 0.100f, 5.2f, 0.56f, 1.16f, 0.17f, 2.3f),
                ("TimberWolf", "timber-wolf.png", 11.8f, 10.6f, 12.6f, 1.12f, -1f, 0.095f, 4.0f, 0.68f, 1.24f, 0.16f, 1.6f),
            };

            float cellW = host.Coordinates.CellToWorld.MultiplyVector(Vector3.right).magnitude;
            float cellH = host.Coordinates.CellToWorld.MultiplyVector(Vector3.up).magnitude;
            float walkDepthPx = 16f;
            var siteArtObj = AssetDatabase.LoadMainAssetAtPath("Assets/Scripts/World/Presentation/Resources/DungeonSiteArt.asset");
            if (siteArtObj != null)
            {
                using var so = new SerializedObject(siteArtObj);
                var prop = so.FindProperty("floorWalkDepthPixels");
                if (prop != null)
                    walkDepthPx = prop.propertyType == SerializedPropertyType.Integer ? prop.intValue : prop.floatValue;
            }
            // Exact resident walking surface offset: -floorWalkDepthPixels / 64 * (cellW / cellH)
            float walkOff = -(walkDepthPx / 64f) * (cellW / cellH);

            for (int i = 0; i < specs.Length; i++)
            {
                var sp = specs[i];
                string path = "Assets/Art/Animals/" + sp.file;
                var sprite = AssetDatabase.LoadAssetAtPath<Sprite>(path);
                Require(sprite != null, "Missing wild animal sprite: " + path);

                var root = new GameObject(sp.name);
                root.transform.SetParent(wildlifeContainer.transform, false);

                var shGo = new GameObject("Shadow");
                shGo.transform.SetParent(root.transform, false);
                var shSr = shGo.AddComponent<SpriteRenderer>();
                shSr.sprite = shadowSprite;
                shSr.color = new Color(0.05f, 0.04f, 0.06f, 0.34f);
                shSr.sortingOrder = 18;

                var bodyGo = new GameObject("Body");
                bodyGo.transform.SetParent(root.transform, false);
                var bodySr = bodyGo.AddComponent<SpriteRenderer>();
                bodySr.sprite = sprite;
                bodySr.sortingOrder = 22 + i;

                var actor = new WildAnimalActor
                {
                    Name = sp.name,
                    Root = root,
                    Body = bodySr,
                    Shadow = shSr,
                    X = sp.startX,
                    MinX = sp.minX,
                    MaxX = sp.maxX,
                    Speed = sp.speed,
                    Dir = sp.dir,
                    PauseTimer = 0f,
                    NextPauseAt = sp.pauseAfter,
                    WalkTimer = 0f,
                    HopHeight = sp.hopH,
                    TiltDeg = sp.tiltDeg,
                    Stride = sp.stride,
                    Phase = i * 0.43f,
                    Blend = 1f,
                    Seed = i * 1.37f,
                    ShadowBaseW = sp.shW * cellW,
                    ShadowBaseH = sp.shH * cellH,
                    BaseYOffset = walkOff,
                };
                animals.Add(actor);
            }

            UpdateWildAnimals(0f);
        }

        private static void UpdateWildAnimals(float dt)
        {
            float cellW = host.Coordinates.CellToWorld.MultiplyVector(Vector3.right).magnitude;
            float cellH = host.Coordinates.CellToWorld.MultiplyVector(Vector3.up).magnitude;
            Vector3 normal = host.Coordinates.Normal;

            for (int i = 0; i < animals.Count; i++)
            {
                var a = animals[i];
                bool moving = false;

                if (dt > 0f)
                {
                    if (a.PauseTimer > 0f)
                    {
                        a.PauseTimer -= dt;
                        if (a.PauseTimer <= 0f)
                        {
                            a.Dir = -a.Dir;
                            a.WalkTimer = 0f;
                        }
                    }
                    else
                    {
                        moving = true;
                        float step = a.Speed * dt;
                        a.X += a.Dir * step;
                        a.WalkTimer += dt;

                        if (a.X <= a.MinX)
                        {
                            a.X = a.MinX;
                            a.PauseTimer = 0.75f;
                        }
                        else if (a.X >= a.MaxX)
                        {
                            a.X = a.MaxX;
                            a.PauseTimer = 0.75f;
                        }
                        else if (a.WalkTimer >= a.NextPauseAt)
                        {
                            a.PauseTimer = 0.85f;
                            a.WalkTimer = 0f;
                        }

                        a.Phase = Mathf.Repeat(a.Phase + step / a.Stride, 2f);
                    }

                    a.Blend = Mathf.MoveTowards(a.Blend, moving ? 1f : 0f, dt * 10f);
                    if (!moving && a.Blend <= 0.001f) a.Phase = 0f;
                }
                else
                {
                    moving = true;
                }

                // Exact same procedural single-pose bounce/tilt/squash-stretch/breath as CharacterWalkBounce!
                float hopCells = 0f;
                float tiltDeg = 0f;
                float scaleX = 1f;
                float scaleY = 1f;
                float shadowFactor = 1f;

                if (a.Blend > 0.001f)
                {
                    float s = Mathf.Sin(Mathf.PI * a.Phase);
                    float hopCurve = Mathf.Pow(Mathf.Abs(s), 0.72f);
                    hopCells = a.HopHeight * hopCurve * a.Blend;
                    tiltDeg = s * a.TiltDeg * a.Blend;
                    float stretch = (hopCurve - 0.36f) * 0.065f * a.Blend;
                    scaleY = 1f + stretch;
                    scaleX = 1f - stretch * 0.62f;
                    shadowFactor = 1f - 0.24f * hopCurve * a.Blend;
                }
                else
                {
                    float breath = Mathf.Sin((float)simClock * 2.35f + a.Seed) * 0.016f;
                    scaleY = 1f + breath;
                    scaleX = 1f - breath * 0.45f;
                }

                // Pixel-snap ground position slightly forward of crops/grass (depth plane matching residents!)
                float depthOffset = 0.26f + i * 0.012f;
                Vector3 groundPos = host.Coordinates.CellToWorld.MultiplyPoint3x4(new Vector3(a.X, GroundY + a.BaseYOffset, 0f))
                    - normal * depthOffset;

                a.Root.transform.position = groundPos;

                // Contact shadow stays flat on ground
                a.Shadow.transform.localPosition = normal * 0.004f;
                a.Shadow.transform.localScale = new Vector3(a.ShadowBaseW * shadowFactor, a.ShadowBaseH * shadowFactor, 1f);

                // Body hops, tilts, squashes, and flips cleanly horizontally (sprites face right by default)
                a.Body.flipX = a.Dir < 0f;
                a.Body.transform.localPosition = new Vector3(0f, hopCells * cellH, 0f);
                a.Body.transform.localRotation = Quaternion.Euler(0f, 0f, tiltDeg);
                a.Body.transform.localScale = new Vector3(cellW * scaleX, cellH * scaleY, 1f);
            }
        }

        private static void CreateContactShadowSprite()
        {
            const int w = 32, h = 12;
            shadowTex = new Texture2D(w, h, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point };
            var px = new Color[w * h];
            for (int y = 0; y < h; y++)
            {
                float ny = ((y + 0.5f) / h - 0.5f) * 2f;
                for (int x = 0; x < w; x++)
                {
                    float nx = ((x + 0.5f) / w - 0.5f) * 2f;
                    float r2 = nx * nx + ny * ny;
                    float a = r2 < 1f ? Mathf.Clamp01(1f - r2) : 0f;
                    px[y * w + x] = new Color(1f, 1f, 1f, a > 0.35f ? 0.9f : a > 0.1f ? 0.45f : 0f);
                }
            }
            shadowTex.SetPixels(px);
            shadowTex.Apply();
            shadowSprite = Sprite.Create(shadowTex, new Rect(0, 0, w, h), new Vector2(0.5f, 0.5f), w);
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
            if (wildlifeContainer != null) { UnityEngine.Object.DestroyImmediate(wildlifeContainer); wildlifeContainer = null; }
            if (shadowSprite != null) { UnityEngine.Object.DestroyImmediate(shadowSprite); shadowSprite = null; }
            if (shadowTex != null) { UnityEngine.Object.DestroyImmediate(shadowTex); shadowTex = null; }
            if (overRt != null) { overRt.Release(); UnityEngine.Object.DestroyImmediate(overRt); overRt = null; }
            if (overTex != null) { UnityEngine.Object.DestroyImmediate(overTex); overTex = null; }
            if (closeRt != null) { closeRt.Release(); UnityEngine.Object.DestroyImmediate(closeRt); closeRt = null; }
            if (closeTex != null) { UnityEngine.Object.DestroyImmediate(closeTex); closeTex = null; }
            if (error == null) Debug.Log("WILDLIFE_CROPS_CAPTURE=PASS");
            else Debug.LogError("WILDLIFE_CROPS_CAPTURE=FAIL " + error);
            EditorApplication.Exit(error == null ? 0 : 1);
        }
    }
}
