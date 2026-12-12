using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DungeonStory.Tests.WorldContracts;
using DungeonStory.World.Expeditions;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UIElements;
using Object = UnityEngine.Object;

namespace DungeonStory.World.Editor
{
    public static partial class GridSandboxVerification
    {
        private static bool TransfersOnly => System.Environment.GetEnvironmentVariable("DUNGEONSTORY_QA_TRANSFERS") == "1";
        private static IEnumerable CaptureTransfers()
        {
            var core = new TravelTransferTests();
            var results = new List<string>();
            foreach (var test in new Action[] {
                core.OutwardTransferPreservesPartyMembersOriginAndMissionDestination,
                core.ReturnTransferFromEnabledGateCompletesOriginalHomeRoute,
                core.LockedEndpointsSameEndpointAndNonHomePairRejectWithoutMutation,
                core.MissingPartyRejectsWithoutMutation,
                core.MidEdgeHeldAndRestingPartiesRejectWithoutMutation,
                core.RescuedFriendlyFollowerCannotTransferIndependently,
                core.CaptiveFollowerTransfersWithCarrierAndSettlesAfterJsonRestore,
                WorldTransferTests.DefeatUnlocksTransfersAndSameWoundedCrewBagsAndCaptiveSurviveReload,
                WorldTransferTests.ActualEncounterAndFieldBattleRejectTransfers,
                WorldJourneySupplyTests.CancelPartialPreparationPreservesDeliveredAndCarriedGoods })
            {
                try { test(); results.Add("PASS " + test.Method.Name); }
                catch (Exception error) { results.Add("FAIL " + test.Method.Name + " " + error); }
            }
            File.WriteAllLines(EvidencePath("transfer-contracts.txt"), results);
            Assert.That(results.All(r => r.StartsWith("PASS ")), Is.True, string.Join("\n", results));
            host.SetSimulationSpeed(0);
            var document = host.GetComponent<UIDocument>();
            capturedPanel = document.panelSettings; previousUiTarget = capturedPanel.targetTexture;
            uiTarget = new RenderTexture(2560, 1440, 24, RenderTextureFormat.ARGB32);
            Assert.That(uiTarget.Create(), Is.True); capturedPanel.targetTexture = uiTarget;
            var root = document.rootVisualElement; var camera = host.WorldCamera;
            var previousCamera = camera.targetTexture; camera.targetTexture = uiTarget;
            var folder = EvidencePath("transfer-frames"); Directory.CreateDirectory(folder);
            var rows = new List<string> { "frame\tmoment\tphase\tparty\tcell\tunlocked\tawaiting\tcaptive\tstock" }; int index = 0;
            foreach (var step in WorldTransferTests.Frames(world =>
            {
                SelectTool("campaign-fort-" + WorldTransferTests.Fort, false);
                SelectTool("campaign-mode-direct", false);
                foreach (var id in WorldJourneySupplyTests.Crew) SelectTool("campaign-resident-" + id, false);
                root.Q<Foldout>("journey-supplies-toggle").value = true;
                root.Q<IntegerField>("journey-rally-x").value = WorldJourneySupplyTests.Rally.X;
                root.Q<IntegerField>("journey-rally-y").value = WorldJourneySupplyTests.Rally.Y;
                root.Q<DropdownField>("journey-source").index = 0;
                var item = root.Q<DropdownField>("journey-item");
                item.index = item.choices.IndexOf(UnityEditor.AssetDatabase.LoadAssetAtPath<DungeonStory.World.Content.WorldContentCatalogSO>("Assets/Settings/World/SandboxContent/WorldCatalog.asset").ItemDisplayName("wood"));
                root.Q<IntegerField>("journey-units").value = 3;
                SelectTool("journey-add", false); SelectTool("journey-prepare", false);
            }, world => SelectTool("journey-start", false), world => SelectTool("campaign-transfer-home", false), (world, target) =>
            {
                SelectTool("campaign-fort-" + target, false);
                root.Q<DropdownField>("campaign-transfer-origin").index = 1;
                SelectTool("campaign-resident-" + WorldTransferTests.Scout, false);
                SelectTool("campaign-depart", false);
            }))
            {
                if (host.World != step.world) host.ReplaceWorld(step.world, host.Coordinates);
                double until = Time.realtimeSinceStartupAsDouble + .15;
                while (Time.realtimeSinceStartupAsDouble < until) yield return null;
                if (!root.Q("campaign-layer").ClassListContains("is-open")) SelectTool("world-map-open", false);
                if (step.world.Campaign.Phase == ExpeditionPhase.Home) root.Q<Foldout>("journey-supplies-toggle").value = true;
                if (step.world.Campaign.Phase == ExpeditionPhase.Siege && !root.Q("campaign-layer").ClassListContains("siege")) SelectTool("campaign-enter-site", false);
                for (int f = 0; f < 3; f++) yield return null;
                var previous = RenderTexture.active; var texture = new Texture2D(uiTarget.width, uiTarget.height, TextureFormat.RGB24, false);
                try
                {
                    RenderTexture.active = uiTarget; GL.Clear(true, true, camera.backgroundColor);
                    if (camera.enabled) RenderPipeline.SubmitRenderRequest(camera, new RenderPipeline.StandardRequest { destination = uiTarget });
                    RenderOffscreenPanels(); RenderTexture.active = uiTarget;
                    texture.ReadPixels(new Rect(0, 0, texture.width, texture.height), 0, 0); texture.Apply();
                    string name = (++index).ToString("D3") + "-" + step.moment;
                    File.WriteAllBytes(Path.Combine(folder, name + ".png"), texture.EncodeToPNG());
                    int stock = step.world.CaptureCheckpoint(false).construction.workers.Where(w => WorldJourneySupplyTests.Crew.Contains(w.id)).Sum(w => w.bag.Sum(s => s.count));
                    rows.Add(string.Join("\t", name, step.moment, step.world.Campaign.Phase, step.world.Campaign.TravelPartyId,
                        step.world.Campaign.TravelCell, step.world.Campaign.IsTransferUnlocked(WorldTransferTests.Fort), step.world.Campaign.AwaitingTransfer, step.captive, stock));
                }
                finally { RenderTexture.active = previous; Object.DestroyImmediate(texture); }
            }
            File.WriteAllLines(Path.Combine(folder, "frames.tsv"), rows);
            camera.targetTexture = previousCamera;
        }
    }
}
