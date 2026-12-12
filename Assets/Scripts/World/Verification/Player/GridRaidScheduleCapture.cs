#if DUNGEONSTORY_GRID_RENDERED_QA
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using DungeonStory.World.Environment;
using DungeonStory.World.Industry;
using DungeonStory.World.Spatial;
using UnityEngine;
using UnityEngine.Rendering;

namespace DungeonStory.World.Presentation
{
    [DefaultExecutionOrder(2000)]
    internal sealed class GridRaidScheduleCapture : MonoBehaviour
    {
        private const int Width = 1080, Height = 230, Columns = 12, Raiders = 3, Wood = 6;
        private const double Step = .15, Interval = 5;
        private const string Store = "raid-store", Till = "raid-till", Shelf = "raid-shelf", Cashier = "raid-cashier";
        private static readonly CellCoord Entry = At(0);
        private enum Stage { Shopping, Warning, EvacuationReload, Entering, CargoReload, Retreat, Reopened }
        private readonly List<string> rows = new()
        {
            "frame\tstage\tseconds\tcustomers\texited\treturned\tentered\tremaining\tactive\tescaped\tstock\tcargo\tlootEscaped\tcustomerPx\traidersPx\tentryPx\tshelfPx\ttillPx\tstorePx"
        };
        private GridWorldBehaviour host;
        private GridSandboxTools sandbox;
        private GridFacilityView view;
        private Func<string> readError;
        private Action<string> finish;
        private string folder;
        private RenderTexture target;
        private Texture2D pixels;
        private RenderPipeline.StandardRequest request;
        private Stage stage;
        private int frame, previousEntered;
        private double clock, lastEntry;

        internal void Initialize(GridWorldBehaviour host, string output, Func<string> readError, Action<string> finish)
        {
            this.host = host;
            this.readError = readError;
            this.finish = finish;
            sandbox = host.GetComponent<GridSandboxTools>();
            view = host.GetComponent<GridFacilityView>();
            folder = Path.Combine(output, "raid-frames");
            Directory.CreateDirectory(folder);
            Require(Directory.GetFileSystemEntries(folder).Length == 0, "Raid capture requires a fresh directory.");
            target = new RenderTexture(Width, Height, 24, RenderTextureFormat.ARGB32);
            Require(target.Create(), "Could not allocate raid capture texture.");
            pixels = new Texture2D(Width, Height, TextureFormat.RGB24, false);
            request = new RenderPipeline.StandardRequest { destination = target };
            Require(RenderPipeline.SupportsRenderRequest(host.WorldCamera, request), "The world camera cannot capture this raid.");

            var world = host.Definition.CreateWorld(Columns, 3, new CellData(TerrainKind.Ground, CellArea.Interior));
            var floor = new BoundaryEdit[Columns];
            for (int x = 0; x < Columns; x++)
                floor[x] = new BoundaryEdit(new BoundaryCoord(x, 1, BoundaryAxis.Horizontal), new CellBoundary(BoundaryKind.Floor));
            Require(world.TryChangeBoundaries(floor, out _, out var failure), failure.ToString());
            Require(world.Facilities.TryPlaceForSetup(Shelf, "shop-shelf", At(4), 0, out var error), error);
            Require(world.Facilities.TryPlaceForSetup(Till, "shop-checkout", At(7), 0, out error), error);
            Require(world.Facilities.TryPlaceForSetup(Store, "warehouse", At(10), 0, out error), error);
            Require(world.Facilities.TryDepositItem(Shelf, "drinking-water", 2) && world.Facilities.TryDepositItem(Store, "wood", Wood),
                "Could not stock the shop and warehouse.");
            Require(world.Construction.Workforce.TryAdd(Cashier, At(8), 4) && world.Residents.TryEnroll(Cashier) &&
                world.Shops.TryAssignCashier(Till, Cashier) && world.Shops.TryAdmit(Entry, 10, 1), "Could not open shop and admit customer.");
            host.ReplaceWorld(world, host.Coordinates, new EnvironmentStepInputs(20, 70));
            host.SetSimulationSpeed(0);
            var camera = host.WorldCamera;
            camera.rect = new Rect(0, 0, 1, 1);
            camera.aspect = (float)Width / Height;
            var basis = host.Coordinates.CellToWorld;
            camera.transform.position = basis.MultiplyPoint3x4(new Vector3(Columns * .5f, 1.55f, 0)) - host.Coordinates.Normal * 10;
            camera.orthographicSize = (Columns + .5f) * basis.MultiplyVector(Vector3.right).magnitude / (2 * camera.aspect);
        }

        private static CellCoord At(int x) => new(x, 1);

        private void Update()
        {
            try
            {
                if (readError() is string error) throw new InvalidOperationException(error);
                var world = host.World;
                var defense = world.Defense;
                var shops = world.Shops;
                if (stage == Stage.Reopened && shops.Customers[0].Cell.X >= 2) { End(null); return; }
                Require(clock < 100, "Raid capture timed out in " + stage);
                world.Tick(Step, host.EnvironmentInputs);
                clock += Step;
                if (defense.Entered != previousEntered)
                {
                    Require(shops.TotalExited == 1 && shops.Customers.Count == 0 && defense.Entered == previousEntered + 1,
                        "Raiders must enter separately after evacuation.");
                    Require(previousEntered == 0 || clock - lastEntry >= Interval - Step - .11,
                        "The next raider arrived before its scheduled interval.");
                    previousEntered = defense.Entered;
                    lastEntry = clock;
                }
                switch (stage)
                {
                    case Stage.Shopping when shops.Customers[0].BasketUnits == 1:
                        Require(defense.TryScheduleRaid("warehouse-raid", Store, "invader:scout", Entry, Raiders, Interval, out var reason), reason);
                        Require(defense.TryReadRaid(out var warning) && warning.WaitingForCustomers && warning.Remaining == Raiders &&
                            !shops.TryAdmit(Entry, 10, 1) && !shops.TryReopen(), "Raid warning did not gate shop admissions.");
                        stage = Stage.Warning;
                        break;
                    case Stage.Warning when shops.ReturnedUnits == 1 && shops.Customers.Count == 1:
                        Reload("evacuation");
                        stage = Stage.EvacuationReload;
                        break;
                    case Stage.EvacuationReload when defense.Entered == 1:
                        stage = Stage.Entering;
                        break;
                    case Stage.Entering when defense.LootTaken > 0:
                        Require(defense.TryReadRaid(out var raid) && raid.Remaining > 0 && Cargo() > 0,
                            "Expected cargo in transit and another scheduled entry at the second save.");
                        Reload("invasion");
                        stage = Stage.CargoReload;
                        break;
                    case Stage.CargoReload when defense.Entered == Raiders:
                        stage = Stage.Retreat;
                        break;
                    case Stage.Retreat when !defense.RaidInProgress:
                        Require(defense.Escaped == Raiders && defense.LootEscaped == Wood && Stock() == 0 &&
                            shops.ReturnedUnits == 1 && shops.CompletedSales == 0 && shops.TotalExited == 1, "Final ledger mismatch.");
                        Require(shops.TryReopen() && shops.TryAdmit(Entry, 10, 1) && shops.TotalAdmitted == 2,
                            "The shop did not admit a new customer after the last retreat.");
                        stage = Stage.Reopened;
                        break;
                }
            }
            catch (Exception ex) { End(ex.ToString()); }
        }

        private void Reload(string name)
        {
            var before = host.World;
            Require(before.Defense.TryReadRaid(out var raid), "Expected a scheduled raid to save.");
            var previousPath = sandbox.SavePath;
            try
            {
                sandbox.SavePath = Path.Combine(folder, name + ".grid.gz");
                Require(sandbox.SaveCheckpoint(), sandbox.LastPersistenceError);
                Require(sandbox.LoadCheckpoint(), sandbox.LastPersistenceError);
            }
            finally { sandbox.SavePath = previousPath; }
            var after = host.World;
            Require(!ReferenceEquals(before, after) && after.Defense.TryReadRaid(out var loaded) &&
                raid.Planned == loaded.Planned && raid.Remaining == loaded.Remaining && raid.Active == loaded.Active &&
                raid.WaitingForCustomers == loaded.WaitingForCustomers && raid.TargetId == loaded.TargetId &&
                after.Defense.Entered == before.Defense.Entered && after.Defense.LootTaken == before.Defense.LootTaken &&
                before.Shops.Customers.Count == after.Shops.Customers.Count && before.Shops.ReturnedUnits == after.Shops.ReturnedUnits &&
                after.Shops.IsEvacuating && !after.Shops.TryReopen(), "Saved raid or evacuation did not survive " + name + " reload.");
        }

        private int Cargo()
        {
            var defense = host.World.Defense;
            int cargo = 0;
            for (int i = 0; i < defense.ActiveCount; i++) cargo += defense.ReadInvader(i).CargoUnits;
            return cargo;
        }

        private int Stock()
        {
            Require(host.World.Facilities.TryGetSnapshot(Store, out var store), "Missing warehouse.");
            return store.Inventory.Count("wood");
        }

        private int Pixel(float x) => Mathf.RoundToInt(Width * host.WorldCamera.WorldToViewportPoint(
            host.Coordinates.CellToWorld.MultiplyPoint3x4(new Vector3(x + .5f, 1.5f, 0))).x);

        private void LateUpdate()
        {
            try
            {
                var defense = host.World.Defense;
                var shops = host.World.Shops;
                int stock = Stock(), cargo = Cargo();
                Require(stock + cargo + defense.LootEscaped == Wood, "Lost or duplicated wood.");
                Require(view.DrawnInvaderCount == defense.ActiveCount && view.DrawnCustomerCount == shops.Customers.Count,
                    "Rendered actor counts differ from the world.");
                host.WorldCamera.rect = new Rect(0, 0, 1, 1);
                RenderPipeline.SubmitRenderRequest(host.WorldCamera, request);
                var previous = RenderTexture.active;
                try
                {
                    RenderTexture.active = target;
                    pixels.ReadPixels(new Rect(0, 0, Width, Height), 0, 0);
                    pixels.Apply();
                    File.WriteAllBytes(Path.Combine(folder, $"{frame:D4}.png"), pixels.EncodeToPNG());
                }
                finally { RenderTexture.active = previous; }
                int customerPixel = -1;
                if (shops.Customers.Count == 1)
                {
                    var visitor = shops.Customers[0];
                    customerPixel = Pixel(Mathf.Lerp(visitor.Cell.X, visitor.NextCell.X, visitor.TravelFraction));
                }
                var raiders = new List<string>();
                for (int i = 0; i < defense.ActiveCount; i++)
                {
                    var actor = defense.ReadInvader(i);
                    raiders.Add($"{actor.Id}:{Pixel(actor.X)}:{actor.CargoUnits}");
                }
                rows.Add(string.Join("\t", frame++, stage, clock.ToString("F2", CultureInfo.InvariantCulture), shops.Customers.Count,
                    shops.TotalExited, shops.ReturnedUnits, defense.Entered, defense.TryReadRaid(out var raid) ? raid.Remaining : 0,
                    defense.ActiveCount, defense.Escaped, stock, cargo, defense.LootEscaped, customerPixel, string.Join(",", raiders),
                    Pixel(0), Pixel(4), Pixel(7), Pixel(10)));
            }
            catch (Exception ex) { End(ex.ToString()); }
        }

        private void End(string error)
        {
            enabled = false;
            File.WriteAllLines(Path.Combine(folder, error == null ? "frames.tsv" : "incomplete.tsv"), rows);
            finish(error);
        }

        private void OnDestroy()
        {
            if (target != null) { target.Release(); Destroy(target); }
            if (pixels != null) Destroy(pixels);
        }

        private static void Require(bool valid, string reason)
        {
            if (!valid) throw new InvalidOperationException(reason);
        }
    }
}
#endif
