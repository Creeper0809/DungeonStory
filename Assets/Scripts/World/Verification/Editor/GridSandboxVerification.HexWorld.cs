using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using DungeonStory.Tests.WorldContracts;
using DungeonStory.World.Environment;
using DungeonStory.World.Expeditions;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UIElements;

namespace DungeonStory.World.Editor
{
    public static partial class GridSandboxVerification
    {
        private static bool HexWorldOnly => System.Environment.GetEnvironmentVariable("DUNGEONSTORY_QA_HEX_WORLD") == "1";
        private static IEnumerable CaptureHexWorld()
        {
            HexWorldGenerationTests.Verify();
            HexCampaignTests.Verify();
            File.WriteAllText(EvidencePath("hex-world-contracts.txt"), "PASS generation radius/seed/connectivity/invalid input; real new-game map, outbound/return reload, same-grid destination, legacy expedition and journal.\n");
            host.SetSimulationSpeed(0);
            var document = host.GetComponent<UIDocument>();
            capturedPanel = document.panelSettings;
            previousUiTarget = capturedPanel.targetTexture;
            uiTarget = new RenderTexture(2560, 1440, 24, RenderTextureFormat.ARGB32);
            Assert.That(uiTarget.Create(), Is.True);
            capturedPanel.targetTexture = uiTarget;
            var output = EvidencePath("hex-world-frames"); Directory.CreateDirectory(output);
            var evidence = new List<string> { "frame\tseed\tphase\tcell\tnext\tfraction\tremaining" };
            var actions = new List<string> { "width\theight\tsite\tpicked\tselected" };
            int frame = 0;
            foreach (int seed in new[] { 111, 222, 333 })
            {
                var world = HexCampaignTests.NewGame(seed);
                host.ReplaceWorld(world, host.Coordinates);
                yield return null;
                SelectTool("world-map-open", false);
                for (int i = 0; i < 5; i++) yield return null;
                foreach (var step in VerifySiteButtons()) yield return step;
                if (seed == 111)
                {
                    foreach (var dimensions in new[] { (width: 1920, height: 1200), (width: 2560, height: 1440) })
                    {
                        uiTarget.Release(); uiTarget.width = dimensions.width; uiTarget.height = dimensions.height;
                        Assert.That(uiTarget.Create(), Is.True);
                        for (int i = 0; i < 5; i++) yield return null;
                        foreach (var step in VerifySiteButtons()) yield return step;
                        Capture("resize-" + dimensions.width + "x" + dimensions.height);
                    }
                }
                Capture("seed-" + seed);
            }
            var active = host.World;
            Assert.That(active.Campaign.TryDepart(HexCampaignTests.Fort, new[] { HexCampaignTests.Scout }, ExpeditionMode.Direct, out var reason), Is.True, reason);
            for (int i = 0; i < 24; i++)
            {
                active.Tick(1, new EnvironmentStepInputs(20, 70));
                yield return null;
                Capture("travel-" + i.ToString("D2"));
                if (i == 5)
                {
                    active = HexCampaignTests.Reload(active);
                    host.ReplaceWorld(active, host.Coordinates);
                    yield return null; SelectTool("world-map-open", false);
                }
                if (active.Campaign.Phase == ExpeditionPhase.Siege) break;
            }
            File.WriteAllLines(Path.Combine(output,"frames.tsv"), evidence);
            File.WriteAllLines(Path.Combine(output,"ui-actions.tsv"), actions);
            yield break;

            IEnumerable VerifySiteButtons()
            {
                RenderOffscreenPanels();
                var root = document.rootVisualElement;
                var chart = root.Q("campaign-chart");
                foreach (var site in host.World.Campaign.Region.Sites)
                {
                    var name = "campaign-fort-" + site.Id;
                    var button = root.Q<Button>(name);
                    if (!host.World.Information.Knowledge.HasSite(site.Id))
                    { Assert.That(button,Is.Null,"Unknown site must not have a hidden clickable button."); continue; }
                    Assert.That(button, Is.Not.Null, name);
                    Assert.That(chart.worldBound.Contains(button.worldBound.center), Is.True, "Site button left the chart: " + site.Id);
                    var picked = root.panel.Pick(button.worldBound.center);
                    Assert.That(picked != null && (picked == button || button.Contains(picked)), Is.True, "Site center did not hit its button: " + site.Id);
                    SelectTool(name, false);
                    for (int i = 0; i < 2; i++) yield return null;
                    Assert.That(button.ClassListContains("selected"), Is.True, "Actual UI selection did not select " + site.Id);
                    actions.Add(string.Join("\t", uiTarget.width, uiTarget.height, site.Id, true, true));
                }
                SelectTool("campaign-fort-" + HexCampaignTests.Fort, false);
                for (int i = 0; i < 2; i++) yield return null;
            }

            void Capture(string name)
            {
                RenderOffscreenPanels();
                var previous = RenderTexture.active;
                var texture = new Texture2D(uiTarget.width, uiTarget.height, TextureFormat.RGB24, false);
                try
                {
                    RenderTexture.active = uiTarget; texture.ReadPixels(new Rect(0,0,texture.width,texture.height),0,0); texture.Apply();
                    File.WriteAllBytes(Path.Combine(output,name+".png"), texture.EncodeToPNG());
                }
                finally { RenderTexture.active = previous; UnityEngine.Object.DestroyImmediate(texture); }
                var c = host.World.Campaign;
                evidence.Add(string.Join("\t",++frame,c.Region.Seed,c.Phase,c.TravelCell,c.NextTravelCell,c.TravelFraction,c.TravelRemaining));
            }
        }
    }
}
