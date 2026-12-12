using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using DungeonStory.Tests.WorldContracts;
using DungeonStory.World.Environment;
using DungeonStory.World.Persistence;
using DungeonStory.World.Presentation;
using DungeonStory.World.Residents;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UIElements;

namespace DungeonStory.World.Editor
{
    public static partial class GridSandboxVerification
    {
        private const string ChildcareFrames = "childcare-frames";
        private static bool ChildcareOnly =>
            System.Environment.GetEnvironmentVariable("DUNGEONSTORY_QA_CHILDCARE") == "1";
        private static IEnumerator childcareCapture;

        private static void BeginChildcareCapture()
        {
            childcareCapture = CaptureChildcare();
            phase = 849;
        }

        private static void AdvanceChildcareCapture()
        {
            if (childcareCapture.MoveNext()) nextFrame = Time.frameCount + 3;
            else Finish(true, "CHILDCARE=PASS infant feeding, soothing, and independent child actions verified in the sandbox.");
        }

        private static IEnumerator CaptureChildcare()
        {
            ChildcareLegacyTests.Verify();
            MedicalOperationTests.MixedBedsideSuppliesRespectCombinedWeight();
            MedicalOperationTests.DischargedStopKeepsItsWaterAndDoesNotCancelOtherCare();
            const string food = "ration-plate";
            Directory.CreateDirectory(EvidencePath(ChildcareFrames));
            host.SetSimulationSpeed(0);
            host.SetEnvironmentInputs(new EnvironmentStepInputs(20, 70));
            host.GetComponent<UIDocument>().rootVisualElement.Q("toolbar").style.display = DisplayStyle.None;
            var view = host.GetComponent<GridFacilityView>();
            var camera = host.WorldCamera;
            renderTarget = new RenderTexture(1120, 318, 24);
            Assert.That(renderTarget.Create(), Is.True);
            camera.targetTexture = renderTarget;
            camera.aspect = (float)renderTarget.width / renderTarget.height;
            camera.rect = new Rect(0, 0, 1, 1);
            var request = new RenderPipeline.StandardRequest { destination = renderTarget };
            Assert.That(RenderPipeline.SupportsRenderRequest(camera, request), Is.True);
            int frame = 0;
            var rows = new List<string> {
                "frame\tscenario\tmoment\tclock\tchild\tcaregiver\tclaim\tyears\tstage\tautonomy\thunger\tsleep\tstock\tstockX\tstockY\tactor\trole\tcell\tmapX\tmapY\tpixelX\tpixelY\tbag\tactivity\tusing\twork\tjournal"
            };
            try
            {
                foreach (var (world, scenario, moment, child, caregiver) in ChildcareTests.Frames())
                {
                    if (!ReferenceEquals(world, host.World)) host.ReplaceWorld(world, host.Coordinates);
                    yield return null;
                    var residents = world.Residents;
                    Assert.That(residents.TryReadParents(child, out string first, out string second), Is.True);
                    Assert.That(world.Bodies.TryReadAge(child, out var age), Is.True);
                    Assert.That(residents.TryReadNeed(child, "need:hunger", out double hunger), Is.True);
                    Assert.That(residents.TryReadNeed(child, "need:sleep", out double sleep), Is.True);
                    bool claimed = world.Medicine.TryReadChildcare(child, out string assigned, out string task);
                    if (claimed) Assert.That(assigned, Is.EqualTo(caregiver));
                    var pantry = world.Construction.SupplySnapshots.FirstOrDefault(s => s.Id == "child-pantry");
                    if (scenario == 1) Assert.That(pantry.Id, Is.Not.Null);
                    var workers = world.Construction.Workforce.WorkerSnapshots;
                    var points = new Dictionary<string, (int index, Vector2 displayed)>();
                    for (int i = 0; i < workers.Count; i++)
                    {
                        var worker = workers[i];
                        if (worker.Id == child || worker.Id == first || worker.Id == second)
                            points.Add(worker.Id, (i, view.GetDisplayedWorkerPosition(worker, i)));
                    }
                    Assert.That(points.Count, Is.EqualTo(3));
                    var childWorker = workers[points[child].index];
                    if (scenario != 3)
                    {
                        Assert.That(childWorker.NextCell, Is.Null);
                        Assert.That(age.Autonomy & ResidentAutonomy.Move, Is.EqualTo(ResidentAutonomy.None));
                    }
                    var extent = points.Values.Select(p => p.displayed).ToList();
                    if (scenario == 1 && pantry.Id != null) extent.Add(new Vector2(pantry.Cell.X + .5f, pantry.Cell.Y + .5f));
                    var low = new Vector2(extent.Min(p => p.x), extent.Min(p => p.y));
                    var high = new Vector2(extent.Max(p => p.x), extent.Max(p => p.y));
                    var origin = host.Coordinates.CellToWorld.MultiplyPoint3x4((low + high) * .5f);
                    camera.transform.position = origin - host.Coordinates.Normal * 10;
                    camera.orthographicSize = Mathf.Max((high.y - low.y + 2.3f) * host.Coordinates.CellHeight * .5f,
                        (high.x - low.x + 2.4f) * host.Coordinates.CellWidth / (2 * camera.aspect));
                    RenderPipeline.SubmitRenderRequest(camera, request);
                    CaptureDiningRoom(Path.Combine(ChildcareFrames, $"{++frame:D2}.png"));
                    Vector3 Pixel(Vector2 point) => camera.WorldToScreenPoint(host.Coordinates.CellToWorld.MultiplyPoint3x4(point));
                    var stockPixel = pantry.Id == null ? default : Pixel(new Vector2(pantry.Cell.X + .5f, pantry.Cell.Y + .5f));
                    double residentClock = GridWorldPersistence.CaptureForSceneReload(world).residents.clock;
                    foreach (string id in new[] { child, first, second })
                    {
                        var (index, shown) = points[id];
                        var worker = workers[index];
                        var pixel = Pixel(shown);
                        var next = worker.NextCell ?? worker.Cell;
                        Assert.That(residents.TryRead(id, out var state), Is.True);
                        var recent = residents.GetRecentActivity(id);
                        var entry = recent.FirstOrDefault(e => e.Description?.Contains("보호자") == true);
                        if (entry.Description == null) entry = recent.FirstOrDefault();
                        string description = (entry.Description ?? "").Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' ');
                        rows.Add(string.Join("\t", frame, scenario, moment, Number(residentClock),
                            child, caregiver ?? "", claimed ? task : "", Number(age.Years), age.Stage, (int)age.Autonomy,
                            Number(hunger), Number(sleep), pantry.Id == null ? 0 : pantry.Inventory.Count(food),
                            Mathf.RoundToInt(stockPixel.x), renderTarget.height - Mathf.RoundToInt(stockPixel.y),
                            id, id == child ? "child" : id == first ? "first" : "second", worker.Cell,
                            Number(Mathf.Lerp(worker.Cell.X, next.X, worker.TravelFraction)),
                            Number(Mathf.Lerp(worker.Cell.Y, next.Y, worker.TravelFraction)),
                            Mathf.RoundToInt(pixel.x), renderTarget.height - Mathf.RoundToInt(pixel.y),
                            worker.Bag.Count(food), state.ActivityId ?? "", state.UsingFacility ? 1 : 0,
                            Number(world.Construction.SiteSnapshots.Sum(site => site.WorkDone)), description));
                    }
                }
                Assert.That(frame, Is.EqualTo(14));
                File.WriteAllLines(EvidencePath(Path.Combine(ChildcareFrames, "frames.tsv")), rows);
            }
            finally { camera.targetTexture = null; }
            static string Number(double value) => value.ToString("R", CultureInfo.InvariantCulture);
        }
    }
}
