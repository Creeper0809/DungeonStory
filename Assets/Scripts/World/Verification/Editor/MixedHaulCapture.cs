using DungeonStory.World.Inventory;
using System;
using System.Globalization;
using System.IO;
using System.Linq;
using DungeonStory.World.Content;
using DungeonStory.World.Construction;
using DungeonStory.World.Environment;
using DungeonStory.World.Presentation;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;

namespace DungeonStory.World.Editor
{
    [InitializeOnLoad]
    internal static class MixedHaulCapture
    {
        private enum Scenario { Construction, Restock, Ground }
        private const string Active = "DungeonStory.MixedHaulFilm", Worker = "porter", Depot = "depot", A = "wood-stop", B = "stone-stop";
        private const int Width = 960, Height = 250, Columns = 18;
        private static readonly EnvironmentStepInputs Air = new(20, 70);
        private static Scenario scenario;
        private static GridWorldBehaviour host;
        private static GridWorld world;
        private static RenderTexture target;
        private static Texture2D pixels;
        private static RenderPipeline.StandardRequest request;
        private static StreamWriter trace;
        private static int frame, lastUnityFrame, walk, trips, previousCargo, previousX;
        private static bool mixedCargo;
        private static string folder, root, failure;
        private static int HomeX => scenario == Scenario.Ground ? 14 : 2;
        private static int Ax => scenario == Scenario.Ground ? 3 : 12;
        private static int Bx => scenario == Scenario.Ground ? 6 : 14;
        private static CellCoord At(int x) => new(x, 1);

        static MixedHaulCapture()
        {
            EditorApplication.update += Update;
            Application.logMessageReceived += (message, stack, type) =>
            {
                if (SessionState.GetBool(Active, false) && (type == LogType.Error || type == LogType.Exception || type == LogType.Assert))
                    failure = message + "\n" + stack;
            };
        }

        internal static void Run()
        {
            EditorSceneManager.OpenScene(GridSandboxVerification.ScenePath);
            SessionState.SetBool(Active, true);
            SessionState.SetFloat(Active + ".start", (float)EditorApplication.timeSinceStartup);
            EditorApplication.isPlaying = true;
        }

        private static void Update()
        {
            if (!SessionState.GetBool(Active, false)) return;
            try
            {
                Require(failure == null, failure);
                Require(EditorApplication.timeSinceStartup - SessionState.GetFloat(Active + ".start", 0) < 300, "Mixed haul Play capture timed out.");
                if (!EditorApplication.isPlaying || Time.frameCount == lastUnityFrame) return;
                lastUnityFrame = Time.frameCount;
                if (host == null)
                {
                    host = UnityEngine.Object.FindFirstObjectByType<GridWorldBehaviour>();
                    if (host == null || host.World == null) { host = null; return; }
                    root = Path.Combine(Path.GetDirectoryName(Application.consoleLogPath), "mixed-haul");
                    target = new RenderTexture(Width, Height, 24, RenderTextureFormat.ARGB32);
                    Require(target.Create(), "No graphics device for haul film.");
                    request = new RenderPipeline.StandardRequest { destination = target };
                    Require(RenderPipeline.SupportsRenderRequest(host.WorldCamera, request), "Grid camera cannot render haul film.");
                    pixels = new Texture2D(Width, Height, TextureFormat.RGB24, false);
                    Setup();
                    return;
                }
                if (Capture())
                {
                    trace.Dispose(); trace = null;
                    if (scenario == Scenario.Ground) { Finish(null); return; }
                    scenario++;
                    Setup();
                    return;
                }
                world.Tick(.25, Air);
                Require(frame < 700, "Courier failed to finish " + scenario);
            }
            catch (Exception ex) { Finish(ex.ToString()); }
        }

        private static void Setup()
        {
            var catalog = AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>("Assets/Settings/World/SandboxContent/WorldCatalog.asset");
            world = catalog.CreateWorld(Columns, 4, new CellData(TerrainKind.Ground, CellArea.Interior));
            var floor = new BoundaryEdit[Columns];
            for (int x = 0; x < Columns; x++)
                floor[x] = new BoundaryEdit(new BoundaryCoord(x, 1, BoundaryAxis.Horizontal), new CellBoundary(BoundaryKind.Floor));
            Require(world.TryChangeBoundaries(floor, out _, out var failure), failure.ToString());
            var facilities = world.Facilities;
            var construction = world.Construction;
            Require(facilities.TryPlaceForSetup(Depot, "warehouse", At(HomeX), 0, out string error), error);
            if (scenario == Scenario.Ground)
            {
                Require(construction.Ground.TryDrop(At(Ax), "wood", 2) && construction.Ground.TryDrop(At(Bx), "stone", 5), "Could not drop ground resources.");
            }
            else
            {
                Require(facilities.TryDepositItem(Depot, "wood", 2) && facilities.TryDepositItem(Depot, "stone", 2), "Could not seed warehouse.");
                if (scenario == Scenario.Construction)
                {
                    Require(construction.TryStart(A, "bed", At(Ax), 0, out error), error);
                    Require(construction.TryStart(B, "toilet", At(Bx), 0, out error), error);
                }
                else
                {
                    Require(facilities.TryPlaceForSetup(A, "shop-shelf", At(Ax), 0, out error), error);
                    Require(facilities.TryPlaceForSetup(B, "shop-shelf", At(Bx), 0, out error), error);
                    Require(facilities.TryConfigureShelf(A, "wood", 2, out error), error);
                    Require(facilities.TryConfigureShelf(B, "stone", 2, out error), error);
                }
            }
            Require(construction.Workforce.TryAdd(Worker, At(1), 4), "Could not add the hauler.");
            host.ReplaceWorld(world, host.Coordinates);
            host.SetSimulationSpeed(0);
            var camera = host.WorldCamera;
            camera.rect = new Rect(0, 0, 1, 1);
            camera.aspect = (float)Width / Height;
            var basis = host.Coordinates.CellToWorld;
            camera.transform.position = basis.MultiplyPoint3x4(new Vector3(Columns * .5f, 1.65f, 0)) - host.Coordinates.Normal * 10;
            camera.orthographicSize = (Columns + .8f) * basis.MultiplyVector(Vector3.right).magnitude / (2 * camera.aspect);
            folder = Path.Combine(root, scenario.ToString().ToLowerInvariant());
            Directory.CreateDirectory(folder);
            Require(Directory.GetFileSystemEntries(folder).Length == 0, "Mixed haul capture requires fresh output: " + folder);
            trace = new StreamWriter(Path.Combine(folder, "frames.tsv")) { AutoFlush = true };
            trace.WriteLine("frame\tseconds\tstage\tworkerX\tworkerPixel\tdepotPixel\taPixel\tbPixel\twarehouseWood\twarehouseStone\tbagWood\tbagStone\taUnits\tbUnits\ttrips\twalk\tdone\tmixedSeen");
            frame = trips = walk = previousCargo = 0;
            previousX = 1;
            mixedCargo = false;
        }

        private static bool Capture()
        {
            Require(world.Construction.Workforce.TryReadWorker(Worker, out var worker), "Missing hauler.");
            var depot = Stock(Depot);
            int wood = worker.Bag.Count("wood"), stone = worker.Bag.Count("stone");
            int loaded = wood + stone, x = worker.Cell.X;
            if (loaded > 0 && previousCargo == 0) trips++;
            walk += Math.Abs(x - previousX);
            previousX = x; previousCargo = loaded;
            mixedCargo |= wood > 0 && stone > 0;
            int aUnits, bUnits;
            bool done;
            if (scenario == Scenario.Construction)
            {
                aUnits = BuiltOrDelivered(A, "wood"); bUnits = BuiltOrDelivered(B, "stone");
                done = world.Facilities.TryGetSnapshot(A, out _) && world.Facilities.TryGetSnapshot(B, out _);
            }
            else if (scenario == Scenario.Restock)
            {
                aUnits = Stock(A).Count("wood"); bUnits = Stock(B).Count("stone");
                done = aUnits == 2 && bUnits == 2;
            }
            else
            {
                aUnits = world.Construction.Ground.ReadPilesAt(At(Ax)).Sum(p => p.Inventory.Count("wood"));
                bUnits = world.Construction.Ground.ReadPilesAt(At(Bx)).Sum(p => p.Inventory.Count("stone"));
                done = depot.Count("wood") == 2 && depot.Count("stone") == 5;
            }
            Require(wood + depot.Count("wood") + aUnits == 2 && stone + depot.Count("stone") + bUnits == (scenario == Scenario.Ground ? 5 : 2), "Cargo conservation failed in " + scenario);
            if (done) Require(loaded == 0 && trips > 0, "Unfinished cargo at completion.");
            host.WorldCamera.rect = new Rect(0, 0, 1, 1);
            RenderPipeline.SubmitRenderRequest(host.WorldCamera, request);
            var previous = RenderTexture.active;
            try
            {
                RenderTexture.active = target; pixels.ReadPixels(new Rect(0, 0, Width, Height), 0, 0);
                pixels.Apply(); File.WriteAllBytes(Path.Combine(folder, $"{frame:D4}.png"), pixels.EncodeToPNG());
            }
            finally { RenderTexture.active = previous; }
            trace.WriteLine(string.Join("\t", frame, (frame * .25).ToString("F2", CultureInfo.InvariantCulture), worker.Stage,
                x, Pixel(x), Pixel(HomeX), Pixel(Ax), Pixel(Bx), depot.Count("wood"), depot.Count("stone"), wood, stone,
                aUnits, bUnits, trips, walk, done, mixedCargo));
            frame++;
            return done;
        }

        private static int BuiltOrDelivered(string id, string item)
        {
            if (world.Facilities.TryGetSnapshot(id, out _)) return 2;
            var site = world.Construction.SiteSnapshots.Single(s => s.Id == id);
            return site.Delivered.Count(item) + site.Consumed(item);
        }

        private static InventorySnapshot Stock(string id)
        {
            Require(world.Facilities.TryGetSnapshot(id, out var facility), "Missing " + id);
            return facility.Inventory;
        }

        private static int Pixel(int x) => Mathf.RoundToInt(Width * host.WorldCamera.WorldToViewportPoint(host.Coordinates.GetCellCenterWorld(At(x))).x);

        private static void Finish(string error)
        {
            SessionState.SetBool(Active, false);
            trace?.Dispose();
            if (target != null) { target.Release(); UnityEngine.Object.DestroyImmediate(target); }
            if (pixels != null) UnityEngine.Object.DestroyImmediate(pixels);
            File.WriteAllText(Path.Combine(Path.GetDirectoryName(Application.consoleLogPath), "mixed-haul-result.txt"), error ?? "PASS");
            if (error == null) Debug.Log("MIXED_HAUL_FILM=PASS");
            else Debug.LogError(error);
            EditorApplication.Exit(error == null ? 0 : 1);
        }

        private static void Require(bool ok, string message)
        {
            if (!ok) throw new InvalidOperationException(message);
        }
    }
}
