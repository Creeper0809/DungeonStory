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
    internal sealed class GridRoomShopCapture : MonoBehaviour
    {
        private enum Stage { TwoRooms, WallRemoved, Shopping, AtRightTill, WallRebuilt, OpenDoor, AtLeftTill, Paid, Exited, MergedSales }
        private const int Width = 1200, Height = 320, Columns = 15, DividerX = 8;
        private const string LeftTill = "left-till", LeftShelf = "left-shelf", RightTill = "right-till", RightShelf = "right-shelf";
        private const string Water = "drinking-water";
        private readonly BoundaryCoord divider = new(DividerX, 0, BoundaryAxis.Vertical);
        private readonly List<string> log = new() { "frame\tstage\tgameSeconds\tboundary\tleftRoom\trightRoom\tleftSales\trightSales\tleftRevenue\trightRevenue\tleftStock\trightStock\tcustomerX\tphase\tcheckout\twallet\tbasket\tpurchased\texited" };
        private GridWorldBehaviour host;
        private Func<string> readError;
        private Action<string> finish;
        private RenderTexture target;
        private Texture2D pixels;
        private RenderPipeline.StandardRequest request;
        private string folder;
        private Stage stage;
        private int frames, stageFrames;
        private double gameSeconds;

        internal void Initialize(GridWorldBehaviour host, string output, Func<string> readError, Action<string> finish)
        {
            this.host = host;
            this.readError = readError;
            this.finish = finish;
            folder = Path.Combine(output, "room-frames");
            Directory.CreateDirectory(folder);
            Require(Directory.GetFileSystemEntries(folder).Length == 0, "Room capture requires an empty directory: " + folder);
            target = new RenderTexture(Width, Height, 24, RenderTextureFormat.ARGB32);
            Require(target.Create(), "Cannot allocate room camera texture.");
            pixels = new Texture2D(Width, Height, TextureFormat.RGB24, false);
            request = new RenderPipeline.StandardRequest { destination = target };
            Require(RenderPipeline.SupportsRenderRequest(host.WorldCamera, request), "Room camera does not support capture.");

            var world = host.Definition.CreateWorld(Columns, 2, new CellData(TerrainKind.Ground, CellArea.Interior));
            var shell = new List<BoundaryEdit>();
            for (int x = 0; x < Columns; x++)
            {
                Edge(x, 0, BoundaryAxis.Horizontal, BoundaryKind.Floor);
                Edge(x, 2, BoundaryAxis.Horizontal, BoundaryKind.Roof);
            }
            for (int y = 0; y < 2; y++)
            {
                Edge(0, y, BoundaryAxis.Vertical, BoundaryKind.Wall);
                Edge(DividerX, y, BoundaryAxis.Vertical, BoundaryKind.Wall);
                Edge(Columns, y, BoundaryAxis.Vertical, BoundaryKind.Wall);
            }
            Require(world.TryChangeBoundaries(shell, out _, out var failure), failure.ToString());
            Shop(LeftTill, LeftShelf, "left-cashier", 1, 6, 2);
            Shop(RightTill, RightShelf, "right-cashier", 10, 13, 11);
            host.ReplaceWorld(world, host.Coordinates, new EnvironmentStepInputs(20, 70));
            host.SetSimulationSpeed(0);
            if (!host.TryGetComponent<GridRoomDebugView>(out var overlay)) overlay = host.gameObject.AddComponent<GridRoomDebugView>();
            overlay.enabled = true;
            var camera = host.WorldCamera;
            camera.rect = new Rect(0, 0, 1, 1);
            camera.aspect = (float)Width / Height;
            var basis = host.Coordinates.CellToWorld;
            camera.transform.position = basis.MultiplyPoint3x4(new Vector3(Columns * .5f, 1, 0)) - host.Coordinates.Normal * 10;
            camera.orthographicSize = (Columns + .8f) * basis.MultiplyVector(Vector3.right).magnitude / (2 * camera.aspect);

            void Edge(int x, int y, BoundaryAxis axis, BoundaryKind kind) =>
                shell.Add(new BoundaryEdit(new BoundaryCoord(x, y, axis), new CellBoundary(kind)));
            void Shop(string till, string shelf, string cashier, int tillX, int shelfX, int personX)
            {
                Require(world.Facilities.TryPlaceForSetup(till, "shop-checkout", new CellCoord(tillX, 0), 0, out var error), error);
                Require(world.Facilities.TryPlaceForSetup(shelf, "shop-shelf", new CellCoord(shelfX, 0), 0, out error), error);
                Require(world.Facilities.TryDepositItem(shelf, Water, 1), "Shelf rejected stock: " + shelf);
                Require(world.Construction.Workforce.TryAdd(cashier, new CellCoord(personX, 0), 4) && world.Residents.TryEnroll(cashier)
                    && world.Shops.TryAssignCashier(till, cashier), "Could not assign cashier: " + cashier);
            }
        }

        private void Update()
        {
            if (host == null) return;
            try
            {
                Require(readError() == null, readError());
                var world = host.World;
                var shops = world.Shops;
                bool holdComplete = stageFrames >= 14;
                switch (stage)
                {
                    case Stage.TwoRooms when holdComplete: ChangeDivider(BoundaryKind.Open); Enter(Stage.WallRemoved); break;
                    case Stage.WallRemoved when holdComplete:
                        Require(shops.TryAdmit(new CellCoord(7, 0), 10, 1), "Could not admit customer to merged shop.");
                        Enter(Stage.Shopping); break;
                    case Stage.Shopping:
                        Tick();
                        if (PayingAt(RightTill)) Enter(Stage.AtRightTill);
                        break;
                    case Stage.AtRightTill when holdComplete: ChangeDivider(BoundaryKind.Wall); Enter(Stage.WallRebuilt); break;
                    case Stage.WallRebuilt when holdComplete: ChangeDivider(BoundaryKind.OpenDoor); Enter(Stage.OpenDoor); break;
                    case Stage.OpenDoor:
                        Tick();
                        if (PayingAt(LeftTill)) Enter(Stage.AtLeftTill);
                        break;
                    case Stage.AtLeftTill when holdComplete:
                        Tick();
                        if (shops.CompletedSales == 1)
                        {
                            var shopper = shops.Customers[0];
                            Require(shopper.Wallet == 7 && shopper.BasketUnits == 0 && shopper.PurchasedUnits == 1, "Customer settlement mismatch.");
                            Enter(Stage.Paid);
                        }
                        break;
                    case Stage.Paid when holdComplete:
                        Tick();
                        if (shops.TotalExited == 1)
                        {
                            Require(shops.Revenue == 3 && shops.ReturnedUnits == 0, "Unexpected exit ledger.");
                            Enter(Stage.Exited);
                        }
                        break;
                    case Stage.Exited when holdComplete: ChangeDivider(BoundaryKind.Open); Enter(Stage.MergedSales); break;
                    case Stage.MergedSales when holdComplete: End(null); break;
                }
            }
            catch (Exception ex) { End(ex.ToString()); }
        }

        private void Tick()
        {
            Require(gameSeconds < 120, "Room capture timed out during " + stage);
            host.World.Tick(.1, host.EnvironmentInputs);
            gameSeconds += .1;
        }

        private bool PayingAt(string till) => host.World.Shops.Customers.Count == 1 &&
            host.World.Shops.Customers[0].Phase == ShopPhase.Paying && host.World.Shops.Customers[0].CheckoutId == till &&
            host.World.Shops.Customers[0].Progress > 0;
        private void Enter(Stage next) { stage = next; stageFrames = 0; }
        private void ChangeDivider(BoundaryKind kind) =>
            Require(host.World.TryChangeBoundary(divider, new CellBoundary(kind), out _, out var failure), failure.ToString());

        private void LateUpdate()
        {
            if (host == null) return;
            try
            {
                var world = host.World;
                var shops = world.Shops;
                var left = ReadRoom(LeftTill, LeftShelf);
                var right = ReadRoom(RightTill, RightShelf);
                var boundary = world.Grid.GetBoundary(divider).Kind;
                bool merged = boundary == BoundaryKind.Open;
                int perRoom = merged ? 2 : 1;
                Require((left.RoomId == right.RoomId) == merged && left.ShelfCount == perRoom && left.CheckoutCount == perRoom
                    && left.CashierCount == perRoom && right.ShelfCount == perRoom && right.CheckoutCount == perRoom
                    && right.CashierCount == perRoom, "Room ownership mismatch at " + stage);
                Require(left.CompletedSales == shops.CompletedSales && right.CompletedSales == (merged ? shops.CompletedSales : 0)
                    && left.Revenue == 3 * left.CompletedSales && right.Revenue == 3 * right.CompletedSales, "Room ledger mismatch.");
                int leftStock = Stock(LeftShelf), rightStock = Stock(RightShelf);
                Require(rightStock == 1 && (stage < Stage.AtRightTill || leftStock == 0), "Room stock mismatch.");
                bool visiting = shops.Customers.Count == 1;
                var customer = visiting ? shops.Customers[0] : default;
                host.WorldCamera.rect = new Rect(0, 0, 1, 1);
                RenderPipeline.SubmitRenderRequest(host.WorldCamera, request);
                var previous = RenderTexture.active;
                try
                {
                    RenderTexture.active = target;
                    pixels.ReadPixels(new Rect(0, 0, Width, Height), 0, 0);
                    pixels.Apply();
                    File.WriteAllBytes(Path.Combine(folder, $"{frames:D4}.png"), pixels.EncodeToPNG());
                }
                finally { RenderTexture.active = previous; }
                log.Add(string.Join("\t", frames, stage, gameSeconds.ToString("F1", CultureInfo.InvariantCulture), boundary,
                    left.RoomId, right.RoomId, left.CompletedSales, right.CompletedSales, left.Revenue, right.Revenue, leftStock, rightStock,
                    visiting ? customer.Cell.X : -1, visiting ? customer.Phase.ToString() : "", customer.CheckoutId,
                    customer.Wallet, customer.BasketUnits, customer.PurchasedUnits, shops.TotalExited));
                frames++; stageFrames++;
            }
            catch (Exception ex) { End(ex.ToString()); }
        }

        private int Stock(string shelf)
        {
            Require(host.World.Facilities.TryGetSnapshot(shelf, out var fixture), "Missing " + shelf);
            return fixture.Inventory.Count(Water);
        }

        private ShopRoomSnapshot ReadRoom(string till, string shelf)
        {
            Require(host.World.Shops.TryReadShopRoom(till, out var room), "Missing room for " + till);
            Require(host.World.Shops.TryReadShopRoom(shelf, out var owner) && room.RoomId == owner.RoomId, "Shelf ownership mismatch.");
            return room;
        }

        private void End(string error)
        {
            enabled = false;
            File.WriteAllLines(Path.Combine(folder, error == null ? "frames.tsv" : "incomplete.tsv"), log);
            finish(error);
        }

        private void OnDestroy()
        {
            if (target != null) { target.Release(); Destroy(target); }
            if (pixels != null) Destroy(pixels);
        }

        private static void Require(bool valid, string error)
        {
            if (!valid) throw new InvalidOperationException(error);
        }
    }
}
#endif
