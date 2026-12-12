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
        private const string BirthFrames = "childbirth-frames";
        private static bool ChildbirthOnly =>
            System.Environment.GetEnvironmentVariable("DUNGEONSTORY_QA_CHILDBIRTH") == "1";
        private static IEnumerator childbirthCapture;

        private static void BeginChildbirthCapture()
        {
            childbirthCapture = CaptureChildbirth();
            phase = 848;
        }

        private static void AdvanceChildbirthCapture()
        {
            if (childbirthCapture.MoveNext()) nextFrame = Time.frameCount + 3;
            else Finish(true, "CHILDBIRTH=PASS surgery, pregnancy and newborn enrollment verified in the sandbox.");
        }

        private static IEnumerator CaptureChildbirth()
        {
            const string mother = ResidentPartnershipTests.First, partner = ResidentPartnershipTests.Second;
            const string clinician = "family-doctor";
            Directory.CreateDirectory(EvidencePath(BirthFrames));
            host.SetSimulationSpeed(0);
            host.SetEnvironmentInputs(new EnvironmentStepInputs(20, 70));
            var root = host.GetComponent<UIDocument>().rootVisualElement;
            var toolbar = root.Q("toolbar");
            toolbar.style.display = DisplayStyle.None;
            var camera = host.WorldCamera;
            renderTarget = new RenderTexture(1080, 300, 24);
            Assert.That(renderTarget.Create(), Is.True);
            camera.targetTexture = renderTarget;
            camera.aspect = (float)renderTarget.width / renderTarget.height;
            var request = new RenderPipeline.StandardRequest { destination = renderTarget };
            Assert.That(RenderPipeline.SupportsRenderRequest(camera, request), Is.True);
            var rows = new List<string> {
                "frame\tscenario\tmoment\tprotected\tpregnant\tstage\tgestation\toperation\tclinician\twork\tpopulation\tchild\tparentA\tparentB\tyears\toccupants\tchildCell\tmotherX\tpartnerX\tdoctorX\tchildX"
            };
            int frame = 0;
            try
            {
                foreach (var (world, scenario, moment, subject) in ReproductiveMedicineTests.Frames())
                {
                    if (!ReferenceEquals(host.World, world)) host.ReplaceWorld(world, host.Coordinates);
                    yield return null;
                    Assert.That(world.TryReadActorCell(mother, out var motherCell), Is.True);
                    Assert.That(world.TryReadActorCell(partner, out var partnerCell), Is.True);
                    bool doctorPresent = world.TryReadActorCell(clinician, out var doctorCell);
                    bool childPresent = world.Residents.TryReadParents(subject, out var parentA, out var parentB);
                    Assert.That(childPresent, Is.EqualTo(moment is "birth" or "restored-birth"));
                    CellCoord childCell = default;
                    string age = "";
                    if (childPresent)
                    {
                        Assert.That(parentA, Is.EqualTo(mother));
                        Assert.That(parentB, Is.EqualTo(partner));
                        Assert.That(world.TryReadActorCell(subject, out childCell), Is.True);
                        Assert.That(world.Construction.Workforce.TryReadWorker(subject, out var worker), Is.True);
                        Assert.That(worker.Cell, Is.EqualTo(childCell));
                        Assert.That(world.Residents.TryRead(subject, out _), Is.True);
                        Assert.That(world.Bodies.TryReadAge(subject, out var newbornAge), Is.True);
                        age = newbornAge.Years.ToString("R", CultureInfo.InvariantCulture);
                    }
                    var cells = new List<CellCoord> { motherCell, partnerCell };
                    if (doctorPresent) cells.Add(doctorCell);
                    if (childPresent) cells.Add(childCell);
                    Assert.That(world.Facilities.TryGetSnapshot("family-bed", out var bed), Is.True);
                    cells.Add(bed.Cell);
                    var low = host.Coordinates.GetCellCenterWorld(new CellCoord(cells.Min(c => c.X), cells.Min(c => c.Y)));
                    var high = host.Coordinates.GetCellCenterWorld(new CellCoord(cells.Max(c => c.X), cells.Max(c => c.Y)));
                    camera.rect = new Rect(0, 0, 1, 1);
                    camera.transform.position = (low + high) * .5f - host.Coordinates.Normal * 10;
                    camera.orthographicSize = Mathf.Max((high.y - low.y + 2.1f * host.Coordinates.CellHeight) * .5f,
                        (high.x - low.x + 2.2f * host.Coordinates.CellWidth) / (2 * camera.aspect));
                    RenderPipeline.SubmitRenderRequest(camera, request);
                    CaptureDiningRoom(Path.Combine(BirthFrames, $"{++frame:D2}.png"));
                    bool operating = world.Medicine.TryRead(mother, out var order);
                    bool pregnant = world.Bodies.TryReadPregnancy(mother, out var gestation);
                    int ScreenX(CellCoord cell) => Mathf.RoundToInt(camera.WorldToScreenPoint(host.Coordinates.GetCellCenterWorld(cell)).x);
                    rows.Add(string.Join("\t", frame, scenario, moment, world.Bodies.IsContracepted(mother) ? 1 : 0,
                        pregnant ? 1 : 0, pregnant ? gestation.Stage : "",
                        pregnant ? gestation.Progress.ToString("R", CultureInfo.InvariantCulture) : "",
                        operating ? order.Label : "", operating ? order.ClinicianId : "",
                        operating ? order.Progress.ToString("R", CultureInfo.InvariantCulture) : "",
                        world.Residents.EnrolledResidents.Count, childPresent ? subject : "", parentA ?? "", parentB ?? "",
                        age, bed.OccupiedSeats, childPresent ? childCell.ToString() : "",
                        ScreenX(motherCell), ScreenX(partnerCell), doctorPresent ? ScreenX(doctorCell) : -1,
                        childPresent ? ScreenX(childCell) : -1));
                    if (moment == "restored-birth")
                    {
                        // Select the newborn through the same grid inspector used by a player.
                        capturedPanel = host.GetComponent<UIDocument>().panelSettings;
                        previousUiTarget = capturedPanel.targetTexture;
                        uiTarget = new RenderTexture(1920, 1080, 24);
                        Assert.That(uiTarget.Create(), Is.True);
                        capturedPanel.targetTexture = uiTarget;
                        toolbar.style.display = DisplayStyle.Flex;
                        yield return null;
                        if (!toolbar.ClassListContains("industry-active")) SelectTool("facility-panel");
                        yield return null;
                        Assert.That(host.Selection.TrySelect(host.Coordinates.GetCellCenterWorld(childCell)), Is.True);
                        SelectTool("facility-inspect");
                        var details = root.Q<Label>("facility-details");
                        int candidates = world.Grid.GetPlacements(childCell).Count + world.Construction.Workforce.WorkerSnapshots.Count;
                        for (int i = 1; i < candidates && !details.text.StartsWith(subject, System.StringComparison.Ordinal); i++)
                            SelectTool("facility-next", false);
                        Assert.That(details.text, Does.StartWith(subject), "The newborn must be selectable on the map after reload.");
                        File.WriteAllText(EvidencePath(Path.Combine(BirthFrames, "newborn-inspection.txt")), details.text);
                        yield return null;
                        CaptureUi("newborn-map-inspection.png", details);
                    }
                }
                File.WriteAllLines(EvidencePath(Path.Combine(BirthFrames, "frames.tsv")), rows);
            }
            finally { camera.targetTexture = null; }
        }
    }
}
