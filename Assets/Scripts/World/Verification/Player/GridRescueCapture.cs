#if DUNGEONSTORY_GRID_RENDERED_QA
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using DungeonStory.World.Environment;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using UnityEngine;
using UnityEngine.Rendering;

namespace DungeonStory.World.Presentation
{
    [DefaultExecutionOrder(2000)]
    internal sealed class GridRescueCapture : MonoBehaviour
    {
        private const int Columns = 18, Width = 1040, Height = 310, Floor = 1, StartX = 2, BedX = 15, DepotX = 12;
        private const string Critical = "patient-critical", Waiting = "patient-waiting", Bed = "ward-bed",
            Depot = "aid-stock", Dressing = "item:wound-dressing";
        private readonly List<string> rows = new()
        {
            "frame\ttime\tcriticalPhase\twaitingPhase\tbed\tcarrier\tfirst\treplacement\tcriticalPixel\twaitingPixel\tcarrierPixel\tbedPixel\tcriticalCell\tcarrierCell\tfieldOrder\tstock\tfieldRecords\tbloodLoss\tinterrupted\tarrivalRecords\tclinician\tclinicianCell\tclinicianPixel\tbag\tdepotCell\tdepotPixel\twaitingCell"
        };
        private GridWorldBehaviour host;
        private Func<string> readError;
        private Action<string> finish;
        private string folder, first, replacement, dressingCarrier;
        private RenderTexture target;
        private Texture2D pixels;
        private RenderPipeline.StandardRequest request;
        private int frame;
        private double seconds, previousBlood;
        private bool interrupted, sawOrder, sawStockSpent, sawCriticalInTransit, readyToInterrupt, arrived;
        private int pickupX = -1;
        private bool movedWithDressing;

        internal void Initialize(GridWorldBehaviour host, string output, Func<string> readError, Action<string> finish)
        {
            this.host = host;
            this.readError = readError;
            this.finish = finish;
            folder = Path.Combine(output, "rescue-frames");
            Directory.CreateDirectory(folder);
            Require(Directory.GetFileSystemEntries(folder).Length == 0, "Rescue capture requires a fresh output directory.");
            target = new RenderTexture(Width, Height, 24, RenderTextureFormat.ARGB32);
            Require(target.Create(), "Could not allocate the rescue capture target.");
            pixels = new Texture2D(Width, Height, TextureFormat.RGB24, false);
            request = new RenderPipeline.StandardRequest { destination = target };
            Require(RenderPipeline.SupportsRenderRequest(host.WorldCamera, request), "Camera cannot capture rescue frames.");

            var world = host.Definition.CreateWorld(Columns, 4, new CellData(TerrainKind.Ground, CellArea.Interior));
            var floor = new BoundaryEdit[Columns];
            for (int x = 0; x < Columns; x++)
                floor[x] = new BoundaryEdit(new BoundaryCoord(x, Floor, BoundaryAxis.Horizontal), new CellBoundary(BoundaryKind.Floor));
            Require(world.TryChangeBoundaries(floor, out _, out var failure), failure.ToString());
            Require(world.Facilities.TryPlaceForSetup(Bed, "medical-bed", At(BedX), 0, out string error), error);
            Require(world.Construction.TryAddSupply(Depot, At(DepotX), 1, out error), error);
            Require(world.Construction.TryDepositSupply(Depot, Dressing, 1), "Supply rejected the dressing.");
            // Place the conscious patient first and nearer the bed, so neither insertion order nor distance favors the critical patient.
            Add(Waiting, 8);
            Add(Critical, StartX);
            Add("helper-near-critical", 4);
            Add("helper-near-waiting", 7);
            Add("helper-reserve", 14);
            InjureLegs(world, Waiting);
            InjureLegs(world, Critical);
            Require(world.Bodies.TryInjure(Critical, "brain", 12), "Critical trauma was not applied.");
            Require(world.Bodies.TryReadVitals(Critical, out var critical) && !critical.IsConscious, "Expected unconscious patient.");
            Require(world.Bodies.TryReadVitals(Waiting, out var waiting) && waiting.IsDowned && waiting.IsConscious,
                "Expected conscious patient unable to walk.");
            previousBlood = waiting.BloodLoss;

            host.ReplaceWorld(world, host.Coordinates, new EnvironmentStepInputs(20, 70));
            host.SetSimulationSpeed(0);
            var camera = host.WorldCamera;
            camera.rect = new Rect(0, 0, 1, 1);
            camera.aspect = (float)Width / Height;
            var basis = host.Coordinates.CellToWorld;
            camera.transform.position = basis.MultiplyPoint3x4(new Vector3(Columns * .5f, Floor + .65f, 0))
                - host.Coordinates.Normal * 10;
            camera.orthographicSize = (Columns + .8f) * basis.MultiplyVector(Vector3.right).magnitude / (2 * camera.aspect);

            void Add(string id, int x) => Require(world.Construction.Workforce.TryAdd(id, At(x), 4) &&
                world.Residents.TryEnroll(id), "Could not enroll " + id);
        }

        private static CellCoord At(int x) => new(x, Floor);

        private static void InjureLegs(GridWorld world, string id)
        {
            Require(world.Bodies.TryInjure(id, "leg:left", 100) && world.Bodies.TryInjure(id, "leg:right", 100),
                "Could not apply mobility injury to " + id);
        }

        private void Update()
        {
            if (host == null) return;
            try
            {
                if (readError() is string error) throw new InvalidOperationException(error);
                if (arrived) { End(null); return; }
                if (frame == 0) return;
                if (readyToInterrupt && !interrupted)
                {
                    InjureLegs(host.World, first);
                    Require(host.World.Bodies.TryReadVitals(first, out var v) && v.IsDowned, "Carrier did not collapse.");
                    interrupted = true;
                }
                host.World.Tick(.1, host.EnvironmentInputs);
                seconds += .1;
                Require(seconds <= 60, "Timed out waiting for rescue or field dressing. Read incomplete.tsv.");
            }
            catch (Exception ex) { End(ex.ToString()); }
        }

        private void LateUpdate()
        {
            if (host == null) return;
            try
            {
                var world = host.World;
                var medicine = world.Medicine;
                bool criticalCase = medicine.TryReadRescue(Critical, out var critical);
                bool waitingCase = medicine.TryReadRescue(Waiting, out var waiting);
                Require(!waitingCase || string.IsNullOrEmpty(waiting.BedId), "The lower-priority patient took the only bed.");
                int patientX = WorkerX(Critical);
                string carrier = critical.RescuerId;
                int carrierX = string.IsNullOrEmpty(carrier) ? -1 : WorkerX(carrier);
                if (criticalCase && !string.IsNullOrEmpty(critical.BedId))
                    Require(critical.BedId == Bed, "Unexpected bed reservation.");
                if (criticalCase && critical.Phase == RescuePhase.Carrying)
                {
                    Require(carrierX == patientX && critical.BedId == Bed, "Carrier, patient and bed assignment disagree.");
                    if (!interrupted)
                    {
                        first ??= carrier;
                        Require(first == carrier, "First carrier changed before interruption.");
                        sawCriticalInTransit |= patientX != StartX;
                    }
                    else if (carrier != first) replacement = carrier;
                }
                bool fieldOrder = medicine.TryRead(Waiting, out var order) && order.Label == "상처 응급 처치";
                int fieldRecords = Records(Waiting, "상처 응급 처치 완료");
                int stock = world.Construction.SupplySnapshots[0].Inventory.Count(Dressing);
                int waitingX = WorkerX(Waiting);
                string clinician = fieldOrder ? order.ClinicianId : waiting.RescuerId;
                int bag = 0;
                foreach (var worker in world.Construction.Workforce.WorkerSnapshots)
                {
                    int quantity = worker.Bag.Count(Dressing);
                    if (quantity == 0) continue;
                    Require(quantity == 1 && bag == 0 && stock == 0, "Dressing must move from storage to one worker.");
                    dressingCarrier ??= worker.Id;
                    Require(dressingCarrier == worker.Id && fieldRecords == 0, "Dressing carrier or journal changed before treatment.");
                    if (pickupX < 0)
                    {
                        pickupX = worker.Cell.X;
                        Require(Math.Abs(pickupX - DepotX) <= 1, "Dressing pickup did not occur at the depot.");
                    }
                    movedWithDressing |= Math.Abs(worker.Cell.X - waitingX) < Math.Abs(pickupX - waitingX);
                    bag = quantity;
                }
                clinician = dressingCarrier ?? clinician;
                int clinicianX = string.IsNullOrEmpty(clinician) ? -1 : WorkerX(clinician);
                if (pickupX >= 0 && bag == 0 && !sawStockSpent)
                    Require(Math.Abs(clinicianX - waitingX) <= 1, "Dressing left the bag before the clinician reached the patient.");
                Require(world.Bodies.TryReadVitals(Waiting, out var vitals), "Waiting patient disappeared.");
                if (fieldOrder)
                {
                    Require(waitingCase && waiting.Phase == RescuePhase.Waiting, "Dressing did not start in the field.");
                    sawOrder = true;
                }
                if (!sawStockSpent && fieldRecords > 0)
                {
                    Require(sawOrder && waitingCase && waiting.Phase == RescuePhase.Waiting && stock == 0 &&
                        previousBlood - vitals.BloodLoss > .04, "Dressing did not spend stock and relieve the waiting patient.");
                    Require(movedWithDressing && bag == 0 && Math.Abs(clinicianX - waitingX) <= 1 &&
                        Records(dressingCarrier, Waiting + " · 상처 응급 처치 완료") == 1,
                        "The same worker must carry the dressing toward the patient and complete treatment at their side.");
                    sawStockSpent = true;
                }
                previousBlood = vitals.BloodLoss;
                readyToInterrupt = sawCriticalInTransit && sawStockSpent;
                int arrivals = Records(Critical, "병상 도착 · " + Bed);
                if (criticalCase && critical.Phase == RescuePhase.InBed)
                {
                    Require(sawStockSpent && fieldRecords == 1 && interrupted && !string.IsNullOrEmpty(replacement),
                        "Bed reached before the filmed handover and waiting treatment.");
                    Require(arrivals == 1 && Records(first, Critical + " · 병상 인계") == 0 &&
                        Records(replacement, Critical + " · 병상 인계") == 1, "Rescue completion journal mismatch.");
                    arrived = true;
                }
                SaveFrame();
                rows.Add(string.Join("\t", frame, seconds.ToString("F1", CultureInfo.InvariantCulture),
                    criticalCase ? critical.Phase.ToString() : "", waitingCase ? waiting.Phase.ToString() : "",
                    critical.BedId, carrier, first, replacement, PixelX(patientX), PixelX(WorkerX(Waiting)),
                    carrierX < 0 ? -1 : PixelX(carrierX), PixelX(BedX), patientX, carrierX, fieldOrder, stock,
                    fieldRecords, vitals.BloodLoss.ToString("F4", CultureInfo.InvariantCulture), interrupted, arrivals,
                    clinician, clinicianX, clinicianX < 0 ? -1 : PixelX(clinicianX), bag, DepotX, PixelX(DepotX), waitingX));
                frame++;
            }
            catch (Exception ex) { End(ex.ToString()); }
        }

        private int WorkerX(string id)
        {
            Require(host.World.Construction.Workforce.TryReadWorker(id, out var worker), "Missing worker " + id);
            return worker.Cell.X;
        }

        private int PixelX(int x) => Mathf.RoundToInt(Width * host.WorldCamera.WorldToViewportPoint(
            host.Coordinates.GetCellCenterWorld(At(x))).x);

        private int Records(string id, string description)
        {
            int count = 0;
            foreach (var row in host.World.Residents.GetRecentActivity(id))
                if (row.Description.Contains(description)) count += row.Count;
            return count;
        }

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
