using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DungeonStory.Tests.WorldContracts;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UIElements;
using Object = UnityEngine.Object;

namespace DungeonStory.World.Editor
{
    public static partial class GridSandboxVerification
    {
        private static bool JourneyCareOnly => System.Environment.GetEnvironmentVariable("DUNGEONSTORY_QA_JOURNEY_CARE") == "1";
        private static IEnumerable CaptureJourneyCare()
        {
            var core = new JourneyCareContractTests();
            var results = new List<string>();
            foreach (var check in new Action[] {
                core.CampPausesTravelButEncounterHoldInterruptsWithoutCompletingRest,
                core.ConsumedNpcSuppliesStayConsumedAcrossJsonRestore,
                core.ResidentsShareOriginalStockAndOnlyOneConsumesItsLastUnit,
                core.RestUsesElapsedTimeAndJsonRestoreCompletesOnlyOnce,
                core.InvalidPackOrCampRejectsBeforeInstallingAnySavedCare,
                core.TreatmentInterruptionEndsClaimWithoutReportingCompletion,
                WorldJourneySupplyTests.OtherShipmentReservationsAndMassLimitRejectWithoutStartingPreparation,
                WorldJourneySupplyTests.CancelPartialPreparationPreservesDeliveredAndCarriedGoods,
                WorldJourneySupplyTests.InvalidPreparationStockAndOrphanCampRejectWithoutAlteringLiveWorld,
                WorldJourneySupplyTests.ActualMixedShipmentsLoadOriginalBagsAndCareSurvivesReload,
                WorldJourneySupplyTests.AlternateFoodUsesTheSamePreparationAndServingContracts,
                GuardLifeTests.PatrollerEatsReturnsToDutyAndReturnsInCustodyWithTheSameInjuries,
                ExpeditionActorParityTests.AwayNeedsAdvanceOnceAcrossReloadAndReturn,
                WorldTravelTradeTests.FieldTradeUsesActualBagCapacityAndReloadDoesNotRepeatPayment,
                WorldTravelCaptureTests.WinningResidentsBringTheSameWoundedRaidersHomeAndAdmitOnce })
            {
                try { check(); results.Add("PASS " + check.Method.Name); }
                catch (Exception error) { results.Add("FAIL " + check.Method.Name + " " + error); }
            }
            File.WriteAllLines(EvidencePath("journey-care-contracts.txt"), results);
            Assert.That(results.All(r => r.StartsWith("PASS ")), Is.True, string.Join("\n", results));
            host.SetSimulationSpeed(0);
            var document = host.GetComponent<UIDocument>();
            capturedPanel = document.panelSettings; previousUiTarget = capturedPanel.targetTexture;
            uiTarget = new RenderTexture(2560, 1440, 24, RenderTextureFormat.ARGB32);
            Assert.That(uiTarget.Create(), Is.True); capturedPanel.targetTexture = uiTarget;
            var root = document.rootVisualElement;
            var camera = host.WorldCamera; var previousTarget = camera.targetTexture; camera.targetTexture = uiTarget;
            var folder = EvidencePath("journey-frames"); Directory.CreateDirectory(folder);
            var records = new List<string> { "frame\tmoment\tphase\tpreparing\tstock\tbag" }; int index = 0;
            var banner = new Label { name = "journey-qa-observation" };
            banner.style.position = Position.Absolute; banner.style.left = 24; banner.style.top = 94; banner.style.fontSize = 22;
            banner.style.color = new Color(.95f, .88f, .65f); banner.style.backgroundColor = new Color(.04f, .08f, .1f, .94f);
            banner.style.paddingLeft = 12; banner.style.paddingRight = 12; banner.style.paddingTop = 8; banner.style.paddingBottom = 8;
            banner.pickingMode = PickingMode.Ignore; root.Add(banner);
            foreach (var step in WorldJourneySupplyTests.Frames(world =>
            {
                SelectTool("campaign-fort-" + HexCampaignTests.Fort, false);
                SelectTool("campaign-mode-recon", false);
                foreach (var id in WorldJourneySupplyTests.Crew) SelectTool("campaign-resident-" + id, false);
                root.Q<Foldout>("journey-supplies-toggle").value = true;
                root.Q<IntegerField>("journey-rally-x").value = WorldJourneySupplyTests.Rally.X;
                root.Q<IntegerField>("journey-rally-y").value = WorldJourneySupplyTests.Rally.Y;
                root.Q<DropdownField>("journey-source").index = 0;
                foreach (var row in WorldJourneySupplyTests.Request)
                {
                    var choice = root.Q<DropdownField>("journey-item");
                    int at = choice.choices.IndexOf(UnityEditor.AssetDatabase.LoadAssetAtPath<DungeonStory.World.Content.WorldContentCatalogSO>("Assets/Settings/World/SandboxContent/WorldCatalog.asset").ItemDisplayName(row.Item));
                    Assert.That(at, Is.GreaterThanOrEqualTo(0), row.Item); choice.index = at;
                    root.Q<IntegerField>("journey-units").value = row.Units; SelectTool("journey-add", false);
                }
                SelectTool("journey-prepare", false);
            }, world => SelectTool("journey-start", false), world => SelectTool("journey-camp", false)))
            {
                if (host.World != step.world) host.ReplaceWorld(step.world, host.Coordinates);
                if (banner.parent != root) root.Add(banner);
                bool home = step.moment.StartsWith("hauling-") || step.moment == "partial-delivery-restored";
                double until = Time.realtimeSinceStartupAsDouble + .20;
                while (Time.realtimeSinceStartupAsDouble < until) yield return null;
                bool open = root.Q("campaign-layer").ClassListContains("is-open");
                if (home && open) SelectTool("campaign-close", false);
                if (!home && !open) SelectTool("world-map-open", false);
                if (!home) root.Q<Foldout>("journey-supplies-toggle").value = true;
                else
                {
                    var center = host.Coordinates.GetCellCenterWorld(new CellCoord(9, 1));
                    camera.transform.position = new Vector3(center.x, center.y, -10);
                    camera.orthographicSize = Mathf.Max(host.Coordinates.CellHeight * 2, host.Coordinates.CellWidth * 21 / (2 * camera.aspect));
                }
                for (int f = 0; f < 3; f++) yield return null;
                string bag = step.world.Construction.Workforce.TryReadWorker(WorldJourneySupplyTests.Courier, out var porter) ? porter.Bag.Total.ToString() : "0";
                banner.text = (home ? "실제 보급 운반" : "출정 준비 · 섭취 · 야영") + " / " + step.moment +
                    "\n집결지 " + (step.world.Outfitting.View?.Stock.Total ?? 0) + "개 · 운반자 가방 " + bag + "개";
                yield return null;
                var previous = RenderTexture.active; var texture = new Texture2D(uiTarget.width, uiTarget.height, TextureFormat.RGB24, false);
                try
                {
                    RenderTexture.active = uiTarget; GL.Clear(true, true, camera.backgroundColor);
                    if (camera.enabled) RenderPipeline.SubmitRenderRequest(camera, new RenderPipeline.StandardRequest { destination = uiTarget });
                    RenderOffscreenPanels(); RenderTexture.active = uiTarget;
                    texture.ReadPixels(new Rect(0, 0, texture.width, texture.height), 0, 0); texture.Apply();
                    string name = (++index).ToString("D3") + "-" + step.moment;
                    File.WriteAllBytes(Path.Combine(folder, name + ".png"), texture.EncodeToPNG());
                    records.Add(string.Join("\t", name, step.moment, step.world.Campaign.Phase, step.world.Outfitting.IsPreparing, step.world.Outfitting.View?.Stock.Total ?? 0, bag));
                }
                finally { RenderTexture.active = previous; Object.DestroyImmediate(texture); }
            }
            File.WriteAllLines(Path.Combine(folder, "frames.tsv"), records);
            banner.RemoveFromHierarchy(); camera.targetTexture = previousTarget;
        }
    }
}
