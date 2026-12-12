using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using DungeonStory.Tests.WorldContracts;
using DungeonStory.World.Environment;
using DungeonStory.World.Persistence;
using DungeonStory.World.Presentation;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UIElements;

namespace DungeonStory.World.Editor
{
    public static partial class GridSandboxVerification
    {
        private const string FamilyPlayFrames = "family-play-frames";
        private static bool FamilyPlayOnly =>
            System.Environment.GetEnvironmentVariable("DUNGEONSTORY_QA_FAMILY_PLAY") == "1";
        private static IEnumerator familyPlayCapture;

        private static void BeginFamilyPlayCapture()
        {
            familyPlayCapture = CaptureFamilyPlay();
            phase = 850;
        }

        private static void AdvanceFamilyPlayCapture()
        {
            if (familyPlayCapture.MoveNext()) nextFrame = Time.frameCount + 3;
            else Finish(true, "FAMILY_PLAY=PASS family evacuation, independent evacuation, paired play and learning.");
        }

        private static IEnumerator CaptureFamilyPlay()
        {
            Directory.CreateDirectory(EvidencePath(FamilyPlayFrames));
            host.SetSimulationSpeed(0);
            host.SetEnvironmentInputs(new EnvironmentStepInputs(20, 70));
            host.GetComponent<UIDocument>().rootVisualElement.Q("toolbar").style.display = DisplayStyle.None;
            var view = host.GetComponent<GridFacilityView>();
            var overlay = host.GetComponent<GridGasOverlay>();
            var camera = host.WorldCamera;
            renderTarget = new RenderTexture(1080, 360, 24);
            Assert.That(renderTarget.Create(), Is.True);
            camera.targetTexture = renderTarget;
            camera.aspect = (float)renderTarget.width / renderTarget.height;
            camera.rect = new Rect(0, 0, 1, 1);
            var request = new RenderPipeline.StandardRequest { destination = renderTarget };
            Assert.That(RenderPipeline.SupportsRenderRequest(camera, request), Is.True);
            var rows = new List<string> {
                "frame\tmoment\tclock\tfocus\tpartner\tactor\tage\tstage\tplayRole\taction\tactivity\tcaregiver\tcare\tcell\tmapX\tmapY\tpixelX\tpixelY\trefuge\trefugeX\trefugeY\tgas\txp\tsessions\tfood\tjournal"
            };
            int frame = 0;
            Vector2 low = default, high = default;
            string previousScene = null;
            try
            {
                foreach (var (world, moment, focus, partner) in FamilyEvacuationLearningTests.Frames())
                {
                    if (!ReferenceEquals(world, host.World)) host.ReplaceWorld(world, host.Coordinates);
                    string scene = moment.StartsWith("tag") ? "tag" : moment.StartsWith("shop") ? "shop" :
                        moment.StartsWith("walking") ? "walking" : "carry";
                    string channel = scene is "carry" or "walking" ? EnvironmentChannels.ToxicGas : EnvironmentChannels.Smoke;
                    if (overlay.Channel != channel) overlay.ShowChannel(channel);
                    yield return null;
                    var residents = world.Residents;
                    var save = GridWorldPersistence.CaptureForSceneReload(world);
                    var claim = save.medical.childcare?.FirstOrDefault(row => row.child == focus && row.evacuating);
                    Assert.That(residents.TryRead(focus, out var child), Is.True);
                    CellCoord? refuge = claim == null ? child.EvacuationDestination : claim.refuge.Coordinate;
                    var workers = world.Construction.Workforce.WorkerSnapshots;
                    var cast = new List<(int index, Vector2 pos)>();
                    for (int i = 0; i < workers.Count; i++)
                        if (workers[i].Id == focus || workers[i].Id == partner)
                            cast.Add((i, view.GetDisplayedWorkerPosition(workers[i], i)));
                    Assert.That(cast.Count, Is.EqualTo(string.IsNullOrEmpty(partner) ? 1 : 2));
                    if (moment is "carrying" or "restored-carry")
                    {
                        var baby = cast.Single(p => workers[p.index].Id == focus).pos;
                        var arms = cast.Single(p => workers[p.index].Id == partner).pos;
                        Assert.That(baby.y - arms.y, Is.InRange(.04f, .18f), "The infant should appear at the carrier's chest.");
                        Assert.That(Mathf.Abs(baby.x - arms.x), Is.LessThan(.3f), "The infant should remain within the carrier's reach.");
                    }
                    var subjects = cast.Select(actor => actor.pos).ToList();
                    if (refuge.HasValue) subjects.Add(new Vector2(refuge.Value.X + .5f, refuge.Value.Y + .5f));
                    if (scene != previousScene) { low = high = subjects[0]; previousScene = scene; }
                    foreach (var point in subjects) { low = Vector2.Min(low, point); high = Vector2.Max(high, point); }
                    camera.transform.position = host.Coordinates.CellToWorld.MultiplyPoint3x4((low + high) * .5f) -
                        host.Coordinates.Normal * 10;
                    camera.orthographicSize = Mathf.Max((high.y - low.y + 1.6f) * host.Coordinates.CellHeight * .5f,
                        (high.x - low.x + 2.1f) * host.Coordinates.CellWidth / (2 * camera.aspect));
                    RenderPipeline.SubmitRenderRequest(camera, request);
                    CaptureDiningRoom(Path.Combine(FamilyPlayFrames, $"{++frame:D2}.png"));
                    Vector3 Pixel(Vector2 point) => camera.WorldToScreenPoint(host.Coordinates.CellToWorld.MultiplyPoint3x4(point));
                    var destination = refuge.HasValue ? Pixel(new Vector2(refuge.Value.X + .5f, refuge.Value.Y + .5f)) : default;
                    world.Medicine.TryReadChildcare(focus, out string guardian, out string care);
                    foreach (var (index, pos) in cast)
                    {
                        var worker = workers[index];
                        var pixel = Pixel(pos);
                        Assert.That(world.Bodies.TryReadAge(worker.Id, out var age), Is.True);
                        Assert.That(residents.TryRead(worker.Id, out var actor), Is.True);
                        Assert.That(world.TryReadProficiency(worker.Id, "proficiency:social", out var xp), Is.True);
                        Assert.That(world.Environment.Query.TryGetValue(EnvironmentChannels.ToxicGas, worker.Cell, out var gas), Is.True);
                        var recent = residents.GetRecentActivity(worker.Id);
                        var entry = scene is "tag" or "shop" ? recent.FirstOrDefault(e => e.KindId == "journal:paired-play") :
                            recent.FirstOrDefault(e => e.Description.Contains("대피"));
                        var next = worker.NextCell ?? worker.Cell;
                        rows.Add(string.Join("\t", frame, moment, Number(save.residents.clock), focus, partner ?? "", worker.Id,
                            Number(age.Years), age.Stage, actor.PlayRole, actor.Action, actor.ActivityId, guardian, care, worker.Cell,
                            Number(Mathf.Lerp(worker.Cell.X, next.X, worker.TravelFraction)),
                            Number(Mathf.Lerp(worker.Cell.Y, next.Y, worker.TravelFraction)), Mathf.RoundToInt(pixel.x),
                            renderTarget.height - Mathf.RoundToInt(pixel.y), refuge?.ToString() ?? "", Mathf.RoundToInt(destination.x),
                            renderTarget.height - Mathf.RoundToInt(destination.y), Number(gas), Number(xp), actor.PlaySessions,
                            worker.Bag.Count("ration-plate"), (entry.Description ?? "").Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' ')));
                    }
                }
                File.WriteAllLines(EvidencePath(Path.Combine(FamilyPlayFrames, "frames.tsv")), rows);
            }
            finally { camera.targetTexture = null; }
            static string Number(double value) => value.ToString("R", CultureInfo.InvariantCulture);
        }
    }
}
