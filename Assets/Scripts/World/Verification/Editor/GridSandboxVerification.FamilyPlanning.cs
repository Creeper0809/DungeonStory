using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using DungeonStory.Tests.WorldContracts;
using DungeonStory.World.Environment;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UIElements;

namespace DungeonStory.World.Editor
{
    public static partial class GridSandboxVerification
    {
        private const string FamilyFrames = "family-planning-frames";
        private static bool FamilyPlanningOnly =>
            System.Environment.GetEnvironmentVariable("DUNGEONSTORY_QA_FAMILY_PLANNING") == "1";
        private static IEnumerator familyPlanningCapture;

        private static void BeginFamilyPlanningCapture()
        {
            familyPlanningCapture = CaptureFamilyPlanning();
            phase = 846;
        }

        private static void AdvanceFamilyPlanningCapture()
        {
            if (familyPlanningCapture.MoveNext()) nextFrame = Time.frameCount + 3;
            else Finish(true, "FAMILY_PLANNING=PASS mutual romance preferences, sleep outcomes and early/late pregnancy walks verified.");
        }

        private static IEnumerator CaptureFamilyPlanning()
        {
            Directory.CreateDirectory(EvidencePath(FamilyFrames));
            File.WriteAllLines(EvidencePath(Path.Combine(FamilyFrames, "romance-preferences.tsv")),
                ResidentPartnershipTests.VerifyRomancePreferences());
            host.GetComponent<UIDocument>().rootVisualElement.Q("toolbar").style.display = DisplayStyle.None;
            host.SetSimulationSpeed(0);
            host.SetEnvironmentInputs(new EnvironmentStepInputs(20, 70));
            var camera = host.WorldCamera;
            renderTarget = new RenderTexture(1024, 240, 24);
            Assert.That(renderTarget.Create(), Is.True);
            camera.targetTexture = renderTarget;
            camera.aspect = (float)renderTarget.width / renderTarget.height;
            var request = new RenderPipeline.StandardRequest { destination = renderTarget };
            Assert.That(RenderPipeline.SupportsRenderRequest(camera, request), Is.True);
            var rows = new List<string> {
                "frame\tscenario\tmoment\tseconds\tsubject\tactor\tinBed\tseat\tpregnant\tstage\tprogress\tcellX\tactorPx\tbedPx\tcontracepted\teligible\tyears\tsex"
            };
            var couple = new[] { ResidentPartnershipTests.First, ResidentPartnershipTests.Second };
            int frame = 0;
            try
            {
                foreach (var (world, scenario, moment, subject, elapsed) in FamilyPlanningTests.Frames())
                {
                    if (!ReferenceEquals(world, host.World)) host.ReplaceWorld(world, host.Coordinates);
                    yield return null; // Let the real scene meshes publish this simulation pose.
                    Assert.That(world.Facilities.TryGetSnapshot("family-bed", out var bed), Is.True);
                    var bedCenter = host.Coordinates.GetCellCenterWorld(bed.Cell);
                    bool walking = scenario >= 4;
                    var start = walking ? host.Coordinates.GetCellCenterWorld(new CellCoord(1, bed.Cell.Y)) : bedCenter;
                    camera.rect = new Rect(0, 0, 1, 1);
                    camera.transform.position = (start + bedCenter) * .5f - host.Coordinates.Normal * 10;
                    camera.orthographicSize = Mathf.Max((walking ? 1.1f : .8f) * host.Coordinates.CellHeight,
                        (Mathf.Abs(start.x - bedCenter.x) + 2.2f * host.Coordinates.CellWidth) / (2 * camera.aspect));
                    RenderPipeline.SubmitRenderRequest(camera, request);
                    CaptureDiningRoom(Path.Combine(FamilyFrames, $"{++frame:D3}.png"));
                    bool eligible = world.Bodies.CanConceiveTogether(couple[0], couple[1]);
                    foreach (var id in couple)
                    {
                        Assert.That(world.Construction.Workforce.TryReadWorker(id, out var worker), Is.True, id);
                        Assert.That(world.Residents.TryRead(id, out var resident), Is.True, id);
                        bool sleeping = resident.UsingFacility && resident.TargetId == bed.Id && resident.ActivityId == "activity:sleep";
                        int seat = -1;
                        for (int i = 0; i < bed.Definition.Seats; i++) if (bed.SeatHolder(i) == id) seat = i;
                        bool pregnant = world.Bodies.TryReadPregnancy(id, out var pregnancy);
                        var next = worker.NextCell ?? worker.Cell;
                        float x = Mathf.Lerp(worker.Cell.X, next.X, worker.TravelFraction);
                        float y = Mathf.Lerp(worker.Cell.Y, next.Y, worker.TravelFraction);
                        var position = host.Coordinates.CellToWorld.MultiplyPoint3x4(new Vector3(x + .5f, y + .5f));
                        string years = world.Bodies.TryReadAge(id, out var age) ? age.Years.ToString("R", CultureInfo.InvariantCulture) : "";
                        Assert.That(world.Bodies.TryReadSex(id, out var sex), Is.True, id);
                        rows.Add(string.Join("\t", frame, scenario, moment, elapsed.ToString("R", CultureInfo.InvariantCulture),
                            subject, id, sleeping ? 1 : 0, seat, pregnant ? 1 : 0, pregnant ? pregnancy.Stage.ToString() : "",
                            pregnant ? pregnancy.Progress.ToString("R", CultureInfo.InvariantCulture) : "",
                            x.ToString("R", CultureInfo.InvariantCulture), Mathf.RoundToInt(camera.WorldToScreenPoint(position).x),
                            Mathf.RoundToInt(camera.WorldToScreenPoint(bedCenter).x),
                            world.Bodies.IsContracepted(id) ? 1 : 0, eligible ? 1 : 0, years, sex.ToString()));
                    }
                }
                File.WriteAllLines(EvidencePath(Path.Combine(FamilyFrames, "frames.tsv")), rows);
            }
            finally { camera.targetTexture = null; }
        }
    }
}
