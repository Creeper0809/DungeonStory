using System.Collections;
using System.Globalization;
using System.IO;
using System.Linq;
using DungeonStory.Tests.WorldContracts;
using DungeonStory.World.Expeditions;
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
        private static bool GuardLifeOnly => System.Environment.GetEnvironmentVariable("DUNGEONSTORY_QA_GUARD_LIFE") == "1";
        private static IEnumerator guardLifeCapture;

        private static IEnumerator CaptureGuardLife()
        {
            CharacterPerformanceTests.InjuryAndPracticeAffectSpeedRiskAndQualityAcrossReload();
            ResidentPerformanceTests.InjuryAndTreatmentChangeOnlyThatResidentsNeedRates();
            ResidentBodyTests.InjuredCarrierSlowsWhileOtherCarrierKeepsPaceAndBothDeliver();
            HealthBodyContractTests.ProsthesisAndAugmentChangeOnlyTheirOwnPartAndSurviveCapture();
            CharacterRecruitmentTests.HungryCustomerConsumesOnlyPaidMerchandise();
            CharacterRecruitmentTests.HungryInvaderConsumesOnlyEdibleLoot();
            CharacterRecruitmentTests.CustomerTreeOnInvaderLeavesTheRaidActionUnselected();
            GuardLifeTests.CustomersRaidersAndResidentsKeepTheirNeedsThroughReload();
            const string folder = "guard-life-frames";
            Directory.CreateDirectory(EvidencePath(folder));
            string trace = EvidencePath(Path.Combine(folder, "frames.tsv"));
            File.WriteAllText(trace, "frame\tmoment\tid\trole\tactivity\tx\ty\tsatiety\tstock\twound\tpart\tpixelX\tpixelY\n");
            host.SetSimulationSpeed(0);
            var camera = host.WorldCamera;
            var previousTarget = camera.targetTexture;
            renderTarget = new RenderTexture(2560, 1440, 24, RenderTextureFormat.ARGB32);
            Assert.That(renderTarget.Create(), Is.True);
            camera.targetTexture = renderTarget;
            var request = new RenderPipeline.StandardRequest { destination = renderTarget };
            Assert.That(RenderPipeline.SupportsRenderRequest(camera, request), Is.True);
            int frame = 0;
            CellCoord? anchor = null;
            try
            {
                foreach (var (world, id, moment) in GuardLifeTests.Frames())
                {
                    if (!ReferenceEquals(world, host.World))
                    {
                        host.ReplaceWorld(world, host.Coordinates);
                        host.SetSimulationSpeed(0);
                    }
                    // The campaign panel redraws the fortress on its normal unscaled interval.
                    double refreshAt = Time.realtimeSinceStartupAsDouble + .20;
                    do { yield return null; } while (Time.realtimeSinceStartupAsDouble < refreshAt);
                    var guard = world.Campaign.Guards.SingleOrDefault(g => g.Id == id);
                    var root = host.GetComponent<UIDocument>().rootVisualElement;
                    Vector3 observed;
                    CellCoord cell;
                    if (world.Captivity.TryRead(id, out var captive))
                    {
                        if (root.Q("campaign-layer").ClassListContains("is-open"))
                        {
                            SelectTool("campaign-close", false);
                            yield return null;
                        }
                        cell = captive.Cell;
                        observed = host.Coordinates.GetCellCenterWorld(cell);
                    }
                    else
                    {
                        var fortress = host.transform.Find("Fortress Grid");
                        Assert.That(fortress != null && fortress.gameObject.activeInHierarchy, Is.True, moment);
                        var sprite = fortress.Find("Garrison").GetComponentsInChildren<SpriteRenderer>()
                            .Single(r => r.name == (guard.IsPatrol ? "Patrol" : guard.EntryId));
                        Assert.That(sprite.enabled && sprite.sprite != null, Is.True, moment);
                        Assert.That(camera.cullingMask & (1 << sprite.gameObject.layer), Is.Not.Zero, moment);
                        observed = sprite.bounds.center;
                        cell = guard.Cell;
                        Assert.That(host.Coordinates.WorldToCell(observed), Is.EqualTo(cell), moment);
                    }
                    var previousPosition = camera.transform.position;
                    float previousSize = camera.orthographicSize;
                    var previousRect = camera.rect;
                    try
                    {
                        // Hold the camera until the subject crosses a floor or walks near the edge.
                        if (!anchor.HasValue || anchor.Value.Y != cell.Y || Mathf.Abs(anchor.Value.X - cell.X) > 3)
                            anchor = cell;
                        camera.rect = new Rect(0, 0, 1, 1);
                        camera.orthographicSize = Mathf.Max(host.Coordinates.CellHeight * 2, host.Coordinates.CellWidth * 2.7f);
                        camera.transform.position = host.Coordinates.GetCellCenterWorld(anchor.Value) - host.Coordinates.Normal * 10;
                        var pixel = camera.WorldToScreenPoint(observed);
                        Assert.That(pixel.z, Is.Positive, moment);
                        Assert.That(camera.pixelRect.Contains(pixel), Is.True, moment);
                        RenderPipeline.SubmitRenderRequest(camera, request);
                        CaptureDiningRoom(Path.Combine(folder, $"{++frame:D3}.png"));
                        var injuries = GuardLifeTests.ReadBody(world, id).Where(p => p.Health < p.MaxHealth).ToArray();
                        string damagedPart = string.Join(", ", injuries.Select(p => p.Label));
                        bool imprisoned = world.Captivity.TryRead(id, out _);
                        string data = string.Join("\t", frame, moment, id, imprisoned ? "prisoner" : "guard", imprisoned ? ExpeditionGuardActivity.Captured : guard.Activity,
                            cell.X, cell.Y, F(GuardLifeTests.ReadHunger(world, id)), world.Campaign.RationsRemaining,
                            F(injuries.Sum(p => p.MaxHealth - p.Health)), damagedPart, F(pixel.x), F(renderTarget.height - pixel.y));
                        File.AppendAllText(trace, data + "\n");
                    }
                    finally
                    {
                        camera.transform.position = previousPosition;
                        camera.orthographicSize = previousSize;
                        camera.rect = previousRect;
                    }
                }
            }
            finally { camera.targetTexture = previousTarget; }

            static string F(double value) => value.ToString("G12", CultureInfo.InvariantCulture);
        }
    }
}
