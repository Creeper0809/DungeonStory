using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using DungeonStory.Tests.WorldContracts;
using DungeonStory.World.Environment;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UIElements;

namespace DungeonStory.World.Editor
{
    public static partial class GridSandboxVerification
    {
        private const string NightFrames = "household-night-frames";
        private static bool HouseholdNightsOnly =>
            System.Environment.GetEnvironmentVariable("DUNGEONSTORY_QA_HOUSEHOLD_NIGHTS") == "1";
        private static IEnumerator householdNightCapture;

        private static void BeginHouseholdNightCapture()
        {
            ResidentPartnershipTests.LegacyHouseholdSeparatesMarriageFromSharedMembership();
            householdNightCapture = CaptureHouseholdNights();
            phase = 845;
        }

        private static void AdvanceHouseholdNightCapture()
        {
            if (householdNightCapture.MoveNext()) nextFrame = Time.frameCount + 3;
            else Finish(true, "HOUSEHOLD_NIGHTS=PASS six camera frames with sleep, ward admission and actual mood before and after waking.");
        }

        private static IEnumerator CaptureHouseholdNights()
        {
            Directory.CreateDirectory(EvidencePath(NightFrames));
            host.GetComponent<UIDocument>().rootVisualElement.Q("toolbar").style.display = DisplayStyle.None;
            host.SetSimulationSpeed(0);
            host.SetEnvironmentInputs(new EnvironmentStepInputs(20, 70));
            var camera = host.WorldCamera;
            renderTarget = new RenderTexture(1120, 300, 24);
            Assert.That(renderTarget.Create(), Is.True);
            camera.targetTexture = renderTarget;
            camera.aspect = (float)renderTarget.width / renderTarget.height;
            var request = new RenderPipeline.StandardRequest { destination = renderTarget };
            Assert.That(RenderPipeline.SupportsRenderRequest(camera, request), Is.True);
            var rows = new List<string> {
                "frame\tnight\tstage\tcaption\tactor\tstate\tbed\troom\tx\ty\tmood\tbonus\tbedAX\tbedBX\tclinicX"
            };
            var couple = new[] { ResidentPartnershipTests.First, ResidentPartnershipTests.Second };
            int frame = 0;
            try
            {
                foreach (var (world, night, caption) in HouseholdSleepTests.ThreeNights())
                {
                    Assert.That(night, Is.EqualTo(frame / 2 + 1));
                    bool sleeping = frame % 2 == 0;
                    frame++;
                    if (!ReferenceEquals(host.World, world)) host.ReplaceWorld(world, host.Coordinates);
                    yield return null;

                    var focus = new List<CellCoord>();
                    foreach (var facility in world.Facilities.Snapshots)
                        if (facility.Id is "home-bed-a" or "home-bed-b" or "clinic") focus.Add(facility.Cell);
                    foreach (string id in couple)
                    {
                        Assert.That(world.TryReadActorCell(id, out var cell), Is.True, id);
                        focus.Add(cell);
                    }
                    var low = host.Coordinates.GetCellCenterWorld(new CellCoord(focus.Min(c => c.X), focus.Min(c => c.Y)));
                    var high = host.Coordinates.GetCellCenterWorld(new CellCoord(focus.Max(c => c.X), focus.Max(c => c.Y)));
                    camera.rect = new Rect(0, 0, 1, 1);
                    camera.transform.position = (low + high) * .5f - host.Coordinates.Normal * 10;
                    camera.orthographicSize = Mathf.Max((high.y - low.y + 2.4f * host.Coordinates.CellHeight) * .5f,
                        (high.x - low.x + 2.2f * host.Coordinates.CellWidth) / (2 * camera.aspect));
                    RenderPipeline.SubmitRenderRequest(camera, request);
                    CaptureDiningRoom(Path.Combine(NightFrames, $"{frame:D2}.png"));

                    int FacilityX(string id) => world.Facilities.TryGetSnapshot(id, out var facility) ?
                        Mathf.RoundToInt(camera.WorldToScreenPoint(host.Coordinates.GetCellCenterWorld(facility.Cell)).x) : -1;
                    foreach (string id in couple)
                    {
                        Assert.That(world.Residents.TryRead(id, out var resident), Is.True, id);
                        Assert.That(world.TryReadActorCell(id, out var cell), Is.True, id);
                        bool admitted = world.Medicine.TryReadRescue(id, out var rescue) && rescue.Phase == RescuePhase.InBed;
                        bool inBed = resident.UsingFacility && resident.ActivityId == "activity:sleep";
                        Assert.That(admitted, Is.EqualTo(night == 3 && id == ResidentPartnershipTests.Second));
                        if (!admitted) Assert.That(inBed, Is.EqualTo(sleeping), id);
                        string bed = admitted ? rescue.BedId : inBed ? resident.TargetId : "";
                        if (bed.Length > 0)
                        {
                            Assert.That(world.Facilities.TryGetSnapshot(bed, out var facility), Is.True, bed);
                            cell = facility.Cell;
                        }
                        Assert.That(world.Rooms.TryGetRoom(cell, out var room), Is.True);
                        var pixel = camera.WorldToScreenPoint(host.Coordinates.GetCellCenterWorld(cell));
                        rows.Add(string.Join("\t", frame, night, sleeping ? "sleep" : "wake", caption, id,
                            admitted ? "InBed" : inBed ? "Sleeping" : "Awake", bed, room.Id,
                            Mathf.RoundToInt(pixel.x), renderTarget.height - Mathf.RoundToInt(pixel.y),
                            resident.Mood.ToString("R", CultureInfo.InvariantCulture),
                            resident.SharedRestMoodBonus.ToString("R", CultureInfo.InvariantCulture),
                            FacilityX("home-bed-a"), FacilityX("home-bed-b"), FacilityX("clinic")));
                    }
                }
                Assert.That(frame, Is.EqualTo(6));
                File.WriteAllLines(EvidencePath(Path.Combine(NightFrames, "frames.tsv")), rows);
            }
            finally { camera.targetTexture = null; }
        }
    }
}
