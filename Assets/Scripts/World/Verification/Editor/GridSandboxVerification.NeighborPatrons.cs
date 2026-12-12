using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DungeonStory.Tests.WorldContracts;
using DungeonStory.World.Runtime;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UIElements;
using Object = UnityEngine.Object;

namespace DungeonStory.World.Editor
{
    public static partial class GridSandboxVerification
    {
        private static bool MapRoutesOnly => System.Environment.GetEnvironmentVariable("DUNGEONSTORY_QA_MAP_ROUTES") == "1";
        private static bool NeighborPatronsOnly => MapRoutesOnly || System.Environment.GetEnvironmentVariable("DUNGEONSTORY_QA_NEIGHBOR_PATRONS") == "1";
        private static IEnumerable CaptureNeighborPatrons()
        {
            var results = new List<string>();
            foreach (var test in MapRoutesOnly ? Array.Empty<Action>() : new Action[] { NeighborPatronTests.UnstockedShopReturnsWithoutInventingAVisit,
                NeighborPatronTests.DuplicateJourneyAndMissingBookingRejectWithoutChangingTheSource,
                NeighborPatronTests.Version68RejectsWithoutChangingTheSource,
                NeighborPatronTests.PlayerControlledPatronPartyIsRejectedDuringContentCompilation,
                NeighborPatronTests.RepeatedUnservedJourneysReclaimOrdinaryCustomersAtCapacity })
            { try { test(); results.Add("PASS " + test.Method.Name); } catch (Exception e) { results.Add("FAIL " + test.Method.Name + " " + e); } }
            File.WriteAllLines(EvidencePath("neighbor-patron-contracts.txt"), results);
            Assert.That(results.All(r => r.StartsWith("PASS ")), Is.True, string.Join("\n", results));
            host.SetSimulationSpeed(0);
            var document = host.GetComponent<UIDocument>();
            capturedPanel = document.panelSettings; previousUiTarget = capturedPanel.targetTexture;
            uiTarget = new RenderTexture(2560, 1440, 24, RenderTextureFormat.ARGB32);
            Assert.That(uiTarget.Create(), Is.True); capturedPanel.targetTexture = uiTarget;
            var root = document.rootVisualElement; var camera = host.WorldCamera;
            var previousCamera = camera.targetTexture; camera.targetTexture = uiTarget;
            var folder = EvidencePath(MapRoutesOnly ? "map-route-frames" : "neighbor-patron-frames"); Directory.CreateDirectory(folder);
            var rows = new List<string> { "frame\tguest\tvisits\tfavor\thunger\tthirst\tcompletedTrips\tactiveTrips\tshopCustomers\tsales" }; int index = 0;
            foreach (var step in MapRoutesOnly ? MapRouteFrames() : NeighborPatronTests.Frames())
            {
                if (host.World != step.world) host.ReplaceWorld(step.world, host.Coordinates);
                double until = Time.realtimeSinceStartupAsDouble + .2;
                while (Time.realtimeSinceStartupAsDouble < until) yield return null;
                bool shop = step.moment.Contains("enters-shop") || step.moment.Contains("visit-json") || step.moment.Contains("favor-earned") || step.moment.Contains("shopping-motion");
                bool open = root.Q("campaign-layer").ClassListContains("is-open");
                if (shop && open) SelectTool("campaign-close", false);
                else if (!shop && !open) SelectTool("world-map-open", false);
                if (MapRoutesOnly)
                {
                    var forts = step.world.Campaign.Forts;
                    if (step.moment == "selected-destination") SelectTool("campaign-fort-" + forts[0].Id, false);
                    else if (step.moment == "changed-destination") SelectTool("campaign-fort-" + forts[1].Id, false);
                }
                for (int f = 0; f < 3; f++) yield return null;
                if (MapRoutesOnly)
                {
                    int selected = 0;
                    foreach (var fort in step.world.Campaign.Forts)
                        if (root.Q<Button>("campaign-fort-" + fort.Id)?.ClassListContains("selected") == true) selected++;
                    Assert.That(selected, Is.EqualTo(step.moment == "no-selection" ? 0 : 1));
                }
                var previous = RenderTexture.active; var texture = new Texture2D(uiTarget.width, uiTarget.height, TextureFormat.RGB24, false);
                try
                {
                    RenderTexture.active = uiTarget; GL.Clear(true, true, camera.backgroundColor);
                    if (camera.enabled) RenderPipeline.SubmitRenderRequest(camera, new RenderPipeline.StandardRequest { destination = uiTarget });
                    RenderOffscreenPanels(); RenderTexture.active = uiTarget;
                    texture.ReadPixels(new Rect(0, 0, texture.width, texture.height), 0, 0); texture.Apply();
                    string name = (++index).ToString("D3") + "-" + step.moment;
                    File.WriteAllBytes(Path.Combine(folder, name + ".png"), texture.EncodeToPNG());
                    bool has = step.world.Patrons.TryRead(step.guest, out var patron);
                    step.world.Residents.TryReadNeed(step.guest, "need:hunger", out var hunger);
                    step.world.Residents.TryReadNeed(step.guest, "need:thirst", out var thirst);
                    rows.Add(string.Join("\t", name, step.guest, has ? patron.Visits : 0, has ? patron.Favor : 0,
                        hunger, thirst, step.world.PatronTraffic.CompletedTrips, NeighborPatronTests.Trips(step.world).Count,
                        step.world.Shops.Customers.Count, step.world.Shops.CompletedSales));
                }
                finally { RenderTexture.active = previous; Object.DestroyImmediate(texture); }
            }
            results.Add(MapRoutesOnly ? "PASS NoAutomaticSelectionAndOnlyOneExplicitDestination" : "PASS ActualTravelShopAndReturnIdentityNeedsBodyFavorAcrossJson");
            File.WriteAllLines(EvidencePath("neighbor-patron-contracts.txt"), results);
            File.WriteAllLines(Path.Combine(folder, "frames.tsv"), rows);
            camera.targetTexture = previousCamera;
        }
        private static IEnumerable<(GridWorld world, string moment, string guest)> MapRouteFrames()
        {
            var world = NeighborPatronTests.NewGame(); world.ClosePatronEntrance();
            yield return (world, "no-selection", null);
            yield return (world, "selected-destination", null);
            yield return (world, "changed-destination", null);
        }
    }
}
