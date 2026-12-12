using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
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
        private const string AffairFrames = "affair-frames";
        private static bool AffairsOnly => System.Environment.GetEnvironmentVariable("DUNGEONSTORY_QA_AFFAIRS") == "1";
        private static IEnumerator affairCapture;

        private static void BeginAffairCapture()
        {
            affairCapture = CaptureAffairs();
            phase = 847;
        }

        private static void AdvanceAffairCapture()
        {
            if (affairCapture.MoveNext()) nextFrame = Time.frameCount + 3;
            else Finish(true, "AFFAIRS=PASS captured actual sleep and play, intimacy, spouse, mood and affinity before and after each outcome.");
        }

        private static IEnumerator CaptureAffairs()
        {
            Directory.CreateDirectory(EvidencePath(AffairFrames));
            host.GetComponent<UIDocument>().rootVisualElement.Q("toolbar").style.display = DisplayStyle.None;
            host.SetSimulationSpeed(0);
            host.SetEnvironmentInputs(new EnvironmentStepInputs(20, 70));
            var camera = host.WorldCamera;
            renderTarget = new RenderTexture(1100, 250, 24);
            Assert.That(renderTarget.Create(), Is.True);
            camera.targetTexture = renderTarget;
            camera.aspect = (float)renderTarget.width / renderTarget.height;
            var request = new RenderPipeline.StandardRequest { destination = renderTarget };
            Assert.That(RenderPipeline.SupportsRenderRequest(camera, request), Is.True);
            var rows = new List<string> {
                "frame\tscenario\tmoment\tactor\ttraits\troom\tsleep\tplayPartner\tseat\tspouse\tstage\tmood\tdiscomfort\tincidents\tlastIncident\tincidentId\taffAB\taffAC\taffBC\tnights\taffair\tchance\tbedCount\tseats\toccupied\tx\tbedX"
            };
            var actors = new[] { "resident", "resident-b", "resident-c" };
            var sleepingPlaces = new List<string>();
            int number = 0;
            try
            {
                foreach (var (world, scenario, moment) in ResidentAffairTests.Frames())
                {
                    if (!ReferenceEquals(world, host.World)) host.ReplaceWorld(world, host.Coordinates);
                    yield return null;
                    Assert.That(world.Facilities.TryGetSnapshot("affair-bed", out var bed), Is.True);
                    int left = bed.Cell.X, right = left;
                    foreach (string id in actors)
                    {
                        Assert.That(world.TryReadActorCell(id, out var cell), Is.True, id);
                        left = Mathf.Min(left, cell.X);
                        right = Mathf.Max(right, cell.X);
                    }
                    var low = host.Coordinates.GetCellCenterWorld(new CellCoord(left, bed.Cell.Y));
                    var high = host.Coordinates.GetCellCenterWorld(new CellCoord(right, bed.Cell.Y));
                    camera.rect = new Rect(0, 0, 1, 1);
                    camera.transform.position = (high + low) * .5f - host.Coordinates.Normal * 10;
                    camera.orthographicSize = Mathf.Max(.93f * host.Coordinates.CellHeight,
                        (high.x - low.x + 2.2f * host.Coordinates.CellWidth) / (2 * camera.aspect));
                    RenderPipeline.SubmitRenderRequest(camera, request);
                    CaptureDiningRoom(Path.Combine(AffairFrames, $"{++number:D2}.png"));
                    var residents = world.Residents;
                    residents.ReadSleepingPlaces(sleepingPlaces);
                    var intimacy = residents.ReadIntimacy(actors[0], actors[2]);
                    int bedPixel = Mathf.RoundToInt(camera.WorldToScreenPoint(host.Coordinates.GetCellCenterWorld(bed.Cell)).x);
                    foreach (string id in actors)
                    {
                        Assert.That(world.Construction.Workforce.TryReadWorker(id, out var worker), Is.True, id);
                        Assert.That(residents.TryRead(id, out var resident), Is.True, id);
                        int seat = -1;
                        for (int i = 0; i < bed.Definition.Seats; i++) if (bed.SeatHolder(i) == id) seat = i;
                        bool asleep = resident.UsingFacility && resident.ActivityId == "activity:sleep" && resident.TargetId == bed.Id;
                        var next = worker.NextCell ?? worker.Cell;
                        var position = Vector3.Lerp(host.Coordinates.GetCellCenterWorld(worker.Cell),
                            host.Coordinates.GetCellCenterWorld(next), worker.TravelFraction);
                        int pixel = asleep ? bedPixel : Mathf.RoundToInt(camera.WorldToScreenPoint(position).x);
                        Assert.That(world.Rooms.TryGetRoom(asleep ? bed.Cell : worker.Cell, out var room), Is.True);
                        bool partnered = residents.TryReadPartnership(id, out var spouse, out var stage);
                        var incidents = residents.GetRecentActivity(id).Where(row => row.KindId == "journal:romantic-incident").ToArray();
                        var last = incidents.FirstOrDefault();
                        string latest = (last.Description ?? "").Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' ');
                        rows.Add(string.Join("\t", number, scenario, moment, id,
                            string.Join(", ", residents.GetTraits(id).Select(t => t.Label)), room.Id, asleep ? 1 : 0,
                            resident.PartnerId ?? "", seat, spouse ?? "", partnered ? stage.ToString() : "",
                            Value(resident.Mood), Value(resident.UncomfortableRestPenalty), incidents.Sum(row => row.Count),
                            latest, last.EventId, residents.AffinityBetween(actors[0], actors[1]),
                            residents.AffinityBetween(actors[0], actors[2]), residents.AffinityBetween(actors[1], actors[2]),
                            intimacy.SharedNights, intimacy.HasAffair ? 1 : 0, Value(intimacy.NextAffairChance), sleepingPlaces.Count,
                            bed.Definition.Seats, bed.OccupiedSeats, pixel, bedPixel));
                    }
                }
                Assert.That(number, Is.EqualTo(12));
                File.WriteAllLines(EvidencePath(Path.Combine(AffairFrames, "frames.tsv")), rows);
            }
            finally { camera.targetTexture = null; }
            static string Value(double value) => value.ToString("R", CultureInfo.InvariantCulture);
        }
    }
}
