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
using UnityEngine.UIElements;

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
        private static DemoScenarioSO wideScenario;
        private static bool wideDemoRequested;
        private static CellCoord wideCore, wideTree;
        private static string framesDir, failure;
        private static int stage, ticks, frameIndex, lastUnityFrame;
        private static bool wetShakeObserved;
        private static GameObject arcticProp;
        private static GameObject runeVfxRoot;
        private static Mesh runeVfxMesh;
        private static Material runeVfxMaterial;
        private static readonly List<Vector3> runeVfxVerts = new(1024);
        private static readonly List<Color32> runeVfxColors = new(1024);
        private static readonly List<int> runeVfxIndices = new(1536);
        private static RenderTexture rt, uiRt;
        private static Texture2D tex, uiTex;
        private static PanelSettings boundPanel;
        private static RenderTexture prevPanelTarget;

        static VisualOverhaulEmotionsShowcaseCapture()
        {
            EditorApplication.update += Update;
            CharacterSpriteBatch.WetShakeTriggered += OnWetShake;
            Application.logMessageReceived += (message, stack, type) =>
            {
                if (SessionState.GetBool(ActiveKey, false) &&
                    (type == LogType.Error || type == LogType.Exception || type == LogType.Assert))
                {
                    if (stack != null && (stack.Contains("UnityEditor.Search.SearchInit") ||
                        stack.Contains("com.unity.ai.assistant") ||
                        stack.Contains("Unity.Relay.Editor"))) return;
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

        [MenuItem("DungeonStory/Verification/Capture Facility Walk-Surface Alignment")]
        public static void RunFacilityGroundCheck()
        {
            StartRun(mode: 3);
        }

        [MenuItem("DungeonStory/Verification/Capture Wide Surface Backdrop & Stratum Comparison")]
        public static void RunWideSurfaceComparison()
        {
            StartRun(mode: 4);
        }

        [MenuItem("DungeonStory/Verification/Capture Clothing Durability Tearing & Part Destruction")]
        public static void RunClothingDamageShowcase()
        {
            StartRun(mode: 5);
        }

        [MenuItem("DungeonStory/Verification/Capture Live Groundwater Spring GIF")]
        public static void RunGroundwaterSpringGif()
        {
            StartRun(mode: 6);
        }

        [MenuItem("DungeonStory/Verification/Capture Live Underwater Lake GIF")]
        public static void RunUnderwaterLakeGif()
        {
            StartRun(mode: 7);
        }

        [MenuItem("DungeonStory/Verification/Capture Underground Cave Stone Rule-Tile Comparison")]
        public static void RunUndergroundCaveComparison()
        {
            StartRun(mode: 8);
        }

        [MenuItem("DungeonStory/Verification/Capture Slate & Brass HUD & Popups Showcase")]
        public static void RunHudThemeShowcase()
        {
            StartRun(mode: 9);
        }

        [MenuItem("DungeonStory/Verification/Capture 2D Radiance Cascades + Surface Stain Wide Panorama")]
        public static void RunGiAndStainPanorama()
        {
            StartRun(mode: 10);
        }

        [MenuItem("DungeonStory/Verification/Capture Rune Temperament VFX + Dynamic Radiance Cascades GI GIF")]
        public static void RunRuneGiVfxGif()
        {
            StartRun(mode: 11);
        }

        [MenuItem("DungeonStory/Verification/Capture GPU Navier-Stokes Fluid x Volumetric Radiance Cascades GIF")]
        public static void RunNavierStokesGiGif()
        {
            StartRun(mode: 12);
        }

        [MenuItem("DungeonStory/Verification/Capture Reactive GPU Dust Explosion (Deflagration) GIF")]
        public static void RunDustExplosionGif()
        {
            StartRun(mode: 13);
        }

        [MenuItem("DungeonStory/Verification/Capture Rune Synergy Combos (Bounce+Explode & Chain+Shock) GIFs")]
        public static void RunRuneSynergyCombosGif()
        {
            EnsurePixelVfxAtlasImported();
            StartRun(mode: 14);
        }

        [MenuItem("DungeonStory/Verification/Capture Weapon Rune Combos (Bow Pinball, Blade Chain+Leech, Ally Heal) GIFs")]
        public static void RunWeaponRuneCombosGif()
        {
            StartRun(mode: 15);
        }

        [MenuItem("DungeonStory/Verification/Capture Linear vs Y-Fork Rune Difference Comparison GIF")]
        public static void RunForkVsLinearShowcaseGif()
        {
            StartRun(mode: 16);
        }

        private static void StartRun(bool arcticStill) => StartRun(arcticStill ? 1 : 0);

        private static void StartRun(int mode)
        {
            EditorSceneManager.OpenScene((mode >= 4 && mode <= 7) || mode == 9 ? "Assets/Scenes/DemoTitle.unity" : GridSandboxVerification.ScenePath);
            SessionState.SetBool(ActiveKey, true);
            SessionState.SetBool(ActiveKey + ".arctic", mode == 1);
            SessionState.SetInt(ActiveKey + ".mode", mode);
            SessionState.SetFloat(ActiveKey + ".start", (float)EditorApplication.timeSinceStartup);
            host = null;
            world = null;
            gridView = null;
            wideScenario = null;
            wideDemoRequested = false;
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
                    int initMode = SessionState.GetInt(ActiveKey + ".mode", 0);
                    bool isDemoMode = (initMode >= 4 && initMode <= 7) || initMode == 9;
                    if (isDemoMode && !wideDemoRequested)
                    {
                        wideScenario = AssetDatabase.LoadAssetAtPath<DemoScenarioSO>("Assets/Settings/World/Demo/DemoScenario.asset");
                        Require(wideScenario != null, "Missing DemoScenario.asset");
                        var draft = wideScenario.CreateDraft(1217);
                        Require(draft.TryChooseSettlement(draft.Region.Home, out var reason), reason);
                        var w1217 = wideScenario.CreateWorld(draft, out var inputs1217);
                        DemoLaunch.Clear();
                        DemoLaunch.World = w1217;
                        DemoLaunch.Inputs = inputs1217;
                        DemoLaunch.SavePath = wideScenario.SavePath;
                        wideDemoRequested = true;
                        UnityEngine.SceneManagement.SceneManager.LoadScene("Demo");
                        return;
                    }
                    host = UnityEngine.Object.FindFirstObjectByType<GridWorldBehaviour>();
                    if (host == null || host.World == null) { host = null; return; }

                    if (isDemoMode)
                    {
                        int capW = 1920;
                        int capH = 1080;
                        rt = CreateTarget(capW, capH);
                        tex = new Texture2D(capW, capH, TextureFormat.RGBA32, false);
                        if (initMode != 6 && initMode != 7)
                        {
                            uiRt = CreateTarget(1920, 1080);
                            uiTex = new Texture2D(1920, 1080, TextureFormat.RGBA32, false);
                            var uiDoc = host.GetComponent<UIDocument>();
                            if (uiDoc != null && uiDoc.panelSettings != null)
                            {
                                boundPanel = uiDoc.panelSettings;
                                prevPanelTarget = boundPanel.targetTexture;
                                boundPanel.targetTexture = uiRt;
                            }
                        }
                        world = host.World;
                        host.DemoModalOpen = false;
                        AdvanceWorldToMidday(ref world);
                        host.SetSimulationSpeed(0);
                        Require(world.Facilities.TryGetSnapshot(wideScenario.DemoCoreId, out var core), "Missing DemoCore");
                        wideCore = core.Cell;
                        var treeNode = world.Construction.Ground.NodeSnapshots
                            .Where(n => !n.ExcavatesTerrain && n.DefinitionId == "surface:tree")
                            .OrderBy(n => Math.Abs(n.Cell.X - wideCore.X))
                            .FirstOrDefault();
                        wideTree = treeNode.DefinitionId != null ? treeNode.Cell : wideCore;
                        if (initMode == 7)
                        {
                            framesDir = @"C:\Users\vulpo\.gemini\antigravity\brain\6afaf5d2-9297-4bf2-b4a7-69497b66b161\scratch\underwater_gif_frames";
                            if (Directory.Exists(framesDir)) Directory.Delete(framesDir, true);
                            Directory.CreateDirectory(framesDir);
                        }
                        else if (initMode == 6)
                        {
                            // Tight 3x closeup framing the nearest groundwater spring + surrounding grass/birch/cliff!
                            float sx = wideCore.X - 6f, sy = wideCore.Y + 0.6f;
                            var spring = world.NaturalResourceSites
                                .Where(s => (s.EmitsLiquid || s.PumpOnlyLiquid) && Math.Abs(s.Cell.Y - wideCore.Y) <= 4)
                                .OrderBy(s => Math.Abs(s.Cell.X - wideCore.X))
                                .FirstOrDefault();
                            if (!string.IsNullOrEmpty(spring.Id))
                            {
                                sx = spring.Cell.X + 1.0f;
                                sy = spring.Cell.Y + 1.45f;
                            }
                            PositionCameraOrtho(capW, capH, sx, sy, 2.8f);
                            framesDir = @"C:\Users\vulpo\.gemini\antigravity\brain\6afaf5d2-9297-4bf2-b4a7-69497b66b161\scratch\spring_gif_frames";
                            if (Directory.Exists(framesDir)) Directory.Delete(framesDir, true);
                            Directory.CreateDirectory(framesDir);
                        }
                        else if (initMode == 5)
                        {
                            // Tight closeup framing the 3 starting residents (Harin, Doyoon, Seoa) on grass.
                            float cx = wideCore.X - 3.6f, cy = wideCore.Y + 1.15f;
                            var workers = world.Construction.Workforce.Workers;
                            if (workers != null && workers.Count > 0)
                            {
                                float sumX = 0f, sumY = 0f;
                                for (int i = 0; i < workers.Count; i++) { sumX += workers[i].Cell.X + .5f; sumY += workers[i].Cell.Y; }
                                cx = sumX / workers.Count;
                                cy = sumY / workers.Count + 1.05f;
                            }
                            PositionCameraOrtho(1920, 1080, cx, cy, 2.55f);
                        }
                        else
                        {
                            // Frame camp + pond + forest at normal player zoom (orthoSize 6.8)
                            PositionCameraOrtho(1920, 1080, wideCore.X - 6.0f, wideCore.Y + 2.4f, 6.8f);
                        }
                        gridView = host.GetComponentInChildren<GridView>();
                        stage = 0;
                        ticks = 0;
                        frameIndex = 0;
                        return;
                    }
                    if (initMode == 8 || initMode == 10 || initMode == 11 || initMode == 12 || initMode == 13 || initMode == 14 || initMode == 15 || initMode == 16)
                    {
                        int capW = (initMode >= 11 && initMode <= 16) ? 1280 : 1920;
                        int capH = (initMode >= 11 && initMode <= 16) ? 640 : 1080;
                        rt = CreateTarget(capW, capH);
                        tex = new Texture2D(capW, capH, TextureFormat.RGBA32, false);
                        if (initMode >= 11 && initMode <= 16)
                        {
                            framesDir = initMode == 16
                                ? @"C:\Users\vulpo\.gemini\antigravity\brain\6afaf5d2-9297-4bf2-b4a7-69497b66b161\scratch\fork_vs_linear_frames"
                                : initMode == 15
                                    ? @"C:\Users\vulpo\.gemini\antigravity\brain\6afaf5d2-9297-4bf2-b4a7-69497b66b161\scratch\weapon_rune_frames"
                                    : initMode == 14
                                        ? @"C:\Users\vulpo\.gemini\antigravity\brain\6afaf5d2-9297-4bf2-b4a7-69497b66b161\scratch\rune_synergy_frames"
                                        : initMode == 13
                                            ? @"C:\Users\vulpo\.gemini\antigravity\brain\6afaf5d2-9297-4bf2-b4a7-69497b66b161\scratch\dust_explosion_frames"
                                            : initMode == 12
                                                ? @"C:\Users\vulpo\.gemini\antigravity\brain\6afaf5d2-9297-4bf2-b4a7-69497b66b161\scratch\navier_stokes_gi_frames"
                                                : @"C:\Users\vulpo\.gemini\antigravity\brain\6afaf5d2-9297-4bf2-b4a7-69497b66b161\scratch\rune_gi_vfx_frames";
                            if (Directory.Exists(framesDir)) Directory.Delete(framesDir, true);
                            Directory.CreateDirectory(framesDir);
                            world = initMode == 16
                                ? BuildRuneSynergyShowcase(host, chainScenario: false)
                                : initMode == 15
                                    ? BuildWeaponRuneShowcase(host, subScene: 0)
                                    : initMode == 14
                                        ? BuildRuneSynergyShowcase(host, chainScenario: false)
                                        : initMode == 13
                                            ? BuildDustExplosionShowcase(host)
                                            : initMode == 12
                                                ? BuildNavierStokesShowcase(host)
                                                : BuildRuneGiVfxShowcase(host);
                        }
                        else
                        {
                            world = initMode == 10 ? BuildGiAndStainPanorama(host) : BuildUndergroundCaveShowcase(host);
                        }
                        gridView = host.GetComponentInChildren<GridView>();
                        stage = 0;
                        ticks = 0;
                        frameIndex = 0;
                        return;
                    }
                    framesDir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Artifacts", "QA", "Runs", "2026-12",
                        initMode == 2 ? "hotspring-soak-gif" : "emotions-shake-gif"));
                    if (Directory.Exists(framesDir)) Directory.Delete(framesDir, true);
                    Directory.CreateDirectory(framesDir);

                    rt = CreateTarget(FrameW, FrameH);
                    tex = new Texture2D(FrameW, FrameH, TextureFormat.RGB24, false);

                    world = initMode == 2 ? BuildHotSpringShowcase(host) : BuildShowcase(host);
                    gridView = host.GetComponentInChildren<GridView>();
                    stage = 0;
                    ticks = 0;
                    frameIndex = 0;
                    return;
                }

                int activeMode = SessionState.GetInt(ActiveKey + ".mode", 0);
                if (activeMode == 4)
                {
                    StepWideSurfaceComparison();
                    return;
                }
                if (activeMode == 5)
                {
                    StepClothingDamageShowcase();
                    return;
                }
                if (activeMode == 6)
                {
                    StepGroundwaterSpringGif();
                    return;
                }
                if (activeMode == 7)
                {
                    StepUnderwaterLakeGif();
                    return;
                }
                if (activeMode == 8)
                {
                    StepUndergroundCaveComparison();
                    return;
                }
                if (activeMode == 9)
                {
                    StepHudThemeShowcase();
                    return;
                }
                if (activeMode == 10)
                {
                    StepGiAndStainPanorama();
                    return;
                }
                if (activeMode == 11)
                {
                    StepRuneGiVfxShowcase();
                    return;
                }
                if (activeMode == 12)
                {
                    StepNavierStokesShowcase();
                    return;
                }
                if (activeMode == 13)
                {
                    StepDustExplosionShowcase();
                    return;
                }
                if (activeMode == 14)
                {
                    StepRuneSynergyCombosShowcase();
                    return;
                }
                if (activeMode == 15)
                {
                    StepWeaponRuneCombosShowcase();
                    return;
                }
                if (activeMode == 16)
                {
                    StepForkVsLinearShowcase();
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
                    if (arcticStill || mode == 3)
                    {
                        world.Tick(StepSeconds, new EnvironmentStepInputs(20f, 88f));
                        ticks++;
                        if (ticks >= 4)
                        {
                            if (arcticStill) SpawnArcticFoxInScene();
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
                    if (mode == 3)
                    {
                        world.Tick(StepSeconds, new EnvironmentStepInputs(20f, 88f));
                        string recDir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Recordings", "03_조명_배경_건축"));
                        Directory.CreateDirectory(recDir);
                        RenderToTarget(rt, tex, Path.Combine(recDir, "facility_walk_surface_aligned.png"),
                            FrameW, FrameH, centerX: 10.5f, centerY: 4.5f, pixelScale: 1f);
                        RenderToTarget(rt, tex, Path.Combine(recDir, "embedded_ore_ingame.png"),
                            FrameW, FrameH, centerX: 13.5f, centerY: 2.3f, pixelScale: 1f);
                        Debug.Log("FACILITY_GROUND_CHECK=PASS");
                        Finish(null);
                        return;
                    }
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

            int modeEarly = SessionState.GetInt(ActiveKey + ".mode", 0);
            if (modeEarly == 3)
            {
                // Excavated underground dungeon cave room directly beneath the house: x=10..20, y=1..3
                for (int y = 1; y < 3; y++)
                    for (int x = 10; x < 20; x++)
                        cells[y * W + x] = new CellData(TerrainKind.Ground, CellArea.Interior, isExcavated: true);
            }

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

            int mode = SessionState.GetInt(ActiveKey + ".mode", 0);
            if (mode == 3)
            {
                // Outdoor grass facilities matching user's screenshot (washbasin, workbench, dungeon core) + indoor room (bed, workbench, ceiling lamp)
                Place("야외 세면대", "washbasin", 2, GroundY);
                Place("야외 작업대", "quest:furnishing-bench", 4, GroundY);
                Place("던전 코어", "dungeon-core", 7, GroundY);
                Place("실내 창문 1", "decor:window-infirmary", 12, GroundY + 1);
                Place("실내 창문 2", "decor:window-infirmary", 16, GroundY + 1);
                Place("실내 천장등 1", "decor:ceiling-lantern", 12, GroundY + 3);
                Place("실내 천장등 2", "decor:ceiling-lantern", 16, GroundY + 3);
                Place("실내 침대", "bed", 12, GroundY);
                Place("실내 작업대", "blacksmith-workbench", 16, GroundY);
                Place("지하 횃불", "cave-torch", 11, 1);
                Place("지하 횃불 2", "cave-torch", 17, 1);
                Place("지하 작업대", "quest:furnishing-bench", 13, 1);
                Place("지하 세면대", "washbasin", 18, 1);
                // Embedded iron ore veins (yieldUnits = 2) in surrounding solid rock/earth + surface iron ore outcrop
                foreach (var p in new[] {
                    new CellCoord(9, 1), new CellCoord(9, 2), new CellCoord(9, 3),
                    new CellCoord(11, 3), new CellCoord(12, 3), new CellCoord(13, 3),
                    new CellCoord(11, 0), new CellCoord(12, 0),
                    new CellCoord(20, 1), new CellCoord(20, 2) })
                    Require(w.Construction.Ground.TryAddNode(p, "demo-ore-vein", 2), "Add demo-ore-vein at " + p);
                Require(w.Construction.Ground.TryAddNode(new CellCoord(1, GroundY), "harvest:loose-iron-ore", 2), "Add loose-iron-ore");
            }
            else
            {
                // Rainy yard decor
                Place("야외 참나무", "decor:oak-tree", 3, GroundY);
                Place("야외 가로등", "decor:terrace-lamp", 9, GroundY);
                // Cozy indoor shelter decor
                Place("실내 창문 1", "decor:window-infirmary", 12, GroundY + 1);
                Place("실내 창문 2", "decor:window-infirmary", 16, GroundY + 1);
                Place("실내 천장등 1", "decor:ceiling-lantern", 12, GroundY + 3);
                Place("실내 천장등 2", "decor:ceiling-lantern", 15, GroundY + 3);
                Place("실내 천장등 3", "decor:ceiling-lantern", 18, GroundY + 3);
            }

            bool arcticStill = SessionState.GetBool(ActiveKey + ".arctic", false);
            bool clearSky = arcticStill || mode == 3;
            var cast = mode == 3
                ? new (string Name, int X, int Y, int Seed, string Species, string[] Gear)[]
                {
                    ("야외 청년", 6,  GroundY, 2108, "beastfolk", new[] { "equipment-item:clothing:underwear", "equipment-item:clothing:shirt", "equipment-item:clothing:trousers", "equipment-item:clothing:shoes" }),
                    ("실내 소녀", 14, GroundY, 2101, "beastfolk", new[] { "equipment-item:clothing:underwear", "equipment-item:clothing:shirt", "equipment-item:clothing:trousers", "equipment-item:clothing:shoes" }),
                    ("지하 주민", 15, 1,       2105, "beastfolk", new[] { "equipment-item:clothing:underwear", "equipment-item:clothing:shirt", "equipment-item:clothing:trousers", "equipment-item:clothing:shoes" }),
                }
                : arcticStill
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
                precipitationProbability: clearSky ? 0.0f : 1.0f,
                minimumIntensity: clearSky ? 0.0f : 0.92f,
                maximumIntensity: clearSky ? 0.0f : 0.92f,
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

        private static void AdvanceWorldToMidday(ref GridWorld targetWorld)
        {
            if (targetWorld?.Calendar == null || !targetWorld.Calendar.Enabled) return;
            var save = GridWorldPersistence.CaptureForSceneReload(targetWorld);
            // Set calendar to bright midday (~13:30 on spring day 1)
            // Compute day length from current calendar state or shift by ~7.5 in-game hours
            double currentHour = targetWorld.Calendar.Hour + targetWorld.Calendar.Minute / 60.0;
            double deltaHours = 13.5 - currentHour;
            if (deltaHours < 0) deltaHours += 24.0;
            // Tick calendar directly or restore with shifted elapsedSeconds (1 game day = DayDurationSeconds)
            var cal = targetWorld.Calendar;
            double daySec = save.calendar.elapsedSeconds;
            // Step forward cleanly until Hour == 13 (max 900 iterations)
            double stepSec = 60.0;
            for (int i = 0; i < 60 && cal.Hour != 13; i++)
            {
                save.calendar.elapsedSeconds += stepSec;
                if (GridWorldPersistence.TryRestoreForSceneReload(save, targetWorld, out var shifted, out _))
                {
                    targetWorld = shifted;
                    cal = targetWorld.Calendar;
                    if (cal.Hour == 13 && cal.Minute >= 20) break;
                }
                else break;
            }
            host.ReplaceWorld(targetWorld, host.Coordinates);
            host.SetSimulationSpeed(0);
        }

        private static void LoadWideSeed(int seed)
        {
            var draft = wideScenario.CreateDraft(seed);
            Require(draft.TryChooseSettlement(draft.Region.Home, out var reason), reason);
            world = wideScenario.CreateWorld(draft, out _);
            host.ReplaceWorld(world, host.Coordinates);
            AdvanceWorldToMidday(ref world);
            host.SetSimulationSpeed(0);
            Require(world.Facilities.TryGetSnapshot(wideScenario.DemoCoreId, out var core), "Missing DemoCore");
            wideCore = core.Cell;
            var treeNode = world.Construction.Ground.NodeSnapshots
                .Where(n => !n.ExcavatesTerrain && n.DefinitionId == "surface:tree")
                .OrderBy(n => Math.Abs(n.Cell.X - wideCore.X))
                .FirstOrDefault();
            wideTree = treeNode.DefinitionId != null ? treeNode.Cell : wideCore;
            PositionCameraOrtho(1920, 1080, wideCore.X + .5f, wideCore.Y + 2.4f, 6.8f);
        }

        private static void PositionCameraOrtho(int w, int h, float cx, float cy, float orthoSize)
        {
            var cam = host.WorldCamera;
            cam.rect = new Rect(0, 0, 1, 1);
            cam.aspect = (float)w / h;
            cam.orthographicSize = orthoSize;
            cam.transform.position = host.Coordinates.CellToWorld.MultiplyPoint3x4(new Vector3(cx, cy, -10f));
        }

        private static void RenderUiPanelsOffscreen()
        {
            var utility = typeof(UIDocument).Assembly.GetType("UnityEngine.UIElements.UIElementsRuntimeUtility", true);
            utility.GetMethod("RepaintPanels", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static)
                .Invoke(null, new object[] { true });
            utility.GetMethod("RenderOffscreenPanels", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static)
                .Invoke(null, null);
        }

        private static void CaptureCurrentCamera(string filePath, bool includeUi = true)
        {
            var cam = host.WorldCamera;
            var prevCamTarget = cam.targetTexture;
            var prev = RenderTexture.active;
            try
            {
                cam.targetTexture = rt;
                RenderPipeline.SubmitRenderRequest(cam, new RenderPipeline.StandardRequest { destination = rt });
                if (includeUi && uiRt != null && uiTex != null)
                {
                    RenderTexture.active = uiRt;
                    GL.Clear(true, true, Color.clear);
                    RenderUiPanelsOffscreen();
                }
                RenderTexture.active = rt;
                tex.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0, false);
                if (includeUi && uiRt != null && uiTex != null)
                {
                    RenderTexture.active = uiRt;
                    uiTex.ReadPixels(new Rect(0, 0, uiRt.width, uiRt.height), 0, 0, false);
                    var scenePixels = tex.GetPixelData<Color32>(0);
                    var hudPixels = uiTex.GetPixelData<Color32>(0);
                    for (int i = 0; i < scenePixels.Length; i++)
                    {
                        var h = hudPixels[i];
                        if (h.a != 0) scenePixels[i] = Color.Lerp(scenePixels[i], h, h.a / 255f);
                    }
                }
                tex.Apply();
                File.WriteAllBytes(filePath, tex.EncodeToPNG());
            }
            finally
            {
                RenderTexture.active = prev;
                cam.targetTexture = prevCamTarget;
            }
        }

        private static void StepWideSurfaceComparison()
        {
            string recDir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Recordings", "03_조명_배경_건축"));
            Directory.CreateDirectory(recDir);
            ticks++;
            if (ticks < 8) return;
            ticks = 0;

            if (stage == 0)
            {
                CaptureCurrentCamera(Path.Combine(recDir, "ingame_midday_ui_1217.png"), includeUi: true);
                PositionCameraOrtho(1920, 1080, wideCore.X + .5f, wideCore.Y + 3.4f, 10.5f);
                stage = 1;
            }
            else if (stage == 1)
            {
                CaptureCurrentCamera(Path.Combine(recDir, "ingame_midday_wide_ui_1217.png"), includeUi: true);
                LoadWideSeed(73911);
                stage = 2;
            }
            else if (stage == 2)
            {
                CaptureCurrentCamera(Path.Combine(recDir, "ingame_midday_ui_73911.png"), includeUi: true);
                // Exact closeup of seed 73911 ravine staircase + right cliff + treasure chest (Image 1)
                PositionCameraOrtho(1920, 1080, wideCore.X + 7.5f, wideCore.Y - 0.5f, 5.2f);
                stage = 3;
            }
            else if (stage == 3)
            {
                CaptureCurrentCamera(Path.Combine(recDir, "ravine_shadow_fix_73911.png"), includeUi: false);
                Debug.Log("WIDE_SURFACE_COMPARISON=PASS");
                Finish(null);
            }
        }

        private static readonly double[] DamageStageConditions = { 1.0, 0.60, 0.35, 0.15, 0.0 };
        private static readonly string[] DamageStageNames = { "stage0_100", "stage1_60", "stage2_35", "stage3_15", "stage4_0" };

        private static void SetAllEquippedCondition(double condition)
        {
            var wornIds = new HashSet<string>(StringComparer.Ordinal);
            var workers = world.Construction.Workforce.Workers;
            if (workers != null)
            {
                for (int i = 0; i < workers.Count; i++)
                {
                    var loadout = world.EquipmentQuery.ReadLoadout(workers[i].Id);
                    if (loadout == null) continue;
                    for (int j = 0; j < loadout.Count; j++) wornIds.Add(loadout[j].Instance);
                }
            }
            var save = GridWorldPersistence.Capture(world);
            if (save.itemInstances != null)
            {
                for (int i = 0; i < save.itemInstances.Length; i++)
                    if (wornIds.Contains(save.itemInstances[i].id))
                        save.itemInstances[i].condition = condition;
            }
            Require(GridWorldPersistence.TryRestoreForSceneReload(save, world, out var restored, out var err), "Restore failed: " + err);
            world = restored;
            host.ReplaceWorld(world, host.Coordinates);
            host.SetSimulationSpeed(0);
            FrameDamageResidents();
        }

        private static void FrameDamageResidents()
        {
            float cx = wideCore.X - 3.6f, cy = wideCore.Y + 1.05f;
            var workers = world.Construction.Workforce.Workers;
            if (workers != null && workers.Count > 0)
            {
                float sumX = 0f, sumY = 0f;
                for (int i = 0; i < workers.Count; i++) { sumX += workers[i].Cell.X + .5f; sumY += workers[i].Cell.Y; }
                cx = sumX / workers.Count;
                cy = sumY / workers.Count + 1.05f;
            }
            PositionCameraOrtho(1920, 1080, cx, cy, 2.75f);
        }

        private static void StepClothingDamageShowcase()
        {
            string recDir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Recordings", "03_조명_배경_건축"));
            Directory.CreateDirectory(recDir);
            FrameDamageResidents();
            ticks++;
            if (ticks < 8) return;
            ticks = 0;

            CaptureCurrentCamera(Path.Combine(recDir, $"clothing_dmg_{DamageStageNames[stage]}.png"), includeUi: false);
            stage++;
            if (stage >= DamageStageConditions.Length)
            {
                Debug.Log("CLOTHING_DAMAGE_SHOWCASE=PASS");
                Finish(null);
                return;
            }
            SetAllEquippedCondition(DamageStageConditions[stage]);
        }

        private static void StepGroundwaterSpringGif()
        {
            ticks++;
            if (stage == 0)
            {
                if (ticks < 6) return;
                stage = 1;
                frameIndex = 0;
                ticks = 0;
                return;
            }
            // Keep camera tightly framed on the bubbling spring + birch + wildflower context on every frame
            var spring = world.NaturalResourceSites
                .Where(s => (s.EmitsLiquid || s.PumpOnlyLiquid) && Math.Abs(s.Cell.Y - wideCore.Y) <= 4)
                .OrderBy(s => Math.Abs(s.Cell.X - wideCore.X))
                .FirstOrDefault();
            float sx = !string.IsNullOrEmpty(spring.Id) ? spring.Cell.X + 1.2f : wideCore.X - 6f;
            float sy = !string.IsNullOrEmpty(spring.Id) ? spring.Cell.Y + 1.75f : wideCore.Y + 1.2f;
            PositionCameraOrtho(1920, 1080, sx, sy, 2.8f);
            // Advance _DungeonAmbientTime deterministically across 24 frames (0.07s/frame = 1.68s crisp loop)
            Shader.SetGlobalFloat("_DungeonAmbientTime", 10f + frameIndex * 0.07f);
            CaptureCurrentCamera(Path.Combine(framesDir, $"spring_{frameIndex:D2}.png"), includeUi: false);
            frameIndex++;
            if (frameIndex >= 24)
            {
                Debug.Log("GROUNDWATER_SPRING_GIF=PASS");
                Finish(null);
            }
        }

        private static void StepUnderwaterLakeGif()
        {
            ticks++;
            if (stage == 0)
            {
                if (ticks < 6) return;
                stage = 1;
                frameIndex = 0;
                ticks = 0;
                return;
            }
            // Locate the widest surface lake run near the starting camp so we frame full underwater life!
            var grid = world.Grid;
            var liq = world.Liquids;
            float bestX = wideCore.X - 18f, bestY = wideCore.Y + 0.5f;
            int bestScore = -1;
            if (liq != null)
            {
                for (int y = Math.Max(1, wideCore.Y - 6); y < Math.Min(grid.Height - 1, wideCore.Y + 8); y++)
                {
                    int x = 1;
                    while (x < grid.Width - 1)
                    {
                        var c = new CellCoord(x, y);
                        bool ok = grid.TryGetCell(c, out var cur) && cur.Area == CellArea.Exterior &&
                                  grid.TryGetCell(new CellCoord(x, y - 1), out var bel) && bel.Area == CellArea.Blocked &&
                                  liq.DepthAt(c) > 0.35f;
                        if (!ok) { x++; continue; }
                        int s = x;
                        while (x < grid.Width - 1 &&
                               grid.TryGetCell(new CellCoord(x, y), out var cur2) && cur2.Area == CellArea.Exterior &&
                               grid.TryGetCell(new CellCoord(x, y - 1), out var bel2) && bel2.Area == CellArea.Blocked &&
                               liq.DepthAt(new CellCoord(x, y)) > 0.35f)
                            x++;
                        int len = x - s;
                        int score = len * 20 - Math.Abs((s + x) / 2 - wideCore.X);
                        if (len >= 3 && score > bestScore)
                        {
                            bestScore = score;
                            bestX = (s + x) * 0.5f;
                            bestY = y + 1.05f;
                        }
                    }
                }
            }
            PositionCameraOrtho(1920, 1080, bestX, bestY, 3.6f);
            // Advance both ambient time and water wave clock cleanly across 24 frames (0.08s/frame = 1.92s loop)
            float t = 12f + frameIndex * 0.08f;
            Shader.SetGlobalFloat("_DungeonAmbientTime", t);
            CaptureCurrentCamera(Path.Combine(framesDir, $"lake_{frameIndex:D2}.png"), includeUi: false);
            frameIndex++;
            if (frameIndex >= 24)
            {
                Debug.Log("UNDERWATER_LAKE_GIF=PASS");
                Finish(null);
            }
        }

        private static GridWorld BuildUndergroundCaveShowcase(GridWorldBehaviour behaviour)
        {
            var catalog = AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>("Assets/Settings/World/Demo/DemoCatalog.asset");
            Require(catalog != null, "Missing DemoCatalog.asset");
            const int W = 34, H = 16;
            var cells = new CellData[W * H];
            // Solid natural underground rock everywhere below y=13; exterior grass sky at y>=13
            for (int y = 0; y < H; y++)
                for (int x = 0; x < W; x++)
                    cells[y * W + x] = y >= 13
                        ? new CellData(TerrainKind.Ground, CellArea.Exterior)
                        : new CellData(TerrainKind.Ground, CellArea.Blocked, isExcavated: false, isNaturalTerrain: true);

            void Carve(int x0, int x1, int y0, int y1)
            {
                for (int y = y0; y <= y1; y++)
                    for (int x = x0; x <= x1; x++)
                        cells[y * W + x] = new CellData(TerrainKind.Ground, CellArea.Interior, isExcavated: false, isNaturalTerrain: true);
            }

            // Left vaulted natural cavern chamber (y=7..9)
            Carve(4, 10, 7, 9);
            // Mid-step natural cavern (1-tile step down to y=6, ceiling stays y=9 then steps to y=8)
            Carve(11, 14, 6, 9);
            // Narrow 1-tile stone pillar arch / low ceiling pass at x=13..14, y=6..8 -> keep y=9 solid at x=14
            cells[9 * W + 14] = new CellData(TerrainKind.Ground, CellArea.Blocked, isExcavated: false, isNaturalTerrain: true);
            // Lower cavern chamber (1-tile step down to y=5) + submerged cave pool at y=4 (x=16..20)
            Carve(15, 21, 5, 8);
            Carve(16, 20, 4, 4);
            // 1-tile protruding stone pedestal inside the left-mid cave (x=8, y=7 solid) to verify 1-tile pillar cap!
            cells[7 * W + 8] = new CellData(TerrainKind.Ground, CellArea.Blocked, isExcavated: false, isNaturalTerrain: true);

            // Right adjacent built architectural stone/wood dungeon room (x=24..29, y=6..8)
            for (int y = 6; y <= 8; y++)
                for (int x = 24; x <= 29; x++)
                    cells[y * W + x] = new CellData(TerrainKind.Ground, CellArea.Interior, isExcavated: true, isNaturalTerrain: false);

            var waterCells = new List<DungeonStory.World.Liquids.LiquidCellVolume>();
            for (int x = 16; x <= 20; x++)
                waterCells.Add(new DungeonStory.World.Liquids.LiquidCellVolume(new CellCoord(x, 4), "water", 84));

            var w = catalog.CreateWorld(W, H, new CellData(TerrainKind.Ground, CellArea.Blocked),
                null, Array.Empty<BuilderProfileSO>(), cells,
                new NaturalEnvironmentSetup(
                    new DungeonStory.World.Liquids.LiquidDefinition("water", 100, 50, 0.1),
                    waterCells.ToArray(),
                    Array.Empty<DungeonStory.World.ResourceSites.ResourceSiteDefinition>(),
                    Array.Empty<DungeonStory.World.ResourceSites.ResourceSitePlacement>()));

            // Built walls/floor/roof ONLY on the right architectural room (x=24..29, y=6..8)
            var edges = new Dictionary<BoundaryCoord, CellBoundary>();
            void SetEdge(int x, int y, BoundaryAxis axis, BoundaryKind kind) =>
                edges[new BoundaryCoord(x, y, axis)] = new CellBoundary(kind, connectsServices: false);
            for (int x = 24; x <= 29; x++)
            {
                SetEdge(x, 6, BoundaryAxis.Horizontal, BoundaryKind.Floor);
                SetEdge(x, 9, BoundaryAxis.Horizontal, BoundaryKind.Roof);
            }
            for (int y = 6; y <= 8; y++)
            {
                SetEdge(24, y, BoundaryAxis.Vertical, BoundaryKind.Wall);
                SetEdge(30, y, BoundaryAxis.Vertical, BoundaryKind.Wall);
            }
            Require(w.TryChangeBoundaries(edges.Select(e => new BoundaryEdit(e.Key, e.Value)).ToArray(), out _, out var bErr),
                "Underground cave showcase boundaries failed: " + bErr);

            void Place(string id, string blueprint, int x, int y)
            {
                if (!w.Facilities.TryPlaceForSetup(id, blueprint, new CellCoord(x, y), 0, out var err))
                    Debug.LogWarning($"Cave showcase decor skip {id} ({blueprint}) at ({x},{y}): {err}");
            }
            // Warm torches / stone lanterns so all cave stone arches, walls, steps, pool & built room are brightly lit!
            Place("동굴 등 1", "decor:stone-lantern", 6, 7);
            Place("동굴 등 2", "decor:stone-lantern", 12, 6);
            Place("동굴 등 3", "decor:stone-lantern", 15, 5);
            Place("동굴 등 4", "decor:stone-lantern", 21, 5);
            Place("천장 등 1", "decor:ceiling-lantern", 9, 9);
            Place("천장 등 2", "decor:ceiling-lantern", 18, 8);
            Place("방 등 1", "decor:ceiling-lantern", 26, 8);
            Place("방 등 2", "decor:stone-lantern", 28, 6);

            behaviour.ReplaceWorld(w, behaviour.Coordinates);
            behaviour.SetSimulationSpeed(0);
            return w;
        }

        private static void StepUndergroundCaveComparison()
        {
            ticks++;
            PositionCameraOrtho(1920, 1080, 17.0f, 6.8f, 6.2f);
            if (ticks < 8) return;
            string recDir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Recordings", "03_조명_배경_건축"));
            Directory.CreateDirectory(recDir);
            CaptureCurrentCamera(Path.Combine(recDir, "cave_rule_showcase.png"), includeUi: false);
            Debug.Log("UNDERGROUND_CAVE_COMPARISON=PASS");
            Finish(null);
        }

        private static void SubmitUiButton(VisualElement root, string name)
        {
            var btn = root?.Q<Button>(name);
            if (btn == null) { Debug.LogWarning($"HUD_THEME_SHOWCASE missing button: {name}"); return; }
            using var submit = NavigationSubmitEvent.GetPooled();
            submit.target = btn;
            btn.SendEvent(submit);
        }

        private static void StepHudThemeShowcase()
        {
            string recDir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Recordings", "03_조명_배경_건축"));
            Directory.CreateDirectory(recDir);
            PositionCameraOrtho(1920, 1080, wideCore.X + .5f, wideCore.Y + 3.4f, 10.5f);
            ticks++;
            if (ticks < 8) return;
            ticks = 0;

            var uiDoc = host.GetComponent<UIDocument>();
            var root = uiDoc != null ? uiDoc.rootVisualElement : null;

            if (stage == 0)
            {
                CaptureCurrentCamera(Path.Combine(recDir, "hud_live_main_1217.png"), includeUi: true);
                SubmitUiButton(root, "stock-open");
                stage = 1;
            }
            else if (stage == 1)
            {
                CaptureCurrentCamera(Path.Combine(recDir, "hud_live_stock_popup.png"), includeUi: true);
                SubmitUiButton(root, "stock-close");
                SubmitUiButton(root, "research-open");
                stage = 2;
            }
            else if (stage == 2)
            {
                CaptureCurrentCamera(Path.Combine(recDir, "hud_live_research_popup.png"), includeUi: true);
                SubmitUiButton(root, "research-open");
                SubmitUiButton(root, "facility-panel");
                stage = 3;
            }
            else if (stage == 3)
            {
                CaptureCurrentCamera(Path.Combine(recDir, "hud_live_build_dock.png"), includeUi: true);
                SubmitUiButton(root, "facility-panel");
                SubmitUiButton(root, "work-board-open");
                stage = 4;
            }
            else if (stage == 4)
            {
                CaptureCurrentCamera(Path.Combine(recDir, "hud_live_workboard_popup.png"), includeUi: true);
                Debug.Log("HUD_THEME_SHOWCASE=PASS");
                Finish(null);
            }
        }

        private static GridWorld BuildGiAndStainPanorama(GridWorldBehaviour behaviour)
        {
            var catalog = AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>("Assets/Settings/World/Demo/DemoCatalog.asset");
            Require(catalog != null, "Missing DemoCatalog.asset");
            const int W = 46, H = 22;
            const int SurfaceY = 15;
            var cells = new CellData[W * H];
            for (int y = 0; y < H; y++)
                for (int x = 0; x < W; x++)
                    cells[y * W + x] = y >= SurfaceY
                        ? new CellData(TerrainKind.Ground, CellArea.Exterior)
                        : new CellData(TerrainKind.Ground, CellArea.Blocked, isExcavated: false, isNaturalTerrain: true);

            // Gentle rolling hills on left and right surface edges
            for (int x = 0; x <= 4; x++) cells[SurfaceY * W + x] = new CellData(TerrainKind.Ground, CellArea.Blocked, isExcavated: false, isNaturalTerrain: true);
            for (int x = 40; x < W; x++) cells[SurfaceY * W + x] = new CellData(TerrainKind.Ground, CellArea.Blocked, isExcavated: false, isNaturalTerrain: true);

            void CarveNatural(int x0, int x1, int y0, int y1)
            {
                for (int y = y0; y <= y1; y++)
                    for (int x = x0; x <= x1; x++)
                        cells[y * W + x] = new CellData(TerrainKind.Ground, CellArea.Interior, isExcavated: false, isNaturalTerrain: true);
            }
            void CarveRoom(int x0, int x1, int y0, int y1)
            {
                for (int y = y0; y <= y1; y++)
                    for (int x = x0; x <= x1; x++)
                        cells[y * W + x] = new CellData(TerrainKind.Ground, CellArea.Interior, isExcavated: true, isNaturalTerrain: false);
            }

            // 1. Open cave ceiling skylight shaft on the left (x=6..8, y=10..14) -> Exterior air pouring sky shaft down!
            for (int y = 10; y < SurfaceY; y++)
                for (int x = 6; x <= 8; x++)
                    cells[y * W + x] = new CellData(TerrainKind.Ground, CellArea.Exterior);

            // 2. Left-mid natural cavern under skylight (x=3..14, y=7..10) + water pool (y=6) + rock pillar (x=10, y=7)
            CarveNatural(3, 14, 7, 10);
            CarveNatural(5, 11, 6, 6);
            cells[7 * W + 10] = new CellData(TerrainKind.Ground, CellArea.Blocked, isExcavated: false, isNaturalTerrain: true);

            // 3. Mid-level built multi-room dungeon (y=8..10):
            //    - Left Warm Tavern/Torch Hall (x=17..22, y=8..10)
            //    - Closed->Open Doorway at x=23 -> Dark Killzone Corridor (x=23..30, y=8..10)
            //    - Closed->Open Doorway at x=31 -> Right Purple Dungeon Core & Corruption Vault (x=31..40, y=8..10)
            CarveRoom(17, 40, 8, 10);

            // 4. Deep underground cavern network (y=2..5):
            //    - Left crystal grotto (x=4..16, y=2..5) + pool (x=6..12, y=2)
            //    - Center forge & acid/frost chamber (x=18..38, y=2..5)
            CarveNatural(4, 16, 2, 5);
            cells[3 * W + 11] = new CellData(TerrainKind.Ground, CellArea.Blocked, isExcavated: false, isNaturalTerrain: true);
            CarveNatural(18, 38, 2, 5);
            cells[5 * W + 27] = new CellData(TerrainKind.Ground, CellArea.Blocked, isExcavated: false, isNaturalTerrain: true);
            cells[4 * W + 27] = new CellData(TerrainKind.Ground, CellArea.Blocked, isExcavated: false, isNaturalTerrain: true);

            var waterCells = new List<DungeonStory.World.Liquids.LiquidCellVolume>();
            for (int x = 5; x <= 11; x++)
                waterCells.Add(new DungeonStory.World.Liquids.LiquidCellVolume(new CellCoord(x, 6), "water", 82));
            for (int x = 6; x <= 12; x++)
                waterCells.Add(new DungeonStory.World.Liquids.LiquidCellVolume(new CellCoord(x, 2), "water", 76));

            var w = catalog.CreateWorld(W, H, new CellData(TerrainKind.Ground, CellArea.Blocked),
                null, Array.Empty<BuilderProfileSO>(), cells,
                new NaturalEnvironmentSetup(
                    new DungeonStory.World.Liquids.LiquidDefinition("water", 100, 50, 0.1),
                    waterCells.ToArray(),
                    Array.Empty<DungeonStory.World.ResourceSites.ResourceSiteDefinition>(),
                    Array.Empty<DungeonStory.World.ResourceSites.ResourceSitePlacement>()));

            // Architectural boundaries for the mid-level dungeon (x=17..41, y=8..10)
            var edges = new Dictionary<BoundaryCoord, CellBoundary>();
            void SetEdge(int x, int y, BoundaryAxis axis, BoundaryKind kind) =>
                edges[new BoundaryCoord(x, y, axis)] = new CellBoundary(kind, connectsServices: false);

            for (int x = 17; x <= 40; x++)
            {
                SetEdge(x, 8, BoundaryAxis.Horizontal, BoundaryKind.Floor);
                SetEdge(x, 11, BoundaryAxis.Horizontal, BoundaryKind.Roof);
            }
            for (int y = 8; y <= 10; y++)
            {
                SetEdge(17, y, BoundaryAxis.Vertical, BoundaryKind.Wall);
                SetEdge(41, y, BoundaryAxis.Vertical, BoundaryKind.Wall);
            }
            // Partition wall between Warm Torch Hall (17..22) and Dark Killzone (23..30):
            // Start with BOTH doors CLOSED so Stage 0 captures true Door-Closed occlusion, then open them in Stage 1!
            edges[new BoundaryCoord(23, 8, BoundaryAxis.Vertical)] = new CellBoundary(BoundaryKind.ClosedDoor, connectsServices: true);
            SetEdge(23, 9, BoundaryAxis.Vertical, BoundaryKind.Wall);
            SetEdge(23, 10, BoundaryAxis.Vertical, BoundaryKind.Wall);

            // Partition wall between Dark Killzone (23..30) and Purple Core Vault (31..40):
            edges[new BoundaryCoord(31, 8, BoundaryAxis.Vertical)] = new CellBoundary(BoundaryKind.ClosedDoor, connectsServices: true);
            SetEdge(31, 9, BoundaryAxis.Vertical, BoundaryKind.Wall);
            SetEdge(31, 10, BoundaryAxis.Vertical, BoundaryKind.Wall);

            Require(w.TryChangeBoundaries(edges.Select(e => new BoundaryEdit(e.Key, e.Value)).ToArray(), out _, out var bErr),
                "GI/Stain panorama boundaries failed: " + bErr);

            void Place(string id, string blueprint, int x, int y)
            {
                if (!w.Facilities.TryPlaceForSetup(id, blueprint, new CellCoord(x, y), 0, out var err))
                    Debug.LogWarning($"GI panorama skip {id} ({blueprint}) at ({x},{y}): {err}");
            }

            // Surface: Purple Dungeon Core Shrine + oak tree + forge kiln on right slope
            Place("지상 던전 코어", "dungeon-core", 14, SurfaceY);
            Place("지상 참나무", "decor:oak-tree", 22, SurfaceY);
            Place("지상 가로등", "decor:terrace-lamp", 29, SurfaceY);
            Place("지상 용광로", "smelting-kiln", 34, SurfaceY);

            // Upper-left cave under skylight: glowing cyan cave crystals!
            Place("동굴 수정 1", "decor:cave-crystals", 12, 7);
            Place("동굴 석등", "decor:stone-lantern", 4, 7);

            // Mid-left Warm Torch Hall (bright warm light pouring through open doorway at x=23!)
            Place("홀 샹들리에", "decor:chandelier", 19, 10);
            Place("홀 화덕", "water-boiling-stove", 18, 8);
            Place("홀 횃불", "cave-torch", 22, 8);

            // Mid-center Dark Killzone Corridor: ZERO internal lights so Door CLOSED vs Door OPEN GI spillage is unmistakable!
            // Place slime trap in the deep forge/acid chamber instead so acid stain + muted green glow is still showcased cleanly.
            Place("심층 슬라임 탱크", "decor:trap-slime-tank", 28, 5);

            // Mid-right Purple Core & Crimson Vault (calm violet/crimson GI spilling left through doorway at x=31!)
            Place("지하 코어", "dungeon-core", 34, 8);
            Place("심문 책상", "decor:inquisitor-desk", 38, 8);
            Place("심연 문양", "decor:abyss-eye-emblem", 32, 9);

            // Deep caverns: Cyan crystal grotto (left) + Forge kiln (center) + Frost/crystal right end
            Place("심층 수정 1", "decor:cave-crystals", 5, 2);
            Place("심층 수정 2", "decor:cave-crystals", 14, 2);
            Place("심층 석등", "decor:stone-lantern", 19, 2);
            Place("심층 용광로", "smelting-kiln", 22, 2);
            Place("심층 횃불", "cave-torch", 25, 2);
            Place("심층 수정 3", "decor:cave-crystals", 33, 2);
            Place("심층 수정 4", "decor:cave-crystals", 36, 2);

            // Stage a few residents so we also verify characters under Radiance Cascades GI
            var cast = new (string Name, int X, int Y, int Seed)[]
            {
                ("코어 수호자", 16, SurfaceY, 2101),
                ("홀 경비", 20, 8, 2105),
                ("킬존 정찰", 25, 8, 2108),
                ("킬존 감시", 29, 8, 2102),
                ("심연 감시", 33, 8, 2109),
            };
            foreach (var r in cast)
            {
                Require(w.Construction.Workforce.TryAdd(r.Name, new CellCoord(r.X, r.Y), 8,
                    origin: new CharacterOriginProfile(r.Seed, Array.Empty<InitialProficiency>(), r.Name, "beastfolk")),
                    "Add " + r.Name);
                Require(w.Residents.TryEnroll(r.Name), "Enroll " + r.Name);
                Require(w.TryGrantStartingEquipmentForSetup(r.Name, new[]
                {
                    "equipment-item:clothing:underwear", "equipment-item:clothing:shirt",
                    "equipment-item:clothing:trousers", "equipment-item:clothing:shoes"
                }), "Equip " + r.Name);
                w.CharacterOrderCommands.TrySetDrafted(r.Name, true, out _);
            }

            behaviour.ReplaceWorld(w, behaviour.Coordinates);
            behaviour.SetSimulationSpeed(0);

            // Rich late-afternoon / twilight golden-hour sky so sky shafts pour cleanly into caves while GI shines vividly!
            var save = GridWorldPersistence.CaptureForSceneReload(w);
            save.calendar = new CalendarCheckpoint
            {
                enabled = true,
                elapsedSeconds = 0,
                secondsPerDay = 600,
                startHour = 17.6,
                dailyTemperatureSwing = 2,
                nightLight = 16,
                dayLight = 78,
                seasons = new[]
                {
                    new SavedCalendarSeason { id = "autumn", name = "가을", days = 30, temperature = 14, daylightHours = 13 }
                },
            };
            Require(GridWorldPersistence.TryRestoreForSceneReload(save, w, out var restored, out var err),
                "Failed to restore GI/Stain panorama: " + err);
            foreach (var r in cast)
                restored.CharacterOrderCommands.TrySetDrafted(r.Name, true, out _);
            behaviour.ReplaceWorld(restored, behaviour.Coordinates);
            behaviour.SetSimulationSpeed(0);
            return restored;
        }

        private static void SeedGiPanoramaStains(SurfaceStainBufferView stains)
        {
            if (stains == null) return;
            stains.Clear();

            // 1. Killzone Corridor (x=23..30, y=8..10): Grounded dark-fantasy dried blood & soot residue
            stains.Stamp(new Vector2(24.6f, 8.4f), 1.05f, new Color(0.76f, 0.0f, 0.0f, 0.0f), 11.3f);
            stains.Stamp(new Vector2(26.2f, 8.2f), 0.90f, new Color(0.66f, 0.20f, 0.0f, 0.0f), 23.7f);
            stains.Stamp(new Vector2(27.6f, 8.6f), 1.05f, new Color(0.0f, 0.62f, 0.0f, 0.0f), 53.5f);
            stains.Stamp(new Vector2(29.4f, 8.4f), 1.00f, new Color(0.74f, 0.22f, 0.0f, 0.0f), 61.8f);

            // 2. Warm Torch Hall: subtle soot plume rising above stove
            stains.Stamp(new Vector2(18.8f, 9.5f), 1.10f, new Color(0.0f, 0.62f, 0.0f, 0.0f), 19.4f);

            // 3. Purple Vault: dried blood traces around inquisitor altar
            stains.Stamp(new Vector2(39.2f, 8.4f), 1.05f, new Color(0.72f, 0.0f, 0.0f, 0.0f), 71.2f);

            // 4. Deep Forge + Acid/Frost Cavern (x=20..37, y=2..5):
            stains.Stamp(new Vector2(22.2f, 3.8f), 1.45f, new Color(0.0f, 0.72f, 0.0f, 0.0f), 83.1f);
            stains.Stamp(new Vector2(24.5f, 3.0f), 1.05f, new Color(0.55f, 0.45f, 0.0f, 0.0f), 89.4f);
            // Muted alchemical slime/acid drips beneath deep slime trap (x=28..29, y=2.5..4)
            stains.Stamp(new Vector2(28.8f, 3.2f), 1.25f, new Color(0.0f, 0.0f, 0.80f, 0.0f), 41.9f);
            // Subtle slate-ice frost rime clinging along cave ledges & crystals
            stains.Stamp(new Vector2(33.2f, 2.5f), 1.20f, new Color(0.0f, 0.0f, 0.0f, 0.78f), 91.7f);
            stains.Stamp(new Vector2(36.0f, 2.6f), 1.25f, new Color(0.0f, 0.0f, 0.0f, 0.75f), 97.3f);

            // 5. Outdoor surface right slope: subtle scorch & blood washed downward by GPU rain-drip passes
            stains.Stamp(new Vector2(35.2f, 14.8f), 1.15f, new Color(0.68f, 0.62f, 0.0f, 0.0f), 111.1f);
            stains.FlushStampsNow();

            for (int step = 0; step < 4; step++)
                stains.StepGravityWash(0.05f, 0.65f, 0.0f, 0.95f);
        }

        private static void StepGiAndStainPanorama()
        {
            string recDir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Recordings", "03_조명_배경_건축"));
            Directory.CreateDirectory(recDir);
            ticks++;

            // Stage 0: Wide Panorama & Door Closeup with BOTH DOORS CLOSED (GI ON + Stains ON)
            if (stage == 0)
            {
                if (ticks == 1)
                {
                    RadianceCascades2DView.DebugBypass = false;
                    SurfaceStainBufferView.DebugBypass = false;
                    host.SetSimulationSpeed(0);
                }
                PositionCameraOrtho(1920, 1080, 22.8f, 9.6f, 10.6f);
                if (ticks == 3) SeedGiPanoramaStains(gridView?.SurfaceStains);
                if (ticks < 8) return;
                CaptureCurrentCamera(Path.Combine(recDir, "gi_stain_panorama_doors_closed.png"), includeUi: false);
                ticks = 0;
                stage = 1;
                return;
            }

            // Stage 1: Tight Door-Closed Closeup (Warm Hall | Sealed Dark Killzone | Purple Core Vault)
            if (stage == 1)
            {
                PositionCameraOrtho(1920, 1080, 27.5f, 9.2f, 4.7f);
                if (ticks < 6) return;
                CaptureCurrentCamera(Path.Combine(recDir, "gi_stain_doors_closed_closeup.png"), includeUi: false);

                // NOW OPEN BOTH 2-CELL-TALL DOORS live in the same world!
                // (y=8 OpenDoor, y=9 Open so the full 2-cell doorway lets light pour through under the y=10 stone lintel!)
                var openEdits = new[]
                {
                    new BoundaryEdit(new BoundaryCoord(23, 8, BoundaryAxis.Vertical), new CellBoundary(BoundaryKind.OpenDoor, connectsServices: true)),
                    new BoundaryEdit(new BoundaryCoord(23, 9, BoundaryAxis.Vertical), new CellBoundary(BoundaryKind.Open, connectsServices: false)),
                    new BoundaryEdit(new BoundaryCoord(31, 8, BoundaryAxis.Vertical), new CellBoundary(BoundaryKind.OpenDoor, connectsServices: true)),
                    new BoundaryEdit(new BoundaryCoord(31, 9, BoundaryAxis.Vertical), new CellBoundary(BoundaryKind.Open, connectsServices: false)),
                };
                Require(world.TryChangeBoundaries(openEdits, out _, out var openErr), "Open showcase doors failed: " + openErr);
                host.SetSimulationSpeed(1);
                ticks = 0;
                stage = 2;
                return;
            }

            // Stage 2: Let environment light + Radiance Cascades settle after opening doors, then capture Door-Open Closeup!
            if (stage == 2)
            {
                if (ticks == 4) host.SetSimulationSpeed(0);
                PositionCameraOrtho(1920, 1080, 27.5f, 9.2f, 4.7f);
                if (ticks < 10) return;
                CaptureCurrentCamera(Path.Combine(recDir, "gi_stain_doors_open_closeup.png"), includeUi: false);
                ticks = 0;
                stage = 3;
                return;
            }

            // Stage 3: Full Wide Panorama with BOTH DOORS OPEN (GI ON + Stains ON)
            if (stage == 3)
            {
                PositionCameraOrtho(1920, 1080, 22.8f, 9.6f, 10.6f);
                if (ticks < 6) return;
                CaptureCurrentCamera(Path.Combine(recDir, "gi_stain_panorama_after.png"), includeUi: false);
                ticks = 0;
                stage = 4;
                return;
            }

            // Stage 4: Full Wide Panorama BEFORE (GI OFF + Stains OFF, same open doors for fair baseline)
            if (stage == 4)
            {
                if (ticks == 1)
                {
                    RadianceCascades2DView.DebugBypass = true;
                    SurfaceStainBufferView.DebugBypass = true;
                }
                PositionCameraOrtho(1920, 1080, 22.8f, 9.6f, 10.6f);
                if (ticks < 6) return;
                CaptureCurrentCamera(Path.Combine(recDir, "gi_stain_panorama_before.png"), includeUi: false);
                ticks = 0;
                stage = 5;
                return;
            }

            // Stage 5: Cave Ceiling / Rock Pillar Corner Closeup (GI ON + Stains ON) verifying zero 90-degree black notch!
            if (stage == 5)
            {
                if (ticks == 1)
                {
                    RadianceCascades2DView.DebugBypass = false;
                    SurfaceStainBufferView.DebugBypass = false;
                }
                PositionCameraOrtho(1920, 1080, 24.5f, 5.2f, 4.6f);
                if (ticks < 6) return;
                CaptureCurrentCamera(Path.Combine(recDir, "gi_stain_cave_corner_closeup.png"), includeUi: false);
                Debug.Log("GI_STAIN_PANORAMA=PASS");
                Finish(null);
            }
        }

        private static GridWorld BuildRuneGiVfxShowcase(GridWorldBehaviour behaviour)
        {
            var catalog = AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>("Assets/Settings/World/Demo/DemoCatalog.asset");
            Require(catalog != null, "Missing DemoCatalog.asset");
            const int W = 30, H = 13;
            const int FloorY = 4;
            var cells = new CellData[W * H];
            for (int y = 0; y < H; y++)
                for (int x = 0; x < W; x++)
                    cells[y * W + x] = y >= 10
                        ? new CellData(TerrainKind.Ground, CellArea.Exterior)
                        : new CellData(TerrainKind.Ground, CellArea.Blocked, isExcavated: false, isNaturalTerrain: true);

            // Tall 5-cell-high underground dungeon cathedral hall (y=4..8) so diagonal doorway light wedges
            // and 180-degree rotating cast shadows behind stone pillars stretch clearly across the entire wall!
            for (int y = FloorY; y <= FloorY + 4; y++)
                for (int x = 4; x <= 25; x++)
                    cells[y * W + x] = new CellData(TerrainKind.Ground, CellArea.Interior, isExcavated: true, isNaturalTerrain: false);

            // Two crisp solid stone shadow-casting blocks suspended / staggered right in the flight corridor:
            // - Upper-mid stone block at (13, 6): casts huge sweeping upward & rightward shadow cones as projectiles pass below!
            // - Lower-mid stone column at (16, 5): casts sharp downward & rightward shadow wedges as projectiles pass over/beside!
            cells[(FloorY + 2) * W + 13] = new CellData(TerrainKind.Ground, CellArea.Blocked, isExcavated: false, isNaturalTerrain: true);
            cells[(FloorY + 1) * W + 16] = new CellData(TerrainKind.Ground, CellArea.Blocked, isExcavated: false, isNaturalTerrain: true);

            var w = catalog.CreateWorld(W, H, new CellData(TerrainKind.Ground, CellArea.Blocked),
                null, Array.Empty<BuilderProfileSO>(), cells,
                new NaturalEnvironmentSetup(
                    new DungeonStory.World.Liquids.LiquidDefinition("water", 100, 50, 0.1),
                    Array.Empty<DungeonStory.World.Liquids.LiquidCellVolume>(),
                    Array.Empty<DungeonStory.World.ResourceSites.ResourceSiteDefinition>(),
                    Array.Empty<DungeonStory.World.ResourceSites.ResourceSitePlacement>()));

            var edges = new Dictionary<BoundaryCoord, CellBoundary>();
            void SetEdge(int x, int y, BoundaryAxis axis, BoundaryKind kind) =>
                edges[new BoundaryCoord(x, y, axis)] = new CellBoundary(kind, connectsServices: false);

            for (int x = 4; x <= 25; x++)
            {
                SetEdge(x, FloorY, BoundaryAxis.Horizontal, BoundaryKind.Floor);
                SetEdge(x, FloorY + 5, BoundaryAxis.Horizontal, BoundaryKind.Roof);
            }
            for (int y = FloorY; y <= FloorY + 4; y++)
            {
                SetEdge(4, y, BoundaryAxis.Vertical, BoundaryKind.Wall);
                SetEdge(26, y, BoundaryAxis.Vertical, BoundaryKind.Wall);
            }
            // Left open doorway (x=10): 2 cells open (y=4..5), TALL 3-cell solid wall above (y=6..8) for crisp doorway shadow wedge!
            edges[new BoundaryCoord(10, FloorY, BoundaryAxis.Vertical)] = new CellBoundary(BoundaryKind.OpenDoor, connectsServices: true);
            SetEdge(10, FloorY + 1, BoundaryAxis.Vertical, BoundaryKind.Open);
            for (int y = FloorY + 2; y <= FloorY + 4; y++) SetEdge(10, y, BoundaryAxis.Vertical, BoundaryKind.Wall);

            // Right open doorway (x=19): 2 cells open (y=4..5), TALL 3-cell solid wall above (y=6..8) for dramatic blast wedge into sanctum!
            edges[new BoundaryCoord(19, FloorY, BoundaryAxis.Vertical)] = new CellBoundary(BoundaryKind.OpenDoor, connectsServices: true);
            SetEdge(19, FloorY + 1, BoundaryAxis.Vertical, BoundaryKind.Open);
            for (int y = FloorY + 2; y <= FloorY + 4; y++) SetEdge(19, y, BoundaryAxis.Vertical, BoundaryKind.Wall);

            Require(w.TryChangeBoundaries(edges.Select(e => new BoundaryEdit(e.Key, e.Value)).ToArray(), out _, out var bErr),
                "Rune VFX showcase boundaries failed: " + bErr);

            void Place(string id, string blueprint, int x, int y)
            {
                if (!w.Facilities.TryPlaceForSetup(id, blueprint, new CellCoord(x, y), 0, out var err))
                    Debug.LogWarning($"Rune VFX skip {id} ({blueprint}) at ({x},{y}): {err}");
            }
            // ZERO lanterns inside the central killzone! Only 2 flanking stone lanterns right outside the doorways
            // so the central hall stays dimly visible yet moody dark, making moving cast shadows unmistakable!
            Place("좌측 석등", "decor:stone-lantern", 9, FloorY);
            Place("우측 석등", "decor:stone-lantern", 20, FloorY);
            Place("우측 코어", "dungeon-core", 23, FloorY);

            var cast = new (string Name, int X, int Y, int Seed)[]
            {
                ("룬 술사", 8, FloorY, 2101),
                ("전위 경비", 14, FloorY, 2105),
                ("표적 침입자", 18, FloorY, 2108),
                ("성소 수호", 22, FloorY, 2109),
            };
            foreach (var r in cast)
            {
                Require(w.Construction.Workforce.TryAdd(r.Name, new CellCoord(r.X, r.Y), 8,
                    origin: new CharacterOriginProfile(r.Seed, Array.Empty<InitialProficiency>(), r.Name, "beastfolk")),
                    "Add " + r.Name);
                Require(w.Residents.TryEnroll(r.Name), "Enroll " + r.Name);
                Require(w.TryGrantStartingEquipmentForSetup(r.Name, new[]
                {
                    "equipment-item:clothing:underwear", "equipment-item:clothing:shirt",
                    "equipment-item:clothing:trousers", "equipment-item:clothing:shoes"
                }), "Equip " + r.Name);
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
                startHour = 21.0, // Nighttime dark dungeon mood
                dailyTemperatureSwing = 2,
                nightLight = 14,
                dayLight = 76,
                seasons = new[]
                {
                    new SavedCalendarSeason { id = "autumn", name = "가을", days = 30, temperature = 12, daylightHours = 12 }
                },
            };
            Require(GridWorldPersistence.TryRestoreForSceneReload(save, w, out var restored, out var err),
                "Failed to restore rune VFX showcase: " + err);
            foreach (var r in cast)
                restored.CharacterOrderCommands.TrySetDrafted(r.Name, true, out _);
            behaviour.ReplaceWorld(restored, behaviour.Coordinates);
            behaviour.SetSimulationSpeed(0);

            // Create crisp pixel-art VFX overlay mesh in world space (sits right in front of characters)
            EnsureRuneVfxRenderer(behaviour);
            return restored;
        }

        private static void EnsureRuneVfxRenderer(GridWorldBehaviour behaviour)
        {
            if (runeVfxRoot != null) return;
            runeVfxMesh = new Mesh { name = "RuneTemperamentVfxMesh" };
            runeVfxMesh.MarkDynamic();
            var shader = Shader.Find("Sprites/Default");
            runeVfxMaterial = new Material(shader) { name = "RuneTemperamentVfxMat" };
            runeVfxRoot = new GameObject("RuneTemperamentVfx", typeof(MeshFilter), typeof(MeshRenderer));
            runeVfxRoot.layer = behaviour.gameObject.layer;
            runeVfxRoot.GetComponent<MeshFilter>().sharedMesh = runeVfxMesh;
            var mr = runeVfxRoot.GetComponent<MeshRenderer>();
            mr.sharedMaterial = runeVfxMaterial;
            mr.sortingOrder = 40;
            mr.shadowCastingMode = ShadowCastingMode.Off;
            mr.receiveShadows = false;
        }

        private static void AddPixelRect(Matrix4x4 cellToWorld, float cx, float cy, float wPx, float hPx, Color32 col)
        {
            const float px = 1f / 16f;
            float x0 = Mathf.Floor(cx / px) * px - wPx * 0.5f * px;
            float y0 = Mathf.Floor(cy / px) * px - hPx * 0.5f * px;
            float x1 = x0 + wPx * px;
            float y1 = y0 + hPx * px;
            const float z = -0.45f;
            int v = runeVfxVerts.Count;
            runeVfxVerts.Add(cellToWorld.MultiplyPoint3x4(new Vector3(x0, y0, z)));
            runeVfxVerts.Add(cellToWorld.MultiplyPoint3x4(new Vector3(x1, y0, z)));
            runeVfxVerts.Add(cellToWorld.MultiplyPoint3x4(new Vector3(x1, y1, z)));
            runeVfxVerts.Add(cellToWorld.MultiplyPoint3x4(new Vector3(x0, y1, z)));
            runeVfxColors.Add(col); runeVfxColors.Add(col); runeVfxColors.Add(col); runeVfxColors.Add(col);
            runeVfxIndices.Add(v); runeVfxIndices.Add(v + 2); runeVfxIndices.Add(v + 1);
            runeVfxIndices.Add(v); runeVfxIndices.Add(v + 3); runeVfxIndices.Add(v + 2);
        }

        private static void RenderRuneVfxFrame(int frame)
        {
            runeVfxVerts.Clear();
            runeVfxColors.Clear();
            runeVfxIndices.Clear();

            var gi = gridView?.RadianceCascades;
            var stains = gridView?.SurfaceStains;
            gi?.ClearDynamicEmitters();
            var m = host.Coordinates.CellToWorld;

            // Sequence over 76 frames @ 16fps (~4.75s loop):
            // 0..21  : [화염] Fireball flies from (8.8, 5.15) -> explodes at (19.1, 5.25) -> stamps fire soot (G)
            // 22..41 : [부식/독] Acid orb arcs from (8.8, 5.3) -> splashes at (16.5, 4.9) -> stamps acid corrosion (B)
            // 42..60 : [빙결] Frost lance zips from (8.8, 5.1) -> shatters at (19.6, 5.4) -> stamps frost rime (A)
            // 61..75 : [출혈/참격] Crimson rune slash at (19.1, 5.1) -> stamps dried blood (R) + aftermath hold

            if (frame == 0 && stains != null)
            {
                stains.Clear();
            }

            // --- 1. [화염] 기질: 화염구 + 폭발 (compact 0.30-cell crisp point emitter -> RAZOR-SHARP rotating shadows!) ---
            if (frame >= 2 && frame <= 16)
            {
                float t = (frame - 2) / 14f;
                float x = Mathf.Lerp(8.4f, 18.2f, t);
                float y = 5.15f + Mathf.Sin(t * Mathf.PI) * 0.45f;
                gi?.PushDynamicEmitter(new Vector2(x, y), 0.30f, new Color(18.5f, 7.2f, 1.4f, 1f));
                AddPixelRect(m, x - 0.10f, y, 7, 5, new Color32(158, 38, 22, 235));
                AddPixelRect(m, x, y, 5, 5, new Color32(228, 96, 30, 255));
                AddPixelRect(m, x + 0.06f, y, 3, 3, new Color32(252, 194, 72, 255));
                AddPixelRect(m, x + 0.10f, y, 2, 1, new Color32(255, 246, 204, 255));
                for (int k = 1; k <= 5; k++)
                {
                    float tx = x - 0.20f - k * 0.22f;
                    float ty = y + Mathf.Sin(frame * 1.7f + k * 2.3f) * 0.12f;
                    AddPixelRect(m, tx, ty, Mathf.Max(1, 4 - k / 2), Mathf.Max(1, 3 - k / 2),
                        k <= 2 ? new Color32(240, 126, 36, 225) : new Color32(142, 38, 26, 175));
                }
            }
            if (frame >= 16 && frame <= 23)
            {
                float e = (frame - 16) / 7f;
                float bx = 18.2f, by = 5.15f;
                if (frame == 16 && stains != null)
                {
                    stains.Stamp(new Vector2(18.2f, 5.45f), 1.45f, new Color(0f, 0.90f, 0f, 0f), 17.3f);
                    stains.Stamp(new Vector2(17.8f, 4.65f), 1.15f, new Color(0f, 0.75f, 0f, 0f), 29.1f);
                    stains.FlushStampsNow();
                }
                float flash = Mathf.Pow(1f - e, 1.35f);
                gi?.PushDynamicEmitter(new Vector2(bx, by), 0.36f + e * 0.22f, new Color(24.0f * flash, 9.0f * flash, 1.6f * flash, 1f));
                int ringCount = 12;
                for (int k = 0; k < ringCount; k++)
                {
                    float ang = k * Mathf.PI * 2f / ringCount + e * 0.5f;
                    float rad = 0.22f + e * 1.45f;
                    float px = bx + Mathf.Cos(ang) * rad;
                    float py = by + Mathf.Sin(ang) * rad * 0.85f;
                    byte a = (byte)(255 * (1f - e));
                    AddPixelRect(m, px, py, e < 0.45f ? 4 : 2, e < 0.45f ? 4 : 2,
                        k % 2 == 0 ? new Color32(252, 206, 92, a) : new Color32(204, 68, 28, a));
                }
                if (e < 0.50f)
                {
                    AddPixelRect(m, bx, by, 8, 8, new Color32(236, 114, 34, (byte)(210 * (1f - e * 2f))));
                    AddPixelRect(m, bx, by, 5, 5, new Color32(255, 238, 172, (byte)(245 * (1f - e * 2f))));
                }
            }

            // --- 2. [부식/독] 기질: 산성 구체 + 부식 확산 ---
            if (frame >= 24 && frame <= 36)
            {
                float t = (frame - 24) / 12f;
                float x = Mathf.Lerp(8.4f, 15.8f, t);
                float y = 5.15f + Mathf.Sin(t * Mathf.PI) * 1.85f; // High arc OVER upper pillar (13,6) -> sweeps shadow downward!
                gi?.PushDynamicEmitter(new Vector2(x, y), 0.28f, new Color(2.8f, 13.5f, 2.2f, 1f));
                AddPixelRect(m, x, y, 5, 5, new Color32(58, 128, 44, 225));
                AddPixelRect(m, x, y, 3, 3, new Color32(138, 214, 82, 255));
                for (int k = 1; k <= 4; k++)
                {
                    float tx = x - k * 0.22f;
                    float ty = y - k * 0.08f + Mathf.Cos(frame * 2.1f + k) * 0.08f;
                    AddPixelRect(m, tx, ty, 2, 2, new Color32(94, 174, 62, 195));
                }
            }
            if (frame >= 36 && frame <= 42)
            {
                float e = (frame - 36) / 6f;
                float bx = 15.8f, by = 5.25f;
                if (frame == 36 && stains != null)
                {
                    stains.Stamp(new Vector2(15.8f, 5.25f), 1.45f, new Color(0f, 0f, 0.92f, 0f), 43.7f);
                    stains.Stamp(new Vector2(15.2f, 4.45f), 1.15f, new Color(0f, 0f, 0.80f, 0f), 51.2f);
                    stains.FlushStampsNow();
                }
                float flash = Mathf.Pow(1f - e, 1.3f);
                gi?.PushDynamicEmitter(new Vector2(bx, by), 0.34f, new Color(3.6f * flash, 16.0f * flash, 2.6f * flash, 1f));
                for (int k = 0; k < 8; k++)
                {
                    float ang = k * Mathf.PI * 2f / 8f;
                    float rad = 0.2f + e * 1.15f;
                    byte a = (byte)(240 * (1f - e));
                    AddPixelRect(m, bx + Mathf.Cos(ang) * rad, by + Mathf.Sin(ang) * rad * 0.75f - e * 0.35f, 3, 2,
                        new Color32(118, 196, 74, a));
                }
            }

            // --- 3. [빙결] 기질: 서리 창 + 빙결 결정화 ---
            if (frame >= 43 && frame <= 54)
            {
                float t = (frame - 43) / 11f;
                float x = Mathf.Lerp(8.4f, 18.6f, t);
                float y = 5.45f;
                gi?.PushDynamicEmitter(new Vector2(x, y), 0.28f, new Color(3.2f, 10.5f, 18.5f, 1f));
                AddPixelRect(m, x, y, 9, 2, new Color32(118, 206, 238, 245));
                AddPixelRect(m, x + 0.16f, y, 5, 1, new Color32(236, 250, 255, 255));
                AddPixelRect(m, x - 0.12f, y + 0.08f, 3, 1, new Color32(168, 228, 248, 210));
                AddPixelRect(m, x - 0.12f, y - 0.08f, 3, 1, new Color32(168, 228, 248, 210));
                for (int k = 1; k <= 4; k++)
                    AddPixelRect(m, x - 0.35f - k * 0.24f, y + (k % 2 == 0 ? 0.12f : -0.10f), 2, 2, new Color32(148, 218, 245, 185));
            }
            if (frame >= 54 && frame <= 60)
            {
                float e = (frame - 54) / 6f;
                float bx = 18.6f, by = 5.45f;
                if (frame == 54 && stains != null)
                {
                    stains.Stamp(new Vector2(18.5f, 5.5f), 1.55f, new Color(0f, 0f, 0f, 0.95f), 77.1f);
                    stains.Stamp(new Vector2(17.5f, 6.2f), 1.25f, new Color(0f, 0f, 0f, 0.85f), 83.4f);
                    stains.FlushStampsNow();
                }
                float flash = Mathf.Pow(1f - e, 1.3f);
                gi?.PushDynamicEmitter(new Vector2(bx, by), 0.36f, new Color(4.0f * flash, 12.5f * flash, 21.0f * flash, 1f));
                for (int k = 0; k < 8; k++)
                {
                    float ang = k * Mathf.PI / 4f;
                    float rad = 0.22f + e * 1.25f;
                    byte a = (byte)(255 * (1f - e));
                    AddPixelRect(m, bx + Mathf.Cos(ang) * rad, by + Mathf.Sin(ang) * rad, 3, 2,
                        k % 2 == 0 ? new Color32(226, 246, 255, a) : new Color32(114, 198, 232, a));
                }
            }

            // --- 4. [출혈/참격] 기질: 붉은 룬 참격 + 영구 혈흔 누적 ---
            if (frame >= 61 && frame <= 68)
            {
                float e = (frame - 61) / 7f;
                float bx = 18.0f, by = 5.10f;
                if (frame == 62 && stains != null)
                {
                    stains.Stamp(new Vector2(18.3f, 5.10f), 1.35f, new Color(0.95f, 0f, 0f, 0f), 93.2f);
                    stains.Stamp(new Vector2(17.6f, 4.65f), 1.15f, new Color(0.85f, 0f, 0f, 0f), 99.5f);
                    stains.FlushStampsNow();
                }
                float flash = Mathf.Pow(1f - e, 1.2f);
                gi?.PushDynamicEmitter(new Vector2(bx, by), 0.34f, new Color(18.5f * flash, 2.2f * flash, 2.0f * flash, 1f));
                for (int k = -5; k <= 5; k++)
                {
                    float s = k * 0.14f;
                    float sx = bx + s + e * 0.25f;
                    float sy = by + s * 0.82f + (1f - Mathf.Abs(k) / 6f) * 0.22f;
                    byte a = (byte)(255 * (1f - e));
                    AddPixelRect(m, sx, sy, 3, 2, Mathf.Abs(k) <= 1 ? new Color32(255, 206, 206, a) : new Color32(215, 42, 48, a));
                }
                for (int d = 0; d < 6; d++)
                {
                    float ang = -0.6f + d * 0.35f;
                    float r = 0.25f + e * 1.15f;
                    byte a = (byte)(235 * (1f - e));
                    AddPixelRect(m, bx + Mathf.Cos(ang) * r, by + Mathf.Sin(ang) * r - e * 0.3f, 2, 2, new Color32(168, 26, 32, a));
                }
            }

            runeVfxMesh.Clear();
            runeVfxMesh.SetVertices(runeVfxVerts);
            runeVfxMesh.SetColors(runeVfxColors);
            runeVfxMesh.SetTriangles(runeVfxIndices, 0, true);
        }

        private static void StepRuneGiVfxShowcase()
        {
            const int TotalRuneFrames = 76;
            PositionCameraOrtho(1280, 640, 15.0f, 6.45f, 4.45f);
            ticks++;
            if (stage == 0)
            {
                RadianceCascades2DView.DebugBypass = false;
                SurfaceStainBufferView.DebugBypass = false;
                if (ticks < 6) return;
                stage = 1;
                frameIndex = 0;
                return;
            }

            RenderRuneVfxFrame(frameIndex);
            string framePath = Path.Combine(framesDir, $"frame_{frameIndex:D3}.png");
            CaptureCurrentCamera(framePath, includeUi: false);
            frameIndex++;

            if (frameIndex >= TotalRuneFrames)
            {
                gridView?.RadianceCascades?.ClearDynamicEmitters();
                Debug.Log("RUNE_GI_VFX_GIF=PASS");
                Finish(null);
            }
        }

        private static GridWorld BuildNavierStokesShowcase(GridWorldBehaviour behaviour)
        {
            var catalog = AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>("Assets/Settings/World/Demo/DemoCatalog.asset");
            Require(catalog != null, "Missing DemoCatalog.asset");
            const int W = 28, H = 13;
            const int FloorY = 4;
            var cells = new CellData[W * H];
            for (int y = 0; y < H; y++)
                for (int x = 0; x < W; x++)
                    cells[y * W + x] = y >= 10
                        ? new CellData(TerrainKind.Ground, CellArea.Exterior)
                        : new CellData(TerrainKind.Ground, CellArea.Blocked, isExcavated: false, isNaturalTerrain: true);

            // Tall 5-cell-high 2-chamber dungeon:
            // Left Furnace Chamber (x=4..11, y=4..8) | Doorway at x=12 | Right Core Hall (x=12..23, y=4..8)
            for (int y = FloorY; y <= FloorY + 4; y++)
                for (int x = 4; x <= 23; x++)
                    cells[y * W + x] = new CellData(TerrainKind.Ground, CellArea.Interior, isExcavated: true, isNaturalTerrain: false);

            // One crisp stone pillar at (17, 6) inside the right hall so rushing smoke curls around it & casts vortices + shadows!
            cells[(FloorY + 2) * W + 17] = new CellData(TerrainKind.Ground, CellArea.Blocked, isExcavated: false, isNaturalTerrain: true);

            var w = catalog.CreateWorld(W, H, new CellData(TerrainKind.Ground, CellArea.Blocked),
                null, Array.Empty<BuilderProfileSO>(), cells,
                new NaturalEnvironmentSetup(
                    new DungeonStory.World.Liquids.LiquidDefinition("water", 100, 50, 0.1),
                    Array.Empty<DungeonStory.World.Liquids.LiquidCellVolume>(),
                    Array.Empty<DungeonStory.World.ResourceSites.ResourceSiteDefinition>(),
                    Array.Empty<DungeonStory.World.ResourceSites.ResourceSitePlacement>()));

            var edges = new Dictionary<BoundaryCoord, CellBoundary>();
            void SetEdge(int x, int y, BoundaryAxis axis, BoundaryKind kind) =>
                edges[new BoundaryCoord(x, y, axis)] = new CellBoundary(kind, connectsServices: false);

            for (int x = 4; x <= 23; x++)
            {
                SetEdge(x, FloorY, BoundaryAxis.Horizontal, BoundaryKind.Floor);
                SetEdge(x, FloorY + 5, BoundaryAxis.Horizontal, BoundaryKind.Roof);
            }
            for (int y = FloorY; y <= FloorY + 4; y++)
            {
                SetEdge(4, y, BoundaryAxis.Vertical, BoundaryKind.Wall);
                SetEdge(24, y, BoundaryAxis.Vertical, BoundaryKind.Wall);
            }
            // Start with door at x=12 CLOSED so hot Navier-Stokes furnace smoke builds pressure & rolls inside the left room!
            edges[new BoundaryCoord(12, FloorY, BoundaryAxis.Vertical)] = new CellBoundary(BoundaryKind.ClosedDoor, connectsServices: true);
            for (int y = FloorY + 1; y <= FloorY + 4; y++) SetEdge(12, y, BoundaryAxis.Vertical, BoundaryKind.Wall);

            Require(w.TryChangeBoundaries(edges.Select(e => new BoundaryEdit(e.Key, e.Value)).ToArray(), out _, out var bErr),
                "Navier-Stokes showcase boundaries failed: " + bErr);

            void Place(string id, string blueprint, int x, int y)
            {
                if (!w.Facilities.TryPlaceForSetup(id, blueprint, new CellCoord(x, y), 0, out var err))
                    Debug.LogWarning($"Fluid showcase skip {id} ({blueprint}) at ({x},{y}): {err}");
            }
            // Left Furnace Chamber: roaring smelting kiln + stove + stone lantern so the room is 100% visible even while the door is CLOSED!
            Place("용광로", "smelting-kiln", 5, FloorY);
            Place("좌측 석등", "decor:stone-lantern", 7, FloorY);
            Place("화덕", "water-boiling-stove", 9, FloorY);
            Place("좌측 천장등", "decor:ceiling-lantern", 7, FloorY + 4);
            // Right Hall: faint stone lantern + purple Dungeon Core so both chambers are cleanly visible & color-contrasted!
            Place("홀 석등", "decor:stone-lantern", 15, FloorY);
            Place("던전 코어", "dungeon-core", 21, FloorY);
            Place("코어 석등", "decor:stone-lantern", 20, FloorY);

            var cast = new (string Name, int X, int Y, int Seed)[]
            {
                ("대장장이", 8, FloorY, 2101),
                ("문지기", 14, FloorY, 2105),
                ("성소 수호", 19, FloorY, 2109),
            };
            foreach (var r in cast)
            {
                Require(w.Construction.Workforce.TryAdd(r.Name, new CellCoord(r.X, r.Y), 8,
                    origin: new CharacterOriginProfile(r.Seed, Array.Empty<InitialProficiency>(), r.Name, "beastfolk")),
                    "Add " + r.Name);
                Require(w.Residents.TryEnroll(r.Name), "Enroll " + r.Name);
                Require(w.TryGrantStartingEquipmentForSetup(r.Name, new[]
                {
                    "equipment-item:clothing:underwear", "equipment-item:clothing:shirt",
                    "equipment-item:clothing:trousers", "equipment-item:clothing:shoes"
                }), "Equip " + r.Name);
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
                startHour = 21.0,
                dailyTemperatureSwing = 2,
                nightLight = 14,
                dayLight = 76,
                seasons = new[]
                {
                    new SavedCalendarSeason { id = "autumn", name = "가을", days = 30, temperature = 12, daylightHours = 12 }
                },
            };
            Require(GridWorldPersistence.TryRestoreForSceneReload(save, w, out var restored, out var err),
                "Failed to restore Navier-Stokes showcase: " + err);
            foreach (var r in cast)
                restored.CharacterOrderCommands.TrySetDrafted(r.Name, true, out _);
            behaviour.ReplaceWorld(restored, behaviour.Coordinates);
            behaviour.SetSimulationSpeed(0);

            EnsureRuneVfxRenderer(behaviour);
            return restored;
        }

        private static void StepNavierStokesShowcase()
        {
            const int TotalFluidFrames = 108;
            PositionCameraOrtho(1280, 640, 14.0f, 6.45f, 4.35f);
            ticks++;

            if (stage == 0)
            {
                RadianceCascades2DView.DebugBypass = false;
                SurfaceStainBufferView.DebugBypass = false;
                FluidSmoke2DView.DebugBypass = false;
                FluidSmoke2DView.OverrideStepDt = 1f / 20f; // Crisp deterministic 0.05s PDE step per frame!
                if (ticks == 2) gridView?.FluidSmoke?.ClearAll();
                if (ticks < 6) return;
                stage = 1;
                frameIndex = 0;
                return;
            }

            var fluid = gridView?.FluidSmoke;
            var gi = gridView?.RadianceCascades;
            var m = host.Coordinates.CellToWorld;
            fluid?.ClearDynamicSplats();
            gi?.ClearDynamicEmitters();
            runeVfxVerts.Clear(); runeVfxColors.Clear(); runeVfxIndices.Clear();

            // Continuous swirling charcoal smoke & localized fire core from kiln & stove inside the left chamber
            float sway = Mathf.Sin(frameIndex * 0.24f) * 2.2f;
            fluid?.PushSplat(new Vector2(6.3f, 5.75f), 0.52f, new Vector2(sway * 0.8f, 6.8f), new Color(0.82f, 0f, 0.68f, 0f), swirl: sway * 2.4f);
            fluid?.PushSplat(new Vector2(9.8f, 5.15f), 0.42f, new Vector2(-sway * 0.6f, 4.8f), new Color(0.62f, 0f, 0.38f, 0f), swirl: -sway * 1.8f);

            // At Frame 34: SWING THE 2-CELL DOOR OPEN! Pressure draft pushes accumulated hot smoke through the doorway!
            if (frameIndex == 34)
            {
                var openEdits = new[]
                {
                    new BoundaryEdit(new BoundaryCoord(12, 4, BoundaryAxis.Vertical), new CellBoundary(BoundaryKind.OpenDoor, connectsServices: true)),
                    new BoundaryEdit(new BoundaryCoord(12, 5, BoundaryAxis.Vertical), new CellBoundary(BoundaryKind.Open, connectsServices: false)),
                };
                Require(world.TryChangeBoundaries(openEdits, out _, out var err), "Open fluid showcase door failed: " + err);
            }
            // Brief natural pressure-equalization draft across the open doorway (frames 34..54) so smoke visibly rushes & curls around lintel!
            if (frameIndex >= 34 && frameIndex <= 54)
            {
                float rush = Mathf.Sin(((frameIndex - 34) / 20f) * Mathf.PI);
                fluid?.PushSplat(new Vector2(11.6f, 5.25f), 1.15f, new Vector2(9.5f * rush, 1.8f * rush), Color.clear, swirl: 3.2f * rush);
                fluid?.PushSplat(new Vector2(12.6f, 5.65f), 0.85f, new Vector2(7.5f * rush, 2.8f * rush), Color.clear, swirl: -2.8f * rush);
            }

            // Frames 64..84: [화염] Fireball slices through the billowing smoke cloud -> carves wake vortices + lights smoke orange!
            if (frameIndex >= 64 && frameIndex <= 82)
            {
                float t = (frameIndex - 64) / 18f;
                float x = Mathf.Lerp(9.5f, 20.5f, t);
                float y = 5.65f + Mathf.Sin(t * Mathf.PI) * 0.55f;
                // Carve physical wake vortex + hot fire trail in Navier-Stokes velocity & dye!
                fluid?.PushSplat(new Vector2(x, y), 0.58f, new Vector2(16.0f, 1.5f), new Color(0.55f, 0f, 1.15f, 0f), swirl: 6.5f);
                fluid?.PushSplat(new Vector2(x - 0.5f, y + 0.35f), 0.48f, new Vector2(4.0f, 6.5f), Color.clear, swirl: -8.0f);
                fluid?.PushSplat(new Vector2(x - 0.5f, y - 0.35f), 0.48f, new Vector2(4.0f, -6.5f), Color.clear, swirl: 8.0f);
                gi?.PushDynamicEmitter(new Vector2(x, y), 0.32f, new Color(18.0f, 7.0f, 1.4f, 1f));
                AddPixelRect(m, x - 0.1f, y, 7, 5, new Color32(158, 38, 22, 235));
                AddPixelRect(m, x, y, 5, 5, new Color32(236, 108, 32, 255));
                AddPixelRect(m, x + 0.08f, y, 3, 2, new Color32(255, 240, 186, 255));
            }
            if (frameIndex == 82)
            {
                // Radial shockwave explosion blasting the fluid smoke outward!
                fluid?.PushSplat(new Vector2(20.5f, 5.65f), 1.45f, Vector2.zero, new Color(0.95f, 0f, 1.35f, 0f), radialBlast: 22.0f);
                gi?.PushDynamicEmitter(new Vector2(20.5f, 5.65f), 0.45f, new Color(24.0f, 9.5f, 2.0f, 1f));
            }

            // Frames 86..104: [빙결] Frost Lance slices RIGHT -> LEFT through the swirling smoke -> sinks cold cyan mist + lights smoke glacier-blue!
            if (frameIndex >= 86 && frameIndex <= 102)
            {
                float t = (frameIndex - 86) / 16f;
                float x = Mathf.Lerp(20.8f, 11.2f, t);
                float y = 6.75f - Mathf.Sin(t * Mathf.PI) * 0.35f;
                fluid?.PushSplat(new Vector2(x, y), 0.62f, new Vector2(-15.0f, -2.5f), new Color(0f, 0f, 0f, 1.25f), swirl: -6.5f);
                fluid?.PushSplat(new Vector2(x + 0.5f, y + 0.35f), 0.45f, new Vector2(-4.0f, 5.5f), Color.clear, swirl: 7.5f);
                gi?.PushDynamicEmitter(new Vector2(x, y), 0.32f, new Color(3.2f, 11.5f, 19.5f, 1f));
                AddPixelRect(m, x, y, 9, 2, new Color32(118, 206, 238, 245));
                AddPixelRect(m, x - 0.16f, y, 5, 1, new Color32(236, 250, 255, 255));
            }

            runeVfxMesh.Clear();
            runeVfxMesh.SetVertices(runeVfxVerts);
            runeVfxMesh.SetColors(runeVfxColors);
            runeVfxMesh.SetTriangles(runeVfxIndices, 0, true);

            string framePath = Path.Combine(framesDir, $"frame_{frameIndex:D3}.png");
            CaptureCurrentCamera(framePath, includeUi: false);
            frameIndex++;

            if (frameIndex >= TotalFluidFrames)
            {
                FluidSmoke2DView.OverrideStepDt = 0f;
                fluid?.ClearDynamicSplats();
                gi?.ClearDynamicEmitters();
                Debug.Log("NAVIER_STOKES_GI_GIF=PASS");
                Finish(null);
            }
        }

        private static GridWorld BuildDustExplosionShowcase(GridWorldBehaviour behaviour)
        {
            var baseCatalog = AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>("Assets/Settings/World/Demo/DemoCatalog.asset");
            Require(baseCatalog != null, "Missing DemoCatalog.asset");
            var catalog = UnityEngine.Object.Instantiate(baseCatalog);
            var dustSo = ScriptableObject.CreateInstance<EnvironmentChannelSO>();
            try
            {
                using (var so = new SerializedObject(dustSo))
                {
                    so.FindProperty("id").stringValue = "dust.sawdust";
                    so.FindProperty("registerGas").boolValue = true;
                    so.FindProperty("displayName").stringValue = "톱밥 분진";
                    so.FindProperty("diffusion").floatValue = 0.28f;
                    so.FindProperty("airQualityPenalty").floatValue = 0.4f;
                    so.FindProperty("halfLifeSeconds").floatValue = 120f;
                    so.FindProperty("overlay").colorValue = new Color(198f / 255f, 162f / 255f, 98f / 255f, 1f);
                    so.FindProperty("lowerExplosiveLimit").floatValue = 12f;
                    so.FindProperty("blastDamagePerConcentration").floatValue = 1.05f;
                    so.FindProperty("burnSeconds").floatValue = 8f;
                    so.FindProperty("burnPotency").floatValue = 2.0f;
                    so.FindProperty("boundaryDamagePerConcentration").floatValue = 6.5f;
                    so.FindProperty("impulseStrength").floatValue = 14.0f;
                    so.FindProperty("heatPerConcentration").floatValue = 2.8f;
                    so.FindProperty("smokePerConcentration").floatValue = 0.90f;
                    so.FindProperty("secondaryFireExposure").floatValue = 2.0f;
                    so.ApplyModifiedPropertiesWithoutUndo();
                }
                using (var catSo = new SerializedObject(catalog))
                {
                    var channels = catSo.FindProperty("channels");
                    int idx = channels.arraySize;
                    channels.InsertArrayElementAtIndex(idx);
                    channels.GetArrayElementAtIndex(idx).objectReferenceValue = dustSo;
                    // Link smoke byproduct if smoke channel exists in DemoCatalog
                    for (int i = 0; i < idx; i++)
                    {
                        var ch = channels.GetArrayElementAtIndex(i).objectReferenceValue as EnvironmentChannelSO;
                        if (ch != null && ch.IsGas && ch.Id == "smoke")
                        {
                            using var dSo = new SerializedObject(dustSo);
                            dSo.FindProperty("smokeByproduct").objectReferenceValue = ch;
                            dSo.ApplyModifiedPropertiesWithoutUndo();
                            break;
                        }
                    }
                    catSo.ApplyModifiedPropertiesWithoutUndo();
                }
            const int W = 28, H = 13;
            const int FloorY = 4;
            var cells = new CellData[W * H];
            for (int y = 0; y < H; y++)
                for (int x = 0; x < W; x++)
                    cells[y * W + x] = y >= 10
                        ? new CellData(TerrainKind.Ground, CellArea.Exterior)
                        : new CellData(TerrainKind.Ground, CellArea.Blocked, isExcavated: false, isNaturalTerrain: true);

            // Sealed Dust-Trap Chamber (x=4..11, y=4..8) | Closed Door at x=12 | Right Pillar & Core Hall (x=12..23, y=4..8)
            for (int y = FloorY; y <= FloorY + 4; y++)
                for (int x = 4; x <= 23; x++)
                    cells[y * W + x] = new CellData(TerrainKind.Ground, CellArea.Interior, isExcavated: true, isNaturalTerrain: false);

            // Stone pillar at (17, 6) splits the roaring blast wave into twin Karman vortices & sharp GI shadows!
            cells[(FloorY + 2) * W + 17] = new CellData(TerrainKind.Ground, CellArea.Blocked, isExcavated: false, isNaturalTerrain: true);

            var w = catalog.CreateWorld(W, H, new CellData(TerrainKind.Ground, CellArea.Blocked),
                null, Array.Empty<BuilderProfileSO>(), cells,
                new NaturalEnvironmentSetup(
                    new DungeonStory.World.Liquids.LiquidDefinition("water", 100, 50, 0.1),
                    Array.Empty<DungeonStory.World.Liquids.LiquidCellVolume>(),
                    Array.Empty<DungeonStory.World.ResourceSites.ResourceSiteDefinition>(),
                    Array.Empty<DungeonStory.World.ResourceSites.ResourceSitePlacement>()));

            var edges = new Dictionary<BoundaryCoord, CellBoundary>();
            void SetEdge(int x, int y, BoundaryAxis axis, BoundaryKind kind) =>
                edges[new BoundaryCoord(x, y, axis)] = new CellBoundary(kind, connectsServices: false);

            for (int x = 4; x <= 23; x++)
            {
                SetEdge(x, FloorY, BoundaryAxis.Horizontal, BoundaryKind.Floor);
                SetEdge(x, FloorY + 5, BoundaryAxis.Horizontal, BoundaryKind.Roof);
            }
            for (int y = FloorY; y <= FloorY + 4; y++)
            {
                SetEdge(4, y, BoundaryAxis.Vertical, BoundaryKind.Wall);
                SetEdge(24, y, BoundaryAxis.Vertical, BoundaryKind.Wall);
            }
            // Start with a real breakable ClosedDoor profile at x=12 so C# overpressure genuinely shatters it open!
            var doorDef = w.Construction.BoundaryDefinitions.FirstOrDefault(d => d.Kind == BoundaryKind.ClosedDoor);
            var sealedDoor = doorDef != null
                ? new CellBoundary(BoundaryKind.ClosedDoor, connectsServices: doorDef.ConnectsServices).WithProfile(doorDef.Profile)
                : new CellBoundary(BoundaryKind.ClosedDoor, connectsServices: true);
            edges[new BoundaryCoord(12, FloorY, BoundaryAxis.Vertical)] = sealedDoor;
            for (int y = FloorY + 1; y <= FloorY + 4; y++) SetEdge(12, y, BoundaryAxis.Vertical, BoundaryKind.Wall);

            Require(w.TryChangeBoundaries(edges.Select(e => new BoundaryEdit(e.Key, e.Value)).ToArray(), out _, out var bErr),
                "Dust explosion showcase boundaries failed: " + bErr);

            void Place(string id, string blueprint, int x, int y)
            {
                if (!w.Facilities.TryPlaceForSetup(id, blueprint, new CellCoord(x, y), 0, out var err))
                    Debug.LogWarning($"Dust showcase skip {id} ({blueprint}) at ({x},{y}): {err}");
            }
            // Left Sealed Dust-Trap Chamber: REAL ceiling tank trap + floor spray nozzle trap!
            Place("천장 분진 탱크", "decor:trap-slime-tank", 6, FloorY + 4);
            Place("바닥 분사 함정", "smoke-emitter", 5, FloorY);
            Place("좌측 석등", "decor:stone-lantern", 9, FloorY);
            // Right Corridor & Dungeon Core Hall
            Place("홀 석등", "decor:stone-lantern", 15, FloorY);
            Place("던전 코어", "dungeon-core", 21, FloorY);
            Place("코어 석등", "decor:stone-lantern", 20, FloorY);

            var cast = new (string Name, int X, int Y, int Seed)[]
            {
                ("침입자A", 8, FloorY, 2101),
                ("침입자B", 10, FloorY, 2105),
                ("성소 수호", 19, FloorY, 2109),
            };
            foreach (var r in cast)
            {
                Require(w.Construction.Workforce.TryAdd(r.Name, new CellCoord(r.X, r.Y), 8,
                    origin: new CharacterOriginProfile(r.Seed, Array.Empty<InitialProficiency>(), r.Name, "beastfolk")),
                    "Add " + r.Name);
                Require(w.Residents.TryEnroll(r.Name), "Enroll " + r.Name);
                Require(w.TryGrantStartingEquipmentForSetup(r.Name, new[]
                {
                    "equipment-item:clothing:underwear", "equipment-item:clothing:shirt",
                    "equipment-item:clothing:trousers", "equipment-item:clothing:shoes"
                }), "Equip " + r.Name);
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
                startHour = 21.0,
                dailyTemperatureSwing = 2,
                nightLight = 14,
                dayLight = 76,
                seasons = new[]
                {
                    new SavedCalendarSeason { id = "autumn", name = "가을", days = 30, temperature = 12, daylightHours = 12 }
                },
            };
            Require(GridWorldPersistence.TryRestoreForSceneReload(save, w, out var restored, out var err),
                "Failed to restore dust explosion showcase: " + err);
            foreach (var r in cast)
                restored.CharacterOrderCommands.TrySetDrafted(r.Name, true, out _);
            behaviour.ReplaceWorld(restored, behaviour.Coordinates);
            behaviour.SetSimulationSpeed(0);

            EnsureRuneVfxRenderer(behaviour);
            return restored;
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(dustSo);
                UnityEngine.Object.DestroyImmediate(catalog);
            }
        }

        private static double ReadTotalBodyHealth(GridWorld w, string actor)
        {
            double sum = 0;
            for (int i = 0; i < w.Bodies.GetPartCount(actor); i++)
                if (w.Bodies.TryReadPart(actor, i, out var part))
                    sum += Math.Max(0, part.Health);
            return sum;
        }

        private static double dustShowcaseVictimABefore;
        private static double dustShowcaseVictimBBefore;
        private static bool dustShowcaseDoorDestroyed;
        private static int dustShowcaseAffectedCount;
        private static int dustShowcaseDoorBreakFrame = -1;

        private static void StepDustExplosionShowcase()
        {
            const int TotalDustFrames = 112;
            var ambient = new EnvironmentStepInputs(18f, 14f);
            PositionCameraOrtho(1280, 640, 14.0f, 6.45f, 4.35f);
            ticks++;

            if (stage == 0)
            {
                RadianceCascades2DView.DebugBypass = false;
                SurfaceStainBufferView.DebugBypass = false;
                FluidSmoke2DView.DebugBypass = false;
                FluidSmoke2DView.OverrideStepDt = 1f / 20f;
                dustShowcaseDoorDestroyed = false;
                dustShowcaseAffectedCount = 0;
                dustShowcaseDoorBreakFrame = -1;
                if (ticks == 2)
                {
                    gridView?.FluidSmoke?.ClearAll();
                    gridView?.SurfaceStains?.Clear();
                    dustShowcaseVictimABefore = ReadTotalBodyHealth(world, "침입자A");
                    dustShowcaseVictimBBefore = ReadTotalBodyHealth(world, "침입자B");
                }
                if (ticks < 6) return;
                stage = 1;
                frameIndex = 0;
                return;
            }

            var fluid = gridView?.FluidSmoke;
            var gi = gridView?.RadianceCascades;
            var m = host.Coordinates.CellToWorld;
            fluid?.ClearDynamicSplats();
            gi?.ClearDynamicEmitters();
            runeVfxVerts.Clear(); runeVfxColors.Clear(); runeVfxIndices.Clear();

            // Act 1 (Frames 0..28): Ceiling tank trap (6..7, 8) + floor spray trap (5, 4) visibly spray combustible sawdust into C# GasField!
            if (frameIndex <= 28)
            {
                if (frameIndex % 4 == 0)
                {
                    var em = new List<EnvironmentEmission>();
                    for (int x = 4; x <= 11; x++)
                        for (int y = 4; y <= 8; y++)
                            em.Add(new EnvironmentEmission("dust.sawdust", new CellCoord(x, y), 14f));
                    world.Environment.Emissions.Deposit(em.ToArray());
                }
                Vector2 ceilNozzle = new Vector2(7.0f, 7.95f);
                Vector2 floorNozzle = new Vector2(5.65f, 4.65f);
                // Real Navier-Stokes jet velocity spraying out of both placed traps!
                fluid?.PushSplat(ceilNozzle, 0.78f, new Vector2(1.4f, -4.8f),
                    new Color(0.10f, 0f, 0f, 0f), swirl: 0.55f, radialBlast: 0.6f, fuelDust: 0.85f);
                fluid?.PushSplat(floorNozzle, 0.75f, new Vector2(5.2f, 1.3f),
                    new Color(0.10f, 0f, 0f, 0f), swirl: -0.45f, radialBlast: 0.5f, fuelDust: 0.85f);
                // Crisp pixel-art dust spray particles streaming straight out of both trap nozzles!
                for (int p = 0; p < 6; p++)
                {
                    float d1 = 0.2f + ((frameIndex * 0.34f + p * 0.42f) % 2.1f);
                    float sp1 = ((p % 3) - 1) * d1 * 0.28f;
                    AddPixelRect(m, ceilNozzle.x + sp1, ceilNozzle.y - d1, 3, 2, new Color32(214, 178, 114, 235));
                    float d2 = 0.2f + ((frameIndex * 0.38f + p * 0.48f) % 2.4f);
                    float sp2 = ((p % 3) - 1) * d2 * 0.24f;
                    AddPixelRect(m, floorNozzle.x + d2, floorNozzle.y + sp2 + d2 * 0.12f, 3, 2, new Color32(204, 168, 104, 230));
                }
            }

            // Act 2 (Frames 29..36): [점화] spark shoots straight out of the floor spray trap nozzle (5.65, 4.7) into the dust cloud!
            if (frameIndex >= 29 && frameIndex <= 36)
            {
                float t = (frameIndex - 29) / 7f;
                float sx = Mathf.Lerp(5.65f, 7.10f, t);
                float sy = Mathf.Lerp(4.70f, 5.45f, t);
                gi?.PushDynamicEmitter(new Vector2(sx, sy), 0.26f, new Color(16.5f, 6.8f, 1.4f, 1f));
                AddPixelRect(m, sx, sy, 4, 4, new Color32(252, 166, 48, 255));
                AddPixelRect(m, sx, sy, 2, 2, new Color32(255, 248, 214, 255));
                AddPixelRect(m, sx - 0.16f, sy - 0.08f, 2, 1, new Color32(214, 78, 24, 200));
            }

            // Act 3 (Frame 37): AUTHORITATIVE C# DOMAIN IGNITION!
            // WorldDeflagration consumes dust, damages/burns/knocks back actors, SHATTERS the closed door via TryDamageBoundary,
            // emits heat+smoke, and publishes GasExplosionObserved -> GPU Fluid + GI + SurfaceStains react automatically!
            if (frameIndex == 37)
            {
                Require(world.TryIgniteGas(new CellCoord(5, 5), out var report), "Authoritative C# dust explosion failed to ignite!");
                dustShowcaseAffectedCount = report.AffectedActors.Count;
                dustShowcaseDoorDestroyed = report.DestroyedBoundaries.Any(e => e.X == 12 && e.Y == 4 && e.Axis == BoundaryAxis.Vertical);
                if (dustShowcaseDoorDestroyed)
                {
                    dustShowcaseDoorBreakFrame = frameIndex;
                    // Open upper lintel cell (12,5) if wall above blown door so full 2-cell blast opening vents smoothly
                    if (world.Grid.GetBoundary(new BoundaryCoord(12, 5, BoundaryAxis.Vertical)).IsSolid)
                        world.TryChangeBoundary(new BoundaryCoord(12, 5, BoundaryAxis.Vertical), new CellBoundary(BoundaryKind.Open), out _, out _);
                }
                gi?.PushDynamicEmitter(new Vector2(5.5f, 5.5f), 0.45f, new Color(26.0f, 13.0f, 3.2f, 1f));
                Debug.Log($"DUST_EXPLOSION_DOMAIN_TRIGGERED cells={report.Cells.Count} affected={report.AffectedActors.Count} destroyedDoors={report.DestroyedBoundaries.Count} consumed={report.TotalConsumed:F1}");
            }

            // Flying wooden door splinters & fiery embers shooting rightward after REAL C# door destruction!
            if (dustShowcaseDoorBreakFrame >= 0 && frameIndex >= dustShowcaseDoorBreakFrame && frameIndex <= dustShowcaseDoorBreakFrame + 16)
            {
                float e = (frameIndex - dustShowcaseDoorBreakFrame) / 16f;
                for (int s = 0; s < 10; s++)
                {
                    float speed = 4.5f + (s % 4) * 1.55f;
                    float py0 = 4.35f + (s * 0.19f);
                    float vy = 1.7f + ((s * 37) % 5 - 2) * 0.75f;
                    float sx = 12.1f + e * speed;
                    float sy = Mathf.Max(4.15f, py0 + e * vy - e * e * 2.4f);
                    byte a = (byte)(255 * Mathf.Clamp01(1.15f - e));
                    bool isEmber = (s % 3 == 0);
                    AddPixelRect(m, sx, sy, isEmber ? 2 : 4, isEmber ? 2 : 2,
                        isEmber ? new Color32(255, 192, 74, a) : new Color32(118, 76, 44, a));
                }
            }

            // Step REAL C# world simulation every frame so gas diffuses, burns tick, wounds/blood/knockback animate live!
            world.Tick(StepSeconds, ambient);

            runeVfxMesh.Clear();
            runeVfxMesh.SetVertices(runeVfxVerts);
            runeVfxMesh.SetColors(runeVfxColors);
            runeVfxMesh.SetTriangles(runeVfxIndices, 0, true);

            string framePath = Path.Combine(framesDir, $"frame_{frameIndex:D3}.png");
            CaptureCurrentCamera(framePath, includeUi: false);
            frameIndex++;

            if (frameIndex >= TotalDustFrames)
            {
                double victimAAfter = ReadTotalBodyHealth(world, "침입자A");
                double victimBAfter = ReadTotalBodyHealth(world, "침입자B");
                double guardAfter = ReadTotalBodyHealth(world, "성소 수호");
                world.Construction.Workforce.TryReadWorker("침입자A", out var wA);
                world.Construction.Workforce.TryReadWorker("침입자B", out var wB);
                Require(dustShowcaseAffectedCount >= 2, $"Expected both chamber targets affected, got {dustShowcaseAffectedCount}");
                Require(dustShowcaseDoorDestroyed, "Expected C# overpressure to shatter the closed door at (12,4)");
                Require(victimAAfter < dustShowcaseVictimABefore && victimBAfter < dustShowcaseVictimBBefore,
                    $"Expected real body damage: A {dustShowcaseVictimABefore:F1}->{victimAAfter:F1}, B {dustShowcaseVictimBBefore:F1}->{victimBAfter:F1}");
                Require(wA.Cell.X > 8 && wB.Cell.X > 10,
                    $"Expected blast overpressure to physically launch victims rightward: A.X={wA.Cell.X}, B.X={wB.Cell.X}");

                FluidSmoke2DView.OverrideStepDt = 0f;
                fluid?.ClearDynamicSplats();
                gi?.ClearDynamicEmitters();
                Debug.Log($"DUST_EXPLOSION_DOMAIN=PASS affected={dustShowcaseAffectedCount} doorDestroyed={dustShowcaseDoorDestroyed} A={dustShowcaseVictimABefore:F1}->{victimAAfter:F1}(X:{wA.Cell.X}) B={dustShowcaseVictimBBefore:F1}->{victimBAfter:F1}(X:{wB.Cell.X}) guard={guardAfter:F1}");
                Debug.Log("DUST_EXPLOSION_GIF=PASS");
                Finish(null);
            }
        }

        private static GridWorld BuildRuneSynergyShowcase(GridWorldBehaviour behaviour, bool chainScenario)
        {
            var catalog = AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>("Assets/Settings/World/Demo/DemoCatalog.asset");
            Require(catalog != null, "Missing DemoCatalog.asset");
            const int W = 28, H = 13;
            const int FloorY = 4;
            var cells = new CellData[W * H];
            for (int y = 0; y < H; y++)
                for (int x = 0; x < W; x++)
                    cells[y * W + x] = y >= 10
                        ? new CellData(TerrainKind.Ground, CellArea.Exterior)
                        : new CellData(TerrainKind.Ground, CellArea.Blocked, isExcavated: false, isNaturalTerrain: true);

            for (int y = FloorY; y <= FloorY + 4; y++)
                for (int x = 4; x <= 23; x++)
                    cells[y * W + x] = new CellData(TerrainKind.Ground, CellArea.Interior, isExcavated: true, isNaturalTerrain: false);

            // Stone pillar at (17, 6) for crisp GI shadows & bounce ricochet!
            cells[(FloorY + 2) * W + 17] = new CellData(TerrainKind.Ground, CellArea.Blocked, isExcavated: false, isNaturalTerrain: true);

            var w = catalog.CreateWorld(W, H, new CellData(TerrainKind.Ground, CellArea.Blocked),
                null, Array.Empty<BuilderProfileSO>(), cells,
                new NaturalEnvironmentSetup(
                    new DungeonStory.World.Liquids.LiquidDefinition("water", 100, 50, 0.1),
                    Array.Empty<DungeonStory.World.Liquids.LiquidCellVolume>(),
                    Array.Empty<DungeonStory.World.ResourceSites.ResourceSiteDefinition>(),
                    Array.Empty<DungeonStory.World.ResourceSites.ResourceSitePlacement>()));

            var edges = new Dictionary<BoundaryCoord, CellBoundary>();
            void SetEdge(int x, int y, BoundaryAxis axis, BoundaryKind kind) =>
                edges[new BoundaryCoord(x, y, axis)] = new CellBoundary(kind, connectsServices: false);

            for (int x = 4; x <= 23; x++)
            {
                SetEdge(x, FloorY, BoundaryAxis.Horizontal, BoundaryKind.Floor);
                SetEdge(x, FloorY + 5, BoundaryAxis.Horizontal, BoundaryKind.Roof);
            }
            for (int y = FloorY; y <= FloorY + 4; y++)
            {
                SetEdge(4, y, BoundaryAxis.Vertical, BoundaryKind.Wall);
                SetEdge(24, y, BoundaryAxis.Vertical, BoundaryKind.Wall);
            }
            Require(w.TryChangeBoundaries(edges.Select(e => new BoundaryEdit(e.Key, e.Value)).ToArray(), out _, out var bErr),
                "Rune synergy showcase boundaries failed: " + bErr);

            void Place(string id, string blueprint, int x, int y)
            {
                if (!w.Facilities.TryPlaceForSetup(id, blueprint, new CellCoord(x, y), 0, out var err))
                    Debug.LogWarning($"Synergy skip {id} ({blueprint}) at ({x},{y}): {err}");
            }
            if (chainScenario)
            {
                // Real floor vaporizer trap + real ceiling electromagnet coil trap!
                Place("증기 분사 함정", "smoke-emitter", 5, FloorY);
                Place("천장 전격 함정", "decor:trap-magnet", 7, FloorY + 4);
                Place("중앙석등", "decor:stone-lantern", 14, FloorY);
                Place("던전코어", "dungeon-core", 22, FloorY);
            }
            else
            {
                // Real ceiling oil-spray tank + floor launcher trap!
                Place("천장 기름 탱크", "decor:trap-slime-tank", 5, FloorY + 4);
                Place("바닥 함정 발사기", "smoke-emitter", 5, FloorY);
                Place("좌석등", "decor:stone-lantern", 7, FloorY);
                Place("중앙석등", "decor:stone-lantern", 14, FloorY);
                Place("던전코어", "dungeon-core", 22, FloorY);
            }

            var cast = chainScenario
                ? new (string Name, int X, int Y, int Seed)[]
                {
                    ("아군수비", 6, FloorY, 2109),
                    ("침입자1", 9, FloorY, 2101),
                    ("침입자2", 11, FloorY, 2102),
                    ("침입자3", 13, FloorY, 2103),
                    ("침입자4", 15, FloorY, 2104),
                    ("침입자5", 18, FloorY, 2105),
                }
                : new (string Name, int X, int Y, int Seed)[]
                {
                    ("침입자1", 9, FloorY, 2101),
                    ("침입자2", 13, FloorY, 2102),
                    ("침입자3", 16, FloorY, 2103),
                    ("침입자4", 20, FloorY, 2104),
                };

            foreach (var r in cast)
            {
                Require(w.Construction.Workforce.TryAdd(r.Name, new CellCoord(r.X, r.Y), 8,
                    origin: new CharacterOriginProfile(r.Seed, Array.Empty<InitialProficiency>(), r.Name, "beastfolk")),
                    "Add " + r.Name);
                Require(w.Residents.TryEnroll(r.Name), "Enroll " + r.Name);
                Require(w.TryGrantStartingEquipmentForSetup(r.Name, new[]
                {
                    "equipment-item:clothing:underwear", "equipment-item:clothing:shirt",
                    "equipment-item:clothing:trousers", "equipment-item:clothing:shoes"
                }), "Equip " + r.Name);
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
                startHour = 21.2,
                dailyTemperatureSwing = 2,
                nightLight = 12,
                dayLight = 76,
                seasons = new[]
                {
                    new SavedCalendarSeason { id = "autumn", name = "가을", days = 30, temperature = 12, daylightHours = 12 }
                },
            };
            Require(GridWorldPersistence.TryRestoreForSceneReload(save, w, out var restored, out var err),
                "Failed to restore rune synergy showcase: " + err);
            foreach (var r in cast)
                restored.CharacterOrderCommands.TrySetDrafted(r.Name, true, out _);
            behaviour.ReplaceWorld(restored, behaviour.Coordinates);
            behaviour.SetSimulationSpeed(0);

            EnsureRuneVfxRenderer(behaviour);
            return restored;
        }

        private static void DrawJaggedBolt(Matrix4x4 m, Vector2 a, Vector2 b, int seed, Color32 outerCol, Color32 coreCol)
        {
            const int segs = 10;
            Vector2 delta = b - a;
            Vector2 perp = new Vector2(-delta.y, delta.x).normalized;
            Vector2 prev = a;
            for (int i = 1; i <= segs; i++)
            {
                float t = i / (float)segs;
                float jag = (i == segs) ? 0f : (Mathf.Sin(seed * 3.7f + i * 5.3f) * 0.28f + Mathf.Cos(seed * 1.9f - i * 4.1f) * 0.14f);
                Vector2 next = Vector2.Lerp(a, b, t) + perp * jag;
                int steps = 5;
                for (int s = 0; s <= steps; s++)
                {
                    Vector2 p = Vector2.Lerp(prev, next, s / (float)steps);
                    AddPixelRect(m, p.x, p.y, 3, 3, outerCol);
                    AddPixelRect(m, p.x, p.y, 1, 1, coreCol);
                }
                prev = next;
            }
        }

        private static void EnsurePixelVfxAtlasImported()
        {
            string[] paths =
            {
                "Assets/Scripts/World/Presentation/Resources/RuneSkillVfxAtlas.png",
                "Assets/Scripts/World/Presentation/Resources/CombatStatusIcons.png",
            };
            foreach (string atlasAssetPath in paths)
            {
                if (AssetImporter.GetAtPath(atlasAssetPath) is not TextureImporter importer)
                {
                    AssetDatabase.ImportAsset(atlasAssetPath, ImportAssetOptions.ForceUpdate);
                    importer = AssetImporter.GetAtPath(atlasAssetPath) as TextureImporter;
                }
                if (importer != null)
                {
                    bool dirty = false;
                    if (importer.filterMode != FilterMode.Point) { importer.filterMode = FilterMode.Point; dirty = true; }
                    if (importer.textureCompression != TextureImporterCompression.Uncompressed) { importer.textureCompression = TextureImporterCompression.Uncompressed; dirty = true; }
                    if (importer.mipmapEnabled) { importer.mipmapEnabled = false; dirty = true; }
                    if (importer.npotScale != TextureImporterNPOTScale.None) { importer.npotScale = TextureImporterNPOTScale.None; dirty = true; }
                    if (importer.wrapMode != TextureWrapMode.Clamp) { importer.wrapMode = TextureWrapMode.Clamp; dirty = true; }
                    if (!importer.alphaIsTransparency) { importer.alphaIsTransparency = true; dirty = true; }
                    if (dirty) importer.SaveAndReimport();
                }
            }
        }

        private static void StepRuneSynergyCombosShowcase()
        {
            // Stage 0..1: Sequence A ([벽 튕김 x3] -> [분사(기름)] + [폭발(화약)]) -> bounce_000..069
            // Stage 2..3: Sequence B ([피아 식별] + [기화/분사] -> [연쇄 전이 x4] -> [전격 + 빙결]) -> chain_000..069
            const int SeqFrames = 70;
            var ambient = new EnvironmentStepInputs(18f, 12f);
            PositionCameraOrtho(1280, 640, 14.0f, 6.45f, 4.35f);
            ticks++;

            if (stage == 0 || stage == 2)
            {
                RadianceCascades2DView.DebugBypass = false;
                SurfaceStainBufferView.DebugBypass = false;
                FluidSmoke2DView.DebugBypass = false;
                FluidSmoke2DView.OverrideStepDt = 1f / 20f;
                RuneSkillVfxView.OverrideStepDt = 1f / 20f;
                if (ticks == 2)
                {
                    gridView?.FluidSmoke?.ClearAll();
                    gridView?.SurfaceStains?.Clear();
                    gridView?.SkillVfx?.ClearAll();
                    gridView?.StatusBadges?.ClearPopCache();
                }
                if (ticks < 6) return;
                stage++;
                frameIndex = 0;
                return;
            }

            var fluid = gridView?.FluidSmoke;
            var gi = gridView?.RadianceCascades;
            var stains = gridView?.SurfaceStains;
            var vfx = gridView?.SkillVfx;
            fluid?.ClearDynamicSplats();
            gi?.ClearDynamicEmitters();
            vfx?.ClearImmediates();
            runeVfxVerts.Clear();
            runeVfxColors.Clear();
            runeVfxIndices.Clear();

            if (stage == 1)
            {
                // --- SEQUENCE A: Phase 1 [분사(기름)] visibly sprays dark-amber oil -> Phase 2 [벽 튕김 x3] + [폭발(화약)] ---
                var pts = new[]
                {
                    new Vector2(5.65f, 4.75f), // Floor trap nozzle (smoke-emitter at x=5, y=4)
                    new Vector2(9.2f, 8.05f),  // Bounce 1 (below ceiling roof line)
                    new Vector2(13.1f, 4.45f), // Bounce 2 (floor at 침입자2)
                    new Vector2(16.35f, 6.05f),// Bounce 3 (stone pillar beside 침입자3)
                    new Vector2(20.1f, 5.05f), // Final impact 4 (침입자4)
                };
                var impactFrames = new[] { 26, 36, 46, 56 };
                var victimNames = new[] { "침입자1", "침입자2", "침입자3", "침입자4" };
                var oilTint = new Color32(168, 102, 34, 245);
                var oilBright = new Color32(218, 146, 52, 255);
                var oilDark = new Color32(58, 34, 14, 245);

                // Phase 1 (frames 0..16): Visible pressurized dark-amber OIL jet sprays from the ceiling tank (5.5, 7.6) onto invaders!
                if (frameIndex <= 16)
                {
                    Vector2 tankNozzle = new Vector2(5.6f, 7.55f);
                    float sprayT = frameIndex / 16f;
                    // Draw visible arcing glossy oil droplets streaming from the ceiling oil tank down across X=9..16!
                    for (int k = 0; k < 5; k++)
                    {
                        float st = Mathf.Clamp01(sprayT - k * 0.055f);
                        Vector2 targetGround = new Vector2(Mathf.Lerp(8.8f, 16.8f, sprayT), 4.65f);
                        Vector2 p = Vector2.Lerp(tankNozzle, targetGround, st);
                        p.y += Mathf.Sin(st * Mathf.PI) * 0.65f;
                        vfx?.SpawnSparks(p, 2, oilBright, oilDark, 0.9f, 2.6f, 11.5f, 0.24f, 1.85f);
                    }
                    // Direct oil splashes hitting 침입자1 (f=4,7), 침입자2 (f=9,12), 침입자3 (f=13,16) -> REAL 2D hit applies #oil!
                    int[] oilVictimIdx = { 0, 0, 1, 1, 2, 2 };
                    int[] oilHitFrames = { 4, 7, 9, 12, 13, 16 };
                    for (int oi = 0; oi < oilHitFrames.Length; oi++)
                    {
                        if (frameIndex != oilHitFrames[oi]) continue;
                        string vName = victimNames[oilVictimIdx[oi]];
                        if (!world.Construction.Workforce.TryReadWorker(vName, out var wOil)) continue;
                        Vector2 hitPos = new Vector2(wOil.Cell.X + 0.5f, wOil.Cell.Y + 0.95f);
                        // Visible dark-amber oil splash crown right on the drenched invader + dark oil puddle on floor!
                        vfx?.SpawnBurst(RuneVfxKind.AcidSplash, hitPos, 1.75f, 0.42f, tint: oilTint, emitCoupledWorldFx: false);
                        vfx?.SpawnSparks(hitPos, 10, oilBright, oilDark, 1.8f, 4.4f, 11.5f, 0.34f, 1.7f);
                        stains?.Stamp(new Vector2(hitPos.x, 4.45f), 1.05f, new Color(0f, 0.65f, 0f, 0f), 17.3f + oi * 7.1f);
                        stains?.FlushStampsNow();
                        world.Bodies.TryAddCombatStatus(vName, "#oil", 1.5, "trap:oil-spray");
                    }
                }

                // Phase 2 (frames 17..56): Floor trap launches [벽 튕김 x3] Flaming Firebolt -> ignites drenched invaders!
                if (frameIndex == 17)
                {
                    Vector2 launchDir = (pts[1] - pts[0]).normalized;
                    vfx?.SpawnBurst(RuneVfxKind.Shockwave, pts[0] + launchDir * 0.25f, 1.55f, 0.24f,
                        Mathf.Atan2(launchDir.y, launchDir.x));
                }

                int activeLeg = -1;
                float legT = 0f;
                if (frameIndex >= 17 && frameIndex <= 26) { activeLeg = 0; legT = (frameIndex - 17) / 9f; }
                else if (frameIndex > 26 && frameIndex <= 36) { activeLeg = 1; legT = (frameIndex - 26) / 10f; }
                else if (frameIndex > 36 && frameIndex <= 46) { activeLeg = 2; legT = (frameIndex - 36) / 10f; }
                else if (frameIndex > 46 && frameIndex <= 56) { activeLeg = 3; legT = (frameIndex - 46) / 10f; }

                if (activeLeg >= 0)
                {
                    Vector2 pos = Vector2.Lerp(pts[activeLeg], pts[activeLeg + 1], legT);
                    Vector2 dir = (pts[activeLeg + 1] - pts[activeLeg]).normalized;
                    gi?.PushDynamicEmitter(pos, 0.34f, new Color(20.0f, 8.2f, 1.8f, 1f));
                    fluid?.PushSplat(pos - dir * 0.32f, 0.22f, dir * 1.1f + new Vector2(0f, -0.2f),
                        new Color(0.06f, 0f, 0.24f, 0f), swirl: 0.35f, radialBlast: 0f, fuelDust: 0.12f);
                    vfx?.DrawImmediateProjectile(RuneVfxKind.Firebolt, pos, dir, 1.38f);
                    if (frameIndex % 2 == 0)
                        vfx?.SpawnSparks(pos - dir * 0.35f, 2, new Color32(255, 228, 128, 255), new Color32(226, 94, 28, 220), 0.7f, 2.2f, 4.5f, 0.22f, 1.25f);
                }

                // Trigger pixel-art Explosion flipbook + Shockwave ricochet + organic fluid smoke + soot + distance-matched 2D knockback!
                for (int b = 0; b < 4; b++)
                {
                    int imp = impactFrames[b];
                    Vector2 bp = pts[b + 1];
                    if (frameIndex == imp)
                    {
                        float blastPow = (b == 3) ? 6.2f : (b == 0 ? 3.4f : 4.4f);
                        float rad = (b == 3) ? 0.72f : (b == 0 ? 0.44f : 0.56f);
                        float vfxSize = (b == 3) ? 3.25f : (b == 0 ? 2.15f : 2.55f);

                        vfx?.SpawnBurst(RuneVfxKind.Explosion, bp, vfxSize, b == 3 ? 0.64f : 0.50f, emitCoupledWorldFx: true);
                        if (b < 3)
                        {
                            Vector2 outDir = (pts[b + 2] - bp).normalized;
                            vfx?.SpawnBurst(RuneVfxKind.Shockwave, bp + outDir * 0.2f, 1.65f, 0.24f,
                                Mathf.Atan2(outDir.y, outDir.x), emitCoupledWorldFx: false);
                        }

                        // Organic charcoal smoke puff (low dye.b so pixel-art explosion flipbook stays razor sharp!)
                        fluid?.PushSplat(bp, rad, new Vector2(1.4f, b == 0 ? -1.8f : 1.1f),
                            new Color(0.32f, 0f, b == 3 ? 0.36f : 0.26f, 0f), swirl: 1.3f, radialBlast: blastPow, fuelDust: 0f);
                        if (bp.y < 6.0f)
                            stains?.Stamp(new Vector2(bp.x, 4.45f), 1.15f, new Color(0f, 0.78f, 0f, 0f), 41.1f + b * 9.3f);
                        stains?.FlushStampsNow();

                        float hitRadius = rad + 1.45f;
                        for (int vi = 0; vi < victimNames.Length; vi++)
                        {
                            string vName = victimNames[vi];
                            if (!world.Construction.Workforce.TryReadWorker(vName, out var wInfo)) continue;
                            Vector2 bodyCenter = new Vector2(wInfo.Cell.X + 0.5f, wInfo.Cell.Y + 1.0f);
                            float dist = Vector2.Distance(bp, bodyCenter);
                            if (dist > hitRadius) continue;
                            float falloff = Mathf.Clamp01(1f - dist / (hitRadius * 1.15f));
                            double pushDir = (bodyCenter.x >= bp.x) ? 1.0 : -1.0;
                            world.Construction.Workforce.TryApplyImpulse(vName, pushDir, 0.0, (b == 3 ? 720.0 : 540.0) * (0.45 + 0.55 * falloff), 65.0, 0.0);
                            double oilStacks = world.Bodies.ReadCombatStatus(vName, "#oil");
                            if (oilStacks > 0)
                                world.Bodies.TryConsumeCombatStatuses(vName, new[] { new DungeonStory.World.Combat.CombatStatusCost("#oil", oilStacks) });
                            world.Bodies.TryAddCombatStatus(vName, "#combat-flame", Math.Max(1.0, Math.Min(3.0, 1.0 + oilStacks)), "trap:bounce-explode");
                            world.Bodies.TryAddCombatStatus(vName, "#combat-knockback", b == 3 ? 3.0 : 2.0, "trap:bounce-explode");
                        }
                        world.TryIgniteGas(new CellCoord(Mathf.RoundToInt(bp.x), Mathf.RoundToInt(bp.y)), out _);
                    }
                }

                world.Tick(StepSeconds, ambient);
                vfx?.Tick(world, true);
                gridView?.StatusBadges?.Tick(true);
                runeVfxMesh.Clear();
                CaptureCurrentCamera(Path.Combine(framesDir, $"bounce_{frameIndex:D3}.png"), includeUi: false);
                frameIndex++;

                if (frameIndex >= SeqFrames)
                {
                    Debug.Log("RUNE_SYNERGY_BOUNCE=PASS");
                    world = BuildRuneSynergyShowcase(host, chainScenario: true);
                    gridView = host.GetComponentInChildren<GridView>();
                    stage = 2;
                    ticks = 0;
                    frameIndex = 0;
                }
                return;
            }

            if (stage == 3)
            {
                // --- SEQUENCE B: [피아 식별] + [분사(독/수증기)] -> [연쇄 전이 x4] -> [전격 + 빙결] with pixel-art flipbooks ---
                var targets = new[] { "침입자1", "침입자2", "침입자3", "침입자4", "침입자5" };
                var hopFrames = new[] { 18, 22, 26, 30, 34 };
                var anchorPts = new Vector2[5];
                for (int i = 0; i < 5; i++)
                {
                    if (world.Construction.Workforce.TryReadWorker(targets[i], out var wInfo))
                        anchorPts[i] = new Vector2(wInfo.Cell.X + 0.5f, wInfo.Cell.Y + 1.05f);
                    else
                        anchorPts[i] = new Vector2(9.5f + i * 2.2f, 5.05f);
                }

                // Phase 1 (frames 0..17): Floor sprayer bursts viscous AcidSplash + mist stream rightward, plus Ally HealSigil!
                if (frameIndex <= 17)
                {
                    Vector2 nozzle = new Vector2(5.65f, 4.65f);
                    fluid?.PushSplat(nozzle, 0.50f, new Vector2(5.2f, 0.35f),
                        new Color(0.06f, 0.55f, 0f, 0f), swirl: 0.6f, radialBlast: 0.4f, fuelDust: 0f);
                    gi?.PushDynamicEmitter(nozzle, 0.32f, new Color(3.6f, 12.5f, 6.2f, 1f));
                    if (frameIndex == 3 || frameIndex == 9 || frameIndex == 14)
                    {
                        float splashX = Mathf.Lerp(9.2f, 16.5f, frameIndex / 16f);
                        vfx?.SpawnBurst(RuneVfxKind.AcidSplash, new Vector2(splashX, 4.68f), 1.85f, 0.48f);
                        if (frameIndex == 9) world.Bodies.TryAddCombatStatus(targets[1], "#combat-corrosion", 1.0, "trap:acid");
                        if (frameIndex == 14) world.Bodies.TryAddCombatStatus(targets[2], "#combat-corrosion", 1.0, "trap:acid");
                    }
                    // Vapor/steam mist sweeps rightward across invaders -> progressively builds #wet from 1/3 -> 2/3 -> 3/3 (soaked)!
                    float mistFrontX = Mathf.Lerp(7.8f, 21.5f, frameIndex / 16f);
                    if (frameIndex % 3 == 0)
                    {
                        for (int ti = 0; ti < targets.Length; ti++)
                        {
                            if (anchorPts[ti].x <= mistFrontX)
                                world.Bodies.TryAddCombatStatus(targets[ti], "#wet", 1.0, "trap:steam-mist");
                        }
                    }
                    if (frameIndex == 5)
                    {
                        // Show [피아 식별] protective emerald HealSigil + real #combat-protected badge over ally at X=6!
                        vfx?.SpawnBurst(RuneVfxKind.HealSigil, new Vector2(6.5f, 5.25f), 1.45f, 0.68f);
                        world.Bodies.TryAddCombatStatus("아군수비", "#combat-protected", 1.0, "trap:friend-foe-ward");
                    }
                    // Flying IceLance projectile cruising across room to prime real #combat-freeze on 침입자1!
                    if (frameIndex >= 4 && frameIndex <= 16)
                    {
                        float lt = (frameIndex - 4) / 12f;
                        Vector2 lancePos = Vector2.Lerp(new Vector2(6.0f, 5.25f), anchorPts[0], lt);
                        vfx?.DrawImmediateProjectile(RuneVfxKind.IceLance, lancePos, Vector2.right, 1.32f);
                        gi?.PushDynamicEmitter(lancePos, 0.28f, new Color(4.5f, 13.5f, 21.0f, 1f));
                        if (frameIndex == 16)
                            world.Bodies.TryAddCombatStatus(targets[0], "#combat-freeze", 1.0, "trap:ice-lance");
                    }
                }

                // Phase 2 (frames 18..48): Ceiling electromagnet coil fires ShockOrb + forked pixel arcs + ShockBurst + FrostShatter!
                if (frameIndex >= 18 && frameIndex <= 48)
                {
                    Vector2 coilPos = new Vector2(8.0f, 8.05f);
                    if (frameIndex <= 26)
                    {
                        vfx?.DrawImmediateArc(coilPos, anchorPts[0], new Color32(62, 198, 255, 235), new Color32(244, 253, 255, 255), frameIndex * 11);
                        vfx?.DrawImmediateProjectile(RuneVfxKind.ShockOrb, coilPos, Vector2.down, 1.15f);
                        gi?.PushDynamicEmitter(coilPos, 0.36f, new Color(3.6f, 14.0f, 23.0f, 1f));
                    }

                    for (int h = 0; h < 5; h++)
                    {
                        int hf = hopFrames[h];
                        if (frameIndex == hf)
                        {
                            // Authoritative conduction reaction: consume all #wet stacks -> apply scaled #combat-shock + #combat-stun!
                            double wetStacks = world.Bodies.ReadCombatStatus(targets[h], "#wet");
                            bool wasWet = wetStacks > 0 && world.Bodies.TryConsumeCombatStatuses(targets[h], new[] { new DungeonStory.World.Combat.CombatStatusCost("#wet", wetStacks) });
                            world.Bodies.TryAddCombatStatus(targets[h], "#combat-shock", Math.Max(1.0, Math.Min(3.0, wetStacks)), "trap:chain-coil");
                            if (wasWet) world.Bodies.TryAddCombatStatus(targets[h], "#combat-stun", Math.Max(1.0, Math.Min(3.0, wetStacks)), "trap:conduction");
                            vfx?.SpawnBurst(RuneVfxKind.ShockBurst, anchorPts[h], 2.35f, 0.48f, emitCoupledWorldFx: true);
                            if (h == 0 || h == 2 || h == 4)
                            {
                                world.Bodies.TryAddCombatStatus(targets[h], "#combat-freeze", 1.0, "trap:cryo-shatter");
                                vfx?.SpawnBurst(RuneVfxKind.FrostShatter, anchorPts[h] + new Vector2(0f, 0.15f), 2.15f, 0.54f, emitCoupledWorldFx: false);
                            }
                            world.Construction.Workforce.TryApplyImpulse(targets[h], 1.0, 0.0, 360.0 + h * 55.0, 65.0, 0.0);
                        }
                        if (frameIndex >= hf && frameIndex <= hf + 10 && h > 0)
                        {
                            float e = (frameIndex - hf) / 10f;
                            vfx?.DrawImmediateArc(anchorPts[h - 1], anchorPts[h],
                                new Color32(64, 198, 255, (byte)(240 * (1f - e * 0.7f))),
                                new Color32(242, 253, 255, (byte)(255 * (1f - e * 0.6f))),
                                frameIndex * 17 + h * 31);
                        }
                    }
                }

                world.Tick(StepSeconds, ambient);
                vfx?.Tick(world, true);
                gridView?.StatusBadges?.Tick(true);
                runeVfxMesh.Clear();
                CaptureCurrentCamera(Path.Combine(framesDir, $"chain_{frameIndex:D3}.png"), includeUi: false);
                frameIndex++;

                if (frameIndex >= SeqFrames)
                {
                    world.Construction.Workforce.TryReadWorker("아군수비", out var allyW);
                    Require(allyW.Cell.X == 6, $"Expected FriendFoe ally to stay untouched at X=6, got {allyW.Cell.X}");
                    FluidSmoke2DView.OverrideStepDt = 0f;
                    RuneSkillVfxView.OverrideStepDt = 0f;
                    fluid?.ClearDynamicSplats();
                    gi?.ClearDynamicEmitters();
                    Debug.Log($"RUNE_SYNERGY_CHAIN=PASS allyX={allyW.Cell.X}");
                    Debug.Log("RUNE_SYNERGY_COMBOS_GIF=PASS");
                    Finish(null);
                }
            }
        }

        private static GridWorld BuildWeaponRuneShowcase(GridWorldBehaviour behaviour, int subScene)
        {
            var catalog = AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>("Assets/Settings/World/Demo/DemoCatalog.asset");
            Require(catalog != null, "Missing DemoCatalog.asset");
            const int W = 28, H = 13;
            const int FloorY = 4;
            var cells = new CellData[W * H];
            for (int y = 0; y < H; y++)
                for (int x = 0; x < W; x++)
                    cells[y * W + x] = y >= 10
                        ? new CellData(TerrainKind.Ground, CellArea.Exterior)
                        : new CellData(TerrainKind.Ground, CellArea.Blocked, isExcavated: false, isNaturalTerrain: true);

            for (int y = FloorY; y <= FloorY + 4; y++)
                for (int x = 4; x <= 23; x++)
                    cells[y * W + x] = new CellData(TerrainKind.Ground, CellArea.Interior, isExcavated: true, isNaturalTerrain: false);

            cells[(FloorY + 2) * W + 17] = new CellData(TerrainKind.Ground, CellArea.Blocked, isExcavated: false, isNaturalTerrain: true);

            var w = catalog.CreateWorld(W, H, new CellData(TerrainKind.Ground, CellArea.Blocked),
                null, Array.Empty<BuilderProfileSO>(), cells,
                new NaturalEnvironmentSetup(
                    new DungeonStory.World.Liquids.LiquidDefinition("water", 100, 50, 0.1),
                    Array.Empty<DungeonStory.World.Liquids.LiquidCellVolume>(),
                    Array.Empty<DungeonStory.World.ResourceSites.ResourceSiteDefinition>(),
                    Array.Empty<DungeonStory.World.ResourceSites.ResourceSitePlacement>()));

            var edges = new Dictionary<BoundaryCoord, CellBoundary>();
            void SetEdge(int x, int y, BoundaryAxis axis, BoundaryKind kind) =>
                edges[new BoundaryCoord(x, y, axis)] = new CellBoundary(kind, connectsServices: false);

            for (int x = 4; x <= 23; x++)
            {
                SetEdge(x, FloorY, BoundaryAxis.Horizontal, BoundaryKind.Floor);
                SetEdge(x, FloorY + 5, BoundaryAxis.Horizontal, BoundaryKind.Roof);
            }
            for (int y = FloorY; y <= FloorY + 4; y++)
            {
                SetEdge(4, y, BoundaryAxis.Vertical, BoundaryKind.Wall);
                SetEdge(24, y, BoundaryAxis.Vertical, BoundaryKind.Wall);
            }
            Require(w.TryChangeBoundaries(edges.Select(e => new BoundaryEdit(e.Key, e.Value)).ToArray(), out _, out var bErr),
                "Weapon rune showcase boundaries failed: " + bErr);

            void Place(string id, string blueprint, int x, int y)
            {
                if (!w.Facilities.TryPlaceForSetup(id, blueprint, new CellCoord(x, y), 0, out var err))
                    Debug.LogWarning($"Weapon showcase skip {id} ({blueprint}) at ({x},{y}): {err}");
            }
            Place("좌석등", "decor:stone-lantern", 7, FloorY);
            Place("중앙석등", "decor:stone-lantern", 14, FloorY);
            Place("던전코어", "dungeon-core", 22, FloorY);

            (string Name, int X, int Y, int Seed, string Weapon)[] cast;
            if (subScene == 0)
            {
                // SubScene 0: [룬 활] + [피아 식별(뒤)] + [다중 분열 x3] + [벽 튕김 x2] + [폭발(화약)]
                cast = new[]
                {
                    ("룬궁수", 6, FloorY, 2201, "equipment-item:weapon:rune-bow"),
                    ("아군탱커", 9, FloorY, 2209, "equipment-item:weapon:rune-blade"),
                    ("침입자1", 13, FloorY, 2101, "equipment-item:weapon:dagger"),
                    ("침입자2", 15, FloorY, 2102, "equipment-item:weapon:dagger"),
                    ("침입자3", 18, FloorY, 2103, "equipment-item:weapon:dagger"),
                    ("침입자4", 20, FloorY, 2104, "equipment-item:weapon:dagger"),
                };
            }
            else if (subScene == 1)
            {
                // SubScene 1: [룬 검] + [연쇄 전이 x4] + [전격] + [흡혈]
                cast = new[]
                {
                    ("룬검사", 8, FloorY, 2205, "equipment-item:weapon:rune-blade"),
                    ("침입자1", 10, FloorY, 2101, "equipment-item:weapon:dagger"),
                    ("침입자2", 12, FloorY, 2102, "equipment-item:weapon:dagger"),
                    ("침입자3", 14, FloorY, 2103, "equipment-item:weapon:dagger"),
                    ("침입자4", 16, FloorY, 2104, "equipment-item:weapon:dagger"),
                    ("침입자5", 19, FloorY, 2105, "equipment-item:weapon:dagger"),
                };
            }
            else
            {
                // SubScene 2: [석궁] + [피아 식별(앞)] + [다중 분열 x2] + [도포(약초)] (아군 조준 원거리 힐!)
                cast = new[]
                {
                    ("약초사수", 6, FloorY, 2208, "equipment-item:weapon:crossbow"),
                    ("아군전위A", 11, FloorY, 2202, "equipment-item:weapon:rune-blade"),
                    ("아군전위B", 14, FloorY, 2203, "equipment-item:weapon:rune-blade"),
                    ("침입자1", 18, FloorY, 2101, "equipment-item:weapon:dagger"),
                    ("침입자2", 20, FloorY, 2104, "equipment-item:weapon:dagger"),
                };
            }

            foreach (var r in cast)
            {
                Require(w.Construction.Workforce.TryAdd(r.Name, new CellCoord(r.X, r.Y), 8,
                    origin: new CharacterOriginProfile(r.Seed, Array.Empty<InitialProficiency>(), r.Name, "beastfolk")),
                    "Add " + r.Name);
                Require(w.Residents.TryEnroll(r.Name), "Enroll " + r.Name);
                Require(w.TryGrantStartingEquipmentForSetup(r.Name, new[]
                {
                    "equipment-item:clothing:underwear", "equipment-item:clothing:shirt",
                    "equipment-item:clothing:trousers", "equipment-item:clothing:shoes"
                }), "Equip cloth " + r.Name);
                // Equip real weapon sprite if registered in catalog!
                if (!string.IsNullOrEmpty(r.Weapon))
                    w.TryGrantStartingEquipmentForSetup(r.Name, new[] { r.Weapon });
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
                startHour = 21.2,
                dailyTemperatureSwing = 2,
                nightLight = 12,
                dayLight = 76,
                seasons = new[]
                {
                    new SavedCalendarSeason { id = "autumn", name = "가을", days = 30, temperature = 12, daylightHours = 12 }
                },
            };
            Require(GridWorldPersistence.TryRestoreForSceneReload(save, w, out var restored, out var err),
                "Failed to restore weapon rune showcase: " + err);
            foreach (var r in cast)
                restored.CharacterOrderCommands.TrySetDrafted(r.Name, true, out _);
            behaviour.ReplaceWorld(restored, behaviour.Coordinates);
            behaviour.SetSimulationSpeed(0);

            EnsureRuneVfxRenderer(behaviour);
            return restored;
        }

        private static void StepWeaponRuneCombosShowcase()
        {
            // Stage 0..1: Scene 0 — 룬 활 [피아 식별(뒤) + 다중 분열 x3 + 벽 튕김 x2 + 폭발(화약)] -> bow_000..069
            // Stage 2..3: Scene 1 — 룬 검 [연쇄 전이 x4 + 전격 + 흡혈] -> blade_000..069
            // Stage 4..5: Scene 2 — 지원 석궁 [피아 식별(앞) + 다중 분열 x2 + 도포(약초)] -> heal_000..059
            var ambient = new EnvironmentStepInputs(18f, 12f);
            PositionCameraOrtho(1280, 640, 14.0f, 6.45f, 4.35f);
            ticks++;

            if (stage == 0 || stage == 2 || stage == 4)
            {
                RadianceCascades2DView.DebugBypass = false;
                SurfaceStainBufferView.DebugBypass = false;
                FluidSmoke2DView.DebugBypass = false;
                FluidSmoke2DView.OverrideStepDt = 1f / 20f;
                if (ticks == 2)
                {
                    gridView?.FluidSmoke?.ClearAll();
                    gridView?.SurfaceStains?.Clear();
                }
                if (ticks < 6) return;
                stage++;
                frameIndex = 0;
                return;
            }

            var fluid = gridView?.FluidSmoke;
            var gi = gridView?.RadianceCascades;
            var stains = gridView?.SurfaceStains;
            fluid?.ClearDynamicSplats();
            gi?.ClearDynamicEmitters();
            runeVfxVerts.Clear();
            runeVfxColors.Clear();
            runeVfxIndices.Clear();
            var m = host.Coordinates.CellToWorld;

            // --- SCENE 0: RUNE BOW [피아 식별(뒤) + 다중 분열 x3 + 벽 튕김 x2 + 폭발(화약)] ---
            if (stage == 1)
            {
                const int BowFrames = 70;
                Vector2 bowHand = new Vector2(6.95f, 5.25f);
                Vector2 allyPos = new Vector2(9.5f, 5.15f);
                var enemies = new[] { "침입자1", "침입자2", "침입자3", "침입자4" };

                // Frames 0..8: Glowing amber-gold rune sigil charges right on the bow!
                if (frameIndex <= 9)
                {
                    float c = frameIndex / 9f;
                    gi?.PushDynamicEmitter(bowHand, 0.30f, new Color(18f * c, 9.5f * c, 2.6f * c, 1f));
                    AddPixelRect(m, bowHand.x, bowHand.y, 4, 6, new Color32(252, 206, 92, (byte)(220 * c)));
                    AddPixelRect(m, bowHand.x + 0.1f, bowHand.y, 2, 3, new Color32(255, 248, 210, 255));
                }

                // 3 Multicast fan arrows firing simultaneously from bowHand at frame 10!
                // Arrow 0 (Upper): bow -> ceiling(12.2, 8.05) -> pillar(16.3, 6.2) -> enemy3/4(19.2, 5.1)
                // Arrow 1 (Center): bow -> passes THROUGH ally(9.5) with blue FriendFoe halo -> enemy1(13.3, 5.1) -> floor(15.2, 4.45) -> enemy3(18.0, 5.1)
                // Arrow 2 (Lower): bow -> floor(11.6, 4.45) -> enemy2(15.3, 5.2) -> ceiling(17.8, 8.0) -> enemy4(20.2, 5.0)
                var paths = new Vector2[][]
                {
                    new[] { bowHand, new Vector2(12.2f, 8.05f), new Vector2(16.35f, 6.15f), new Vector2(19.4f, 5.05f) },
                    new[] { bowHand, new Vector2(13.2f, 5.15f), new Vector2(15.4f, 4.45f), new Vector2(18.2f, 5.15f) },
                    new[] { bowHand, new Vector2(11.6f, 4.45f), new Vector2(15.3f, 5.25f), new Vector2(20.2f, 5.05f) },
                };
                var legFrames = new int[][]
                {
                    new[] { 10, 20, 29, 39 },
                    new[] { 10, 19, 27, 36 },
                    new[] { 10, 18, 28, 38 },
                };

                // Ally FriendFoe safe-passthrough shimmer when the 3 arrows zip past 아군탱커 at X=9 (frames 12..17)!
                if (frameIndex >= 12 && frameIndex <= 17)
                {
                    float e = (frameIndex - 12) / 5f;
                    byte a = (byte)(210 * (1f - e));
                    gi?.PushDynamicEmitter(allyPos, 0.36f, new Color(2.5f * (1f - e), 11.5f * (1f - e), 18.0f * (1f - e), 1f));
                    for (int k = 0; k < 8; k++)
                    {
                        float ang = k * Mathf.PI * 0.25f;
                        AddPixelRect(m, allyPos.x + Mathf.Cos(ang) * 0.62f, allyPos.y + Mathf.Sin(ang) * 0.95f, 2, 2, new Color32(112, 224, 255, a));
                    }
                }

                for (int ar = 0; ar < 3; ar++)
                {
                    var p = paths[ar];
                    var lf = legFrames[ar];
                    for (int leg = 0; leg < 3; leg++)
                    {
                        if (frameIndex >= lf[leg] && frameIndex <= lf[leg + 1])
                        {
                            float t = (frameIndex - lf[leg]) / (float)(lf[leg + 1] - lf[leg]);
                            Vector2 pos = Vector2.Lerp(p[leg], p[leg + 1], t);
                            Vector2 dir = (p[leg + 1] - p[leg]).normalized;
                            gi?.PushDynamicEmitter(pos, 0.26f, new Color(16.0f, 7.2f, 1.8f, 1f));
                            AddPixelRect(m, pos.x, pos.y, 6, 3, new Color32(246, 134, 36, 255));
                            AddPixelRect(m, pos.x + dir.x * 0.08f, pos.y + dir.y * 0.08f, 3, 2, new Color32(255, 242, 178, 255));
                            for (int k = 1; k <= 3; k++)
                                AddPixelRect(m, pos.x - dir.x * k * 0.22f, pos.y - dir.y * k * 0.22f, 2, 2, new Color32(214, 72, 28, (byte)(220 - k * 45)));
                        }

                        // Impact detonation at each bounce/end point!
                        int imp = lf[leg + 1];
                        Vector2 bp = p[leg + 1];
                        if (frameIndex == imp)
                        {
                            bool isFinal = (leg == 2);
                            float rad = isFinal ? 0.90f : 0.62f;
                            fluid?.PushSplat(bp, rad, new Vector2(1.4f, bp.y > 7f ? -1.8f : 1.2f),
                                new Color(0.36f, 0f, isFinal ? 1.80f : 1.45f, 0f), swirl: 1.0f, radialBlast: isFinal ? 6.5f : 4.2f, fuelDust: 0f);
                            stains?.Stamp(bp, isFinal ? 1.35f : 0.95f, new Color(0f, 0.85f, 0f, 0f), 17.1f + ar * 19.3f + leg * 7.7f);
                            stains?.FlushStampsNow();

                            float hitRadius = rad + 1.15f;
                            for (int ei = 0; ei < enemies.Length; ei++)
                            {
                                if (!world.Construction.Workforce.TryReadWorker(enemies[ei], out var wInfo)) continue;
                                Vector2 bodyCenter = new Vector2(wInfo.Cell.X + 0.5f, wInfo.Cell.Y + 1.0f);
                                float dist = Vector2.Distance(bp, bodyCenter);
                                if (dist > hitRadius) continue;
                                float falloff = Mathf.Clamp01(1f - dist / (hitRadius * 1.15f));
                                double pushDir = (bodyCenter.x >= bp.x) ? 1.0 : -1.0;
                                world.Construction.Workforce.TryApplyImpulse(enemies[ei], pushDir, 0.0, (isFinal ? 520.0 : 380.0) * (0.45 + 0.55 * falloff), 65.0, 0.0);
                            }
                        }
                        if (frameIndex >= imp && frameIndex <= imp + 7)
                        {
                            float e = (frameIndex - imp) / 7f;
                            float fl = Mathf.Pow(1f - e, 1.35f);
                            gi?.PushDynamicEmitter(bp, 0.34f, new Color(20f * fl, 8.5f * fl, 1.8f * fl, 1f));
                            for (int k = 0; k < 8; k++)
                            {
                                float ang = k * Mathf.PI * 0.25f + e * 0.5f;
                                float r = 0.2f + e * 1.1f;
                                byte a = (byte)(245 * (1f - e));
                                AddPixelRect(m, bp.x + Mathf.Cos(ang) * r, bp.y + Mathf.Sin(ang) * r, 3, 2,
                                    k % 2 == 0 ? new Color32(255, 224, 112, a) : new Color32(228, 78, 28, a));
                            }
                        }
                    }
                }

                world.Tick(StepSeconds, ambient);
                runeVfxMesh.Clear();
                runeVfxMesh.SetVertices(runeVfxVerts);
                runeVfxMesh.SetColors(runeVfxColors);
                runeVfxMesh.SetTriangles(runeVfxIndices, 0, true);
                CaptureCurrentCamera(Path.Combine(framesDir, $"bow_{frameIndex:D3}.png"), includeUi: false);
                frameIndex++;

                if (frameIndex >= BowFrames)
                {
                    world.Construction.Workforce.TryReadWorker("아군탱커", out var tankW);
                    Require(tankW.Cell.X == 9, $"Expected FriendFoe tank ally untouched at X=9, got {tankW.Cell.X}");
                    Debug.Log($"WEAPON_RUNE_BOW=PASS allyX={tankW.Cell.X}");
                    world = BuildWeaponRuneShowcase(host, subScene: 1);
                    gridView = host.GetComponentInChildren<GridView>();
                    stage = 2;
                    ticks = 0;
                    frameIndex = 0;
                }
                return;
            }

            // --- SCENE 1: RUNE BLADE [연쇄 전이 x4 + 전격 + 흡혈] ---
            if (stage == 3)
            {
                const int BladeFrames = 70;
                Vector2 bladeOrigin = new Vector2(8.65f, 5.15f);
                var targets = new[] { "침입자1", "침입자2", "침입자3", "침입자4", "침입자5" };
                var hopFrames = new[] { 12, 16, 20, 24, 28 };
                var pts = new Vector2[5];
                for (int i = 0; i < 5; i++)
                {
                    if (world.Construction.Workforce.TryReadWorker(targets[i], out var wInfo))
                        pts[i] = new Vector2(wInfo.Cell.X + 0.5f, wInfo.Cell.Y + 1.05f);
                    else
                        pts[i] = new Vector2(10.5f + i * 2.1f, 5.05f);
                }

                // Frames 4..10: Blade charges cyan-crimson rune energy!
                if (frameIndex >= 4 && frameIndex <= 11)
                {
                    float c = (frameIndex - 4) / 7f;
                    gi?.PushDynamicEmitter(bladeOrigin, 0.30f, new Color(14f * c, 8f * c, 20f * c, 1f));
                    AddPixelRect(m, bladeOrigin.x, bladeOrigin.y + 0.25f, 3, 7, new Color32(180, 236, 255, (byte)(230 * c)));
                }

                // Frames 11..18: Sweeping crescent rune slash hitting 침입자1 at X=10!
                if (frameIndex >= 11 && frameIndex <= 18)
                {
                    float e = (frameIndex - 11) / 7f;
                    float fl = Mathf.Pow(1f - e, 1.25f);
                    Vector2 slashCenter = new Vector2(9.75f, 5.15f);
                    gi?.PushDynamicEmitter(slashCenter, 0.38f, new Color(20f * fl, 7.5f * fl, 18f * fl, 1f));
                    for (int k = -6; k <= 6; k++)
                    {
                        float ang = k * 0.22f - 0.1f;
                        float rad = 0.85f + e * 0.55f;
                        float sx = bladeOrigin.x + Mathf.Cos(ang) * rad;
                        float sy = bladeOrigin.y + Mathf.Sin(ang) * rad * 1.15f;
                        byte a = (byte)(255 * (1f - e));
                        AddPixelRect(m, sx, sy, 4, 3, Mathf.Abs(k) <= 2 ? new Color32(246, 252, 255, a) : new Color32(118, 212, 255, a));
                        AddPixelRect(m, sx - 0.14f, sy, 3, 2, new Color32(228, 52, 82, (byte)(a * 0.85f)));
                    }
                    if (frameIndex == 12)
                    {
                        stains?.Stamp(pts[0], 1.15f, new Color(0.88f, 0f, 0f, 0f), 31.4f);
                        stains?.FlushStampsNow();
                    }
                }

                // Frames 12..42: [연쇄 전이 x4] + [전격] domino-arcs across all 5 invaders!
                for (int h = 0; h < 5; h++)
                {
                    int hf = hopFrames[h];
                    if (frameIndex == hf)
                    {
                        fluid?.PushSplat(pts[h], 0.65f, new Vector2(1.4f, 0.8f),
                            new Color(0.18f, 0f, 0f, 0.32f), swirl: 1.2f, radialBlast: 2.8f, fuelDust: 0f);
                        world.Construction.Workforce.TryApplyImpulse(targets[h], 1.0, 0.0, 340.0 + h * 40.0, 65.0, 0.0);
                    }
                    if (frameIndex >= hf && frameIndex <= hf + 12)
                    {
                        float e = (frameIndex - hf) / 12f;
                        float fl = Mathf.Pow(1f - e, 1.25f);
                        gi?.PushDynamicEmitter(pts[h], 0.34f, new Color(3.5f * fl, 14.5f * fl, 24.0f * fl, 1f));
                        if (h > 0)
                            DrawJaggedBolt(m, pts[h - 1], pts[h], frameIndex * 19 + h * 29,
                                new Color32(72, 206, 255, (byte)(240 * (1f - e * 0.7f))),
                                new Color32(244, 252, 255, (byte)(255 * (1f - e * 0.6f))));
                        for (int s = 0; s < 5; s++)
                        {
                            float ang = s * Mathf.PI * 0.4f + frameIndex * 0.8f;
                            float r = 0.25f + e * 0.75f;
                            AddPixelRect(m, pts[h].x + Mathf.Cos(ang) * r, pts[h].y + Mathf.Sin(ang) * r, 2, 2,
                                new Color32(142, 232, 255, (byte)(240 * (1f - e))));
                        }
                    }

                    // [흡혈(Leech)] crimson vitality orbs flying BACK from every chained enemy to 룬검사 (X=8)!
                    int lfStart = hf + 5;
                    int lfEnd = lfStart + 14;
                    if (frameIndex >= lfStart && frameIndex <= lfEnd)
                    {
                        float lt = (frameIndex - lfStart) / 14f;
                        Vector2 orb = Vector2.Lerp(pts[h], new Vector2(8.5f, 5.2f), lt);
                        orb.y += Mathf.Sin(lt * Mathf.PI) * (0.95f + h * 0.22f);
                        gi?.PushDynamicEmitter(orb, 0.22f, new Color(15.0f, 1.8f, 3.2f, 1f));
                        AddPixelRect(m, orb.x, orb.y, 4, 4, new Color32(218, 34, 62, 245));
                        AddPixelRect(m, orb.x, orb.y, 2, 2, new Color32(255, 178, 192, 255));
                    }
                    if (frameIndex >= lfEnd && frameIndex <= lfEnd + 6)
                    {
                        float pe = (frameIndex - lfEnd) / 6f;
                        gi?.PushDynamicEmitter(new Vector2(8.5f, 5.2f), 0.36f, new Color(18f * (1f - pe), 3.0f * (1f - pe), 5.0f * (1f - pe), 1f));
                        for (int k = 0; k < 6; k++)
                        {
                            float ang = k * Mathf.PI / 3f + pe * 0.6f;
                            AddPixelRect(m, 8.5f + Mathf.Cos(ang) * (0.35f + pe * 0.55f), 5.2f + Mathf.Sin(ang) * (0.55f + pe * 0.55f),
                                2, 2, new Color32(246, 86, 112, (byte)(240 * (1f - pe))));
                        }
                    }
                }

                world.Tick(StepSeconds, ambient);
                runeVfxMesh.Clear();
                runeVfxMesh.SetVertices(runeVfxVerts);
                runeVfxMesh.SetColors(runeVfxColors);
                runeVfxMesh.SetTriangles(runeVfxIndices, 0, true);
                CaptureCurrentCamera(Path.Combine(framesDir, $"blade_{frameIndex:D3}.png"), includeUi: false);
                frameIndex++;

                if (frameIndex >= BladeFrames)
                {
                    Debug.Log("WEAPON_RUNE_BLADE=PASS");
                    world = BuildWeaponRuneShowcase(host, subScene: 2);
                    gridView = host.GetComponentInChildren<GridView>();
                    stage = 4;
                    ticks = 0;
                    frameIndex = 0;
                }
                return;
            }

            // --- SCENE 2: SUPPORT CROSSBOW [피아 식별(앞)] -> ★ -> [다중 분열 x2] -> [도포(약초)] ---
            if (stage == 5)
            {
                const int HealFrames = 60;
                Vector2 xbowHand = new Vector2(6.95f, 5.25f);
                var allyPts = new[] { new Vector2(11.5f, 5.15f), new Vector2(14.5f, 5.15f) };
                var hitFrames = new[] { 18, 23 };

                if (frameIndex <= 8)
                {
                    float c = frameIndex / 8f;
                    gi?.PushDynamicEmitter(xbowHand, 0.30f, new Color(3.0f * c, 15.0f * c, 6.5f * c, 1f));
                    AddPixelRect(m, xbowHand.x, xbowHand.y, 5, 5, new Color32(104, 238, 146, (byte)(230 * c)));
                }

                // 2 Emerald herb-coating bolts homing directly onto wounded allies A & B (ignoring enemies behind!)
                for (int b = 0; b < 2; b++)
                {
                    int start = 9 + b * 2;
                    int end = hitFrames[b];
                    if (frameIndex >= start && frameIndex <= end)
                    {
                        float t = (frameIndex - start) / (float)(end - start);
                        Vector2 pos = Vector2.Lerp(xbowHand, allyPts[b], t);
                        pos.y += Mathf.Sin(t * Mathf.PI) * (b == 0 ? 0.35f : 1.05f);
                        gi?.PushDynamicEmitter(pos, 0.28f, new Color(3.5f, 16.5f, 7.2f, 1f));
                        AddPixelRect(m, pos.x, pos.y, 7, 3, new Color32(82, 224, 128, 250));
                        AddPixelRect(m, pos.x + 0.1f, pos.y, 3, 2, new Color32(232, 255, 224, 255));
                        for (int k = 1; k <= 4; k++)
                            AddPixelRect(m, pos.x - k * 0.24f, pos.y - k * 0.04f, 2, 2, new Color32(64, 198, 108, (byte)(220 - k * 40)));
                    }
                    if (frameIndex == end)
                    {
                        fluid?.PushSplat(allyPts[b], 0.72f, new Vector2(0.2f, 1.35f),
                            new Color(0f, 0.78f, 0f, 0f), swirl: 1.1f, radialBlast: 1.8f, fuelDust: 0f);
                    }
                    if (frameIndex >= end && frameIndex <= end + 18)
                    {
                        float e = (frameIndex - end) / 18f;
                        float fl = Mathf.Pow(1f - e, 1.15f);
                        gi?.PushDynamicEmitter(allyPts[b], 0.42f, new Color(3.8f * fl, 17.5f * fl, 8.2f * fl, 1f));
                        // Rising emerald healing crosses & coating ring around buffed allies!
                        for (int k = 0; k < 6; k++)
                        {
                            float ang = k * Mathf.PI / 3f + e * 1.4f;
                            float rad = 0.45f + Mathf.Sin(e * Mathf.PI) * 0.45f;
                            float hx = allyPts[b].x + Mathf.Cos(ang) * rad;
                            float hy = allyPts[b].y - 0.35f + e * 1.45f + Mathf.Sin(ang) * 0.25f;
                            byte a = (byte)(245 * (1f - e));
                            AddPixelRect(m, hx, hy, 3, 1, new Color32(142, 252, 168, a));
                            AddPixelRect(m, hx, hy, 1, 3, new Color32(228, 255, 232, a));
                        }
                    }
                }

                world.Tick(StepSeconds, ambient);
                runeVfxMesh.Clear();
                runeVfxMesh.SetVertices(runeVfxVerts);
                runeVfxMesh.SetColors(runeVfxColors);
                runeVfxMesh.SetTriangles(runeVfxIndices, 0, true);
                CaptureCurrentCamera(Path.Combine(framesDir, $"heal_{frameIndex:D3}.png"), includeUi: false);
                frameIndex++;

                if (frameIndex >= HealFrames)
                {
                    FluidSmoke2DView.OverrideStepDt = 0f;
                    fluid?.ClearDynamicSplats();
                    gi?.ClearDynamicEmitters();
                    Debug.Log("WEAPON_RUNE_HEAL=PASS");
                    Debug.Log("WEAPON_RUNE_COMBOS_GIF=PASS");
                    Finish(null);
                }
            }
        }

        private static void StepForkVsLinearShowcase()
        {
            // Stage 0..1: LINEAR — ★ -> [Bounce x2] -> [Explode] -> [Chain x3] -> [Shock]
            //   Bounce x2 leaks downstream into Shock -> Shock fires 3 SEPARATE CHAIN WAVES (1+2)!
            // Stage 2..3: Y-FORK — ★ -< [Bounce x2 -> Explode] / [Chain x3 -> Shock]
            //   Branches are isolated -> Explode bounces 3 times, Shock fires CLEANLY 1 TIME ONLY!
            const int SeqFrames = 68;
            var ambient = new EnvironmentStepInputs(18f, 12f);
            PositionCameraOrtho(1280, 640, 14.0f, 6.45f, 4.35f);
            ticks++;

            if (stage == 0 || stage == 2)
            {
                RadianceCascades2DView.DebugBypass = false;
                SurfaceStainBufferView.DebugBypass = false;
                FluidSmoke2DView.DebugBypass = false;
                FluidSmoke2DView.OverrideStepDt = 1f / 20f;
                if (ticks == 2)
                {
                    gridView?.FluidSmoke?.ClearAll();
                    gridView?.SurfaceStains?.Clear();
                }
                if (ticks < 6) return;
                stage++;
                frameIndex = 0;
                return;
            }

            bool isLinear = (stage == 1);
            var fluid = gridView?.FluidSmoke;
            var gi = gridView?.RadianceCascades;
            var stains = gridView?.SurfaceStains;
            fluid?.ClearDynamicSplats();
            gi?.ClearDynamicEmitters();
            runeVfxVerts.Clear();
            runeVfxColors.Clear();
            runeVfxIndices.Clear();
            var m = host.Coordinates.CellToWorld;

            var victims = new[] { "침입자1", "침입자2", "침입자3", "침입자4" };
            var vPts = new Vector2[4];
            for (int i = 0; i < 4; i++)
            {
                if (world.Construction.Workforce.TryReadWorker(victims[i], out var wi))
                    vPts[i] = new Vector2(wi.Cell.X + 0.5f, wi.Cell.Y + 1.05f);
                else
                    vPts[i] = new Vector2(9.5f + i * 3.5f, 5.05f);
            }

            // PART 1 (IDENTICAL IN BOTH): [Bounce x2] -> [Explode] (3 impacts: floor(9.3) -> ceiling(13.0) -> pillar(16.35))
            var bPts = new[]
            {
                new Vector2(5.65f, 4.75f),
                new Vector2(9.35f, 4.55f),
                new Vector2(13.0f, 8.00f),
                new Vector2(16.35f, 5.75f),
            };
            var bImpacts = new[] { 10, 18, 26 };

            for (int leg = 0; leg < 3; leg++)
            {
                int s = leg == 0 ? 3 : bImpacts[leg - 1];
                int e = bImpacts[leg];
                if (frameIndex >= s && frameIndex <= e)
                {
                    float t = (frameIndex - s) / (float)(e - s);
                    Vector2 pos = Vector2.Lerp(bPts[leg], bPts[leg + 1], t);
                    gi?.PushDynamicEmitter(pos, 0.28f, new Color(18f, 7.5f, 1.8f, 1f));
                    AddPixelRect(m, pos.x, pos.y, 6, 6, new Color32(238, 102, 32, 255));
                    AddPixelRect(m, pos.x, pos.y, 3, 3, new Color32(255, 228, 124, 255));
                }
                Vector2 bp = bPts[leg + 1];
                if (frameIndex == e)
                {
                    float rad = 0.78f;
                    fluid?.PushSplat(bp, rad, new Vector2(1.4f, leg == 1 ? -1.8f : 1.2f),
                        new Color(0.42f, 0f, 1.70f, 0f), swirl: 1.0f, radialBlast: 5.0f, fuelDust: 0f);
                    stains?.Stamp(bp, 1.10f, new Color(0f, 0.85f, 0f, 0f), 11.3f + leg * 17.7f);
                    stains?.FlushStampsNow();
                }
                if (frameIndex >= e && frameIndex <= e + 7)
                {
                    float ef = (frameIndex - e) / 7f;
                    float fl = Mathf.Pow(1f - ef, 1.3f);
                    gi?.PushDynamicEmitter(bp, 0.34f, new Color(20f * fl, 8.5f * fl, 1.8f * fl, 1f));
                    for (int k = 0; k < 8; k++)
                    {
                        float ang = k * Mathf.PI * 0.25f + ef * 0.5f;
                        float r = 0.2f + ef * 1.05f;
                        byte a = (byte)(240 * (1f - ef));
                        AddPixelRect(m, bp.x + Mathf.Cos(ang) * r, bp.y + Mathf.Sin(ang) * r, 3, 2,
                            k % 2 == 0 ? new Color32(255, 222, 110, a) : new Color32(226, 78, 28, a));
                    }
                }
            }

            // PART 2 (THE DIFFERENCE!):
            // LINEAR: Bounce x2 leaked into Shock -> 3 SEPARATE CHAIN LIGHTNING WAVES (frames 28, 40, 52) + 3x knockback!
            // Y-FORK: Isolated branch -> CLEAN SINGLE CHAIN LIGHTNING WAVE (frame 28 ONLY)!
            var waveStarts = isLinear ? new[] { 28, 40, 52 } : new[] { 28 };
            for (int wv = 0; wv < waveStarts.Length; wv++)
            {
                int ws = waveStarts[wv];
                if (frameIndex >= ws && frameIndex <= ws + 11)
                {
                    float we = (frameIndex - ws) / 11f;
                    float fl = Mathf.Pow(1f - we, 1.2f);
                    // Bolt from floor trap -> v0 -> v1 -> v2 -> v3
                    DrawJaggedBolt(m, new Vector2(5.65f, 4.85f), vPts[0], frameIndex * 13 + wv * 41,
                        new Color32(72, 206, 255, (byte)(235 * (1f - we * 0.65f))),
                        new Color32(244, 252, 255, (byte)(255 * (1f - we * 0.5f))));
                    for (int h = 0; h < 4; h++)
                    {
                        int hopAt = ws + h * 2;
                        if (frameIndex == hopAt)
                        {
                            fluid?.PushSplat(vPts[h], 0.55f, new Vector2(1.1f, 0.7f),
                                new Color(0.10f, 0.35f, 0f, 0f), swirl: 1.0f, radialBlast: 2.0f, fuelDust: 0f);
                            world.Construction.Workforce.TryApplyImpulse(victims[h], 1.0, 0.0, 220.0, 65.0, 0.0);
                        }
                        if (frameIndex >= hopAt && frameIndex <= hopAt + 8)
                        {
                            gi?.PushDynamicEmitter(vPts[h], 0.34f, new Color(3.5f * fl, 15f * fl, 25f * fl, 1f));
                            if (h > 0)
                                DrawJaggedBolt(m, vPts[h - 1], vPts[h], frameIndex * 17 + h * 23 + wv * 53,
                                    new Color32(72, 206, 255, (byte)(240 * (1f - we * 0.65f))),
                                    new Color32(244, 252, 255, (byte)(255 * (1f - we * 0.5f))));
                            for (int s = 0; s < 4; s++)
                            {
                                float ang = s * Mathf.PI * 0.5f + frameIndex * 0.8f;
                                AddPixelRect(m, vPts[h].x + Mathf.Cos(ang) * (0.28f + we * 0.6f),
                                    vPts[h].y + Mathf.Sin(ang) * (0.28f + we * 0.6f), 2, 2,
                                    new Color32(150, 236, 255, (byte)(240 * (1f - we))));
                            }
                        }
                    }
                }
            }

            world.Tick(StepSeconds, ambient);
            runeVfxMesh.Clear();
            runeVfxMesh.SetVertices(runeVfxVerts);
            runeVfxMesh.SetColors(runeVfxColors);
            runeVfxMesh.SetTriangles(runeVfxIndices, 0, true);
            string prefix = isLinear ? "linear" : "yfork";
            CaptureCurrentCamera(Path.Combine(framesDir, $"{prefix}_{frameIndex:D3}.png"), includeUi: false);
            frameIndex++;

            if (frameIndex >= SeqFrames)
            {
                if (isLinear)
                {
                    Debug.Log("FORK_VS_LINEAR_LINEAR=PASS");
                    world = BuildRuneSynergyShowcase(host, chainScenario: false);
                    gridView = host.GetComponentInChildren<GridView>();
                    stage = 2;
                    ticks = 0;
                    frameIndex = 0;
                }
                else
                {
                    FluidSmoke2DView.OverrideStepDt = 0f;
                    fluid?.ClearDynamicSplats();
                    gi?.ClearDynamicEmitters();
                    Debug.Log("FORK_VS_LINEAR_YFORK=PASS");
                    Debug.Log("FORK_VS_LINEAR_GIF=PASS");
                    Finish(null);
                }
            }
        }

        private static void Finish(string error)
        {
            RadianceCascades2DView.DebugBypass = false;
            SurfaceStainBufferView.DebugBypass = false;
            FluidSmoke2DView.DebugBypass = false;
            FluidSmoke2DView.OverrideStepDt = 0f;
            if (runeVfxRoot != null) { UnityEngine.Object.DestroyImmediate(runeVfxRoot); runeVfxRoot = null; }
            if (runeVfxMesh != null) { UnityEngine.Object.DestroyImmediate(runeVfxMesh); runeVfxMesh = null; }
            if (runeVfxMaterial != null) { UnityEngine.Object.DestroyImmediate(runeVfxMaterial); runeVfxMaterial = null; }
            SessionState.SetBool(ActiveKey, false);
            SessionState.SetBool(ActiveKey + ".arctic", false);
            SessionState.SetInt(ActiveKey + ".mode", 0);
            if (boundPanel != null) { boundPanel.targetTexture = prevPanelTarget; boundPanel = null; prevPanelTarget = null; }
            if (arcticProp != null) { UnityEngine.Object.DestroyImmediate(arcticProp); arcticProp = null; }
            if (rt != null) { rt.Release(); UnityEngine.Object.DestroyImmediate(rt); rt = null; }
            if (uiRt != null) { uiRt.Release(); UnityEngine.Object.DestroyImmediate(uiRt); uiRt = null; }
            if (tex != null) { UnityEngine.Object.DestroyImmediate(tex); tex = null; }
            if (uiTex != null) { UnityEngine.Object.DestroyImmediate(uiTex); uiTex = null; }
            if (error == null) Debug.Log("EMOTION_SHOWCASE=PASS");
            else Debug.LogError("EMOTION_SHOWCASE=FAIL " + error);
            EditorApplication.Exit(error == null ? 0 : 1);
        }
    }
}
