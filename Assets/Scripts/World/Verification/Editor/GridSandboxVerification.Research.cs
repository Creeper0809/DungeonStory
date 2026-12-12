using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using DungeonStory.World.Environment;
using DungeonStory.World.Presentation;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UIElements;
using ResearchCase = DungeonStory.Tests.WorldContracts.ResearchContractTests;

namespace DungeonStory.World.Editor
{
    public static partial class GridSandboxVerification
    {
        private const string ResearchFrames = "research-frames";
        private static bool ResearchOnly =>
            System.Environment.GetEnvironmentVariable("DUNGEONSTORY_QA_RESEARCH") == "1";
        private static IEnumerator researchCapture;

        private static void BeginResearchCapture()
        {
            researchCapture = CaptureResearch();
            phase = 851;
        }

        private static void AdvanceResearchCapture()
        {
            if (researchCapture.MoveNext()) nextFrame = Time.frameCount + 3;
            else Finish(true, "RESEARCH=PASS research UI, handoff, persistence, recipe output and finished construction.");
        }

        private static IEnumerator CaptureResearch()
        {
            DungeonStory.Tests.WorldContracts.ProductionOrderTests.PausedOperatorLeavesCompletionToTheArrivingCoworker();
            Directory.CreateDirectory(EvidencePath(ResearchFrames));
            host.SetSimulationSpeed(0);
            host.SetEnvironmentInputs(new EnvironmentStepInputs(20, 70));
            var document = host.GetComponent<UIDocument>();
            capturedPanel = document.panelSettings;
            previousUiTarget = capturedPanel.targetTexture;
            uiTarget = new RenderTexture(1920, 1080, 24);
            Assert.That(uiTarget.Create(), Is.True);
            capturedPanel.targetTexture = uiTarget;
            var controls = document.rootVisualElement;
            var view = host.GetComponent<GridFacilityView>();
            var camera = host.WorldCamera;
            renderTarget = new RenderTexture(960, 320, 24);
            Assert.That(renderTarget.Create(), Is.True);
            camera.targetTexture = renderTarget;
            camera.aspect = (float)renderTarget.width / renderTarget.height;
            camera.rect = new Rect(0, 0, 1, 1);
            var request = new RenderPipeline.StandardRequest { destination = renderTarget };
            Assert.That(RenderPipeline.SupportsRenderRequest(camera, request), Is.True);
            var rows = new List<string> {
                "frame\tmoment\tproject\twork\trequired\tactor\tstation\tlogCount\trecipeUnlocked\tbuildingUnlocked\twood\twater\tdressings\tproductionProgress\tbuildWork\tbuildRequired\tbuilt\tstatus\tactorX\tactorY"
            };
            int frame = 0;
            try
            {
                foreach (var (world, moment, project) in ResearchCase.Frames(QueueFromPanel, () => SelectTool("facility-research-remove", false)))
                {
                    if (!ReferenceEquals(world, host.World))
                    {
                        host.ReplaceWorld(world, host.Coordinates);
                        host.SetSimulationSpeed(0);
                        yield return null;
                        if (!controls.Q("toolbar").ClassListContains("industry-active"))
                        {
                            SelectTool("facility-panel");
                            yield return null;
                        }
                        var benchCell = new CellCoord(ResearchCase.BenchX, 0);
                        Assert.That(host.Selection.TrySelect(host.Coordinates.GetCellCenterWorld(benchCell)), Is.True);
                        SelectTool("facility-inspect");
                    }
                    yield return null;
                    var panel = controls.Q("research-settings");
                    Assert.That(panel.resolvedStyle.display, Is.EqualTo(DisplayStyle.Flex));
                    var choices = panel.Q<DropdownField>("research-project");
                    Assert.That(choices.choices, Does.Contain(project));
                    choices.value = project;
                    yield return null;
                    if (moment == "locked")
                    {
                        choices.value = ResearchCase.Defense;
                        yield return null;
                        var add = panel.Q<Button>("facility-research-add");
                        if (add.enabledSelf)
                        {
                            SelectTool(add.name, false);
                            Assert.That(controls.Q<Label>("status").text, Does.Contain("선행"));
                        }
                        Assert.That(world.Research.TryRead(ResearchCase.Defense, out var blocked), Is.True);
                        Assert.That(blocked.IsQueued, Is.False);
                        choices.value = ResearchCase.Medicine;
                        yield return null;
                    }
                    Assert.That(world.Research.TryRead(project, out var research), Is.True);
                    var description = panel.Q<Label>("research-status");
                    string amount = $"{research.Work:0.#} / {research.RequiredWork:0.#}";
                    string phaseText = research.IsCompleted ? "완료" :
                        research.IsActive ? "연구 중" : research.ResearcherId != null ? "연구대로 이동 중" :
                        research.IsQueued ? "연구원 대기" : "미예약";
                    bool InspectorCaughtUp() => description.text.StartsWith(phaseText) && description.text.Contains(amount) &&
                        (research.ResearcherId == null || description.text.Contains(research.ResearcherId));
                    double deadline = Time.realtimeSinceStartupAsDouble + 3;
                    while (!InspectorCaughtUp() && Time.realtimeSinceStartupAsDouble < deadline) yield return null;
                    Assert.That(InspectorCaughtUp(), Is.True, $"Expected {phaseText} {amount}, saw {description.text}");
                    Assert.That(world.Facilities.TryGetSnapshot(ResearchCase.Bench, out var bench), Is.True);
                    bool building = moment is "building" or "built" or "restored";
                    int x = building ? ResearchCase.TrapX : ResearchCase.BenchX;
                    var center = host.Coordinates.GetCellCenterWorld(new CellCoord(x, 0));
                    // The toolbar reserves part of the interactive camera. Render the evidence at the target aspect.
                    camera.rect = new Rect(0, 0, 1, 1);
                    camera.aspect = (float)renderTarget.width / renderTarget.height;
                    camera.transform.position = center - host.Coordinates.Normal * 10;
                    camera.orthographicSize = Mathf.Max(1.1f * host.Coordinates.CellHeight,
                        5.5f * host.Coordinates.CellWidth / (2 * camera.aspect));
                    RenderPipeline.SubmitRenderRequest(camera, request);
                    Assert.That(camera.pixelHeight, Is.EqualTo(renderTarget.height));
                    string prefix = Path.Combine(ResearchFrames, (++frame).ToString("D2"));
                    CaptureDiningRoom(prefix + ".png");
                    CaptureUi(prefix + "-panel.png", panel);
                    var build = world.Construction.SiteSnapshots.FirstOrDefault(s => s.Id == ResearchCase.Trap);
                    bool built = world.Facilities.Contains(ResearchCase.Trap);
                    string status = (panel.Q<Label>("research-status").text ?? "").Replace('\t', ' ').Replace('\n', ' ').Replace('\r', ' ');
                    int actorX = -1, actorY = -1;
                    var workers = world.Construction.Workforce.WorkerSnapshots;
                    for (int i = 0; i < workers.Count; i++)
                    {
                        if (workers[i].Id != research.ResearcherId) continue;
                        var position = view.GetDisplayedWorkerPosition(workers[i], i);
                        var pixel = camera.WorldToScreenPoint(host.Coordinates.CellToWorld.MultiplyPoint3x4(position));
                        actorX = Mathf.RoundToInt(pixel.x);
                        actorY = renderTarget.height - Mathf.RoundToInt(pixel.y);
                        break;
                    }
                    rows.Add(string.Join("\t", frame, moment, world.Research.Projects.Single(definition => definition.Id == project).Label, Number(research.Work), Number(research.RequiredWork),
                        research.ResearcherId, research.StationId, world.Research.CompletionLog.Count,
                        world.Facilities.IsRecipeUnlocked(ResearchCase.BenchBlueprint, ResearchCase.Recipe),
                        world.Facilities.IsConstructionUnlocked(ResearchCase.TrapBlueprint),
                        bench.Inventory.Count("wood"), bench.Inventory.Count("drinking-water"), bench.Inventory.Count(ResearchCase.Product),
                        Number(bench.Progress), Number(build.WorkDone), Number(build.Id == null ? 0 : build.WorkRequired), built, status, actorX, actorY));
                    if (moment == "crafted")
                    {
                        choices.value = ResearchCase.Defense;
                        yield return null;
                    }
                }
                File.WriteAllLines(EvidencePath(Path.Combine(ResearchFrames, "frames.tsv")), rows);
            }
            finally { camera.targetTexture = null; }

            static string Number(double value) => value.ToString("0.###", CultureInfo.InvariantCulture);
            void QueueFromPanel(string project)
            {
                controls.Q<DropdownField>("research-project").value = project;
                var add = controls.Q<Button>("facility-research-add");
                Assert.That(add.enabledSelf, Is.True, project);
                SelectTool(add.name, false);
            }
        }
    }
}
