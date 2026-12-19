using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DungeonStory.World.Calendar;
using DungeonStory.World.Content;
using DungeonStory.World.Cultivation;
using DungeonStory.World.Environment;
using DungeonStory.World.Liquids;
using DungeonStory.World.Navigation;
using DungeonStory.World.Persistence;
using DungeonStory.World.Presentation;
using DungeonStory.World.Residents;
using DungeonStory.World.ResourceSites;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;

namespace DungeonStory.World.Editor
{
    [InitializeOnLoad]
    public static class VisualOverhaulAntFarmCapture
    {
        private const string ActiveKey = "DungeonStory.VisualOverhaulAntFarm";
        private const string LiveKey = "DungeonStory.VisualOverhaulAntFarm.Live";
        private const int Ox = 14, MapW = 68, MapH = 36, SurfaceY = 17;
        private const double StepSeconds = 0.05;
        private const int LiveFrameCount = 300; // 15.0s at 20fps
        private static readonly EnvironmentStepInputs Air = new(20, 70);

        private static GridWorldBehaviour host;
        private static GridWorld world;
        private static string outputDir, onsenFramesDir, fullFramesDir, outdoorFramesDir, failure;
        private static int stage, ticks, liveFrame, outdoorFrame, lastUnityFrame;
        private static RenderTexture onsenRt, fullRt, outdoorRt;
        private static Texture2D onsenTex, fullTex, outdoorTex;
        private static readonly Dictionary<string, CellCoord> liveStartCells = new();
        private static readonly HashSet<string> liveMovedActors = new();

        static VisualOverhaulAntFarmCapture()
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

        [MenuItem("DungeonStory/Verification/Capture Organic Ant-Farm Dungeon")]
        public static void Run()
        {
            EditorSceneManager.OpenScene(GridSandboxVerification.ScenePath);
            SessionState.SetBool(ActiveKey, true);
            SessionState.SetBool(LiveKey, false);
            SessionState.SetFloat(ActiveKey + ".start", (float)EditorApplication.timeSinceStartup);
            stage = 0;
            host = null;
            failure = null;
            EditorApplication.isPlaying = true;
        }

        [MenuItem("DungeonStory/Verification/Capture Organic Ant-Farm Live GIF")]
        public static void RunLiveGif()
        {
            EditorSceneManager.OpenScene(GridSandboxVerification.ScenePath);
            SessionState.SetBool(ActiveKey, true);
            SessionState.SetBool(LiveKey, true);
            SessionState.SetFloat(ActiveKey + ".start", (float)EditorApplication.timeSinceStartup);
            stage = 0;
            liveFrame = 0;
            host = null;
            failure = null;
            EditorApplication.isPlaying = true;
        }

        private static void Update()
        {
            if (!SessionState.GetBool(ActiveKey, false)) return;
            try
            {
                Require(failure == null, failure);
                Require(EditorApplication.timeSinceStartup - SessionState.GetFloat(ActiveKey + ".start", 0) < 300,
                    "Ant-farm dungeon capture timed out.");
                if (!EditorApplication.isPlaying || Time.frameCount == lastUnityFrame) return;
                lastUnityFrame = Time.frameCount;

                bool liveMode = SessionState.GetBool(LiveKey, false);
                if (host == null)
                {
                    host = UnityEngine.Object.FindFirstObjectByType<GridWorldBehaviour>();
                    if (host == null || host.World == null) { host = null; return; }
                    outputDir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Artifacts", "QA", "Runs", "2026-12", "visual-overhaul-antfarm"));
                    Directory.CreateDirectory(outputDir);
                    if (liveMode)
                    {
                        onsenFramesDir = Path.Combine(outputDir, "frames_onsen");
                        fullFramesDir = Path.Combine(outputDir, "frames_stronghold");
                        if (Directory.Exists(onsenFramesDir)) Directory.Delete(onsenFramesDir, true);
                        if (Directory.Exists(fullFramesDir)) Directory.Delete(fullFramesDir, true);
                        Directory.CreateDirectory(onsenFramesDir);
                        Directory.CreateDirectory(fullFramesDir);
                        onsenRt = CreateTarget(1280, 544);
                        onsenTex = new Texture2D(1280, 544, TextureFormat.RGB24, false);
                        fullRt = CreateTarget(1920, 1088);
                        fullTex = new Texture2D(1920, 1088, TextureFormat.RGB24, false);
                    }
                    stage = 0;
                }

                if (stage == 0)
                {
                    BuildAndBind(liveMode);
                    ticks = 0;
                    liveFrame = 0;
                    stage = 1;
                    return;
                }
                if (stage == 1)
                {
                    world.Tick(StepSeconds, Air);
                    ticks++;
                    if (!liveMode)
                    {
                        if (ticks >= 20)
                        {
                            Debug.Log($"POOL_DIAG depth={world.Liquids.DepthAt(new CellCoord(5 + Ox, 5)):F3} units={world.Liquids.UnitsAt(new CellCoord(5 + Ox, 5))} cap={world.Liquids.CapacityPerCell}");
                            // Pixel-perfect 1x (64px/cell) full overview & underground, and exact 2x (128px/cell) closeups!
                            RenderPixelPerfectCamera(Path.Combine(outputDir, "antfarm_stronghold_overview.png"),
                                4224, 2240, centerX: 33.5f, centerY: 17.5f, pixelScale: 1f);
                            RenderPixelPerfectCamera(Path.Combine(outputDir, "antfarm_underground_closeup.png"),
                                3840, 1216, centerX: 33.0f, centerY: 9.0f, pixelScale: 1f);
                            RenderPixelPerfectCamera(Path.Combine(outputDir, "stronghold_greenhouse_closeup.png"),
                                2176, 960, centerX: 18.0f + Ox, centerY: 30.5f, pixelScale: 2f);
                            RenderPixelPerfectCamera(Path.Combine(outputDir, "stronghold_west_farm_closeup.png"),
                                2560, 960, centerX: 11.0f, centerY: 18.5f, pixelScale: 2f);
                            RenderPixelPerfectCamera(Path.Combine(outputDir, "stronghold_mushroom_cavern_closeup.png"),
                                2176, 960, centerX: 8.5f, centerY: 8.5f, pixelScale: 2f);
                            // Also capture 40 crisp 1x frames of living outdoor nature (butterflies, petals, birds, clouds, swaying trees)
                            outdoorFramesDir = Path.Combine(outputDir, "frames_outdoor");
                            if (Directory.Exists(outdoorFramesDir)) Directory.Delete(outdoorFramesDir, true);
                            Directory.CreateDirectory(outdoorFramesDir);
                            outdoorRt = CreateTarget(1440, 896);
                            outdoorTex = new Texture2D(1440, 896, TextureFormat.RGB24, false);
                            outdoorFrame = 0;
                            stage = 2;
                            return;
                        }
                    }
                    else if (ticks >= 12)
                    {
                        if (liveFrame == 0)
                        {
                            liveStartCells.Clear();
                            liveMovedActors.Clear();
                            foreach (var w in world.Construction.Workforce.WorkerSnapshots)
                                liveStartCells[w.Id] = w.Cell;
                        }
                        else
                        {
                            foreach (var w in world.Construction.Workforce.WorkerSnapshots)
                                if (liveStartCells.TryGetValue(w.Id, out var c0) && c0 != w.Cell)
                                    liveMovedActors.Add(w.Id);
                        }
                        RenderToReusableTarget(onsenRt, onsenTex, Path.Combine(onsenFramesDir, $"{liveFrame:D4}.png"),
                            1280, 544, centerX: 10.5f, centerY: 7.75f, pixelScale: 1f);
                        RenderToReusableTarget(fullRt, fullTex, Path.Combine(fullFramesDir, $"{liveFrame:D4}.png"),
                            1920, 1088, centerX: 21.0f, centerY: 13.5f, pixelScale: 1f);
                        liveFrame++;
                        if (liveFrame >= LiveFrameCount)
                        {
                            Debug.Log($"ANTFARM_LIVE_GIF=PASS frames={liveFrame} moved={liveMovedActors.Count}/{liveStartCells.Count}");
                            Finish(null);
                        }
                    }
                }
                else if (stage == 2)
                {
                    world.Tick(0.10, Air);
                    RenderToReusableTarget(outdoorRt, outdoorTex, Path.Combine(outdoorFramesDir, $"{outdoorFrame:D4}.png"),
                        1440, 896, centerX: 11.25f, centerY: 22.0f, pixelScale: 1f);
                    outdoorFrame++;
                    if (outdoorFrame >= 40)
                    {
                        Debug.Log($"OUTDOOR_LIVE_FRAMES=PASS frames={outdoorFrame}");
                        Finish(null);
                    }
                }
            }
            catch (Exception ex)
            {
                Finish(ex.ToString());
            }
        }

        internal static GridWorld BuildBaseWorldForSeasons(GridWorldBehaviour targetHost)
        {
            host = targetHost;
            BuildAndBind(liveMode: false);
            return world;
        }

        private static void BuildAndBind(bool liveMode = false)
        {
            var catalog = AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>("Assets/Settings/World/Demo/DemoCatalog.asset");
            Require(catalog != null, "Missing DemoCatalog.asset");

            // =========================================================================
            // ORGANIC ANT-FARM DUNGEON LAYOUT (SurfaceY = 17, MapW = 54, MapH = 35)
            // Above-ground stepped castle sits centered at x=8..44;
            // Underground burrows zig-zag organically from x=2 to x=51 with thick natural
            // bedrock pillars, narrow 3-cell lantern-lit tunnels, split-level offsets,
            // and narrow vertical stair shafts piercing earth strata!
            // =========================================================================
            const int f1Y = 17;
            const int f2LeftY = 21, f3LeftY = 25, roofLeftY = 29;
            const int f2RightY = 22, f3RightY = 26, roofRightY = 30;

            var cells = new CellData[MapW * MapH];
            for (int y = 0; y < MapH; y++)
            for (int x = 0; x < MapW; x++)
            {
                bool below = y < SurfaceY;
                cells[y * MapW + x] = new CellData(TerrainKind.Ground,
                    below ? CellArea.Blocked : CellArea.Exterior,
                    isNaturalTerrain: below);
            }

            void CarveAbs(int xMin, int yMin, int xMax, int yMax, CellArea area = CellArea.Interior)
            {
                for (int y = yMin; y < yMax; y++)
                for (int x = xMin; x < xMax; x++)
                    cells[y * MapW + x] = new CellData(TerrainKind.Ground, area);
            }
            void Carve(int xMin, int yMin, int xMax, int yMax, CellArea area = CellArea.Interior)
                => CarveAbs(xMin + Ox, yMin, xMax + Ox, yMax, area);

            // --- ABOVE-GROUND STEPPED CASTLE (x=8..44 + Ox) + 4F GRAND SUNLIT GREENHOUSE (x=11..25 + Ox) ---
            Carve(8, f1Y, 26, f3LeftY);            // 1F Tavern/Kitchen (17..21) + 2F Bedroom (21..25)
            Carve(26, f1Y, 44, f3RightY);          // 1F Killzone (17..22) + 2F Bath/Shower (22..26)
            Carve(10, f3LeftY, 26, roofLeftY);     // 3F Recovery Ward (10..26, 25..29)
            Carve(11, roofLeftY, 25, 33);          // 4F Rooftop Grand Greenhouse (14 cells wide, 3 irrigated beds!)
            Carve(26, f3RightY, 38, roofRightY);   // 3F Clinic Tower (26..38, 26..30); 38..44 @ y=26 is Sky Terrace!

            // --- ORGANIC ANT-FARM UNDERGROUND BURROWS ---
            // B1-Left Protruding Forge Burrow: x=4..14, y=13..17 (4h, pokes 4 cells past castle left wall!)
            Carve(4, 13, 14, 17);
            // Narrow 3h carved rock tunnel Forge -> Study: x=14..17, y=13..16 (1 cell bedrock ceiling above!)
            Carve(14, 13, 17, 16);
            // B1-Center Study (dropped 1 cell lower!): x=17..27, y=12..16 (4h, 1 cell earth stratum above!)
            Carve(17, 12, 27, 16);
            // Narrow vertical stair shaft from 1F Tavern (23..25, y=17) down through y=16 rock into Study!
            Carve(23, 16, 25, 17);
            // Narrow 3h carved rock tunnel Study -> Prison Gallery: x=27..30, y=12..15 (2 cells rock above!)
            Carve(27, 12, 30, 15);
            // B1-East Grand Exhibition Prison Gallery (pokes far right under east oak roots!): x=30..50, y=13..17 (4h)
            Carve(30, 13, 50, 17);

            // B2-West GRAND VAULTED HOT SPRING GROTTO: x=1..20, y=6..12 (19w x 6h dome!)
            // Stepped 2-cell-deep hot spring basin: shallow entry steps at x=4 & x=13 (y=5), DEEP 86px soaking basin x=5..13 (y=4..6)!
            Carve(1, 6, 20, 12);
            Carve(4, 5, 14, 6);
            Carve(5, 4, 13, 5);
            // Narrow 3h cave tunnel Hot Spring -> Sanctum: x=20..22, y=6..9
            Carve(20, 6, 22, 9);
            // B2-Center Dungeon Core Sanctum: x=22..32, y=6..11 (10w x 5h, stays cleanly left of B3 Fishbowl x=32..48@y=2..7!)
            Carve(22, 6, 32, 11);
            // Narrow vertical stair shaft Study (y=12) -> Sanctum (y=6) through y=11 rock stratum
            Carve(22, 11, 24, 12);
            // B2-Far-West SUBTERRANEAN MUSHROOM CULTIVATION CAVERN (under the West Wheat Farm, fed by hot spring humidity!):
            CarveAbs(2, 6, 13, 11);                // 11w x 5h humid cave mushroom cellar (3 mushroom-bed racks = 9 slots!)
            CarveAbs(13, 6, 15, 9);                // 2-cell damp cave tunnel -> B2 Hot Spring Grotto (15..34)!
            // B2-East VIP Exhibition Prison (offset 1 cell higher than Sanctum & separated by thick bedrock x=31..36!): x=36..48, y=7..12 (5h)
            Carve(36, 7, 48, 12);
            // Narrow vertical stair shaft B1 Prison (y=13) -> B2 VIP Prison (y=7) through y=12 rock stratum
            Carve(46, 12, 48, 13);

            // B3-Lower-Left Secret Captive Dining Theater (tucked cleanly right of the 10-cell Hot Spring pool!): x=14..29, y=1..6 (5h)
            Carve(14, 1, 29, 6);
            // 3-cell narrow dark rock tunnel connecting B3 Theater -> B3 Fishbowl Panopticon! (x=29..32, y=1..4, 3h!)
            Carve(29, 1, 32, 4);
            // B3-Lower-Right Deepest Abyssal Corruption Chamber (pokes far right to x=51 & 1 cell higher y=2..7!): x=32..48, y=2..7 (5h)
            Carve(32, 2, 48, 7);

            var waterVolumes = new List<LiquidCellVolume>();
            for (int x = 5; x <= 12; x++)
                waterVolumes.Add(new LiquidCellVolume(new CellCoord(x + Ox, 4), "water", 100));
            for (int x = 4; x <= 13; x++)
                waterVolumes.Add(new LiquidCellVolume(new CellCoord(x + Ox, 5), "water", 92));

            world = catalog.CreateWorld(
                MapW, MapH,
                new CellData(TerrainKind.Ground, CellArea.Exterior),
                null,
                Array.Empty<BuilderProfileSO>(),
                cells,
                new NaturalEnvironmentSetup(
                    new LiquidDefinition("water", 100, 50, 0.1),
                    waterVolumes,
                    Array.Empty<ResourceSiteDefinition>(),
                    Array.Empty<ResourceSitePlacement>()));

            var edges = new Dictionary<BoundaryCoord, CellBoundary>();
            void SetEdgeAbs(int x, int y, BoundaryAxis axis, BoundaryKind kind)
            {
                bool isDoor = kind == BoundaryKind.ClosedDoor || kind == BoundaryKind.OpenDoor;
                edges[new BoundaryCoord(x, y, axis)] = new CellBoundary(kind, connectsServices: isDoor);
            }
            void SetEdge(int x, int y, BoundaryAxis axis, BoundaryKind kind) => SetEdgeAbs(x + Ox, y, axis, kind);

            // Helper: auto-outline any carved underground room/tunnel with clean floors, ceilings (under rock), and walls!
            // Keep natural rock boundaries around carved rooms crisp with structural floor slabs on walkable bottoms & ceilings.
            bool IsInterior(int x, int y) => x >= 0 && x < MapW && y >= 0 && y < MapH && cells[y * MapW + x].Area == CellArea.Interior;

            // 1. Auto-seal ALL underground interior vs natural-rock boundaries!
            for (int y = 0; y < SurfaceY; y++)
            for (int x = 0; x < MapW; x++)
            {
                if (!IsInterior(x, y)) continue;
                // Bottom floor slab whenever cell below is natural rock
                if (!IsInterior(x, y - 1))
                    SetEdgeAbs(x, y, BoundaryAxis.Horizontal, BoundaryKind.Floor);
                // Top ceiling slab whenever cell above is natural rock (or surface)
                if (y + 1 < SurfaceY && !IsInterior(x, y + 1))
                    SetEdgeAbs(x, y + 1, BoundaryAxis.Horizontal, BoundaryKind.Floor);
                // Left/Right walls whenever neighbour is natural rock
                if (!IsInterior(x - 1, y))
                    SetEdgeAbs(x, y, BoundaryAxis.Vertical, BoundaryKind.Wall);
                if (!IsInterior(x + 1, y))
                    SetEdgeAbs(x + 1, y, BoundaryAxis.Vertical, BoundaryKind.Wall);
            }

            // 2. Surface & Above-Ground Castle Floors, Roofs, and Walls
            // Solid floor slab at y=17 only across the castle footprint (x=8..44 + Ox) + forge/prison ceilings that touch surface!
            for (int x = 4; x < 50; x++)
            {
                if (IsInterior(x + Ox, 16) || (x >= 8 && x < 44))
                    SetEdge(x, f1Y, BoundaryAxis.Horizontal, BoundaryKind.Floor);
            }
            // Left 2F/3F floors, 4F Rooftop Grand Greenhouse (11..25 @ y=29..33), & pitched roofs
            for (int x = 8; x < 26; x++)
            {
                SetEdge(x, f2LeftY, BoundaryAxis.Horizontal, BoundaryKind.Floor);
                SetEdge(x, f3LeftY, BoundaryAxis.Horizontal, x < 10 ? BoundaryKind.Roof : BoundaryKind.Floor);
                if (x >= 10)
                    SetEdge(x, roofLeftY, BoundaryAxis.Horizontal, (x >= 11 && x < 25) ? BoundaryKind.Floor : BoundaryKind.Roof);
                if (x >= 11 && x < 25)
                    SetEdge(x, 33, BoundaryAxis.Horizontal, BoundaryKind.Roof);
            }
            // Right 2F/3F floors + Sky Terrace deck (38..44 @ y=26) + Clinic pitched roof (26..38 @ y=30)
            for (int x = 26; x < 44; x++)
            {
                SetEdge(x, f2RightY, BoundaryAxis.Horizontal, BoundaryKind.Floor);
                SetEdge(x, f3RightY, BoundaryAxis.Horizontal, BoundaryKind.Floor);
                if (x < 38) SetEdge(x, roofRightY, BoundaryAxis.Horizontal, BoundaryKind.Roof);
            }
            // Outer castle walls above ground
            for (int y = f1Y; y < f3LeftY; y++)
                SetEdge(8, y, BoundaryAxis.Vertical, y == f1Y ? BoundaryKind.ClosedDoor : BoundaryKind.Wall);
            for (int y = f3LeftY; y < roofLeftY; y++)
                SetEdge(10, y, BoundaryAxis.Vertical, BoundaryKind.Wall);
            for (int y = roofLeftY; y < 33; y++)
            {
                SetEdge(11, y, BoundaryAxis.Vertical, BoundaryKind.Wall);
                SetEdge(25, y, BoundaryAxis.Vertical, BoundaryKind.Wall);
            }
            for (int y = f1Y; y < f3RightY; y++)
                SetEdge(44, y, BoundaryAxis.Vertical, y == f1Y ? BoundaryKind.ClosedDoor : BoundaryKind.Wall);
            for (int y = f3RightY; y < roofRightY; y++)
                SetEdge(38, y, BoundaryAxis.Vertical, y == f3RightY ? BoundaryKind.ClosedDoor : BoundaryKind.Wall);

            // Central above-ground spine wall at x=26 (split-level doors at 2F y=22 and 3F y=26!)
            for (int y = f1Y; y < f2LeftY; y++)
                SetEdge(26, y, BoundaryAxis.Vertical, y == f1Y ? BoundaryKind.ClosedDoor : BoundaryKind.Wall);
            SetEdge(26, f2LeftY, BoundaryAxis.Vertical, BoundaryKind.Wall);
            SetEdge(26, f2RightY, BoundaryAxis.Vertical, BoundaryKind.ClosedDoor);
            SetEdge(26, f2RightY + 1, BoundaryAxis.Vertical, BoundaryKind.Wall);
            SetEdge(26, f2RightY + 2, BoundaryAxis.Vertical, BoundaryKind.Wall);
            SetEdge(26, f3LeftY, BoundaryAxis.Vertical, BoundaryKind.Wall);
            SetEdge(26, f3RightY, BoundaryAxis.Vertical, BoundaryKind.ClosedDoor);
            SetEdge(26, f3RightY + 1, BoundaryAxis.Vertical, BoundaryKind.Wall);
            SetEdge(26, f3RightY + 2, BoundaryAxis.Vertical, BoundaryKind.Wall);
            SetEdge(26, f3RightY + 3, BoundaryAxis.Vertical, BoundaryKind.Wall);

            // 3. Underground Interior Tunnel Doors & Inter-Floor Floors
            // Forge <-> Tunnel (x=14, y=13..16)
            SetEdge(14, 13, BoundaryAxis.Vertical, BoundaryKind.ClosedDoor);
            SetEdge(14, 14, BoundaryAxis.Vertical, BoundaryKind.Wall);
            SetEdge(14, 15, BoundaryAxis.Vertical, BoundaryKind.Wall);
            // Tunnel (y=13) <-> Study (y=12) split-level door at x=17! (retaining wall @ 12, door @ 13, wall @ 14..15)
            SetEdge(17, 12, BoundaryAxis.Vertical, BoundaryKind.Wall);
            SetEdge(17, 13, BoundaryAxis.Vertical, BoundaryKind.ClosedDoor);
            SetEdge(17, 14, BoundaryAxis.Vertical, BoundaryKind.Wall);
            SetEdge(17, 15, BoundaryAxis.Vertical, BoundaryKind.Wall);
            // Study (y=12) <-> Tunnel (y=12) door at x=27
            SetEdge(27, 12, BoundaryAxis.Vertical, BoundaryKind.ClosedDoor);
            SetEdge(27, 13, BoundaryAxis.Vertical, BoundaryKind.Wall);
            SetEdge(27, 14, BoundaryAxis.Vertical, BoundaryKind.Wall);
            // Tunnel (y=12) <-> B1 Prison Gallery (y=13) split-level door at x=30! (retaining wall @ 12, door @ 13, wall @ 14)
            SetEdge(30, 12, BoundaryAxis.Vertical, BoundaryKind.Wall);
            SetEdge(30, 13, BoundaryAxis.Vertical, BoundaryKind.ClosedDoor);
            SetEdge(30, 14, BoundaryAxis.Vertical, BoundaryKind.Wall);

            // Waterproof retaining wall separating the Hot Spring right shelf (13,5) from B3 Dining Theater (14,5)!
            SetEdge(14, 5, BoundaryAxis.Vertical, BoundaryKind.Wall);

            // Hot Spring Grotto <-> Cave Tunnel <-> Sanctum doors (x=20 & x=22 @ y=6..9)
            SetEdge(20, 6, BoundaryAxis.Vertical, BoundaryKind.ClosedDoor);
            SetEdge(20, 7, BoundaryAxis.Vertical, BoundaryKind.Wall);
            SetEdge(20, 8, BoundaryAxis.Vertical, BoundaryKind.Wall);
            SetEdge(22, 6, BoundaryAxis.Vertical, BoundaryKind.ClosedDoor);
            SetEdge(22, 7, BoundaryAxis.Vertical, BoundaryKind.Wall);
            SetEdge(22, 8, BoundaryAxis.Vertical, BoundaryKind.Wall);

            // Top floor slabs across narrow vertical bedrock stair shafts so stair landings stay continuous
            SetEdge(22, 12, BoundaryAxis.Horizontal, BoundaryKind.Floor);
            SetEdge(23, 12, BoundaryAxis.Horizontal, BoundaryKind.Floor);
            SetEdge(46, 13, BoundaryAxis.Horizontal, BoundaryKind.Floor);
            SetEdge(47, 13, BoundaryAxis.Horizontal, BoundaryKind.Floor);
            // Continuous floor slab between B1 Study (x=17..20 @ y=12) and vaulted Hot Spring dome ceiling (y=12)
            for (int x = 17; x < 20; x++)
                SetEdge(x, 12, BoundaryAxis.Horizontal, BoundaryKind.Floor);

            // B2 Hot Spring right deck + Cave Tunnel + Sanctum floor over B3 Dining Theater (x=14..29 @ y=6)
            for (int x = 14; x < 29; x++)
                SetEdge(x, 6, BoundaryAxis.Horizontal, BoundaryKind.Floor);
            // B2 VIP Prison floor over B3 Corruption Chamber (x=36..48 @ y=7)
            for (int x = 36; x < 48; x++)
                SetEdge(x, 7, BoundaryAxis.Horizontal, BoundaryKind.Floor);

            // B3 Dining Theater (y=1) <-> Narrow Secret Rock Tunnel (x=29..32, y=1..4) <-> B3 Fishbowl Panopticon (y=2)!
            SetEdge(29, 1, BoundaryAxis.Vertical, BoundaryKind.ClosedDoor);
            SetEdge(29, 2, BoundaryAxis.Vertical, BoundaryKind.Wall);
            SetEdge(29, 3, BoundaryAxis.Vertical, BoundaryKind.Wall);
            // Split-level doorway stepping UP from tunnel (31, 1) into B3 Corruption Chamber (32, 2)!
            SetEdge(32, 1, BoundaryAxis.Vertical, BoundaryKind.Wall);
            SetEdge(32, 2, BoundaryAxis.Vertical, BoundaryKind.ClosedDoor);
            SetEdge(32, 3, BoundaryAxis.Vertical, BoundaryKind.Wall);

            // B2 West Mushroom Cavern (2..13, 6..11) <-> Damp Tunnel (13..15, 6..9) <-> B2 Hot Spring Grotto (15..34, 6..12)!
            SetEdgeAbs(13, 6, BoundaryAxis.Vertical, BoundaryKind.ClosedDoor);
            SetEdgeAbs(13, 7, BoundaryAxis.Vertical, BoundaryKind.Wall);
            SetEdgeAbs(13, 8, BoundaryAxis.Vertical, BoundaryKind.Wall);
            SetEdgeAbs(15, 6, BoundaryAxis.Vertical, BoundaryKind.ClosedDoor);
            SetEdgeAbs(15, 7, BoundaryAxis.Vertical, BoundaryKind.Wall);
            SetEdgeAbs(15, 8, BoundaryAxis.Vertical, BoundaryKind.Wall);

            Require(world.TryChangeBoundaries(edges.Select(e => new BoundaryEdit(e.Key, e.Value)).ToArray(), out _, out var bErr),
                "Boundaries failed: " + bErr);

            // =========================================================================
            // OPEN WOODEN STAIRCASES & SPLIT-LEVEL TUNNEL STEPS (Ant-Farm Connections!)
            // =========================================================================
            // Above-ground castle stairs + 2F/3F split-levels + 3F->4F Greenhouse stair
            void AddStair(string name, int x0, int y0, int x1, int y1, int cost, int width)
            {
                Require(world.TryAddTraversalLink(new TraversalLink(name, new CellCoord(x0 + Ox, y0), new CellCoord(x1 + Ox, y1), TraversalKind.Stairs, cost, openingWidth: width), out var err), err.ToString());
            }
            AddStair("계단 4F-3F 온실", 22, f3LeftY, 23, roofLeftY, 420, 2);
            AddStair("계단 3F-2F",     22, f2LeftY, 23, f3LeftY,   420, 2);
            AddStair("계단 2F-1F",     23, f1Y,     24, f2LeftY,   420, 2);
            AddStair("2F 단차 계단",   25, f2LeftY, 26, f2RightY,  120, 1);
            AddStair("3F 단차 계단",   25, f3LeftY, 26, f3RightY,  120, 1);

            // Ant-Farm Vertical Stair Shafts piercing bedrock strata!
            AddStair("갱도 1F-B1",     24, 12, 23, f1Y, 520, 2);
            AddStair("갱도 B1-B2 성소",23, 6,  22, 12,  600, 2);
            AddStair("갱도 B2-B3 극장",22, 1,  23, 6,   540, 2);
            AddStair("갱도 B1-B2 감옥",47, 7,  46, 13,  600, 2);
            AddStair("갱도 B2-B3 타락",46, 2,  45, 7,   540, 2);

            // Split-Level Underground Tunnel Steps!
            AddStair("대장간-연구실 단차", 17, 12, 16, 13, 120, 1);
            AddStair("연구실-감옥 단차",   29, 12, 30, 13, 120, 1);
            AddStair("극장-타락실 단차",   31, 1,  32, 2,  120, 1);

            void PlaceAbs(string id, string blueprint, int x, int y)
            {
                Require(world.Facilities.TryPlaceForSetup(id, blueprint, new CellCoord(x, y), 0, out var err),
                    $"Place {id} ({blueprint}) at ({x},{y}): {err}");
            }
            void Place(string id, string blueprint, int x, int y) => PlaceAbs(id, blueprint, x + Ox, y);

            // WEST MEADOW SPRAWLING OPEN-SKY FARMLAND (right outside the 1F Kitchen/Tavern door! 12 continuous plowed cells!)
            PlaceAbs("서쪽 야외 나무",   "decor:oak-tree",     1, f1Y);
            PlaceAbs("서쪽 노지 밭 1",   "soil-planter",       4, f1Y);
            PlaceAbs("서쪽 노지 밭 2",   "soil-planter",       7, f1Y);
            PlaceAbs("서쪽 노지 밭 3",   "soil-planter",      10, f1Y);
            PlaceAbs("서쪽 노지 밭 4",   "soil-planter",      13, f1Y);
            PlaceAbs("서쪽 농장 가로등", "decor:terrace-lamp",16, f1Y);
            PlaceAbs("서쪽 통나무 수레", "decor:wood-cart",   20, f1Y);
            // East Killzone Front Approach (clean defensive meadow — NO crops in front of the traps!)
            Place("동쪽 야외 가로등", "decor:terrace-lamp", 46, f1Y);
            Place("동쪽 야외 나무",   "decor:oak-tree",     51, f1Y);
            Place("지붕 굴뚝", "decor:roof-chimney", 8, f3LeftY);

            // =========================================================================
            // 4F: ROOFTOP GRAND SUNLIT GREENHOUSE (11..25 + Ox, y=29..33) — 3 Stone & Copper Hydro-Irrigated Beds (9 slots!)
            // =========================================================================
            Place("4F 온실 창문 1", "decor:window-infirmary", 13, roofLeftY + 1);
            Place("4F 온실 창문 2", "decor:window-infirmary", 17, roofLeftY + 1);
            Place("4F 온실 창문 3", "decor:window-infirmary", 20, roofLeftY + 1);
            Place("4F 관개 재배대 1", "irrigated-planter", 12, roofLeftY);
            Place("4F 관개 재배대 2", "irrigated-planter", 15, roofLeftY);
            Place("4F 관개 재배대 3", "irrigated-planter", 18, roofLeftY);
            Place("4F 온실 허브 선반", "decor:herb-shelf", 23, roofLeftY + 2);
            Place("4F 온실 등 1", "decor:ceiling-lantern", 13, 32);
            Place("4F 온실 등 2", "decor:ceiling-lantern", 18, 32);
            Place("4F 온실 등 3", "decor:ceiling-lantern", 23, 32);

            // =========================================================================
            // 3F: RECOVERY WARD (10..26) | INFIRMARY CLINIC (26..38) | SKY TERRACE (38..44)
            // =========================================================================
            for (int tx = 38; tx < 44; tx++)
                Place("테라스 난간 " + tx, "decor:terrace-railing", tx, f3RightY);
            Place("테라스 화분 1", "decor:terrace-planter", 38, f3RightY);
            Place("테라스 파라솔 테이블", "decor:terrace-parasol", 40, f3RightY);
            Place("테라스 화분 2", "decor:terrace-planter", 42, f3RightY);
            Place("테라스 가로등", "decor:terrace-lamp", 43, f3RightY);

            for (int wx = 10; wx < 26; wx += 4)
                Place("3F 병실 벽지 " + wx, "decor:wall-infirmary", wx, f3LeftY);
            Place("3F 병실 창문 1", "decor:window-infirmary", 12, f3LeftY + 1);
            Place("3F 병실 창문 2", "decor:window-infirmary", 19, f3LeftY + 1);
            Place("3F 병실 허브 선반", "decor:herb-shelf", 16, f3LeftY + 2);
            Place("3F 병실 현판", "decor:clinic-sign", 24, f3LeftY + 2);
            Place("3F 병상 1", "medical-bed", 11, f3LeftY);
            Place("3F 병실 가림막 1", "decor:ward-screen", 14, f3LeftY);
            Place("3F 병상 2", "medical-bed", 15, f3LeftY);
            Place("3F 병실 가림막 2", "decor:ward-screen", 18, f3LeftY);
            Place("3F 병상 3", "medical-bed", 19, f3LeftY);
            Place("3F 병실 등 1", "decor:ceiling-lantern", 12, roofLeftY - 1);
            Place("3F 병실 등 2", "decor:ceiling-lantern", 17, roofLeftY - 1);
            Place("3F 병실 등 3", "decor:ceiling-lantern", 23, roofLeftY - 1);

            for (int cx = 26; cx < 38; cx += 4)
                Place("3F 병원 벽지 " + cx, "decor:wall-infirmary", cx, f3RightY);
            Place("3F 병원 창문", "decor:window-infirmary", 29, f3RightY + 1);
            Place("3F 해부도 차트", "decor:anatomy-chart", 32, f3RightY + 2);
            Place("3F 병원 현판", "decor:clinic-sign", 27, f3RightY + 2);
            Place("3F 소독 세면대", "washbasin", 27, f3RightY);
            Place("3F 수술 기구 카트", "decor:surgical-cart", 28, f3RightY);
            Place("3F 수술 처치대", "decor:operating-table", 29, f3RightY);
            Place("3F 약제 조제대", "decor:apothecary-bench", 32, f3RightY);
            Place("3F 약품 수령함", "medicine-cabinet", 35, f3RightY);
            Require(world.Facilities.TryDepositItem("3F 약품 수령함", "item:stimulant", 6), "meds");
            Place("3F 청소 양동이", "decor:mop-bucket", 37, f3RightY);
            Place("3F 병원 등 1", "decor:ceiling-lantern", 28, roofRightY - 1);
            Place("3F 병원 등 2", "decor:ceiling-lantern", 32, roofRightY - 1);
            Place("3F 병원 등 3", "decor:ceiling-lantern", 36, roofRightY - 1);

            // --- 2F: Bedroom (8..26) | Restroom & Shower (26..44) ---
            Place("2F 침대 1", "bed", 9, f2LeftY);
            Place("2F 협탁 1", "decor:nightstand", 12, f2LeftY);
            Place("2F 옷장 1", "decor:wardrobe", 13, f2LeftY);
            Place("2F 협탁 2", "decor:nightstand", 15, f2LeftY);
            Place("2F 침대 2", "bed", 16, f2LeftY);
            Place("2F 자재 창고", "demo-start-storage", 19, f2LeftY);
            Place("2F 침실 창문 1", "decor:window-curtain", 10, f2LeftY + 1);
            Place("2F 침실 창문 2", "decor:window-curtain", 17, f2LeftY + 1);
            Place("2F 침실 등 1", "decor:ceiling-lantern", 9, f3LeftY - 1);
            Place("2F 침실 등 2", "decor:ceiling-lantern", 15, f3LeftY - 1);
            Place("2F 침실 등 3", "decor:ceiling-lantern", 21, f3LeftY - 1);

            foreach (int bx in new[] { 26, 30, 34, 38, 40 })
                Place("2F 욕실 타일벽 " + bx, "decor:wall-bath-tile", bx, f2RightY);
            Place("2F 청소 양동이", "decor:mop-bucket", 27, f2RightY);
            Place("2F 허브 선반", "decor:herb-shelf", 27, f2RightY + 1);
            Place("2F 세면대 1", "washbasin", 28, f2RightY);
            Place("2F 세면대 2", "washbasin", 30, f2RightY);
            Place("2F 수건 걸이", "decor:towel-rack", 29, f2RightY + 1);
            Place("2F 욕실 창문 1", "decor:window-bath", 30, f2RightY + 2);
            Place("2F 변기 칸막이 1", "decor:wall-toilet-stall", 32, f2RightY);
            Place("2F 변기 1", "flush-toilet", 32, f2RightY);
            Place("2F 변기 칸막이 2", "decor:wall-toilet-stall", 34, f2RightY);
            Place("2F 변기 2", "flush-toilet", 34, f2RightY);
            Place("2F 수건 바구니", "decor:towel-basket", 36, f2RightY);
            Place("2F 수건 고리", "decor:towel-hooks", 36, f2RightY + 2);
            Place("2F 욕실 창문 2", "decor:window-bath", 38, f2RightY + 2);
            Place("2F 샤워 부스 1", "decor:wall-shower-stall", 38, f2RightY);
            Place("2F 샤워기 1", "shower", 38, f2RightY);
            Place("2F 샤워기 2", "shower", 39, f2RightY);
            Place("2F 샤워 부스 2", "decor:wall-shower-stall", 40, f2RightY);
            Place("2F 샤워기 3", "shower", 40, f2RightY);
            Place("2F 목욕 의자", "decor:bath-stool", 42, f2RightY);
            Place("2F 욕실 등 1", "decor:ceiling-lantern", 28, f3RightY - 1);
            Place("2F 욕실 등 2", "decor:ceiling-lantern", 34, f3RightY - 1);
            Place("2F 욕실 등 3", "decor:ceiling-lantern", 41, f3RightY - 1);

            // --- 1F: Tavern (8..26) | 5-Cell Trap Killzone (26..44) ---
            Place("1F 화덕", "water-boiling-stove", 8, f1Y);
            Place("1F 배식대", "buffet-counter", 10, f1Y);
            Place("1F 오크통", "decor:keg-rack", 13, f1Y);
            Place("1F 식탁 1", "commons-table", 15, f1Y);
            Place("1F 식탁 2", "commons-table", 18, f1Y);
            Place("1F 진열대", "shop-shelf", 21, f1Y);
            Require(world.Facilities.TryDepositItem("1F 식탁 1", "meal", 4), "meal1");
            Require(world.Facilities.TryDepositItem("1F 식탁 2", "meal", 4), "meal2");
            Place("1F 식당 창문 1", "decor:window-tavern", 11, f1Y + 1);
            Place("1F 식당 창문 2", "decor:window-tavern", 18, f1Y + 1);
            Place("1F 식당 등", "decor:ceiling-lantern", 9, f2LeftY - 1);
            Place("1F 샹들리에 1", "decor:chandelier", 15, f2LeftY - 1);
            Place("1F 샹들리에 2", "decor:chandelier", 20, f2LeftY - 1);

            int trapCeil = f2RightY - 1;
            Place("1F 발리스타 포탑", "watch-turret", 27, f1Y);
            Place("1F 가시 함정", "combat-facility:spikes", 31, f1Y);
            Place("1F 회전 톱날", "decor:trap-sawblade", 34, f1Y);
            Place("1F 스프링 함정", "combat-facility:knockback", 37, f1Y);
            Place("1F 가고일 포탑", "burst-turret", 40, f1Y);
            Place("1F 진자 도끼", "decor:trap-pendulum", 30, trapCeil);
            Place("1F 슬라임 탱크", "decor:trap-slime-tank", 33, trapCeil);
            Place("1F 천장 전자석", "decor:trap-magnet", 38, trapCeil);
            Place("1F 성벽 창문 1", "decor:window-arrow", 29, f1Y + 2);
            Place("1F 성벽 창문 2", "decor:window-arrow", 41, f1Y + 2);
            Place("1F 함정 깃발 1", "decor:banner", 32, f1Y + 2);
            Place("1F 함정 깃발 2", "decor:banner", 37, f1Y + 2);
            Place("1F 함정 등 1", "decor:ceiling-lantern", 28, trapCeil);
            Place("1F 함정 등 2", "decor:ceiling-lantern", 32, trapCeil);
            Place("1F 함정 등 3", "decor:ceiling-lantern", 41, trapCeil);

            // =========================================================================
            // ANT-FARM B1 BURROWS: Forge(4..14,y=13) ~ Tunnel ~ Study(17..27,y=12) ~ Tunnel ~ Prison(30..50,y=13)
            // =========================================================================
            Place("B1 용광로", "smelting-kiln", 4, 13);
            Place("B1 대장간 작업대", "blacksmith-workbench", 7, 13);
            Place("B1 숫돌", "decor:grindstone", 10, 13);
            Place("B1 담금질 통", "decor:quench-barrel", 11, 13);
            Place("B1 무기 거치대", "decor:weapon-rack", 8, 15);
            Place("B1 대장간 등 1", "decor:ceiling-lantern", 6, 16);
            Place("B1 대장간 등 2", "decor:ceiling-lantern", 12, 16);
            Place("갱도 등 1", "decor:ceiling-lantern", 15, 15);

            Place("B1 연구대", "research-bench", 20, 12);
            Place("B1 독서대", "decor:lectern", 23, 12);
            Place("B1 재봉 작업대", "tailoring-workbench", 24, 12);
            Place("B1 연구실 등 1", "decor:ceiling-lantern", 19, 15);
            Place("B1 연구실 등 2", "decor:ceiling-lantern", 25, 15);
            Place("갱도 등 2", "decor:ceiling-lantern", 28, 14);

            // B1 East Exhibition Prison Gallery (x=30..50, y=13..17)
            Place("감옥 입구 안내판", "decor:prison-bounty-plaque", 31, 13);
            Place("감옥 관람 벤치 1", "decor:prison-viewing-bench", 32, 13);
            Place("감옥 갤러리 깃발 1", "decor:banner", 31, 15);
            Place("감옥 갤러리 깃발 2", "decor:banner", 33, 15);
            Place("감옥 로비 등", "decor:ceiling-lantern", 32, 16);
            for (int c = 0; c < 3; c++)
            {
                int cx = 34 + c * 4;
                Place($"전시 감방 벽 {c+1}", "decor:wall-prison", cx, 13);
                Place($"전시 감방 철창 {c+1}", "decor:prison-bars", cx, 13);
                Place($"전시 감방 침대 {c+1}", "decor:prison-cot", cx, 13);
                Place($"전시 감방 사슬 {c+1}", "decor:chains", cx + 2, 15);
                Place($"전시 감방 통제선 {c+1}", "decor:prison-viewing-rope", cx + 1, 13);
                Place($"전시 감방 안내판 {c+1}", "decor:prison-bounty-plaque", cx + 3, 13);
                Place($"전시 감방 조명 {c+1}", "decor:prison-spotlight", cx + 1, 16);
            }
            Place("감옥 계단실 깃발", "decor:banner", 49, 15);
            Place("감옥 계단실 등", "decor:ceiling-lantern", 48, 16);

            // =========================================================================
            // ANT-FARM B2 CAVERNS: GRAND VAULTED HOT SPRING GROTTO (1..20,y=6..12, pool 4..14@y=5) ~ Tunnel ~ Sanctum (22..33,y=6..11) | Bedrock | Dread Chamber (36..48,y=7..12)
            // =========================================================================
            foreach (int hx in new[] { 1, 5, 9, 13, 16 })
                Place("B2 동굴 암벽 " + hx, "decor:wall-cave-arch", hx, 6);
            // Grand Hot Spring Grotto: brimming 2-cell-deep steaming pool + central cavern waterfall + vaulted crystal stalactites + rock garden + bathhouse pavilion!
            Place("B2 동굴 온천 폭포", "decor:cave-waterfall", 6, 6);
            Place("B2 동굴 종유석 1", "decor:cave-stalactites", 1, 11);
            Place("B2 동굴 종유석 2", "decor:cave-stalactites-b", 5, 11);
            Place("B2 동굴 종유석 3", "decor:cave-stalactites", 9, 11);
            Place("B2 동굴 종유석 4", "decor:cave-stalactites-b", 13, 11);
            Place("B2 온천 이끼 바위정원", "decor:onsen-rock-garden", 1, 6);
            Place("B2 온천 수정", "decor:cave-crystals", 3, 6);
            Place("B2 온천 바위턱 1", "decor:onsen-pool-rim", 7, 5);
            Place("B2 온천 바위턱 2", "decor:onsen-pool-rim", 10, 5);
            Place("B2 온천 목조 정자", "decor:onsen-pavilion", 15, 6);
            Place("B2 온천 토출구", "decor:spring-spout", 14, 6);
            Place("B2 온천 석등", "decor:stone-lantern", 15, 6);
            Place("B2 히노끼 욕조·다과상", "decor:onsen-relax-set", 16, 6);
            Place("B2 목욕 의자", "decor:bath-stool", 19, 6);
            Place("B2 수건 고리", "decor:towel-hooks", 19, 8);
            Place("B2 온천 수증기 1", "decor:hot-spring-steam", 4, 6);
            Place("B2 온천 수증기 2", "decor:hot-spring-steam", 10, 6);
            Place("B2 온천 수증기 3", "decor:hot-spring-steam", 12, 6);
            Place("B2 온천 정자 등", "decor:ceiling-lantern", 17, 11);
            Place("동굴 통로 등", "decor:ceiling-lantern", 21, 8);

            Place("B2 성소 창고", "demo-start-storage", 29, 6);
            Place("B2 석재 제단", "decor:dais-steps", 25, 6);
            Place("B2 던전석", "dungeon-stone", 25, 6);
            Place("B2 동굴 수정", "decor:cave-crystals", 24, 6);
            Place("B2 성소 깃발 1", "decor:banner", 24, 8);
            Place("B2 성소 깃발 2", "decor:banner", 28, 8);
            Place("B2 성소 등 1", "decor:ceiling-lantern", 24, 10);
            Place("B2 성소 등 2", "decor:ceiling-lantern", 27, 10);
            Place("B2 성소 등 3", "decor:ceiling-lantern", 30, 10);

            // =========================================================================
            // B2 EAST: CHAMBER OF DREAD & BROKEN WILL / 공포·전의 상실 심문실 (x=36..48, y=7..12)
            // ZERO cozy yellow lanterns: stark cold interrogation glare + blood-crimson branding coals + peering eyes!
            // =========================================================================
            Place("공포 감시 벽 36", "decor:wall-corruption", 36, 7);
            Place("공포 감시 벽 40", "decor:wall-corruption", 40, 7);
            Place("공포 감시 벽 44", "decor:wall-corruption", 44, 7);
            Place("철의 처녀", "decor:iron-maiden", 36, 7);
            Place("노출 구속 연단", "decor:exposure-dais", 37, 7);
            Place("심연의 감시 눈", "decor:abyss-eye-emblem", 37, 9);
            Place("심문관 기록·낙인대", "decor:inquisitor-desk", 40, 7);
            Place("꺾인 전의의 벽", "decor:broken-trophies", 40, 9);
            Place("타락의 마력 의자", "decor:corruption-chair", 42, 7);
            Place("공포 심문 조명", "decor:interrogation-spot", 38, 11);
            Place("공포 공중 철제 우리", "decor:prison-hanging-cage", 42, 11);

            // B2 FAR-WEST: SUBTERRANEAN MUSHROOM CULTIVATION CAVERN (x=2..13, y=6..11, directly beneath West Wheat Farm!)
            PlaceAbs("버섯 갱도 등",     "decor:ceiling-lantern", 14, 8);
            PlaceAbs("B2 버섯 암벽 2",   "decor:wall-cave-arch",   2, 6);
            PlaceAbs("B2 버섯 암벽 6",   "decor:wall-cave-arch",   6, 6);
            PlaceAbs("B2 버섯 암벽 9",   "decor:wall-cave-arch",   9, 6);
            PlaceAbs("B2 버섯 동굴 수정","decor:cave-crystals",    2, 6);
            PlaceAbs("지하 버섯 재배대 1","mushroom-bed",          3, 6);
            PlaceAbs("지하 버섯 재배대 2","mushroom-bed",          6, 6);
            PlaceAbs("지하 버섯 재배대 3","mushroom-bed",          9, 6);
            PlaceAbs("B2 버섯실 등 1",   "decor:ceiling-lantern",  4, 10);
            PlaceAbs("B2 버섯실 등 2",   "decor:ceiling-lantern",  8, 10);
            PlaceAbs("B2 버섯실 등 3",   "decor:ceiling-lantern", 11, 10);

            // =========================================================================
            // ANT-FARM B3 DEEPEST VAULTS:
            //   Captive Dining Theater (14..29, y=1..6) ~ 3-cell Dark Rock Tunnel (29..32, y=1..4) ~
            //   FISHBOWL PANOPTICON & PUBLIC HUMILIATION CHAMBER (32..48, y=2..7)!
            // =========================================================================
            Place("극장 무대 커튼", "decor:stage-valance", 19, 5);
            Place("극장 스포트라이트 1", "decor:prison-spotlight", 18, 5);
            Place("극장 스포트라이트 2", "decor:prison-spotlight", 23, 5);
            Place("극장 관람석 등", "decor:ceiling-lantern", 16, 5);
            Place("극장 배식구 등", "decor:ceiling-lantern", 26, 5);
            Place("극장 깃발 1", "decor:banner", 15, 3);
            Place("극장 깃발 2", "decor:banner", 24, 3);
            Place("극장 2단 관람석", "decor:gallery-tier-seating", 15, 1);
            Place("공개 식사 안내판", "decor:prison-bounty-plaque", 18, 1);
            Place("공개 식사 무대", "decor:captive-dining-stage", 19, 1);
            Place("무대 통제선 1", "decor:prison-viewing-rope", 19, 1);
            Place("무대 통제선 2", "decor:prison-viewing-rope", 21, 1);
            Place("급식용 대형 쇠솥", "decor:gruel-cauldron", 25, 1);

            // Narrow 3-cell subterranean rock tunnel lantern (x=29..32, y=1..4)
            Place("심층 비밀 갱도 등 1", "decor:ceiling-lantern", 30, 3);

            // B3 Right: FISHBOWL PANOPTICON & HUMILIATION SHOWCASE (x=32..48, y=2..7)
            // Left 8 cells (x=32..40): Crystal-clear glass fishbowl with ZERO privacy (exposed toilet, shower, cot, floor bowl, 3-way mirror stage & task board!)
            Place("어항 파놉티콘 벽 32", "decor:wall-fishbowl", 32, 2);
            Place("어항 파놉티콘 벽 36", "decor:wall-fishbowl", 36, 2);
            Place("어항 강화유리창 32", "decor:fishbowl-glass", 32, 2);
            Place("어항 강화유리창 36", "decor:fishbowl-glass", 36, 2);
            Place("어항 노출 변기", "flush-toilet", 32, 2);
            Place("어항 노출 샤워기", "shower", 33, 2);
            Place("어항 노출 침상", "decor:prison-cot", 34, 2);
            Place("어항 3면 거울 단상", "decor:shame-mirror-stage", 36, 2);
            Place("어항 바닥 급식기", "decor:humiliation-bowl", 37, 2);
            Place("어항 진찰용 의자", "decor:exam-chair", 38, 2);
            Place("어항 수치 과제판", "decor:humiliation-board", 34, 4);
            Place("어항 노출 조명 1", "decor:interrogation-spot", 33, 6);
            Place("어항 노출 조명 2", "decor:interrogation-spot", 38, 6);
            // Right 8 cells (x=40..48): Dimmed spectator gallery outside the glass (rotten tomato basket + plaque + 2-tier velvet seating!)
            Place("야유 투척 바구니", "decor:jeer-basket", 40, 2);
            Place("어항 전시 안내판", "decor:prison-bounty-plaque", 41, 2);
            Place("어항 2단 관람석", "decor:gallery-tier-seating", 42, 2);
            Place("어항 관람석 깃발", "decor:banner", 43, 4);
            Place("어항 관람석 등", "decor:ceiling-lantern", 44, 6);

            // Living cast populating every chamber AND strolling through the ant-farm tunnels!
            var cast = new (string Name, int X, int Y, int Seed, string Species, string[] Gear)[]
            {
                // 3F Terrace & Medical Wing
                ("테라스 손님 1", 39, f3RightY, 601, "beastfolk", new[] { "equipment-item:clothing:underwear", "equipment-item:clothing:coat", "equipment-item:clothing:trousers", "equipment-item:clothing:shoes" }),
                ("테라스 손님 2", 42, f3RightY, 602, "human",     new[] { "equipment-item:clothing:underwear", "equipment-item:clothing:shirt", "equipment-item:clothing:trousers", "equipment-item:clothing:shoes" }),
                ("병실 환자 1",   12, f3LeftY,  301, "human",     new[] { "equipment-item:clothing:underwear", "equipment-item:clothing:shirt" }),
                ("병실 간호사",   22, f3LeftY,  312, "beastfolk", new[] { "equipment-item:clothing:underwear", "equipment-item:clothing:shirt", "equipment-item:clothing:trousers", "equipment-item:clothing:shoes" }),
                ("의무관 세라",   28, f3RightY, 323, "beastfolk", new[] { "equipment-item:clothing:underwear", "equipment-item:clothing:coat", "equipment-item:clothing:trousers", "equipment-item:clothing:shoes" }),
                ("약제사 리안",   34, f3RightY, 334, "human",     new[] { "equipment-item:clothing:underwear", "equipment-item:clothing:shirt", "equipment-item:clothing:trousers", "equipment-item:clothing:shoes" }),
                // 2F Living & Hygiene
                ("주민 미르",     10, f2LeftY,  729, "beastfolk", new[] { "equipment-item:clothing:underwear", "equipment-item:clothing:shirt", "equipment-item:clothing:trousers" }),
                ("주민 도윤",     29, f2RightY, 227, "beastfolk", new[] { "equipment-item:clothing:underwear", "equipment-item:clothing:coat", "equipment-item:clothing:trousers", "equipment-item:clothing:shoes" }),
                // 1F Tavern & Trap Killzone
                ("식객 하린",     16, f1Y, 512, "slime",     new[] { "equipment-item:clothing:underwear", "equipment-item:clothing:shirt", "equipment-item:clothing:trousers" }),
                ("여관 손님",     19, f1Y, 618, "beastfolk", new[] { "equipment-item:clothing:underwear", "equipment-item:clothing:coat", "equipment-item:clothing:trousers", "equipment-item:clothing:shoes" }),
                ("성문 경비",     30, f1Y, 941, "beastfolk", new[] { "equipment-item:clothing:underwear", "equipment-item:clothing:coat", "equipment-item:clothing:trousers", "equipment-item:clothing:shoes", "equipment-item:weapon:halberd" }),
                // B1 Ant-Farm Burrows & Tunnels
                ("대장장이",      8,  13, 834, "beastfolk", new[] { "equipment-item:clothing:underwear", "equipment-item:clothing:shirt", "equipment-item:clothing:trousers", "equipment-item:clothing:shoes", "equipment-item:weapon:longsword" }),
                ("연구원",        20, 12, 445, "beastfolk", new[] { "equipment-item:clothing:underwear", "equipment-item:clothing:coat", "equipment-item:clothing:trousers", "equipment-item:clothing:shoes" }),
                ("갱도 순찰",     28, 12, 1509,"beastfolk", new[] { "equipment-item:clothing:underwear", "equipment-item:clothing:coat", "equipment-item:clothing:trousers", "equipment-item:clothing:shoes", "equipment-item:weapon:halberd" }),
                ("감옥 관람객 1", 32, 13, 1501,"beastfolk", new[] { "equipment-item:clothing:underwear", "equipment-item:clothing:coat", "equipment-item:clothing:trousers", "equipment-item:clothing:shoes" }),
                ("인간 기사 포로",36, 13, 1163,"human",     new[] { "equipment-item:clothing:underwear", "equipment-item:clothing:shirt", "equipment-item:clothing:trousers" }),
                ("슬라임 포로",   40, 13, 1502,"slime",     new[] { "equipment-item:clothing:underwear", "equipment-item:clothing:shirt" }),
                ("수인 도적 포로",44, 13, 1503,"beastfolk", new[] { "equipment-item:clothing:underwear", "equipment-item:clothing:shirt", "equipment-item:clothing:trousers" }),
                ("전시관 간수",   46, 13, 1052,"beastfolk", new[] { "equipment-item:clothing:underwear", "equipment-item:clothing:coat", "equipment-item:clothing:trousers", "equipment-item:clothing:shoes", "equipment-item:weapon:halberd" }),
                // B2 Grand Brimming 2-Cell-Deep Hot Spring Grotto (4 bathers soaking chest-deep in brimming steaming water!)
                ("입욕객 1",      5,  5,  1385,"beastfolk", new[] { "equipment-item:clothing:underwear" }),
                ("입욕객 2",      7,  5,  1496,"slime",     new[] { "equipment-item:clothing:underwear" }),
                ("입욕객 3",      10, 5,  1412,"human",     new[] { "equipment-item:clothing:underwear" }),
                ("입욕객 4",      13, 5,  1428,"beastfolk", new[] { "equipment-item:clothing:underwear" }),
                ("성소 수호",     28, 6,  1274,"beastfolk", new[] { "equipment-item:clothing:underwear", "equipment-item:clothing:coat", "equipment-item:clothing:trousers", "equipment-item:clothing:shoes", "equipment-item:weapon:halberd" }),
                ("공포 심문 포로", 38, 7,  1601,"human",     new[] { "equipment-item:clothing:underwear" }),
                ("심문관",        40, 7,  1602,"beastfolk", new[] { "equipment-item:clothing:underwear", "equipment-item:clothing:coat", "equipment-item:clothing:trousers", "equipment-item:clothing:shoes", "equipment-item:weapon:longsword" }),
                ("심문실 간수",    44, 7,  1603,"beastfolk", new[] { "equipment-item:clothing:underwear", "equipment-item:clothing:coat", "equipment-item:clothing:trousers", "equipment-item:clothing:shoes", "equipment-item:weapon:halberd" }),
                // B3 Captive Dining Theater, Secret Rock Tunnel & Fishbowl Panopticon Humiliation Showcase
                ("극장 관람객 1", 15, 1,  1701,"beastfolk", new[] { "equipment-item:clothing:underwear", "equipment-item:clothing:coat", "equipment-item:clothing:trousers", "equipment-item:clothing:shoes" }),
                ("극장 관람객 2", 17, 1,  1702,"human",     new[] { "equipment-item:clothing:underwear", "equipment-item:clothing:coat", "equipment-item:clothing:trousers", "equipment-item:clothing:shoes" }),
                ("식사 연기 포로1",19, 1, 1703,"human",     new[] { "equipment-item:clothing:underwear", "equipment-item:clothing:shirt" }),
                ("식사 연기 포로2",21, 1, 1704,"slime",     new[] { "equipment-item:clothing:underwear", "equipment-item:clothing:shirt" }),
                ("급식 감독 간수", 24, 1, 1705,"beastfolk", new[] { "equipment-item:clothing:underwear", "equipment-item:clothing:coat", "equipment-item:clothing:trousers", "equipment-item:clothing:shoes", "equipment-item:weapon:halberd" }),
                ("배식 담당",      27, 1, 1706,"beastfolk", new[] { "equipment-item:clothing:underwear", "equipment-item:clothing:shirt", "equipment-item:clothing:trousers", "equipment-item:clothing:shoes" }),
                ("비밀 갱도 호송", 30, 1, 1709,"beastfolk", new[] { "equipment-item:clothing:underwear", "equipment-item:clothing:coat", "equipment-item:clothing:trousers", "equipment-item:clothing:shoes", "equipment-item:weapon:halberd" }),
                // Inside Fishbowl Glass (ZERO privacy! Exposed in underwear beside toilet, shower, floor bowl & 3-way mirror!)
                ("어항 노출 포로1",33, 2, 1801,"human",     new[] { "equipment-item:clothing:underwear" }),
                ("어항 노출 포로2",36, 2, 1804,"beastfolk", new[] { "equipment-item:clothing:underwear" }),
                // Outside Fishbowl Glass (Spectators jeering & watching from 2-tier velvet seating!)
                ("어항 관람객 1", 40, 2, 1802,"beastfolk", new[] { "equipment-item:clothing:underwear", "equipment-item:clothing:coat", "equipment-item:clothing:trousers", "equipment-item:clothing:shoes" }),
                ("어항 관람객 2", 42, 2, 1803,"slime",     new[] { "equipment-item:clothing:underwear", "equipment-item:clothing:coat", "equipment-item:clothing:trousers", "equipment-item:clothing:shoes" }),
                ("어항 관람객 3", 44, 2, 1805,"human",     new[] { "equipment-item:clothing:underwear", "equipment-item:clothing:coat", "equipment-item:clothing:trousers", "equipment-item:clothing:shoes" }),
                // West Outdoor Meadow Farmers, 4F Rooftop Greenhouse Keeper & Deep West Cave Mushroom Tender!
                ("야외 농부 1",    8 - Ox, f1Y,       1901,"beastfolk", new[] { "equipment-item:clothing:underwear", "equipment-item:clothing:shirt", "equipment-item:clothing:trousers", "equipment-item:clothing:shoes" }),
                ("야외 농부 2",   14 - Ox, f1Y,       1904,"human",     new[] { "equipment-item:clothing:underwear", "equipment-item:clothing:shirt", "equipment-item:clothing:trousers", "equipment-item:clothing:shoes" }),
                ("4F 온실 관리인", 17,     roofLeftY, 1902,"human",     new[] { "equipment-item:clothing:underwear", "equipment-item:clothing:shirt", "equipment-item:clothing:trousers", "equipment-item:clothing:shoes" }),
                ("지하 버섯지기",  7 - Ox, 6,         1903,"goblin",    new[] { "equipment-item:clothing:underwear", "equipment-item:clothing:coat",  "equipment-item:clothing:trousers", "equipment-item:clothing:shoes" }),
            };
            foreach (var r in cast)
            {
                Require(world.Construction.Workforce.TryAdd(r.Name, new CellCoord(r.X + Ox, r.Y), 8,
                    origin: new CharacterOriginProfile(r.Seed, Array.Empty<InitialProficiency>(), r.Name, r.Species)),
                    "Add " + r.Name);
                Require(world.Residents.TryEnroll(r.Name), "Enroll " + r.Name);
                Require(world.TryGrantStartingEquipmentForSetup(r.Name, r.Gear), "Equip " + r.Name);
            }

            if (liveMode)
            {
                // Pause default water-scooping restock requests so residents don't drain the hot spring with buckets!
                var catalogSo = new SerializedObject(catalog);
                var itemsProp = catalogSo.FindProperty("items");
                var allItemIds = new List<string>();
                for (int i = 0; i < itemsProp.arraySize; i++)
                {
                    var itemAsset = itemsProp.GetArrayElementAtIndex(i).objectReferenceValue as WorldItemSO;
                    if (itemAsset != null && !string.IsNullOrEmpty(itemAsset.Id)) allItemIds.Add(itemAsset.Id);
                }
                foreach (var fac in world.Facilities.Snapshots.ToArray())
                {
                    foreach (var itemId in allItemIds)
                        if (world.Facilities.RequestedStock(fac.Id, itemId) > 0)
                            world.Facilities.TryRequestStock(fac.Id, itemId, 0);
                    foreach (var recipe in fac.Definition.ProductionOptions)
                        if (world.Facilities.TryReadProductionPlan(fac.Id, recipe.Key, out _))
                            world.Facilities.TryPauseProductionPlan(fac.Id, recipe.Key);
                }

                world.Facilities.TryDepositItem("2F 자재 창고", "wood", 24);
                world.Facilities.TryDepositItem("B2 성소 창고", "wood", 24);
                world.Facilities.TryDepositItem("1F 식탁 1", "meal", 8);
                world.Facilities.TryDepositItem("1F 식탁 2", "meal", 8);
                world.Construction.TryStart("B1 신규 독서대", "decor:lectern", new CellCoord(18 + Ox, 12), 0, out _);
                world.Construction.TryStart("B1 신규 목욕의자", "decor:bath-stool", new CellCoord(13 + Ox, 13), 0, out _);
                world.Construction.TryStart("B2 성소 신규 책장", "decor:bookshelf", new CellCoord(27 + Ox, 6), 0, out _);
                world.Construction.TryStart("2F 신규 책장", "decor:bookshelf", new CellCoord(23 + Ox, f2LeftY), 0, out _);
            }

            var save = GridWorldPersistence.CaptureForSceneReload(world);
            SavedCultivationPlot FarmPlot(string fac, string slot, string crop, string st, double g, double m, CultivationJob job) => new()
            {
                facility = fac, slot = slot, selected = crop, crop = crop, stage = st, growth = g, moisture = m,
                ripeAge = 0, harvests = 0, work = 0, workSequence = 1, job = job, worker = null, once = false, damage = 0
            };
            save.cultivation = new CultivationCheckpoint
            {
                plots = new[]
                {
                    // West Outdoor Sprawling Plowed Wheat Field (4 continuous beds = 12 lush wheat slots!)
                    FarmPlot("서쪽 노지 밭 1", "slot-1", "sun-grain", "sprout",   20, 0.7, CultivationJob.None),
                    FarmPlot("서쪽 노지 밭 1", "slot-2", "sun-grain", "sprout",   45, 0.7, CultivationJob.None),
                    FarmPlot("서쪽 노지 밭 1", "slot-3", "sun-grain", "growing",  35, 0.7, CultivationJob.None),
                    FarmPlot("서쪽 노지 밭 2", "slot-1", "sun-grain", "growing",  60, 0.7, CultivationJob.None),
                    FarmPlot("서쪽 노지 밭 2", "slot-2", "sun-grain", "ripening", 15, 0.7, CultivationJob.None),
                    FarmPlot("서쪽 노지 밭 2", "slot-3", "sun-grain", "ripening", 22, 0.7, CultivationJob.None),
                    FarmPlot("서쪽 노지 밭 3", "slot-1", "sun-grain", "ripening", 25, 0.8, CultivationJob.None),
                    FarmPlot("서쪽 노지 밭 3", "slot-2", "sun-grain", null,       0,  0.8, CultivationJob.Harvest),
                    FarmPlot("서쪽 노지 밭 3", "slot-3", "sun-grain", null,       0,  0.8, CultivationJob.Harvest),
                    FarmPlot("서쪽 노지 밭 4", "slot-1", "sun-grain", "ripening", 20, 0.8, CultivationJob.None),
                    FarmPlot("서쪽 노지 밭 4", "slot-2", "sun-grain", null,       0,  0.8, CultivationJob.Harvest),
                    FarmPlot("서쪽 노지 밭 4", "slot-3", "sun-grain", null,       0,  0.8, CultivationJob.Harvest),
                    // 4F Rooftop Grand Sunlit Greenhouse (3 stone & copper hydro beds = 9 slots!)
                    FarmPlot("4F 관개 재배대 1", "slot-1", "sun-grain", "growing",  40, 0.8, CultivationJob.None),
                    FarmPlot("4F 관개 재배대 1", "slot-2", "sun-grain", "ripening", 20, 0.8, CultivationJob.None),
                    FarmPlot("4F 관개 재배대 1", "slot-3", "sun-grain", null,       0,  0.8, CultivationJob.Harvest),
                    FarmPlot("4F 관개 재배대 2", "slot-1", "sun-grain", "ripening", 15, 0.8, CultivationJob.None),
                    FarmPlot("4F 관개 재배대 2", "slot-2", "sun-grain", null,       0,  0.8, CultivationJob.Harvest),
                    FarmPlot("4F 관개 재배대 2", "slot-3", "sun-grain", null,       0,  0.8, CultivationJob.Harvest),
                    FarmPlot("4F 관개 재배대 3", "slot-1", "sun-grain", "growing",  50, 0.8, CultivationJob.None),
                    FarmPlot("4F 관개 재배대 3", "slot-2", "sun-grain", "ripening", 18, 0.8, CultivationJob.None),
                    FarmPlot("4F 관개 재배대 3", "slot-3", "sun-grain", null,       0,  0.8, CultivationJob.Harvest),
                    // B2 Far-West Humid Mushroom Cavern (3 mossy shade racks = 9 slots!)
                    FarmPlot("지하 버섯 재배대 1", "slot-1", "cave-mushroom", "sprout",  20, 0.8, CultivationJob.None),
                    FarmPlot("지하 버섯 재배대 1", "slot-2", "cave-mushroom", "growing", 45, 0.8, CultivationJob.None),
                    FarmPlot("지하 버섯 재배대 1", "slot-3", "cave-mushroom", null,      0,  0.8, CultivationJob.Harvest),
                    FarmPlot("지하 버섯 재배대 2", "slot-1", "cave-mushroom", "growing", 55, 0.8, CultivationJob.None),
                    FarmPlot("지하 버섯 재배대 2", "slot-2", "cave-mushroom", null,      0,  0.8, CultivationJob.Harvest),
                    FarmPlot("지하 버섯 재배대 2", "slot-3", "cave-mushroom", null,      0,  0.8, CultivationJob.Harvest),
                    FarmPlot("지하 버섯 재배대 3", "slot-1", "cave-mushroom", "growing", 40, 0.8, CultivationJob.None),
                    FarmPlot("지하 버섯 재배대 3", "slot-2", "cave-mushroom", null,      0,  0.8, CultivationJob.Harvest),
                    FarmPlot("지하 버섯 재배대 3", "slot-3", "cave-mushroom", null,      0,  0.8, CultivationJob.Harvest),
                }
            };
            save.calendar = new CalendarCheckpoint
            {
                enabled = true,
                elapsedSeconds = 0,
                secondsPerDay = 600,
                startHour = 12,
                dailyTemperatureSwing = 4,
                nightLight = 18,
                dayLight = 94,
                seasons = new[]
                {
                    new SavedCalendarSeason { id = "spring", name = "봄", days = 30, temperature = 20, daylightHours = 14 }
                }
            };
            if (liveMode && save.residents?.actors != null)
            {
                for (int ai = 0; ai < save.residents.actors.Length; ai++)
                {
                    var actor = save.residents.actors[ai];
                    if (actor.needs == null) continue;
                    foreach (var need in actor.needs)
                    {
                        // Exposed fishbowl prisoners use the glass-walled shower & toilet live!
                        if (actor.id == "어항 노출 포로1" && need.id == "need:hygiene") { need.value = 0.16; continue; }
                        if (actor.id == "어항 노출 포로2" && need.id == "need:excretion") { need.value = 0.16; continue; }
                        // Hot spring bathers enjoy water play & soaking without draining the pool!
                        if (actor.id.StartsWith("입욕객") && need.id == "need:fun") { need.value = 0.14; continue; }
                        if (actor.id.StartsWith("입욕객")) continue;
                        // Distribute realistic needs (walk to eat, shower, toilet, play, sleep in bed — no floor-collapse values!)
                        int bucket = ai % 5;
                        if (bucket == 0 && need.id == "need:hunger") need.value = 0.18;
                        else if (bucket == 1 && need.id == "need:hygiene") need.value = 0.18;
                        else if (bucket == 2 && need.id == "need:excretion") need.value = 0.18;
                        else if (bucket == 3 && need.id == "need:fun") need.value = 0.16;
                        else if (bucket == 4 && need.id == "need:sleep") need.value = 0.28;
                    }
                }
            }
            Require(GridWorldPersistence.TryRestoreForSceneReload(save, world, out var restored, out var rErr), "Restore: " + rErr);
            world = restored;

            // Plant natural harvestable mixed-species woodland groves (Tall Pine, Silver Birch, Young Pine, Flowering Sapling)
            // alongside the flowering Cherry-Oak so outdoor yards have rich natural height rhythm & wind-swaying crowns!
            foreach (int tx in new[] { 0, 2, 3, 17, 18, 62, 63, 64, 66 })
                world.Construction.Ground.TryAddNode(new CellCoord(tx, SurfaceY), "wood", 10);

            host.ReplaceWorld(world, host.Coordinates);
            host.SetSimulationSpeed(0);
        }

        private static RenderTexture CreateTarget(int w, int h)
        {
            var rt = new RenderTexture(w, h, 24, RenderTextureFormat.ARGB32) { filterMode = FilterMode.Point };
            Require(rt.Create(), $"Failed to create RT {w}x{h}");
            return rt;
        }

        private static void RenderToReusableTarget(RenderTexture rt, Texture2D tex, string filePath, int w, int h, float centerX, float centerY, float pixelScale)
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
            cam.backgroundColor = new Color(0.55f, 0.64f, 0.67f, 1f);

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

        private static void RenderPixelPerfectCamera(string filePath, int w, int h, float centerX, float centerY, float pixelScale)
        {
            var rt = CreateTarget(w, h);
            var tex = new Texture2D(w, h, TextureFormat.RGB24, false);
            try
            {
                RenderToReusableTarget(rt, tex, filePath, w, h, centerX, centerY, pixelScale);
            }
            finally
            {
                rt.Release();
                UnityEngine.Object.DestroyImmediate(rt);
                UnityEngine.Object.DestroyImmediate(tex);
            }
        }

        private static void Finish(string err)
        {
            SessionState.SetBool(ActiveKey, false);
            SessionState.SetBool(LiveKey, false);
            if (onsenRt != null) { onsenRt.Release(); UnityEngine.Object.DestroyImmediate(onsenRt); onsenRt = null; }
            if (fullRt != null) { fullRt.Release(); UnityEngine.Object.DestroyImmediate(fullRt); fullRt = null; }
            if (outdoorRt != null) { outdoorRt.Release(); UnityEngine.Object.DestroyImmediate(outdoorRt); outdoorRt = null; }
            if (onsenTex != null) { UnityEngine.Object.DestroyImmediate(onsenTex); onsenTex = null; }
            if (fullTex != null) { UnityEngine.Object.DestroyImmediate(fullTex); fullTex = null; }
            if (outdoorTex != null) { UnityEngine.Object.DestroyImmediate(outdoorTex); outdoorTex = null; }
            if (err == null) Debug.Log("ANTFARM_CAPTURE=PASS");
            else Debug.LogError("ANTFARM_CAPTURE=FAIL " + err);
            EditorApplication.Exit(err == null ? 0 : 1);
        }

        private static void Require(bool ok, string msg)
        {
            if (!ok) throw new InvalidOperationException(msg);
        }
    }
}
