#if DUNGEONSTORY_GRID_RENDERED_QA
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using DungeonStory.World.Environment;
using DungeonStory.World.Persistence;
using DungeonStory.World.Spatial;
using UnityEngine;
using UnityEngine.Rendering;

namespace DungeonStory.World.Presentation
{
    // Sample the world camera after the facility and worker meshes have updated for this simulation frame.
    [DefaultExecutionOrder(2000)]
    internal sealed class GridFacilityInteractionCapture : MonoBehaviour
    {
        private const int Width = 800, Height = 450, Floor = 2;
        private const string Actor = "showcase-resident", Target = "showcase-facility", Checkout = "showcase-checkout";
        private static readonly string[] Clips = { "bed", "water", "shop" };
        private readonly List<string> frames = new List<string>();
        private GridWorldBehaviour host;
        private RenderTexture target;
        private Texture2D pixels;
        private RenderPipeline.StandardRequest request;
        private Func<string> readError;
        private Action<string> finish;
        private string root, folder;
        private int clip, frame;
        private double clock;
        private bool recording, seenUse, completed;

        internal void Initialize(GridWorldBehaviour worldHost, string output, Func<string> error, Action<string> onFinish)
        {
            host = worldHost;
            root = Path.Combine(output, "interaction-frames");
            readError = error;
            finish = onFinish;
            target = new RenderTexture(Width, Height, 24, RenderTextureFormat.ARGB32);
            Require(target.Create(), "Could not allocate the interaction capture target.");
            pixels = new Texture2D(Width, Height, TextureFormat.RGB24, false);
            request = new RenderPipeline.StandardRequest { destination = target };
            Require(RenderPipeline.SupportsRenderRequest(host.WorldCamera, request), "The world camera cannot render the interaction capture.");
            SetUp();
        }

        private void SetUp()
        {
            frame = 0;
            clock = 0;
            recording = seenUse = completed = false;
            folder = Path.Combine(root, Clips[clip]);
            Directory.CreateDirectory(folder);
            Require(Directory.GetFiles(folder).Length == 0, "Capture output must be a fresh folder: " + folder);
            frames.Clear();
            frames.Add("frame\tgameSeconds\taction\ttarget\tcompletedUses\tactiveCustomers\tpaidSales\trevenue\tstock\ttapOpen\tuseProgress");
            var world = host.Definition.CreateWorld(13, 5, new CellData(TerrainKind.Ground, CellArea.Interior));
            var floor = new BoundaryEdit[13];
            for (int x = 0; x < floor.Length; x++)
                floor[x] = new BoundaryEdit(new BoundaryCoord(x, Floor, BoundaryAxis.Horizontal), new CellBoundary(BoundaryKind.Floor));
            Require(world.TryChangeBoundaries(floor, out _, out var failure), "Could not lay the showcase floor: " + failure);
            string definition = clip == 0 ? "bed" : clip == 1 ? "washbasin" : "shop-shelf";
            Require(world.Facilities.TryPlaceForSetup(Target, definition, new CellCoord(6, Floor), 0, out var error), error);
            if (clip != 0) Require(world.Facilities.TryDepositItem(Target, "drinking-water", 1), "The facility rejected its water stock.");
            if (clip == 2)
                Require(world.Facilities.TryPlaceForSetup(Checkout, "shop-checkout", new CellCoord(9, Floor), 0, out error), error);
            Require(world.Construction.Workforce.TryAdd(Actor, new CellCoord(clip == 2 ? 10 : 3, Floor), 4) &&
                world.Residents.TryEnroll(Actor), "Could not enroll the showcase resident.");
            if (clip < 2)
            {
                // Start with a tired or dirty resident. AI chooses the facility and runs the entire visit.
                var start = GridWorldPersistence.CaptureForSceneReload(world);
                string needId = clip == 0 ? "need:sleep" : "need:hygiene";
                var need = Array.Find(start.residents.actors[0].needs, row => row.id == needId);
                Require(need != null, "Missing showcase need " + needId);
                need.value = clip == 0 ? .28 : .15;
                Require(GridWorldPersistence.TryRestoreForSceneReload(start, world, out var restored, out error), error);
                world = restored;
            }
            else
            {
                Require(world.Shops.TryAssignCashier(Checkout, Actor), "The showcase checkout rejected its cashier.");
                Require(world.Shops.TryAdmit(new CellCoord(2, Floor), 10), "The showcase shop rejected its customer.");
            }
            host.ReplaceWorld(world, host.Coordinates, new EnvironmentStepInputs(20, 70));
            host.SetSimulationSpeed(0);
            host.WorldCamera.transform.position = host.Coordinates.GetCellCenterWorld(new CellCoord(clip == 2 ? 6 : 5, Floor))
                - host.Coordinates.Normal * 10;
            host.WorldCamera.orthographicSize = (clip == 2 ? 3f : 1.8f) * host.Coordinates.CellHeight;
        }

        private void Update()
        {
            if (host == null) return;
            try
            {
                if (readError() is string error) throw new InvalidOperationException(error);
                if (completed)
                {
                    if (++clip == Clips.Length) { StopCapture(null); return; }
                    SetUp();
                    return;
                }
                // Advance the normal world clock by a fixed amount per captured frame. Disk I/O cannot distort the sequence.
                double step = .1;
                if (clip == 0 && host.World.Residents.TryRead(Actor, out var sleeper) && sleeper.UsingFacility &&
                    sleeper.FacilityUseSeconds > 1 && sleeper.FacilityUseProgress < .85)
                    step = .5;
                host.World.Tick(step, host.EnvironmentInputs);
                clock += step;
                Require(clock <= 600, "No completed " + Clips[clip] + " interaction within 600 game seconds.");
            }
            catch (Exception ex) { StopCapture(ex.ToString()); }
        }

        private void LateUpdate()
        {
            if (host == null) return;
            try
            {
                var world = host.World;
                Require(world.Residents.TryRead(Actor, out var resident), "The showcase resident disappeared.");
                string action = resident.Action, targetId = resident.TargetId;
                long uses = 0;
                if (clip == 2)
                {
                    recording = true;
                    if (world.Shops.Customers.Count > 0)
                    {
                        var visitor = world.Shops.Customers[0];
                        action = visitor.Phase.ToString();
                        targetId = visitor.CheckoutId;
                    }
                    else
                    {
                        action = "Exited";
                        Require(world.Shops.CompletedSales == 1 && world.Shops.TotalExited == 1 &&
                            world.Shops.Revenue == 3, "The filmed customer must pick up, pay for and leave with one item.");
                        completed = true;
                    }
                }
                else
                {
                    recording |= targetId == Target;
                    seenUse |= targetId == Target && resident.UsingFacility;
                    uses = world.Residents.CompletedFacilityUsesForQa(clip == 0 ? "need:sleep" : "need:hygiene");
                    completed = seenUse && uses == 1;
                }
                if (!recording && frame > 0) return;
                Require(world.Facilities.TryGetSnapshot(Target, out var facility), "The filmed facility disappeared.");
                int stock = clip == 0 ? 0 : facility.Inventory.Count("drinking-water");
                if (completed && clip != 0) Require(stock == 0, "The filmed interaction must spend one unit of stock.");
                if (clip == 1) Require(facility.IsTapOpen == resident.UsingFacility,
                    "The filmed water valve must follow the actual facility-use interval.");
                if (completed)
                {
                    int logged = 0;
                    string kind = clip == 2 ? "journal:checkout" : "journal:facility-use";
                    foreach (var entry in world.Residents.GetRecentActivity(Actor))
                        if (entry.KindId == kind) logged += entry.Count;
                    Require(logged == 1, "The resident must record the filmed outcome exactly once: " + kind);
                }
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
                frames.Add(string.Join("\t", frame, clock.ToString("F2", CultureInfo.InvariantCulture),
                    action, targetId, uses, world.Shops.Customers.Count, world.Shops.CompletedSales, world.Shops.Revenue,
                    stock, facility.IsTapOpen, resident.FacilityUseProgress.ToString("F3", CultureInfo.InvariantCulture)));
                frame++;
                if (completed)
                    File.WriteAllLines(Path.Combine(folder, "frames.tsv"), frames);
            }
            catch (Exception ex) { StopCapture(ex.ToString()); }
        }

        private void StopCapture(string error)
        {
            enabled = false;
            if (error != null && folder != null) File.WriteAllLines(Path.Combine(folder, "incomplete.tsv"), frames);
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
