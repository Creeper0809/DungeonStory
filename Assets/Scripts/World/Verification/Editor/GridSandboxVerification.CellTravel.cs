using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DungeonStory.Tests.WorldContracts;
using DungeonStory.World.Expeditions;
using DungeonStory.World.Runtime;
using DungeonStory.World.WorldMap;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UIElements;
using Object = UnityEngine.Object;

namespace DungeonStory.World.Editor
{
    public static partial class GridSandboxVerification
    {
        private static bool CellTravelOnly => System.Environment.GetEnvironmentVariable("DUNGEONSTORY_QA_CELL_TRAVEL") == "1";
        private static IEnumerable CaptureCellTravel()
        {
            var results = new List<string>();
            foreach (var test in new Action[] { CellExpeditionTests.CoordinatesReusePhysicalSuppliesCrewAndNeedsAcrossAllJourneyPhases,
                CellExpeditionTests.ArrivalDiscoversTheFortButOnlyAnExplicitCommandEntersSiege,
                CellExpeditionTests.WaitingPartyCanCampRestoreAndResumeWithTheSameTravelOwner,
                CellExpeditionTests.OutsideCoordinatesAndMismatchedWaitingCheckpointRejectWithoutMovingResidents,
                WorldJourneySupplyTests.CancelPartialPreparationPreservesDeliveredAndCarriedGoods,
                ExpeditionContractTests.ScoutsOpenGateAndAnotherCompanyTakesFort })
            {
                try { test(); results.Add("PASS " + test.Method.Name); }
                catch (Exception error) { results.Add("FAIL " + test.Method.Name + " " + error); }
            }
            File.WriteAllLines(EvidencePath("cell-travel-contracts.txt"), results);
            Assert.That(results.All(r => r.StartsWith("PASS ")), Is.True, string.Join("\n", results));
            host.SetSimulationSpeed(0);
            var document = host.GetComponent<UIDocument>();
            capturedPanel = document.panelSettings; previousUiTarget = capturedPanel.targetTexture;
            uiTarget = new RenderTexture(2560, 1440, 24, RenderTextureFormat.ARGB32);
            Assert.That(uiTarget.Create(), Is.True); capturedPanel.targetTexture = uiTarget;
            var camera = host.WorldCamera; var previousCamera = camera.targetTexture; camera.targetTexture = uiTarget;
            var root = document.rootVisualElement;
            var folder = EvidencePath("cell-travel-frames"); Directory.CreateDirectory(folder);
            var rows = new List<string> { "frame\tphase\tparty\tq\tr\tknownCells\tknownSites\thunger" }; int index = 0;
            foreach (var step in CellTravelFrames((world, cell) => ClickMapCell(world, cell, root),
                () => { SelectTool("campaign-resident-" + WorldJourneySupplyTests.First, false); SelectTool("campaign-depart", false); },
                () => SelectTool("campaign-depart", false), () => SelectTool("campaign-withdraw", false)))
            {
                if (host.World != step.world) host.ReplaceWorld(step.world, host.Coordinates);
                double until = Time.realtimeSinceStartupAsDouble + .2;
                while (Time.realtimeSinceStartupAsDouble < until) yield return null;
                if (!root.Q("campaign-layer").ClassListContains("is-open")) SelectTool("world-map-open", false);
                for (int i = 0; i < 3; i++) yield return null;
                if ((step.world.Campaign.Phase == ExpeditionPhase.Outbound || step.world.Campaign.Phase == ExpeditionPhase.Waiting) &&
                    step.world.Campaign.Mode == ExpeditionMode.Travel)
                {
                    Assert.That(root.Q<Button>("campaign-depart").text, Is.EqualTo("선택한 칸으로 이동"), "Restored coordinate travel must retain its destination selection.");
                    Assert.That(root.Q<Label>("campaign-target-hint").text, Does.Contain("목적지"));
                }
                if (step.moment == "02-fog-cell-selected")
                {
                    string hint = root.Q<Label>("campaign-target-hint").text;
                    Assert.That(hint, Does.Contain("미탐사")); Assert.That(hint, Does.Not.Contain("편도"));
                }
                var previous = RenderTexture.active; var image = new Texture2D(2560, 1440, TextureFormat.RGB24, false);
                try
                {
                    RenderTexture.active = uiTarget; GL.Clear(true, true, camera.backgroundColor);
                    if (camera.enabled) RenderPipeline.SubmitRenderRequest(camera, new RenderPipeline.StandardRequest { destination = uiTarget });
                    RenderOffscreenPanels(); RenderTexture.active = uiTarget;
                    image.ReadPixels(new Rect(0, 0, 2560, 1440), 0, 0); image.Apply();
                    string name = (++index).ToString("D3") + "-" + step.moment;
                    File.WriteAllBytes(Path.Combine(folder, name + ".png"), image.EncodeToPNG());
                    var region = step.world.Campaign.Region;
                    rows.Add(string.Join("\t", name, step.world.Campaign.Phase, step.world.Campaign.TravelPartyId,
                        step.world.Campaign.TravelCell.Q, step.world.Campaign.TravelCell.R,
                        region.Cells.Count(c => step.world.Information.Knowledge.IsKnown(c.Cell)),
                        region.Sites.Count(s => step.world.Information.Knowledge.HasSite(s.Id)),
                        step.world.Residents.TryReadNeed(WorldJourneySupplyTests.First, "need:hunger", out var hunger) ? hunger : -1));
                }
                finally { RenderTexture.active = previous; Object.DestroyImmediate(image); }
            }
            File.WriteAllLines(Path.Combine(folder, "frames.tsv"), rows);
            results.Add("PASS ActualFogCellClickDepartureWaitingRedirectRestoreAndReturnUI");
            results.Add("PASS RestoredDestinationSelectionAndTransferOriginPreviewUI");
            File.WriteAllLines(EvidencePath("cell-travel-contracts.txt"), results);
            camera.targetTexture = previousCamera;
        }
        private static void ClickMapCell(GridWorld world, HexCoord cell, VisualElement root)
        {
            var chart = root.Q("campaign-chart");
            var home = chart.Query<Label>().ToList().Single(l => l.text == "던전 본거지").worldBound.center;
            var site = world.Campaign.Region.Sites.First(s => s.IsAttackTarget && world.Information.Knowledge.HasSite(s.Id));
            var button = root.Q<Button>("campaign-fort-" + site.Id);
            var basis = new Vector2(Mathf.Sqrt(3) * (site.Cell.Q + site.Cell.R * .5f), site.Cell.R * 1.5f);
            float scale = Vector2.Dot(button.worldBound.center - home, basis) / basis.sqrMagnitude;
            var point = home + new Vector2(Mathf.Sqrt(3) * (cell.Q + cell.R * .5f), cell.R * 1.5f) * scale;
            var picked = root.panel.Pick(point);
            Assert.That(picked != null && (picked == chart || chart.Contains(picked)), Is.True, "The actual map cell must be clickable outside HUD panels.");
            using var click = ClickEvent.GetPooled(new Event { type = EventType.MouseUp, button = 0, mousePosition = point });
            click.target = picked; picked.SendEvent(click);
        }
        private static IEnumerable<(GridWorld world, string moment)> CellTravelFrames(Action<GridWorld, HexCoord> select,
            Action depart, Action redirect, Action returnHome)
        {
            var world = CellExpeditionTests.NewGame(); var target = CellExpeditionTests.HiddenCell(world);
            yield return (world, "01-unexplored-map");
            select(world, target);
            yield return (world, "02-fog-cell-selected");
            depart(); Assert.That(world.Campaign.Destination.Value.Cell, Is.EqualTo(target));
            string party = world.Campaign.TravelPartyId;
            yield return (world, "03-same-resident-departed");
            for (int i = 0; i < 10 && world.Campaign.Phase == ExpeditionPhase.Outbound; i++)
            { CellExpeditionTests.Step(world, 2); yield return (world, "outbound-" + i.ToString("D2")); }
            world = CellExpeditionTests.Reload(world);
            yield return (world, "04-travel-restored");
            CellExpeditionTests.Until(world, () => world.Campaign.Phase == ExpeditionPhase.Waiting, "UI expedition never reached its cell.");
            yield return (world, "05-arrived-and-waiting");
            world = CellExpeditionTests.Reload(world); yield return (world, "06-waiting-restored");
            var next = world.Campaign.Region.Cells.First(c => c.Terrain.Passable && c.Cell != target &&
                c.Cell != world.Campaign.Region.Home && c.Cell.DistanceTo(target) <= 2 &&
                world.Campaign.Region.TryFindPath(target, c.Cell, out _)).Cell;
            select(world, next); yield return (world, "07-second-cell-selected");
            redirect(); Assert.That(world.Campaign.TravelPartyId, Is.EqualTo(party));
            for (int i = 0; i < 5 && world.Campaign.Phase == ExpeditionPhase.Outbound; i++)
            { CellExpeditionTests.Step(world, 1); yield return (world, "redirect-" + i.ToString("D2")); }
            CellExpeditionTests.Until(world, () => world.Campaign.Phase == ExpeditionPhase.Waiting, "Redirected UI expedition did not arrive.");
            yield return (world, "08-same-party-second-arrival");
            returnHome(); Assert.That(world.Campaign.Phase, Is.EqualTo(ExpeditionPhase.Returning));
            world = CellExpeditionTests.Reload(world); yield return (world, "09-return-restored");
            for (int i = 0; i < 8 && world.Campaign.Phase != ExpeditionPhase.Home; i++)
            { CellExpeditionTests.Step(world, 2); yield return (world, "return-" + i.ToString("D2")); }
            CellExpeditionTests.Until(world, () => world.Campaign.Phase == ExpeditionPhase.Home, "UI resident did not return home.");
            yield return (world, "10-original-resident-home");
            // Obtain the transfer unlock by completing the existing real fortress/capture/return fixture.
            world = WorldTransferTests.Frames().First(s => s.moment == "returned-and-admitted-once").world;
            yield return (world, "11-unlocked-transfer-origin");
            world.Campaign.Region.TryGetSite(WorldTransferTests.Fort, out var portal);
            next = world.Campaign.Region.Cells.First(c => c.Terrain.Passable && c.Cell != portal.Cell &&
                c.Cell != world.Campaign.Region.Home && !world.Campaign.Region.Sites.Any(s => s.Cell == c.Cell) &&
                world.Campaign.Region.TryFindPath(world.Campaign.Region.Home, c.Cell, out var homePath) &&
                world.Campaign.Region.TryFindPath(portal.Cell, c.Cell, out var portalPath) && homePath.Count != portalPath.Count).Cell;
            select(world, next); yield return (world, "12-home-origin-preview");
            var root = host.GetComponent<UIDocument>().rootVisualElement;
            var origin = root.Q<DropdownField>("campaign-transfer-origin");
            string label = world.Campaign.Forts.Single(f => f.Id == WorldTransferTests.Fort).Label;
            origin.value = origin.choices.Single(c => c.Contains(label));
            yield return (world, "13-transfer-origin-preview");
            world.Campaign.Region.TryFindPath(portal.Cell, next, out var route);
            double seconds = 0;
            for (int i = 1; i < route.Count; i++) seconds += world.Campaign.Region.StepSeconds(route[i - 1], route[i]);
            Assert.That(root.Q<Label>("campaign-status").text, Does.Contain($"경로 {route.Count - 1}칸 · 편도 {seconds:0.#}초"));
        }
    }
}
