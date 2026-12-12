using DungeonStory.World.Content;
#if DUNGEONSTORY_GRID_RENDERED_QA
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using DungeonStory.World.Environment;
using DungeonStory.World.Expeditions;
using DungeonStory.World.Spatial;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Tilemaps;
using UnityEngine.UIElements;

namespace DungeonStory.World.Presentation
{
    [DefaultExecutionOrder(2000)]
    internal sealed class GridSiegeBenchmark : MonoBehaviour
    {
        private GridWorldBehaviour host;
        private RenderPipeline.StandardRequest cameraRequest;
        private UIDocument document;
        private RenderTexture originalPanelTarget;
        private bool originalClearColor;
        private VisualElement campaignLayer, viewport, sidebar;
        private int fortressMask;
        private Action<bool> repaint;
        private Action renderPanels;
        private Action<string> finish;
        private Func<string> readError;
        private Func<double> takeWorldMs;
        private string output, fort, upper;
        private readonly string[] scouts = { "scout-a", "scout-b" };
        private readonly List<double> intervals = new(), ticks = new();
        private readonly List<string> rows = new() { "speed,frames,workFrames,frameP99Ms,workP99Ms,over6_94ms,maxMs,gateCrossers" };
        private int trial = -1;
        private bool mainSent, sampledLastFrame, checkedPixels, capturedHome;
        private long lastFrame, lastStep, trialStart;
        private readonly HashSet<string> crossed = new(StringComparer.Ordinal);

        internal void Initialize(GridWorldBehaviour host, RenderPipeline.StandardRequest cameraRequest,
            Func<double> takeWorldMs, Func<string> readError, Action<string> finish)
        {
            this.host = host; this.cameraRequest = cameraRequest; this.takeWorldMs = takeWorldMs;
            this.readError = readError;
            output = Path.GetDirectoryName(Application.consoleLogPath);
            document = host.GetComponent<UIDocument>();
            var target = cameraRequest.destination;
            if (target.width != 2560 || target.height != 1440 || !target.IsCreated())
                throw new InvalidOperationException("Missing QHD world camera render target.");
            fortressMask = LayerMask.GetMask("Fortress");
            if (fortressMask == 0) throw new InvalidOperationException("Missing Fortress rendering layer.");
            originalPanelTarget = document.panelSettings.targetTexture;
            originalClearColor = document.panelSettings.clearColor;
            document.panelSettings.targetTexture = target;
            document.panelSettings.clearColor = false;
            var runtime = typeof(UIDocument).Assembly.GetType("UnityEngine.UIElements.UIElementsRuntimeUtility", true);
            var repaintMethod = runtime.GetMethod("RepaintPanels", new[] { typeof(bool) });
            var renderMethod = runtime.GetMethod("RenderOffscreenPanels", Type.EmptyTypes);
            repaint = (Action<bool>)Delegate.CreateDelegate(typeof(Action<bool>), repaintMethod);
            renderPanels = (Action)Delegate.CreateDelegate(typeof(Action), renderMethod);
            this.finish = finish;
        }

        private void Begin()
        {
            trial++;
            var world = host.Definition.CreateWorld(36, 2, new CellData(TerrainKind.Ground, CellArea.Interior));
            var floor = new BoundaryEdit[36];
            for (int x = 0; x < floor.Length; x++)
                floor[x] = new BoundaryEdit(new BoundaryCoord(x, 1, BoundaryAxis.Horizontal), new CellBoundary(BoundaryKind.Floor));
            if (!world.TryChangeBoundaries(floor, out _, out var failure)) throw new InvalidOperationException(failure.ToString());
            for (int i = 0; i < 100; i++)
            {
                string id = i < scouts.Length ? scouts[i] : "siege-resident-" + i;
                if (!world.Construction.Workforce.TryAdd(id, new CellCoord(i % 36, 1), 4) || !world.Residents.TryEnroll(id))
                    throw new InvalidOperationException("Could not enroll " + id);
            }
            host.ReplaceWorld(world, host.Coordinates, new EnvironmentStepInputs(20, 70));
            campaignLayer = document.rootVisualElement.Q("campaign-layer");
            viewport = campaignLayer.Q("campaign-fortress-viewport");
            sidebar = campaignLayer.Q("campaign-sidebar");
            host.SetSimulationSpeed(trial == 2 ? 4 : 3);
            var target = world.Campaign.Forts.Single(f => f.Id == "fort:east-watch");
            fort = target.Id; upper = target.Entrances.First(entry => entry.TargetsGate).Id;
            if (trial > 0) DepartScouts();
            mainSent = sampledLastFrame = false; crossed.Clear(); ticks.Clear(); intervals.Clear();
            lastStep = world.CompletedWorkSteps; lastFrame = trialStart = Stopwatch.GetTimestamp();
        }

        private void DepartScouts()
        {
            if (!host.World.Campaign.TryDepart(fort, scouts, ExpeditionMode.Direct, out string reason))
                throw new InvalidOperationException(reason);
            if (campaignLayer.ClassListContains("is-open")) return;
            var open = document.rootVisualElement.Q<Button>("world-map-open");
            using var submit = NavigationSubmitEvent.GetPooled();
            submit.target = open;
            open.SendEvent(submit);
        }

        private void LateUpdate()
        {
            if (finish == null) return;
            try
            {
                string error = readError();
                if (error != null) throw new InvalidOperationException(error);
                if (trial < 0) { Begin(); return; }
                if (!capturedHome)
                {
                    CaptureSite(host.WorldCamera, false);
                    capturedHome = true;
                    DepartScouts();
                    return;
                }
                long now = Stopwatch.GetTimestamp();
                if ((now - trialStart) / (double)Stopwatch.Frequency > 90) throw new InvalidOperationException("Fortress trial did not finish.");
                var world = host.World;
                var map = world.Campaign;
                double tickMs = takeWorldMs();
                bool siege = map.Phase == ExpeditionPhase.Siege;
                bool visibleSiege = siege && host.WorldCamera.cullingMask == fortressMask &&
                    campaignLayer.ClassListContains("siege");
                if (sampledLastFrame && visibleSiege)
                {
                    intervals.Add((now - lastFrame) * 1000.0 / Stopwatch.Frequency);
                    if (world.CompletedWorkSteps > lastStep) ticks.Add(tickMs);
                }
                sampledLastFrame = visibleSiege; lastStep = world.CompletedWorkSteps; lastFrame = now;
                if (siege && !mainSent)
                {
                    if (map.Members[0].EntryId == null)
                    {
                        if (!map.TryDeploy(upper, scouts, ExpeditionOrder.OpenGateQuietly, out var deployReason))
                            throw new InvalidOperationException(deployReason);
                    }
                    else if (map.GateOpen && !map.IsWithdrawing && !map.TryWithdraw(out var withdrawReason))
                        throw new InvalidOperationException(withdrawReason);
                }
                if (siege && mainSent)
                    foreach (var m in map.Members) if (m.CrossedGate) crossed.Add(m.Id);
                if (map.Phase == ExpeditionPhase.Home && !mainSent)
                {
                    if (map.LastWounded != 0 || !map.IsGateOpen(fort)) throw new InvalidOperationException("Scout mission failed.");
                    var main = world.Residents.EnrolledResidents.Where(id => !scouts.Contains(id) && map.CanDepart(id)).Take(3).ToArray();
                    if (main.Length != 3) return;
                    if (!map.TryDepart(fort, main, ExpeditionMode.Automatic, out string why)) throw new InvalidOperationException(why);
                    mainSent = true;
                }
                if (map.Phase == ExpeditionPhase.Home && mainSent)
                {
                    if (!map.IsCaptured(fort) || crossed.Count != 3 || intervals.Count < 100 || ticks.Count < 30)
                        throw new InvalidOperationException("Incomplete grid siege workload.");
                    if (trial > 0)
                    {
                        intervals.Sort(); ticks.Sort();
                        double P99(List<double> values) => values[(int)Math.Ceiling(values.Count * .99) - 1];
                        rows.Add(string.Format(CultureInfo.InvariantCulture, "{0},{1},{2},{3:F4},{4:F4},{5},{6:F3},{7}",
                            host.SimulationSpeed, intervals.Count, ticks.Count, P99(intervals), P99(ticks),
                            intervals.Count(ms => ms > 1000d / 144), intervals[intervals.Count - 1], crossed.Count));
                        File.WriteAllLines(Path.Combine(output, "fortress-profile.csv"), rows);
                    }
                    if (trial == 2) { Complete(null); return; }
                    Begin();
                }
                var camera = host.WorldCamera;
                if (trial == 0 && !checkedPixels && visibleSiege && map.GateOpen && viewport.worldBound.width > 0 && viewport.worldBound.height > 0)
                {
                    CaptureSite(camera, true);
                    checkedPixels = true;
                }
                else
                {
                    if (camera.enabled) RenderPipeline.SubmitRenderRequest(camera, cameraRequest);
                    repaint(true);
                    renderPanels();
                }
                if (trial > 0 && !checkedPixels) throw new InvalidOperationException("No fortress camera and HUD during warmup.");
            }
            catch (Exception ex) { Complete(ex.ToString()); }
        }

        private void CaptureSite(Camera camera, bool fortress)
        {
            // Reference renders and readbacks run only in the warmup trial.
            string gridName = fortress ? "Fortress Grid" : "Home Dungeon";
            var grid = host.GetComponentsInChildren<UnityEngine.Grid>().SingleOrDefault(g => g.name == gridName);
            if (grid == null) throw new InvalidOperationException("Missing active tile grid: " + gridName);
            if (!fortress && (campaignLayer.ClassListContains("is-open") || host.World.Campaign.Phase != ExpeditionPhase.Home))
                throw new InvalidOperationException("The home camera must be visible before departure.");
            var origin = grid.CellToWorld(Vector3Int.zero);
            float cellWidth = Vector3.Distance(origin, grid.CellToWorld(Vector3Int.right));
            float floorHeight = Vector3.Distance(origin, grid.CellToWorld(new Vector3Int(0, 3, 0)));
            var mapping = host.Coordinates;
            if (!Mathf.Approximately(cellWidth, mapping.CellToWorld.MultiplyVector(Vector3.right).magnitude) ||
                !Mathf.Approximately(floorHeight, mapping.CellToWorld.MultiplyVector(Vector3.up).magnitude))
                throw new InvalidOperationException($"{gridName} does not use the home mapping: {cellWidth} x {floorHeight}.");

            var terrain = grid.transform.Find("Dungeon Terrain");
            if (terrain == null) throw new InvalidOperationException("Missing shared terrain in " + gridName);
            var maps = terrain.GetComponentsInChildren<Tilemap>();
            if (grid.GetComponentsInChildren<Transform>(true).Any(t => t.name == "Cutaway" || t.name == "Masonry"))
                throw new InvalidOperationException("Unexpected exterior fill in " + gridName);
            var names = new[] { "Hallway", "Ground", "Wall" };
            var tiles = names.Select(name => maps.Single(map => map.name == name)).ToArray();
            CheckHallArt(tiles[0], host.Definition.Appearance);
            var tileRenderers = tiles.Select(map => map.GetComponent<TilemapRenderer>()).ToArray();
            if (tileRenderers.Any(r => r == null || !r.enabled || r.forceRenderingOff))
                throw new InvalidOperationException("An expected terrain tilemap renderer is inactive in " + gridName);
            var guards = fortress ? CheckFortressActors(grid) : Array.Empty<SpriteRenderer>();

            var target = cameraRequest.destination;
            var reference = RenderTexture.GetTemporary(target.descriptor);
            var previous = RenderTexture.active;
            var previousCameraTarget = camera.targetTexture;
            var image = new Texture2D(target.width, target.height, TextureFormat.RGBA32, false);
            var area = new Rect(0, 0, target.width, target.height);
            Color32[] Read(RenderTexture source)
            {
                RenderTexture.active = source;
                image.ReadPixels(area, 0, 0, false);
                return image.GetPixels32();
            }
            Color32[] CameraOnly(Renderer[] suppressed)
            {
                try
                {
                    foreach (var renderer in suppressed) renderer.forceRenderingOff = true;
                    RenderPipeline.SubmitRenderRequest(camera, new RenderPipeline.StandardRequest { destination = reference });
                    return Read(reference);
                }
                finally
                {
                    foreach (var renderer in suppressed) renderer.forceRenderingOff = false;
                }
            }
            try
            {
                var world = CameraOnly(Array.Empty<Renderer>());
                var withoutGuards = fortress ? CameraOnly(guards) : null;
                var withoutWallpaper = CameraOnly(new Renderer[] { tileRenderers[0] });
                var background = terrain.Find("Background");
                if (fortress && (background == null || !background.GetComponentsInChildren<SpriteRenderer>().Any(r => r.enabled && !r.forceRenderingOff && r.sprite != null)))
                    throw new InvalidOperationException("Missing fortress backdrop.");
                var backdropOnly = fortress ? CameraOnly(grid.GetComponentsInChildren<Renderer>()
                    .Where(r => !r.forceRenderingOff && !r.transform.IsChildOf(background)).ToArray()) : null;
                var withoutStairs = fortress ? CameraOnly(new Renderer[] { maps.Single(m => m.name == "BuildingBack").GetComponent<TilemapRenderer>() }) : null;
                var withoutTiles = CameraOnly(tileRenderers);
                RenderPipeline.SubmitRenderRequest(camera, cameraRequest);
                repaint(true);
                renderPanels();
                var composed = Read(target);
                File.WriteAllBytes(Path.Combine(output, fortress ? "fortress-qhd.png" : "home-qhd.png"), image.EncodeToPNG());
                camera.targetTexture = target;
                VerifyComposite(camera, grid, tiles, target.width, target.height, world, composed, withoutTiles,
                    withoutGuards, backdropOnly, withoutStairs, withoutWallpaper);
            }
            finally
            {
                camera.targetTexture = previousCameraTarget;
                RenderTexture.active = previous;
                RenderTexture.ReleaseTemporary(reference);
                Destroy(image);
            }
        }

        private static void CheckHallArt(Tilemap map, WorldSiteArtSO art)
        {
            int occupied = 0;
            foreach (var cell in map.cellBounds.allPositionsWithin)
            {
                var sprite = map.GetSprite(cell);
                if (sprite == null) continue;
                occupied++;
                var source = art.WallpaperColumn(cell.x);
                var matrix = map.transform.localToWorldMatrix * map.GetTransformMatrix(cell);
                float width = matrix.MultiplyVector(Vector3.right * sprite.bounds.size.x).magnitude;
                float height = matrix.MultiplyVector(Vector3.up * sprite.bounds.size.y).magnitude;
                if (source.texture != art.Hallway.sprite.texture || sprite.texture != source.texture ||
                    !Mathf.Approximately(sprite.pixelsPerUnit, source.pixelsPerUnit) ||
                    source.rect != new Rect((cell.x % 3) * 16, 0, 16, 48) || sprite.rect.x != source.rect.x || sprite.rect.width != source.rect.width ||
                    sprite.rect.yMin < source.rect.yMin || sprite.rect.yMax > source.rect.yMax ||
                    Mathf.Abs(width / height - sprite.rect.width / sprite.rect.height) > .015f)
                    throw new InvalidOperationException($"Hallway at {cell} must use the original palette slice at its pixel proportions.");
            }
            if (occupied == 0) throw new InvalidOperationException("Missing hallway art in " + map.layoutGrid.name);
        }

        private static SpriteRenderer[] CheckFortressActors(UnityEngine.Grid grid)
        {
            var hierarchy = grid.GetComponentsInChildren<Transform>();
            var party = hierarchy.SingleOrDefault(t => t.name == "Party");
            var garrison = hierarchy.SingleOrDefault(t => t.name == "Garrison");
            if (party == null || garrison == null) throw new InvalidOperationException("Missing fortress actor groups.");
            bool Present(SpriteRenderer r) => r.enabled && !r.forceRenderingOff && r.sprite != null;
            if (!party.GetComponentsInChildren<SpriteRenderer>().Any(Present))
                throw new InvalidOperationException("Missing deployed party sprites.");
            var guards = garrison.GetComponentsInChildren<SpriteRenderer>().Where(Present).ToArray();
            if (guards.Length == 0) throw new InvalidOperationException("Missing garrison sprites.");
            return guards;
        }

        private void VerifyComposite(Camera camera, UnityEngine.Grid grid, Tilemap[] maps, int width, int height,
            Color32[] world, Color32[] composed, Color32[] withoutTiles, Color32[] withoutGuards, Color32[] backdropOnly,
            Color32[] withoutStairs, Color32[] withoutWallpaper)
        {
            var panel = document.rootVisualElement.worldBound;
            var field = viewport.worldBound;
            bool fortress = withoutGuards != null;
            var controls = (fortress ? sidebar : document.rootVisualElement.Q("toolbar")).worldBound;
            if (fortress && ((field.min - panel.min).sqrMagnitude > 1 || (field.max - panel.max).sqrMagnitude > 1 ||
                viewport.panel.Pick(panel.center) != viewport || controls.yMin < panel.yMin + panel.height * .65f))
                throw new InvalidOperationException("The fortress viewport must fill the screen with its commands at the bottom.");

            int guardSamples = 0, hudSamples = 0;
            var stairCounts = new Dictionary<CellCoord, int>();
            if (fortress)
            {
                var battlefield = host.World.Campaign.BattlefieldGrid;
                int exposed = 0;
                for (int y = 0; y < battlefield.Height; y++)
                for (int x = 0; x < battlefield.Width; x++)
                {
                    if (!battlefield.TryGetCell(new CellCoord(x, y), out var data) || data.Area != CellArea.Blocked) continue;
                    var screen = camera.WorldToScreenPoint(grid.GetCellCenterWorld(new Vector3Int(x, 3 * y + 1, 0)));
                    if (!camera.pixelRect.Contains(screen)) continue;
                    int i = (int)screen.y * width + (int)screen.x;
                    if (Difference(world[i], backdropOnly[i]) != 0)
                        throw new InvalidOperationException($"Exterior cell ({x},{y}) obscures the backdrop.");
                    exposed++;
                }
                if (exposed < 4) throw new InvalidOperationException("Missing visible exterior cells in QHD capture.");
                var layout = host.World.Campaign.Forts.Single(site => site.Id == fort).Layout;
                foreach (var link in layout.Stairs) { stairCounts[link.From] = 0; stairCounts[link.To] = 0; }
            }
            var endpoints = stairCounts.Keys.ToArray();
            var visibleTiles = new HashSet<Vector3Int>();
            var visibleWallpaper = new HashSet<CellCoord>();
            var renderedArea = camera.pixelRect;
            float gridDepth = camera.WorldToScreenPoint(grid.CellToWorld(Vector3Int.zero)).z;
            for (int y = 0; y < height; y += 4)
            for (int x = 0; x < width; x += 4)
            {
                int index = y * width + x;
                float u = (x + .5f) / width, v = (y + .5f) / height;
                var point = new Vector2(panel.xMin + u * panel.width, panel.yMax - v * panel.height);
                int difference = Difference(world[index], composed[index]);
                if (controls.Contains(point))
                {
                    if (difference > 12) hudSamples++;
                    continue;
                }
                if (difference > 3 || !renderedArea.Contains(new Vector2(x + .5f, y + .5f))) continue;
                if (Difference(world[index], withoutWallpaper[index]) > 12)
                {
                    var wallPixel = camera.ScreenToWorldPoint(new Vector3(x + .5f, y + .5f, gridDepth));
                    visibleWallpaper.Add(host.Coordinates.WorldToCell(wallPixel));
                }
                if (fortress && Difference(world[index], withoutGuards[index]) > 12) guardSamples++;
                if (fortress && Difference(world[index], withoutStairs[index]) > 12)
                {
                    var stairPixel = camera.ScreenToWorldPoint(new Vector3(x + .5f, y + .5f, gridDepth));
                    var logical = host.Coordinates.WorldToCell(stairPixel);
                    foreach (var end in endpoints)
                        if (Math.Abs(logical.X - end.X) <= 1 && logical.Y >= end.Y && logical.Y < end.Y + 3)
                            stairCounts[end]++;
                }
                if (Difference(world[index], withoutTiles[index]) <= 12) continue;
                var position = camera.ScreenToWorldPoint(new Vector3(x + .5f, y + .5f, gridDepth));
                var cell = grid.WorldToCell(position);
                if (visibleTiles.Contains(cell)) continue;
                foreach (var map in maps)
                {
                    if (!map.HasTile(cell)) continue;
                    visibleTiles.Add(cell);
                    break;
                }
            }
            if (visibleTiles.Count < 4 || (fortress && guardSamples < 4) || hudSamples < 20)
                throw new InvalidOperationException($"QHD {grid.name} composition failed: tile cells={visibleTiles.Count}, guard samples={guardSamples}, HUD samples={hudSamples}.");
            if (!visibleWallpaper.Any(cell => visibleWallpaper.Contains(new CellCoord(cell.X + 1, cell.Y)) &&
                visibleWallpaper.Contains(new CellCoord(cell.X + 2, cell.Y))))
                throw new InvalidOperationException("The composed QHD camera must show three adjacent wallpaper columns in " + grid.name);
            if (fortress && (endpoints.Length == 0 || endpoints.Any(end => stairCounts[end] < 4)))
                throw new InvalidOperationException("Missing visible stair opening in the QHD camera and HUD: " +
                    string.Join(", ", endpoints.Select(end => $"{end}={stairCounts[end]}")));
        }

        private static int Difference(Color32 a, Color32 b) =>
            Math.Max(Math.Abs(a.r - b.r), Math.Max(Math.Abs(a.g - b.g), Math.Abs(a.b - b.b)));

        private void Complete(string error)
        {
            var callback = finish;
            finish = null;
            document.panelSettings.targetTexture = originalPanelTarget;
            document.panelSettings.clearColor = originalClearColor;
            callback(error);
        }
    }
}
#endif
