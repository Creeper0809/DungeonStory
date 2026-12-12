#if DUNGEONSTORY_GRID_RENDERED_QA
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using DungeonStory.World.Environment;
using DungeonStory.World.Persistence;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using UnityEngine;
using UnityEngine.Rendering;

namespace DungeonStory.World.Presentation
{
    [DefaultExecutionOrder(2000)]
    internal sealed class GridWardCareCapture : MonoBehaviour
    {
        private const string A = "patient-a", B = "patient-b", Carer = "caregiver", Store = "ward-store",
            Water = "drinking-water", Food = "ration-plate", Thirst = "need:thirst", Hunger = "need:hunger";
        private const int Columns = 18, StoreX = 2, Width = 1040, Height = 310;
        private static readonly EnvironmentStepInputs Ambient = new(20, 70);
        private readonly List<string> rows = new() {
            "frame\tcase\ttime\tstock\treserved\tbag\taHydration\tbHydration\taDrinks\tbDrinks\tassists\tbInBed\tcarerCell\taPixel\tbPixel\tcarerPixel\tstorePixel\tpickups\tfoodStock\tfoodReserved\tfoodBag\taMeals\tbMeals\taSatiety" };
        private GridWorldBehaviour host;
        private GridWorldSaveData baseline;
        private Func<string> readError;
        private Action<string> finish;
        private string folder;
        private RenderTexture target;
        private Texture2D pixels;
        private RenderPipeline.StandardRequest request;
        private int frame, steps, pickupX, previousStock, pickups;
        private bool batch, mixed, discharge, treatNow, treated, capturedFirst, complete, sawClaim, moved, sawFirstDelivery;

        internal void Initialize(GridWorldBehaviour host, string output, Func<string> readError, Action<string> finish, string mode)
        {
            this.host = host;
            this.readError = readError;
            this.finish = finish;
            mixed = mode == "film-ward-mixed";
            batch = mixed || mode == "film-ward-batch";
            folder = Path.Combine(output, mixed ? "ward-mixed-frames" : batch ? "ward-batch-frames" : "ward-care-frames");
            Directory.CreateDirectory(folder);
            Require(Directory.GetFileSystemEntries(folder).Length == 0, "Ward capture requires a fresh output directory.");
            target = new RenderTexture(Width, Height, 24, RenderTextureFormat.ARGB32);
            Require(target.Create(), "Could not allocate the ward capture target.");
            pixels = new Texture2D(Width, Height, TextureFormat.RGB24, false);
            request = new RenderPipeline.StandardRequest { destination = target };
            Require(RenderPipeline.SupportsRenderRequest(host.WorldCamera, request), "Camera cannot capture ward frames.");

            var world = host.Definition.CreateWorld(Columns, 4, new CellData(TerrainKind.Ground, CellArea.Interior));
            var floor = new BoundaryEdit[Columns];
            for (int x = 0; x < Columns; x++)
                floor[x] = new BoundaryEdit(new BoundaryCoord(x, 1, BoundaryAxis.Horizontal), new CellBoundary(BoundaryKind.Floor));
            Require(world.TryChangeBoundaries(floor, out _, out var failure), failure.ToString());
            int bedA = batch ? 14 : 6, bedB = batch ? 12 : 15;
            Require(world.Facilities.TryPlaceForSetup("bed-a", "medical-bed", At(bedA), 0, out var error), error);
            Require(world.Facilities.TryPlaceForSetup("bed-b", "medical-bed", At(bedB), 0, out error), error);
            if (batch)
                Require(world.Facilities.TryPlaceForSetup(Store, "warehouse", At(StoreX), 0, out error), error);
            else
                Require(world.Construction.TryAddSupply(Store, At(StoreX), 4, out error), error);
            Add(A, bedA - 1);
            Add(B, bedB - 1);
            Add(Carer, 9);
            foreach (string id in new[] { A, B })
                Require(world.Bodies.TryInjure(id, "leg:left", 100) && world.Bodies.TryInjure(id, "leg:right", 100),
                    "Could not induce mobility injury on " + id);
            for (int i = 0; i < 900 && !(InBed(world, A) && InBed(world, B)); i++) world.Tick(.1, Ambient);
            Require(InBed(world, A) && InBed(world, B), "The single caregiver failed to admit both conscious patients.");
            Require(world.Construction.TryDepositSupply(Store, Water, batch && !mixed ? 2 : 1), "Supply rejected water.");
            if (mixed) Require(world.Construction.TryDepositSupply(Store, Food, 1), "Supply rejected food.");
            baseline = GridWorldPersistence.CaptureForSceneReload(world);
            foreach (var actor in baseline.residents.actors)
            {
                var need = Array.Find(actor.needs, n => n.id == Thirst);
                Require(need != null, "Missing thirst need on " + actor.id);
                need.value = actor.id == B ? .02f : actor.id == A && !mixed ? .17f : .90f;
                if (mixed)
                {
                    var hunger = Array.Find(actor.needs, n => n.id == Hunger);
                    Require(hunger != null, "Missing hunger need on " + actor.id);
                    hunger.value = actor.id == A ? .17f : .90f;
                }
            }
            BeginTake(world);
            var camera = host.WorldCamera;
            camera.rect = new Rect(0, 0, 1, 1);
            camera.aspect = (float)Width / Height;
            var basis = host.Coordinates.CellToWorld;
            camera.transform.position = basis.MultiplyPoint3x4(new Vector3(Columns * .5f, 1.65f, 0)) - host.Coordinates.Normal * 10;
            camera.orthographicSize = (Columns + .8f) * basis.MultiplyVector(Vector3.right).magnitude / (2 * camera.aspect);

            void Add(string id, int x) => Require(world.Construction.Workforce.TryAdd(id, At(x), 4) &&
                world.Residents.TryEnroll(id), "Could not enroll " + id);
        }

        private void BeginTake(GridWorld source)
        {
            Require(GridWorldPersistence.TryRestoreForSceneReload(baseline, source, out var world, out var error), error);
            host.ReplaceWorld(world, host.Coordinates, Ambient);
            host.SetSimulationSpeed(0);
            steps = 0; pickupX = -1; capturedFirst = complete = sawClaim = moved = false;
            pickups = 0;
            previousStock = batch ? 2 : 1;
        }

        private static CellCoord At(int x) => new(x, 1);
        private static bool InBed(GridWorld world, string patient) =>
            world.Medicine.TryReadRescue(patient, out var rescue) && rescue.Phase == RescuePhase.InBed;

        private void Update()
        {
            if (host == null) return;
            try
            {
                if (readError() is string error) throw new InvalidOperationException(error);
                if (complete)
                {
                    if (batch || discharge) { End(null); return; }
                    discharge = true;
                    BeginTake(host.World);
                }
                if (!capturedFirst) return;
                if (treatNow && !treated)
                {
                    Require(host.World.Bodies.TryTreat(B, "leg:left", 100) && host.World.Bodies.TryTreat(B, "leg:right", 100),
                        "Patient B could not recover during transport.");
                    treated = true;
                }
                host.World.Tick(.1, Ambient);
                Require(++steps < 600, "Timed out waiting for bedside care or water return. See incomplete.tsv.");
            }
            catch (Exception ex) { End(ex.ToString()); }
        }

        private void LateUpdate()
        {
            if (host == null) return;
            try
            {
                var world = host.World;
                var workers = world.Construction.Workforce;
                Require(workers.TryReadWorker(Carer, out var carer), "Missing caregiver.");
                Require(workers.TryReadWorker(A, out var a), "Missing patient A.");
                Require(workers.TryReadWorker(B, out var b), "Missing patient B.");
                Require(world.Residents.TryReadSatisfaction(A, Thirst, out var aHydration), "Missing patient A thirst.");
                Require(world.Residents.TryReadSatisfaction(B, Thirst, out var bHydration), "Missing patient B thirst.");
                var store = world.Construction.SupplySnapshots[0];
                Require(store.Id == Store, "Expected the ward's own supply.");
                var stock = store.Inventory;
                int count = stock.Count(Water), reserved = count - stock.Available(Water), bag = carer.Bag.Count(Water);
                int aDrinks = Events(A, "journal:drink"), bDrinks = Events(B, "journal:drink"), assists = 0;
                int foodStock = stock.Count(Food), foodReserved = foodStock - stock.Available(Food), foodBag = carer.Bag.Count(Food);
                int aMeals = Events(A, "journal:meal"), bMeals = Events(B, "journal:meal");
                Require(world.Residents.TryReadSatisfaction(A, Hunger, out var aSatiety), "Missing patient A hunger.");
                foreach (var record in world.Residents.GetRecentActivity(Carer))
                    if (record.Description.Contains(A + " · 병상 섭취 보조 · " + (mixed ? Food : Water)) ||
                        record.Description.Contains(B + " · 병상 섭취 보조 · " + Water)) assists += record.Count;
                int servings = batch && !mixed ? 2 : 1;
                Require(a.Bag.Count(Water) + b.Bag.Count(Water) == 0 &&
                    count + bag + aDrinks + bDrinks == servings && reserved >= 0 && reserved <= count,
                    "Water ownership or store reservation is inconsistent.");
                if (mixed)
                    Require(aDrinks == 0 && bMeals == 0 && a.Bag.Count(Food) + b.Bag.Count(Food) == 0 &&
                        foodStock + foodBag + aMeals == 1 && foodReserved >= 0 && foodReserved <= foodStock,
                        "Food ownership, recipient or store reservation is inconsistent.");
                int cargo = bag + foodBag, remainingStock = count + foodStock;
                bool bInBed = InBed(world, B);
                if (reserved > 0 && !treated)
                {
                    Require(world.Medicine.TryReadRescue(B, out var task) && task.RescuerId == Carer,
                        "Water reserved for someone other than the more thirsty eligible patient.");
                    sawClaim = true;
                }
                if (remainingStock < previousStock)
                {
                    pickups++;
                    if (batch) Require(remainingStock == 0 && cargo == 2 && pickups == 1, "Expected a single pickup of both servings.");
                }
                previousStock = remainingStock;
                if (cargo > 0 && !treated)
                {
                    if (pickupX < 0)
                    {
                        Require(sawClaim && Math.Abs(carer.Cell.X - StoreX) <= 1, "No physical stock pickup.");
                        pickupX = carer.Cell.X;
                    }
                    moved |= Math.Abs(carer.Cell.X - b.Cell.X) < Math.Abs(pickupX - b.Cell.X);
                    if (discharge && moved && Math.Abs(carer.Cell.X - b.Cell.X) >= 2) treatNow = true;
                }
                if (discharge && treated && !bInBed)
                {
                    Require(bDrinks == 0 && bHydration <= .021, "Discharged patient consumed water.");
                    // The released bag follows normal cargo return. A later valid claim by patient A is allowed.
                    if (count == 1 || aDrinks == 1) complete = true;
                }
                if (batch)
                {
                    int servedA = mixed ? aMeals : aDrinks;
                    if (bDrinks == 1 && servedA == 0 && !sawFirstDelivery)
                    {
                        Require(bInBed && moved && cargo == 1 && assists == 1 && Math.Abs(carer.Cell.X - b.Cell.X) <= 1 &&
                            bHydration > .4, "Missing first bedside handoff to B.");
                        sawFirstDelivery = true;
                    }
                    if (servedA > 0)
                    {
                        Require(sawFirstDelivery && InBed(world, A) && servedA == 1 && bDrinks == 1 && assists == 2 &&
                            Math.Abs(carer.Cell.X - a.Cell.X) <= 1 && pickups == 1 && cargo == 0 && (mixed ? aSatiety : aHydration) > .4,
                            "Missing second bedside handoff to A from the same pickup.");
                        complete = true;
                    }
                }
                else if (!discharge && bDrinks > 0)
                {
                    Require(bInBed && moved && aDrinks == 0 && assists == 1 && Math.Abs(carer.Cell.X - b.Cell.X) <= 1 &&
                        bHydration > .4 && aHydration <= .171, "Missing bedside relief, physical handoff, or journal.");
                    complete = true;
                }
                host.WorldCamera.rect = new Rect(0, 0, 1, 1);
                SaveFrame();
                rows.Add(string.Join("\t", frame, mixed ? "mixed" : batch ? "batch" : discharge ? "discharge" : "drink", (steps * .1).ToString("F1", CultureInfo.InvariantCulture),
                    count, reserved, bag, aHydration.ToString("F3", CultureInfo.InvariantCulture), bHydration.ToString("F3", CultureInfo.InvariantCulture),
                    aDrinks, bDrinks, assists, bInBed, carer.Cell.X, PixelX(a.Cell), PixelX(b.Cell), PixelX(carer.Cell), PixelX(At(StoreX)), pickups,
                    foodStock, foodReserved, foodBag, aMeals, bMeals, aSatiety.ToString("F3", CultureInfo.InvariantCulture)));
                capturedFirst = true;
                frame++;
            }
            catch (Exception ex) { End(ex.ToString()); }
        }

        private int Events(string id, string kind)
        {
            int count = 0;
            foreach (var row in host.World.Residents.GetRecentActivity(id))
                if (row.KindId == kind) count += row.Count;
            return count;
        }
        private int PixelX(CellCoord cell) => Mathf.RoundToInt(Width * host.WorldCamera.WorldToViewportPoint(
            host.Coordinates.GetCellCenterWorld(cell)).x);

        private void SaveFrame()
        {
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

        private static void Require(bool ok, string reason)
        {
            if (!ok) throw new InvalidOperationException(reason);
        }
    }
}
#endif
